using System.Net;
using System.Text;
using System.Text.Json;

namespace MangaShelf.Tests;

/// <summary>Stands in for AniList, so tests never use the network.</summary>
public class FakeAniList : HttpMessageHandler
{
    // Shaped like a real AniList answer, recorded on 2026-12-28 and shortened.
    public const string AttackOnTitan = """
        {
          "id": 53390,
          "title": { "english": "Attack on Titan", "romaji": "Shingeki no Kyojin", "native": "進撃の巨人" },
          "synonyms": ["SnK", "AoT"],
          "description": "Humanity hides behind walls &amp; waits.\n<br><br>\n(Source: Kodansha USA)\n<br><br>\n<i>__Note:__ Includes two extra chapters.</i> ~!Eren did it.!~",
          "chapters": 141,
          "volumes": 34,
          "status": "FINISHED",
          "format": "MANGA",
          "startDate": { "year": 2009 },
          "averageScore": 84,
          "genres": ["Action", "Drama"],
          "coverImage": { "extraLarge": "https://s4.anilist.co/cover.jpg" },
          "staff": { "edges": [
            { "role": "Assistant", "node": { "name": { "full": "Tatsuya Endou" } } },
            { "role": "Story & Art", "node": { "name": { "full": "Hajime Isayama" } } },
            { "role": "Touch-up Art & Lettering (English)", "node": { "name": { "full": "Steve Wands" } } },
            { "role": "Translator (English)", "node": { "name": { "full": "Ko Ransom" } } }
          ] }
        }
        """;

    public const string Sparse = """
        {
          "id": 2,
          "title": { "english": null, "romaji": "Lost Girls", "native": null },
          "synonyms": [], "description": null, "chapters": null, "volumes": null, "status": null,
          "format": "NOVEL", "startDate": { "year": null }, "averageScore": null, "genres": [],
          "coverImage": { "extraLarge": null }, "staff": { "edges": [] }
        }
        """;

    public int Calls { get; private set; }
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public Exception? Failure { get; set; }
    public string Body { get; set; } = Answer(AttackOnTitan, Sparse);

    public static string Answer(params string[] media) =>
        $$"""{ "data": { "Page": { "media": [{{string.Join(',', media)}}] } } }""";

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        if (Failure is not null)
        {
            throw Failure;
        }

        // A lookup by ID gets only that manga, as it would from AniList.
        var body = Body;
        using var sent = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        if (sent.RootElement.GetProperty("variables").TryGetProperty("id", out var id))
        {
            body = id.GetInt32() switch
            {
                53390 => Answer(AttackOnTitan),
                2 => Answer(Sparse),
                _ => Answer()
            };
        }

        return new HttpResponseMessage(Status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
    }
}
