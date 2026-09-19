using System.Net.Http.Json;
using System.Text.Json;
using MangaShelf.Models;

namespace MangaShelf.Services;

public class AniListClient
{
    private const string SearchQuery = """
        query ($search: String!) {
          Page(page: 1, perPage: 5) {
            media(search: $search, type: MANGA) {
              id
              title {
                english
                romaji
              }
              averageScore
              genres
              siteUrl
              coverImage {
                large
              }
              staff(perPage: 10) {
                edges {
                  role
                  node {
                    name {
                      full
                    }
                  }
                }
              }
            }
          }
        }
        """;

    private readonly HttpClient _httpClient;

    public AniListClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<IReadOnlyList<Manga>> SearchAsync(string query)
    {
        var request = new
        {
            query = SearchQuery,
            variables = new { search = query }
        };

        using var response = await _httpClient.PostAsJsonAsync("", request);
        response.EnsureSuccessStatusCode();

        using var document = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync());

        if (document.RootElement.TryGetProperty("errors", out var errors))
        {
            throw new JsonException($"AniList returned an error: {errors}");
        }

        if (!document.RootElement.TryGetProperty("data", out var data)
            || !data.TryGetProperty("Page", out var page)
            || page.ValueKind == JsonValueKind.Null
            || !page.TryGetProperty("media", out var mediaItems)
            || mediaItems.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("AniList returned an unexpected response.");
        }

        var results = new List<Manga>();
        foreach (var media in mediaItems.EnumerateArray())
        {
            if (!media.TryGetProperty("id", out var idElement)
                || !idElement.TryGetInt32(out var aniListId))
            {
                continue;
            }

            var title = GetNestedString(media, "title", "english")
                ?? GetNestedString(media, "title", "romaji")
                ?? "Untitled";

            double? score = null;
            if (media.TryGetProperty("averageScore", out var scoreElement)
                && scoreElement.ValueKind == JsonValueKind.Number
                && scoreElement.TryGetDouble(out var averageScore))
            {
                score = averageScore / 10;
            }

            results.Add(new Manga
            {
                AniListId = aniListId,
                Title = title,
                Authors = GetAuthors(media),
                Genres = JoinStringArray(media, "genres"),
                Score = score,
                CoverImageUrl = GetNestedString(media, "coverImage", "large") ?? "",
                SourceUrl = GetString(media, "siteUrl") ?? $"https://anilist.co/manga/{aniListId}"
            });
        }

        return results;
    }

    private static string GetAuthors(JsonElement media)
    {
        if (!media.TryGetProperty("staff", out var staff)
            || staff.ValueKind == JsonValueKind.Null
            || !staff.TryGetProperty("edges", out var edges)
            || edges.ValueKind != JsonValueKind.Array)
        {
            return "Unknown";
        }

        var preferredNames = new List<string>();
        var otherNames = new List<string>();

        foreach (var edge in edges.EnumerateArray())
        {
            var name = GetNestedString(edge, "node", "name", "full");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var role = GetString(edge, "role") ?? "";
            if (role.Contains("Story", StringComparison.OrdinalIgnoreCase)
                || role.Contains("Art", StringComparison.OrdinalIgnoreCase)
                || role.Contains("Creator", StringComparison.OrdinalIgnoreCase))
            {
                preferredNames.Add(name);
            }
            else
            {
                otherNames.Add(name);
            }
        }

        var selectedNames = preferredNames.Count > 0 ? preferredNames : otherNames;
        var distinctNames = selectedNames
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToList();

        return distinctNames.Count > 0 ? string.Join(", ", distinctNames) : "Unknown";
    }

    private static string JoinStringArray(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var values)
            || values.ValueKind != JsonValueKind.Array)
        {
            return "";
        }

        return string.Join(", ", values.EnumerateArray()
            .Where(value => value.ValueKind == JsonValueKind.String)
            .Select(value => value.GetString())
            .Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }

    private static string? GetNestedString(JsonElement element, params string[] propertyNames)
    {
        var current = element;
        foreach (var propertyName in propertyNames)
        {
            if (current.ValueKind != JsonValueKind.Object
                || !current.TryGetProperty(propertyName, out current)
                || current.ValueKind == JsonValueKind.Null)
            {
                return null;
            }
        }

        return current.ValueKind == JsonValueKind.String ? current.GetString() : null;
    }
}
