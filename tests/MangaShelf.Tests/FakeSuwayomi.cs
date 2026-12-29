using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace MangaShelf.Tests;

/// <summary>
/// Stands in for the reading server and for picture downloads. Three sources have Attack on Titan:
/// "Free" opens, "Shop" has mostly locked chapters, and "Blocked" lists the most but its pages don't open.
/// </summary>
public class FakeSuwayomi : HttpMessageHandler
{
    public static readonly byte[] Picture = [0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3];
    private const string Lock = "🔒 ";

    private static readonly (int Id, string Source, string Title, string Author, string[] Chapters)[] Mangas =
    [
        (11, "Free", "Shingeki no Kyojin", "ISAYAMA Hajime", ["Chapter 1", "Chapter 2", "Chapter 3"]),
        (12, "Shop", "Attack on Titan", "Hajime Isayama", ["Chapter 1", Lock + "Chapter 2", Lock + "Chapter 3", Lock + "Chapter 4"]),
        (13, "Blocked", "Attack on Titan", "Hajime Isayama", ["Chapter 1", "Chapter 2", "Chapter 3", "Chapter 4", "Chapter 5"]),
        (14, "Free", "Attack on Titan (Fan Colored)", "Someone Else", ["Chapter 1"]),
        (15, "Free", "Only Here", "New Author, New Artist", ["Oneshot"]),
        (16, "Free", "Taken down", "Hajime Isayama", [])
    ];

    public bool IsDown { get; set; }
    public List<string> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        lock (Requests)
        {
            Requests.Add($"{request.RequestUri} {request.Headers.Authorization}");
        }

        if (IsDown)
        {
            throw new HttpRequestException("down");
        }

        if (request.Method == HttpMethod.Get)
        {
            // Page addresses look like /api/page/1101/2: manga 11, chapter 1, page 2.
            return request.RequestUri!.AbsolutePath.StartsWith("/api/page/13")
                ? new HttpResponseMessage(HttpStatusCode.Forbidden)
                : new HttpResponseMessage { Content = new ByteArrayContent(Picture) };
        }

        var body = await request.Content!.ReadFromJsonAsync<JsonElement>(cancel);
        return new HttpResponseMessage
        {
            Content = JsonContent.Create(new { data = Answer(body.GetProperty("query").GetString()!, body.GetProperty("variables")) })
        };
    }

    private static object Answer(string query, JsonElement variables)
    {
        if (query.Contains("sources {"))
        {
            return new
            {
                sources = new
                {
                    nodes = new[] { "Free", "Shop", "Blocked" }.Select(name => new { id = name, name, lang = "en" })
                        .Append(new { id = "Other", name = "Other", lang = "fr" })
                }
            };
        }

        if (query.Contains("manga(id: $id)"))
        {
            var manga = Find(variables.GetProperty("id").GetInt32());
            return new { manga = new { title = manga.Title, source = new { name = manga.Source } } };
        }

        var input = variables.GetProperty("input");
        if (query.Contains("fetchSourceManga("))
        {
            // Like the real sites, a search finds any title that shares a word.
            var words = input.GetProperty("query").GetString()!.ToLowerInvariant().Split(' ');
            var source = input.GetProperty("source").GetString();
            var mangas = Mangas
                .Where(manga => manga.Source == source && words.Any(manga.Title.ToLowerInvariant().Contains))
                .Select(manga => new { id = manga.Id, title = manga.Title });
            return new { fetchSourceManga = new { mangas } };
        }

        if (query.Contains("fetchManga("))
        {
            var manga = Find(input.GetProperty("id").GetInt32());
            return new { fetchManga = new { manga = new { author = manga.Author, artist = string.Join(", ", manga.Author.Split(", ").Reverse()), description = "**A** story" } } };
        }

        if (query.Contains("fetchChapters("))
        {
            var id = input.GetProperty("mangaId").GetInt32();
            var chapters = Find(id).Chapters
                .Select((name, index) => new { id = id * 100 + index + 1, name, chapterNumber = index + 1 })
                .Reverse(); // Sites list the newest first.
            return new { fetchChapters = new { chapters } };
        }

        var chapter = input.GetProperty("chapterId").GetInt32();
        return new { fetchChapterPages = new { pages = new[] { $"/api/page/{chapter}/1", $"/api/page/{chapter}/2" } } };
    }

    private static (int Id, string Source, string Title, string Author, string[] Chapters) Find(int id) =>
        Mangas.Single(manga => manga.Id == id);
}
