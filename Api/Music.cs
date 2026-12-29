using System.Text.Json;
using System.Text.RegularExpressions;

namespace MangaShelf.Api;

/// <summary>
/// Songs come from a "music" folder in the data directory, not from the app itself, because most free
/// music may be used but not passed on. songs.json gives their names.
/// </summary>
public static partial class Music
{
    public record Song(string Name, string File, string By = "", string Length = "");

    public static async Task<IReadOnlyList<Song>> ListAsync(string dataDirectory)
    {
        var folder = Path.Combine(dataDirectory, "music");
        var list = Path.Combine(folder, "songs.json");
        if (!File.Exists(list))
        {
            return [];
        }

        await using var stream = File.OpenRead(list);
        var songs = await JsonSerializer.DeserializeAsync<List<Song>>(stream, JsonSerializerOptions.Web) ?? [];
        return songs.Where(song => FileName().IsMatch(song.File) && File.Exists(Path.Combine(folder, song.File))).ToList();
    }

    public static IResult Get(string dataDirectory, string file, HttpResponse response)
    {
        var path = Path.Combine(dataDirectory, "music", file);
        if (!FileName().IsMatch(file) || !File.Exists(path))
        {
            return Results.NotFound();
        }

        response.Headers.CacheControl = "private, max-age=86400";
        return Results.File(path, file.EndsWith(".mp3") ? "audio/mpeg" : "audio/ogg", enableRangeProcessing: true);
    }

    [GeneratedRegex(@"^[A-Za-z0-9_-]+\.(ogg|mp3)$")]
    private static partial Regex FileName();
}
