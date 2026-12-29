namespace MangaShelf.Api;

/// <summary>
/// The same app runs in two ways: for its owner, or for guests on a sharing link. Guests each get
/// a private temporary shelf and can't save anything to the server.
/// </summary>
public record AppMode(bool IsGuest)
{
    /// <summary>Where the database, covers, music and saved chapters live.</summary>
    public static string DataDirectory(IConfiguration configuration) =>
        Path.GetFullPath(configuration["DataDirectory"] ?? "data");
}
