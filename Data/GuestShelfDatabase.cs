using MangaShelf.Models;

namespace MangaShelf.Data;

/// <summary>
/// Guest mode: everyone starts on the same sample shelf, and a visitor's first change gives
/// them a private copy. A random ID in a cookie says which copy is theirs.
/// </summary>
public class GuestShelfDatabase(string directory, IHttpContextAccessor httpContextAccessor, TimeProvider clock)
    : IShelfDatabase
{
    public const string CookieName = "guest-shelf";
    public const int MaxCopies = 500;
    public static readonly TimeSpan CopyLifetime = TimeSpan.FromHours(24);

    private readonly string _samplePath = Path.Combine(directory, "sample.db");
    private readonly string _copiesDirectory = Path.Combine(directory, "guests");
    private readonly Lock _createLock = new();

    /// <summary>Builds the sample shelf. Old copies are dropped because the app may have changed.</summary>
    public async Task InitializeAsync(IReadOnlyList<Manga> sample)
    {
        if (Directory.Exists(_copiesDirectory))
        {
            Directory.Delete(_copiesDirectory, recursive: true);
        }

        Directory.CreateDirectory(_copiesDirectory);
        File.Delete(_samplePath);
        await DatabaseMigrator.MigrateAsync(_samplePath);

        // Added in reverse, so the first title in the file is the newest on the shelf.
        var repository = new MangaRepository(new SingleShelfDatabase(_samplePath));
        foreach (var manga in sample.Reverse())
        {
            var id = await repository.UpsertAsync(manga);
            await repository.UpdateTrackingAsync(
                id, new Tracking(manga.ReadingStatus, manga.ChaptersRead, manga.MyScore, manga.Notes));
        }
    }

    public string GetPathForReading() => FindCopy() ?? _samplePath;

    public string GetPathForWriting()
    {
        if (FindCopy() is string existing)
        {
            return existing;
        }

        var context = httpContextAccessor.HttpContext
            ?? throw new InvalidOperationException("A guest shelf can only be changed during a request.");
        var id = Guid.NewGuid().ToString("N");
        var path = CopyPath(id);

        lock (_createLock)
        {
            RemoveOldCopies(MaxCopies - 1);
            File.Copy(_samplePath, path);
            File.SetLastWriteTimeUtc(path, clock.GetUtcNow().UtcDateTime);
        }

        context.Items[CookieName] = id;
        context.Response.Cookies.Append(CookieName, id, new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            MaxAge = CopyLifetime
        });
        return path;
    }

    /// <summary>Puts the current visitor back on the sample shelf.</summary>
    public void Reset()
    {
        if (FindCopy() is string path)
        {
            File.Delete(path);
        }

        httpContextAccessor.HttpContext?.Items.Remove(CookieName);
        httpContextAccessor.HttpContext?.Response.Cookies.Delete(CookieName);
    }

    /// <summary>Deletes expired copies, then the least recently used ones above the limit.</summary>
    public void RemoveOldCopies(int keep = MaxCopies)
    {
        var oldest = clock.GetUtcNow().UtcDateTime - CopyLifetime;
        var copies = new DirectoryInfo(_copiesDirectory)
            .GetFiles("*.db")
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ToList();

        for (var i = 0; i < copies.Count; i++)
        {
            if (i >= keep || copies[i].LastWriteTimeUtc < oldest)
            {
                copies[i].Delete();
            }
        }
    }

    private string? FindCopy()
    {
        var context = httpContextAccessor.HttpContext;
        var value = context?.Items[CookieName] as string ?? context?.Request.Cookies[CookieName];

        // The value goes into a file path, so accept only the exact format this class creates.
        if (!Guid.TryParseExact(value, "N", out var id))
        {
            return null;
        }

        var path = CopyPath(id.ToString("N"));
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            File.SetLastWriteTimeUtc(path, clock.GetUtcNow().UtcDateTime);
            return path;
        }
        catch (FileNotFoundException)
        {
            return null; // Cleaned up a moment ago.
        }
    }

    private string CopyPath(string id) => Path.Combine(_copiesDirectory, $"{id}.db");
}
