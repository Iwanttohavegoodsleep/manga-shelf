using System.IO.Compression;
using System.Text.RegularExpressions;
using MangaShelf.Data;
using MangaShelf.Models;

namespace MangaShelf.Reading;

/// <summary>
/// Chapter files kept on this server as CBZ, the usual format for comics: a ZIP of pictures.
/// Any other comic reader can open them too.
/// </summary>
public partial class ChapterFiles(
    string dataDirectory, MangaRepository repository, IConfiguration configuration)
{
    /// <summary>Saving stops before the disk gets this full.</summary>
    public long KeepFree { get; } = configuration.GetValue("KeepFreeGigabytes", 10L) * 1024 * 1024 * 1024;

    private const long MaxPageBytes = 40 * 1024 * 1024;
    private const int MaxPages = 2000;

    private readonly string _library = Path.Combine(dataDirectory, "library");

    public long FreeBytes => new DriveInfo(Path.GetFullPath(dataDirectory)).AvailableFreeSpace;

    /// <exception cref="ReadingException">The disk is nearly full.</exception>
    public void CheckSpace()
    {
        if (FreeBytes < KeepFree)
        {
            throw new ReadingException("The server's disk is nearly full. Delete some saved chapters first.");
        }
    }

    public async Task<int?> CountPagesAsync(int savedId) => (await OpenableAsync(savedId))?.Pages;

    public async Task<byte[]?> GetPageAsync(int savedId, int number)
    {
        if (await OpenableAsync(savedId) is not { } saved)
        {
            return null;
        }

        using var archive = ZipFile.OpenRead(PathOf(saved.FileName));
        var pages = PagesOf(archive);
        return number >= 1 && number <= pages.Count ? ReadPage(pages[number - 1]) : null;
    }

    /// <summary>Moves a finished CBZ into the library and marks the chapter as saved.</summary>
    /// <exception cref="ReadingException">The file isn't a comic this app can show.</exception>
    public async Task KeepAsync(Manga manga, int savedId, string chapterName, string temporaryFile)
    {
        var pages = CountPages(temporaryFile);
        var name = Path.Combine(
            $"{SafeName(manga.Title, 60)} ({manga.Id})", $"{SafeName(chapterName, 80)} ({savedId}).cbz");
        var target = PathOf(name);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(temporaryFile, target, overwrite: true);
        if (!await repository.SetSavedFileAsync(savedId, name, pages, new FileInfo(target).Length))
        {
            Delete(name); // Removed from the shelf while it was being saved.
        }
    }

    public async Task DeleteAsync(SavedChapter saved)
    {
        await repository.DeleteSavedAsync(saved.Id);
        if (saved.IsReady)
        {
            Delete(saved.FileName);
        }
    }

    public string PathOf(string fileName) => Path.Combine(_library, fileName);

    /// <summary>A name that is safe on every system, for files and downloads.</summary>
    public static string SafeName(string name, int length)
    {
        name = Spaces().Replace(Unsafe().Replace(name, " "), " ").Trim(' ', '.');
        name = name.Length > length ? name[..length].Trim(' ', '.') : name;
        return name == "" ? "chapter" : name;
    }

    /// <summary>Reads a chapter number from a file name, such as "Chobits v01 c003.5.cbz" or "Chapter 12".</summary>
    public static double NumberFrom(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        var match = Chapter().Match(name);
        if (!match.Success)
        {
            match = LastNumber().Match(name);
        }

        return match.Success
            ? double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
            : -1;
    }

    private async Task<SavedChapter?> OpenableAsync(int savedId) =>
        await repository.GetSavedChapterAsync(savedId) is { IsReady: true } saved && File.Exists(PathOf(saved.FileName))
            ? saved
            : null;

    private void Delete(string fileName)
    {
        var path = PathOf(fileName);
        File.Delete(path);
        var folder = Path.GetDirectoryName(path)!;
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
        }
    }

    private static int CountPages(string file)
    {
        try
        {
            using var archive = ZipFile.OpenRead(file);
            var pages = PagesOf(archive);
            if (pages.Count is > 0 and <= MaxPages && Images.TypeOf(ReadPage(pages[0])) is not null)
            {
                return pages.Count;
            }
        }
        catch (InvalidDataException)
        {
            // Not a ZIP file at all.
        }

        throw new ReadingException("This isn't a CBZ file with pictures in it.");
    }

    private static List<ZipArchiveEntry> PagesOf(ZipArchive archive) => archive.Entries
        .Where(entry => Picture().IsMatch(entry.Name) && !entry.FullName.StartsWith("__MACOSX/"))
        .OrderBy(entry => Number().Replace(entry.FullName, number => number.Value.PadLeft(12, '0')), StringComparer.OrdinalIgnoreCase)
        .ToList();

    private static byte[] ReadPage(ZipArchiveEntry entry)
    {
        // The size a ZIP claims can be a lie, so count while reading.
        using var stream = entry.Open();
        using var page = new MemoryStream();
        var buffer = new byte[81920];
        for (int read; (read = stream.Read(buffer)) > 0;)
        {
            page.Write(buffer, 0, read);
            if (page.Length > MaxPageBytes)
            {
                throw new ReadingException("A page in this file is too large.");
            }
        }

        return page.ToArray();
    }

    [GeneratedRegex(@"\.(jpe?g|png|webp|gif|avif)$", RegexOptions.IgnoreCase)]
    private static partial Regex Picture();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Number();

    [GeneratedRegex(@"(?:chapter|ch|c|#)[\s._-]*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex Chapter();

    [GeneratedRegex(@"(\d+(?:\.\d+)?)(?!.*\d)")]
    private static partial Regex LastNumber();

    [GeneratedRegex(@"[^\p{L}\p{N} .,&!()'_-]")]
    private static partial Regex Unsafe();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
