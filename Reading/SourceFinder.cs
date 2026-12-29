using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using MangaShelf.Models;
using Microsoft.Extensions.Caching.Memory;

namespace MangaShelf.Reading;

/// <summary>Finds which reading source to use for a manga. Answers are remembered for a while.</summary>
public partial class SourceFinder(SuwayomiClient server, IMemoryCache cache)
{
    /// <summary>These show the first pages only, so they are used last.</summary>
    private static readonly HashSet<string> PreviewSources = ["BookWalker"];

    private static readonly TimeSpan SearchTime = TimeSpan.FromSeconds(14);
    private static readonly TimeSpan ShortMemory = TimeSpan.FromMinutes(15);

    // Shared by everyone, so a burst of searches can't swamp the small server.
    private static readonly SemaphoreSlim Slots = new(12);

    public bool IsConfigured => server.IsConfigured;

    public static bool IsPreview(string source) => PreviewSources.Contains(source);

    /// <summary>Searches every source at once. Sources that fail or are too slow are left out.</summary>
    public async Task<IReadOnlyList<SourceManga>> SearchAsync(string search, CancellationToken cancel)
    {
        var sources = await RememberAsync("sources", TimeSpan.FromMinutes(10), () => server.GetSourcesAsync(cancel));

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(SearchTime);
        var found = await Task.WhenAll(sources.Select(source => TryAsync(() => RememberAsync(
            $"search:{source.Id}:{search.ToLowerInvariant()}", ShortMemory,
            () => server.SearchAsync(source.Id, source.Name, search, deadline.Token)))));
        cancel.ThrowIfCancellationRequested();
        return found.SelectMany(hits => hits ?? []).ToList();
    }

    /// <summary>Finds every source that seems to have this manga, by any of its names.</summary>
    public async Task<IReadOnlyList<SourceManga>> FindMatchesAsync(Manga manga, CancellationToken cancel)
    {
        // The romaji name comes first in the list and is the one sites use when they don't use the English one.
        var names = manga.AltTitleList.Prepend(manga.Title).Where(name => Plain(name) != "").ToList();
        foreach (var name in names.Take(2))
        {
            var hits = await SearchAsync(SearchText(name), cancel);
            var matches = hits.Where(hit => names.Any(known => IsSameTitle(known, hit.Title))).ToList();
            if (matches.Count > 0)
            {
                return matches;
            }
        }

        return [];
    }

    /// <summary>
    /// Picks the source with the most chapters. Some sites list chapters but block the pictures,
    /// so a source only counts if its first page really opens.
    /// </summary>
    public async Task<(OpenSource? Best, IReadOnlyList<string> Blocked)> PickBestAsync(
        IEnumerable<SourceManga> matches, string authors, CancellationToken cancel)
    {
        var candidates = (await CheckAsync(matches, cancel)).Where(candidate => candidate.Chapters.Count > 0).ToList();
        var ranked = candidates
            .Where(candidate => candidate.Opens)
            .OrderBy(candidate => IsPreview(candidate.Manga.Source))
            .ThenByDescending(candidate => candidate.Chapters.Count);

        foreach (var candidate in ranked)
        {
            var details = await DetailsAsync(candidate.Manga.Id, cancel);
            if (IsSameAuthor(authors, details.Authors))
            {
                return (new OpenSource(candidate.Manga, candidate.Chapters, details.Authors, details.Description), []);
            }
        }

        return (null, candidates.Where(candidate => !candidate.Opens).Select(candidate => candidate.Manga.Source).ToList());
    }

    /// <summary>Gets the chapters of each match and tries to open one page.</summary>
    public async Task<IReadOnlyList<Candidate>> CheckAsync(IEnumerable<SourceManga> matches, CancellationToken cancel) =>
        await Task.WhenAll(matches.Take(8).Select(async match =>
        {
            var chapters = await TryAsync(() => ChaptersAsync(match.Id, cancel)) ?? [];
            var opens = chapters is [var first, ..]
                && await RememberAsync($"opens:{first.Id}", ShortMemory, async () =>
                    await TryAsync(() => GetPageAsync(first.Id, 1, cancel)) is not null);
            cancel.ThrowIfCancellationRequested();
            return new Candidate(match, chapters, opens);
        }));

    public record Candidate(SourceManga Manga, IReadOnlyList<SourceChapter> Chapters, bool Opens);

    public Task<SourceManga> MangaAsync(int id, CancellationToken cancel) =>
        RememberAsync($"manga:{id}", TimeSpan.FromHours(6), () => server.GetMangaAsync(id, cancel));

