using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MangaShelf.Models;

namespace MangaShelf.Reading;

/// <summary>The reading server could not help. The message is written for the reader.</summary>
public class ReadingException(string message, Exception? innerException = null) : Exception(message, innerException);

public class SuwayomiOptions
{
    public string Url { get; set; } = "";
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    /// <summary>Language of the sources to use.</summary>
    public string Language { get; set; } = "en";
}

/// <summary>
/// Talks to a Suwayomi server, which knows how to read from each manga site.
/// Only this app talks to it; the browser never does.
/// </summary>
public class SuwayomiClient
{
    private const string LockMark = "🔒";
    private const int MaxImageBytes = 40 * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly string _language;

    public SuwayomiClient(HttpClient http, SuwayomiOptions options)
    {
        _http = http;
        _language = options.Language;
        if (!Uri.TryCreate(options.Url, UriKind.Absolute, out var address))
        {
            return;
        }

        http.BaseAddress = address;
        http.Timeout = TimeSpan.FromSeconds(60);
        http.MaxResponseContentBufferSize = MaxImageBytes;
        if (options.User != "")
        {
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.User}:{options.Password}")));
        }
    }

    public bool IsConfigured => _http.BaseAddress is not null;

    public async Task<IReadOnlyList<(string Id, string Name)>> GetSourcesAsync(CancellationToken cancel)
    {
        var data = await QueryAsync("{ sources { nodes { id name lang } } }", new { }, cancel);
        return data.GetProperty("sources").GetProperty("nodes").EnumerateArray()
            .Where(source => Text(source, "lang") == _language)
            .Select(source => (Text(source, "id"), Text(source, "name")))
            .ToList();
    }

    public async Task<IReadOnlyList<SourceManga>> SearchAsync(
        string sourceId, string sourceName, string search, CancellationToken cancel)
    {
        var data = await QueryAsync(
            "mutation ($input: FetchSourceMangaInput!) { fetchSourceManga(input: $input) { mangas { id title } } }",
            new { input = new { source = sourceId, type = "SEARCH", query = search, page = 1 } }, cancel);
        return data.GetProperty("fetchSourceManga").GetProperty("mangas").EnumerateArray()
            .Take(12)
            .Select(manga => new SourceManga(manga.GetProperty("id").GetInt32(), Text(manga, "title"), sourceName))
            .ToList();
    }

    public async Task<SourceManga> GetMangaAsync(int id, CancellationToken cancel)
    {
        var data = await QueryAsync(
            "query ($id: Int!) { manga(id: $id) { title source { name } } }", new { id }, cancel);
        var manga = data.GetProperty("manga");
        var source = manga.GetProperty("source") is { ValueKind: JsonValueKind.Object } found ? Text(found, "name") : "";
        return new SourceManga(id, Text(manga, "title"), source);
    }

    public async Task<(string Authors, string Description)> GetDetailsAsync(int id, CancellationToken cancel)
    {
        var data = await QueryAsync(
            "mutation ($input: FetchMangaInput!) { fetchManga(input: $input) { manga { author artist description } } }",
            new { input = new { id } }, cancel);
        var manga = data.GetProperty("fetchManga").GetProperty("manga");
        // Both fields can list several people, and often the same ones in another order.
        var names = $"{Text(manga, "author")},{Text(manga, "artist")}"
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        return (string.Join(", ", names), Text(manga, "description"));
    }

    /// <summary>The chapters that can be read, in reading order. Locked ones are left out.</summary>
    public async Task<IReadOnlyList<SourceChapter>> GetChaptersAsync(int mangaId, CancellationToken cancel)
    {
        var data = await QueryAsync(
            "mutation ($input: FetchChaptersInput!) { fetchChapters(input: $input) { chapters { id name chapterNumber } } }",
            new { input = new { mangaId } }, cancel);
        return data.GetProperty("fetchChapters").GetProperty("chapters").EnumerateArray()
            .Where(chapter => !Text(chapter, "name").Contains(LockMark))
            .Select(chapter => new SourceChapter(
                chapter.GetProperty("id").GetInt32(),
                Math.Round(chapter.GetProperty("chapterNumber").GetDouble(), 3),
                Text(chapter, "name").Replace("💵", "(preview)").Trim()))
            .GroupBy(chapter => chapter.Number >= 0 ? (object)chapter.Number : chapter.Name)
            .Select(copies => copies.First())
            .OrderBy(chapter => chapter.Number)
            .ToList();
    }

    /// <summary>The addresses of a chapter's pages, for <see cref="GetImageAsync"/>.</summary>
    public async Task<IReadOnlyList<string>> GetPagesAsync(int chapterId, CancellationToken cancel)
    {
        var data = await QueryAsync(
            "mutation ($input: FetchChapterPagesInput!) { fetchChapterPages(input: $input) { pages } }",
            new { input = new { chapterId } }, cancel);
        return data.GetProperty("fetchChapterPages").GetProperty("pages").EnumerateArray()
            .Select(page => page.GetString() ?? "")
            .ToList();
    }

    public Task<byte[]> GetThumbnailAsync(int mangaId, CancellationToken cancel) =>
        GetImageAsync($"/api/v1/manga/{mangaId}/thumbnail", cancel);

    public async Task<byte[]> GetImageAsync(string path, CancellationToken cancel)
    {
        // The address must stay on the reading server, whatever a source sends.
        if (!path.StartsWith("/api/", StringComparison.Ordinal))
        {
            throw new ReadingException("This source sent a page address the app doesn't trust.");
        }

        try
        {
            using var response = await _http.GetAsync(path, cancel);
            response.EnsureSuccessStatusCode();
            var image = await response.Content.ReadAsByteArrayAsync(cancel);
            return Images.TypeOf(image) is null ? throw new ReadingException("This page is not a picture.") : image;
        }
        catch (Exception exception) when (IsTrouble(exception, cancel))
        {
            throw NoAnswer(exception);
        }
    }

    private async Task<JsonElement> QueryAsync(string query, object variables, CancellationToken cancel)
    {
        if (!IsConfigured)
        {
            throw new ReadingException("No manga server is connected yet.");
        }

        try
        {
            using var response = await _http.PostAsJsonAsync("/api/graphql", new { query, variables }, cancel);
            response.EnsureSuccessStatusCode();
            var answer = await response.Content.ReadFromJsonAsync<JsonElement>(cancel);
            return answer.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
                && !data.EnumerateObject().Any(part => part.Value.ValueKind == JsonValueKind.Null)
                    ? data
                    : throw new ReadingException("This source didn't answer. Try again in a moment.");
        }
        catch (Exception exception) when (IsTrouble(exception, cancel))
        {
            throw NoAnswer(exception);
        }
    }

    private static bool IsTrouble(Exception exception, CancellationToken cancel) =>
        exception is HttpRequestException or JsonException
        || exception is TaskCanceledException && !cancel.IsCancellationRequested;

    private static ReadingException NoAnswer(Exception exception) =>
        new("The manga server didn't answer. Try again in a moment.", exception);

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.ToString() : "";
}
