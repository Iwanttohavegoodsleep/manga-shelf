using MangaShelf.Data;
using MangaShelf.Models;
using Microsoft.Extensions.Caching.Memory;

namespace MangaShelf.Reading;

/// <summary>Puts a manga's chapters together from its source and the files on this server.</summary>
public class Chapters(
    SourceFinder finder, ChapterFiles files, MangaRepository repository, IMemoryCache cache)
{
    public async Task<ChapterList> GetAsync(Manga manga, bool rememberSource, CancellationToken cancel)
    {
        var saved = (await repository.GetSavedAsync(manga.Id)).Where(chapter => chapter.IsReady).ToList();
        if (!finder.IsConfigured)
        {
            return Merge("", [], saved, [], saved.Count > 0 ? null : "No manga server is connected yet.");
        }

        try
        {
            var (source, chapters, blocked) = await FindAsync(manga, rememberSource, cancel);
            return Merge(source, chapters, saved, blocked, null);
        }
        catch (ReadingException exception)
        {
            // Files on this server still open when the reading server doesn't answer.
            return Merge("", [], saved, [], saved.Count > 0 ? null : exception.Message);
        }
    }

    /// <summary>Every source that has this manga, for the source picker.</summary>
    public async Task<IReadOnlyList<SourceChoice>> GetSourcesAsync(Manga manga, CancellationToken cancel)
    {
        var matches = await finder.FindMatchesAsync(manga, cancel);
        if (manga.SourceMangaId is int current && matches.All(match => match.Id != current))
        {
            matches = [await finder.MangaAsync(current, cancel), .. matches];
        }

        return (await finder.CheckAsync(matches, cancel))
            .Select(candidate => new SourceChoice(
                candidate.Manga.Id, candidate.Manga.Title, candidate.Manga.Source,
                candidate.Chapters.Count, SourceFinder.IsPreview(candidate.Manga.Source),
                candidate.Opens, candidate.Manga.Id == manga.SourceMangaId))
            .Where(choice => choice.Chapters > 0)
            .OrderByDescending(choice => choice.Opens)
            .ThenByDescending(choice => choice.Chapters)
            .ToList();
    }

    public async Task<int?> CountPagesAsync(ChapterKey chapter, CancellationToken cancel) => chapter.IsFile
        ? await files.CountPagesAsync(chapter.Id)
        : (await finder.PagesAsync(chapter.Id, cancel)).Count;

    public Task<byte[]?> GetPageAsync(ChapterKey chapter, int number, CancellationToken cancel) => chapter.IsFile
        ? files.GetPageAsync(chapter.Id, number)
        : finder.GetPageAsync(chapter.Id, number, cancel);

    private async Task<(string Source, IReadOnlyList<SourceChapter> Chapters, IReadOnlyList<string> Blocked)> FindAsync(
        Manga manga, bool rememberSource, CancellationToken cancel)
    {
        if (manga.SourceMangaId is int known)
        {
            var chapters = await finder.ChaptersAsync(known, cancel);
            return await FindBetterAsync(manga, chapters.Count, rememberSource, cancel) is { } better
                ? (better.Manga.Source, better.Chapters, [])
                : ((await finder.MangaAsync(known, cancel)).Source, chapters, []);
        }

        var matches = await finder.FindMatchesAsync(manga, cancel);
        var (best, blocked) = await finder.PickBestAsync(matches, manga.Authors, cancel);
        if (best is null)
        {
            return ("", [], blocked);
        }

        if (rememberSource)
        {
            await repository.SetSourceAsync(manga.Id, best.Manga.Id);
        }

        return (best.Manga.Source, best.Chapters, []);
    }

    /// <summary>
    /// A source that was chosen automatically and has only a few of the chapters gives way when
    /// another one, perhaps added later, has more. A source the reader picked always stays.
    /// </summary>
    private async Task<OpenSource?> FindBetterAsync(Manga manga, int count, bool rememberSource, CancellationToken cancel)
    {
        var key = $"better:{manga.Title}:{manga.SourceMangaId}";
        if (manga.IsSourcePicked || count >= (manga.Chapters ?? 40) / 2 || cache.TryGetValue(key, out _))
        {
            return null;
        }

        var (best, _) = await finder.PickBestAsync(await finder.FindMatchesAsync(manga, cancel), manga.Authors, cancel);
        if (best is null || best.Chapters.Count <= count || SourceFinder.IsPreview(best.Manga.Source))
        {
            cache.Set(key, true, TimeSpan.FromHours(1));
            return null;
        }

        if (rememberSource)
        {
            await repository.SetSourceAsync(manga.Id, best.Manga.Id);
        }

        return best;
    }

    private static ChapterList Merge(
        string source, IReadOnlyList<SourceChapter> chapters, List<SavedChapter> saved,
        IReadOnlyList<string> blocked, string? error)
    {
        // A file replaces the same chapter at the source: by ID if it was saved from there, otherwise by number.
        var lines = saved
            .Select(file => new ChapterLine(new ChapterKey(true, file.Id).ToString(), file.Number, file.Name, true))
            .ToList();
        var savedIds = saved.Select(file => file.SourceChapterId).ToHashSet();
        var savedNumbers = saved.Where(file => file.Number >= 0).Select(file => file.Number).ToHashSet();
        lines.AddRange(chapters
            .Where(chapter => !savedIds.Contains(chapter.Id) && !savedNumbers.Contains(chapter.Number))
            .Select(chapter => new ChapterLine(
                new ChapterKey(false, chapter.Id).ToString(), chapter.Number, chapter.Name, false)));
        return new ChapterList(
            source, SourceFinder.IsPreview(source), lines.OrderBy(line => line.Number).ToList(), blocked, error);
    }
}