    public Task<IReadOnlyList<SourceChapter>> ChaptersAsync(int mangaId, CancellationToken cancel) =>
        RememberAsync($"chapters:{mangaId}", ShortMemory, () => server.GetChaptersAsync(mangaId, cancel));

    public Task<IReadOnlyList<string>> PagesAsync(int chapterId, CancellationToken cancel) =>
        RememberAsync($"pages:{chapterId}", TimeSpan.FromMinutes(25), () => server.GetPagesAsync(chapterId, cancel));

    /// <summary>One page's picture. Sites often fail once, so it is tried twice.</summary>
    /// <returns>Null if the chapter has no such page.</returns>
    public async Task<byte[]?> GetPageAsync(int chapterId, int number, CancellationToken cancel)
    {
        var pages = await PagesAsync(chapterId, cancel);
        if (number < 1 || number > pages.Count)
        {
            return null;
        }

        try
        {
            return await server.GetImageAsync(pages[number - 1], cancel);
        }
        catch (ReadingException)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), cancel);
            return await server.GetImageAsync(pages[number - 1], cancel);
        }
    }

    private async Task<(string Authors, string Description)> DetailsAsync(int id, CancellationToken cancel)
    {
        try
        {
            var details = await RememberAsync($"details:{id}", ShortMemory, () => server.GetDetailsAsync(id, cancel));
            return (details.Authors, CleanDescription(details.Description));
        }
        catch (ReadingException)
        {
            return ("", ""); // The chapters open, and that is what counts.
        }
    }

    private static async Task<T?> TryAsync<T>(Func<Task<T>> work)
    {
        await Slots.WaitAsync();
        try
        {
            return await work();
        }
        catch (Exception exception) when (exception is ReadingException or OperationCanceledException)
        {
            return default;
        }
        finally
        {
            Slots.Release();
        }
    }

    // Two readers asking the same thing at once share one request. Failures are not remembered.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Asking = new();

    private async Task<T> RememberAsync<T>(string key, TimeSpan time, Func<Task<T>> ask)
    {
        key = "reading:" + key;
        if (cache.TryGetValue(key, out T? known))
        {
            return known!;
        }

        var turn = Asking.GetOrAdd(key, _ => new SemaphoreSlim(1));
        await turn.WaitAsync();
        try
        {
            if (cache.TryGetValue(key, out known))
            {
                return known!;
            }

            return cache.Set(key, await ask(), time);
        }
        finally
        {
            turn.Release();
            Asking.TryRemove(key, out _);
        }
    }

    // Comparing titles and authors.

    /// <summary>Lower-case letters and digits only, in any alphabet.</summary>
    public static string Plain(string text) =>
        string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    /// <summary>Same name, with or without a subtitle, or a named edition of it. Coloured versions don't count.</summary>
    public static bool IsSameTitle(string known, string found)
    {
        var name = Plain(found);
        var main = Plain(known.Split(':')[0]);
        return name != "" && (name == Plain(known) || name == main
            || main.Length > 5 && name.StartsWith(main) && Edition().IsMatch(found) && !Coloured().IsMatch(found));
    }

    /// <summary>True if they share a name, or if either side doesn't say. Name order differs between sites.</summary>
    public static bool IsSameAuthor(string known, string found)
    {
        var ours = Words(known);
        var theirs = Words(found);
        return ours.Count == 0 || theirs.Count == 0 || ours.Overlaps(theirs);

        static HashSet<string> Words(string names) => names == "Unknown"
            ? []
            : NotLetters().Split(names.ToLowerInvariant()).Where(word => word.Length > 2).ToHashSet();
    }

    private static string SearchText(string title) => Punctuation().Replace(title.Split(':')[0], " ").Trim();

    private static string CleanDescription(string text)
    {
        text = MarkdownLink().Replace(text, "$1");
        text = Markup().Replace(text, "");
        text = Spaces().Replace(WebUtility.HtmlDecode(text), " ").Trim();
        return text.Length > 1500 ? text[..1500] : text;
    }

    [GeneratedRegex("edition|official", RegexOptions.IgnoreCase)]
    private static partial Regex Edition();

    [GeneratedRegex("colou?r", RegexOptions.IgnoreCase)]
    private static partial Regex Coloured();

    [GeneratedRegex(@"\P{L}+")]
    private static partial Regex NotLetters();

    [GeneratedRegex("[!’']")]
    private static partial Regex Punctuation();

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex MarkdownLink();

    [GeneratedRegex("<[^>]+>|[*_#]")]
    private static partial Regex Markup();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
