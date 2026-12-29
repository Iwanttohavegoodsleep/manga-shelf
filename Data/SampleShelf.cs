using System.Text.Json;
using MangaShelf.Models;

namespace MangaShelf.Data;

/// <summary>Well-known titles, saved from AniList, for guests and for trying the app out.</summary>
public static class SampleShelf
{
    public static async Task<List<Manga>> ReadAsync(string contentRoot)
    {
        await using var stream = File.OpenRead(Path.Combine(contentRoot, "Data", "sample-shelf.json"));
        return await JsonSerializer.DeserializeAsync<List<Manga>>(stream) ?? [];
    }
}
