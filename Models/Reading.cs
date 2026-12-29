using System.Globalization;

namespace MangaShelf.Models;

/// <summary>
/// Names a chapter in a web address: "s12" is on the reading server, "f3" is a file on this server.
/// </summary>
public readonly record struct ChapterKey(bool IsFile, int Id)
{
    public override string ToString() => $"{(IsFile ? 'f' : 's')}{Id}";

    public static ChapterKey? Parse(string? text) =>
        text is { Length: > 1 and < 12 } && text[0] is 's' or 'f'
        && int.TryParse(text.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? new ChapterKey(text[0] == 'f', id)
            : null;
}

/// <summary>A manga as one reading source lists it.</summary>
public record SourceManga(int Id, string Title, string Source);

public record SourceChapter(int Id, double Number, string Name);

/// <summary>A source with its chapters, checked to open real pages.</summary>
public record OpenSource(SourceManga Manga, IReadOnlyList<SourceChapter> Chapters, string Authors, string Description);

/// <summary>A chapter file on this server: saved from a source, or added by the user.</summary>
public record SavedChapter(
    int Id, int MangaId, double Number, string Name, int? SourceChapterId, string FileName, int Pages, long Bytes)
{
    /// <summary>False while it is still waiting in the queue.</summary>
    public bool IsReady => FileName != "";
}

/// <summary>One line in the chapter list.</summary>
public record ChapterLine(string Key, double Number, string Name, bool IsSaved);

/// <param name="Source">Where the chapters come from, or empty if there are only files.</param>
/// <param name="IsPreview">The source shows samples only.</param>
/// <param name="Blocked">Sources that list the manga but whose pages don't open.</param>
public record ChapterList(
    string Source, bool IsPreview, IReadOnlyList<ChapterLine> Chapters, IReadOnlyList<string> Blocked, string? Error = null);

/// <summary>One line in the source picker.</summary>
public record SourceChoice(int Id, string Title, string Source, int Chapters, bool IsPreview, bool Opens, bool IsCurrent);

/// <summary>A search result: an AniList entry, matching titles in the reading sources, or both.</summary>
public record SearchResult(
    string Title, string Authors, int? Year, int? AniListId, IReadOnlyList<SourceManga> Sources, int? ShelfId);
