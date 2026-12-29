namespace MangaShelf.Services;

/// <summary>AniList could not answer. The message is written for visitors.</summary>
public class AniListException(string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public static AniListException TooManyRequests() =>
        new("Too many AniList requests right now. Wait a minute, then try again.");
}
