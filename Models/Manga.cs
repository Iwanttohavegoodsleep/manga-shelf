using System.Text.Json.Serialization;

namespace MangaShelf.Models;

[JsonConverter(typeof(JsonStringEnumConverter<ReadingStatus>))]
public enum ReadingStatus
{
    Reading,
    Planned,
    Completed,
    Paused,
    Dropped
}

public class Manga
{
    public int Id { get; set; }

    // From AniList. Refreshing an entry replaces these.
    /// <summary>Empty when the manga was added from a reading source that AniList doesn't know.</summary>
    public int? AniListId { get; set; }
    public string Title { get; set; } = "";
    /// <summary>Other names, one per line: romaji and native first, then synonyms.</summary>
    public string AltTitles { get; set; } = "";
    public string Authors { get; set; } = "";
    public string Genres { get; set; } = "";
    public string Description { get; set; } = "";
    public string Format { get; set; } = "";
    public string PublishingStatus { get; set; } = "";
    public int? Chapters { get; set; }
    public int? Volumes { get; set; }
    public int? StartYear { get; set; }
    public double? Score { get; set; }
    public string CoverImageUrl { get; set; } = "";
    public string SourceUrl { get; set; } = "";

    // Personal. AniList data never overwrites these.
    public ReadingStatus ReadingStatus { get; set; } = ReadingStatus.Planned;
    public int ChaptersRead { get; set; }
    public int? MyScore { get; set; }
    public string Notes { get; set; } = "";

    /// <summary>The manga's ID on the reading server, once a source has been found or picked.</summary>
    public int? SourceMangaId { get; set; }
    /// <summary>True if the reader picked the source, so it is never changed for them.</summary>
    public bool IsSourcePicked { get; set; }
    /// <summary>The chapter being read, as a <see cref="ChapterKey"/>. Empty means "the next unread one".</summary>
    public string PlaceKey { get; set; } = "";
    public int PlacePage { get; set; } = 1;

    public IEnumerable<string> AltTitleList => AltTitles.Split(
        '\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public record Tracking(ReadingStatus Status, int ChaptersRead, int? MyScore, string Notes);
