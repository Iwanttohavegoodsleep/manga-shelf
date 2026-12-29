using MangaShelf.Models;

namespace MangaShelf.Reading;

/// <summary>
/// Serves covers from this server, because the page draws them in its own style and a browser
/// only allows that for pictures from the same site. Each cover is downloaded once.
/// </summary>
public class Covers(string dataDirectory, IHttpClientFactory clients, SuwayomiClient server)
{
    public const string ClientName = "covers";

    private readonly string _directory = Directory.CreateDirectory(Path.Combine(dataDirectory, "covers")).FullName;

    public async Task<byte[]?> GetAsync(Manga manga, CancellationToken cancel)
    {
        var fromAniList = Uri.TryCreate(manga.CoverImageUrl, UriKind.Absolute, out var address)
            && address.Scheme == Uri.UriSchemeHttps
            && address.Host.EndsWith(".anilist.co", StringComparison.OrdinalIgnoreCase);
        var name = fromAniList && manga.AniListId is int id ? $"a{id}"
            : manga.SourceMangaId is int source ? $"s{source}"
            : null;
        if (name is null)
        {
            return null;
        }

        var path = Path.Combine(_directory, name);
        if (File.Exists(path))
        {
            return await File.ReadAllBytesAsync(path, cancel);
        }

        try
        {
            var image = fromAniList
                ? await clients.CreateClient(ClientName).GetByteArrayAsync(address, cancel)
                : await server.GetThumbnailAsync(manga.SourceMangaId!.Value, cancel);
            if (Images.TypeOf(image) is null)
            {
                return null;
            }

            // Written elsewhere first, so a half-finished file is never served.
            var temporary = $"{path}.{Guid.NewGuid():N}";
            await File.WriteAllBytesAsync(temporary, image, cancel);
            File.Move(temporary, path, overwrite: true);
            return image;
        }
        catch (Exception exception) when (exception is HttpRequestException or ReadingException)
        {
            return null;
        }
    }
}
