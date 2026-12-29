namespace MangaShelf.Reading;

/// <summary>Recognises pictures by their first bytes, so nothing else is ever shown or saved as a page.</summary>
public static class Images
{
    /// <summary>The picture's media type, or null if it isn't a picture browsers can show.</summary>
    public static string? TypeOf(ReadOnlySpan<byte> file) => file switch
    {
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x89, (byte)'P', (byte)'N', (byte)'G', ..] => "image/png",
        [(byte)'G', (byte)'I', (byte)'F', (byte)'8', ..] => "image/gif",
        [_, _, _, _, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'a', (byte)'v', (byte)'i', ..] => "image/avif",
        [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] =>
            "image/webp",
        _ => null
    };

    public static string ExtensionOf(ReadOnlySpan<byte> file) => TypeOf(file) switch
    {
        "image/jpeg" => "jpg",
        { } type => type["image/".Length..],
        null => throw new ReadingException("This page is not a picture.")
    };
}
