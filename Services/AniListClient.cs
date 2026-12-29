using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MangaShelf.Models;
using Microsoft.Extensions.Caching.Memory;

namespace MangaShelf.Services;

public partial class AniListClient(HttpClient httpClient, IMemoryCache cache, AniListRateLimiter rateLimiter)
{
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(10);

    private const string MediaFields = """
        fragment details on Media {
          id
          title { english romaji native }
          synonyms
          description(asHtml: false)
          format
          status
          chapters
          volumes
          startDate { year }
          averageScore
          genres
          siteUrl
          coverImage { extraLarge }
          staff(sort: [RELEVANCE], perPage: 25) {
            edges { role node { name { full } } }
          }
        }
        """;

    private const string SearchQuery = $$"""
        query ($search: String!) {
          Page(page: 1, perPage: 20) {
            media(search: $search, type: MANGA, isAdult: false, sort: [SEARCH_MATCH]) { ...details }
          }
        }
        {{MediaFields}}
        """;

    // A list query, so an unknown ID gives an empty list instead of an error.
    private const string ByIdQuery = $$"""
        query ($id: Int!) {
          Page(page: 1, perPage: 1) {
            media(id: $id, type: MANGA, isAdult: false) { ...details }
          }
        }
        {{MediaFields}}
        """;

    /// <exception cref="AniListException">AniList could not answer. The message can be shown to visitors.</exception>
    public async Task<IReadOnlyList<Manga>> SearchAsync(string search)
    {
        var key = $"anilist-search:{search.Trim().ToLowerInvariant()}";
        if (cache.TryGetValue(key, out IReadOnlyList<Manga>? cached))
        {
            return cached!;
        }

        var results = await QueryAsync(SearchQuery, new { search = search.Trim() });
        cache.Set(key, results, CacheTime);
        foreach (var manga in results)
        {
            cache.Set(IdKey(manga.AniListId!.Value), manga, CacheTime);
        }

        return results;
    }

    /// <summary>Gets one manga, or null if AniList has no such manga.</summary>
    /// <exception cref="AniListException">AniList could not answer. The message can be shown to visitors.</exception>
    public async Task<Manga?> GetAsync(int aniListId)
    {
        if (cache.TryGetValue(IdKey(aniListId), out Manga? cached))
        {
            return cached;
        }

        var manga = (await QueryAsync(ByIdQuery, new { id = aniListId })).FirstOrDefault();
        if (manga is not null)
        {
            cache.Set(IdKey(aniListId), manga, CacheTime);
        }

        return manga;
    }

    private static string IdKey(int aniListId) => $"anilist-id:{aniListId}";

    private async Task<IReadOnlyList<Manga>> QueryAsync(string query, object variables)
    {
        if (!rateLimiter.TryAcquire())
        {
            throw AniListException.TooManyRequests();
        }

        try
        {
            using var response = await httpClient.PostAsJsonAsync("", new { query, variables });
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw AniListException.TooManyRequests();
            }

            response.EnsureSuccessStatusCode();
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            return ParseMedia(document.RootElement);
        }
        catch (HttpRequestException exception)
        {
            throw new AniListException("AniList is unavailable right now. Your shelf still works.", exception);
        }
        catch (TaskCanceledException exception)
        {
            throw new AniListException("AniList took too long to answer. Try again in a moment.", exception);
        }
        catch (JsonException exception)
        {
            throw new AniListException("AniList sent an answer this app doesn't understand.", exception);
        }
    }

    private static List<Manga> ParseMedia(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || root.TryGetProperty("errors", out _)
            || Find(root, "data", "Page", "media") is not { ValueKind: JsonValueKind.Array } mediaItems)
        {
            throw new JsonException("AniList returned an error or an unexpected response.");
        }

        var results = new List<Manga>();
        foreach (var media in mediaItems.EnumerateArray())
        {
            if (GetInt(media, "id") is not int aniListId)
            {
                continue;
            }

            var romaji = GetString(media, "title", "romaji");
            var native = GetString(media, "title", "native");
            var title = GetString(media, "title", "english") ?? romaji ?? native ?? "Untitled";
            var altTitles = new[] { romaji, native }
                .Concat(GetStrings(media, "synonyms"))
                .Where(name => !string.IsNullOrWhiteSpace(name) && name != title)
                .Select(name => name!.ReplaceLineEndings(" ").Trim())
                .Distinct();

            results.Add(new Manga
            {
                AniListId = aniListId,
                Title = title,
                AltTitles = string.Join('\n', altTitles),
                Authors = GetAuthors(media),
                Genres = string.Join(", ", GetStrings(media, "genres")),
                Description = CleanDescription(GetString(media, "description") ?? ""),
                Format = GetString(media, "format") ?? "",
                PublishingStatus = GetString(media, "status") ?? "",
                Chapters = GetInt(media, "chapters") is > 0 and var chapters ? chapters : null,
                Volumes = GetInt(media, "volumes") is > 0 and var volumes ? volumes : null,
                StartYear = GetInt(media, "startDate", "year"),
                Score = GetInt(media, "averageScore") is int score ? score / 10.0 : null,
                CoverImageUrl = GetString(media, "coverImage", "extraLarge") ?? "",
                SourceUrl = $"https://anilist.co/manga/{aniListId}"
            });
        }

        return results;
    }

    private static string GetAuthors(JsonElement media)
    {
        if (Find(media, "staff", "edges") is not { ValueKind: JsonValueKind.Array } edges)
        {
            return "Unknown";
        }

        var names = edges.EnumerateArray()
            .Where(edge => CreatorRole().IsMatch(GetString(edge, "role") ?? ""))
            .Select(edge => GetString(edge, "node", "name", "full"))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToList();

        return names.Count > 0 ? string.Join(", ", names) : "Unknown";
    }

    // The whole role has to match, so "Touch-up Art & Lettering" and "Assistant" don't count.
    // A trailing note is allowed, as in "Art (chapters 1-10)".
    [GeneratedRegex(
        @"^(story|art|story & art|original (creator|story)|creator|illustration)(\s*\(.*\))?$",
        RegexOptions.IgnoreCase)]
    private static partial Regex CreatorRole();

    /// <summary>Turns AniList's HTML synopsis into plain text with line breaks.</summary>
    private static string CleanDescription(string html)
    {
        var text = Spoiler().Replace(html.ReplaceLineEndings("\n"), "");
        text = LineBreak().Replace(text, "\n");
        text = Tag().Replace(text, "");
        text = Bold().Replace(text, "$1");
        text = WebUtility.HtmlDecode(text);
        text = SpaceAroundNewline().Replace(text, "\n");
        return ExtraNewlines().Replace(text, "\n\n").Trim();
    }

    [GeneratedRegex("~!.*?!~", RegexOptions.Singleline)]
    private static partial Regex Spoiler();

    [GeneratedRegex(@"<br\s*/?>\n?", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();

    [GeneratedRegex("</?[a-zA-Z][^>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex("__(.+?)__")]
    private static partial Regex Bold();

    [GeneratedRegex(@"[ \t]*\n[ \t]*")]
    private static partial Regex SpaceAroundNewline();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ExtraNewlines();

    private static JsonElement? Find(JsonElement element, params string[] path)
    {
        foreach (var name in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element))
            {
                return null;
            }
        }

        return element;
    }

    private static string? GetString(JsonElement element, params string[] path) =>
        Find(element, path) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static int? GetInt(JsonElement element, params string[] path) =>
        Find(element, path) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var number)
            ? number
            : null;

    private static IEnumerable<string> GetStrings(JsonElement element, string name) =>
        Find(element, name) is { ValueKind: JsonValueKind.Array } values
            ? values.EnumerateArray()
                .Where(value => value.ValueKind == JsonValueKind.String)
                .Select(value => value.GetString()!)
                .Where(value => !string.IsNullOrWhiteSpace(value))
            : [];
}
