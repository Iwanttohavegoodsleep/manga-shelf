using System.Globalization;
using MangaShelf.Models;
using Microsoft.Data.Sqlite;

namespace MangaShelf.Data;

public class MangaRepository(IShelfDatabase database)
{
    private const string Columns = """
        Id, AniListId, Title, AltTitles, Authors, Genres, Description, Format, PublishingStatus,
        Chapters, Volumes, StartYear, Score, CoverImageUrl, SourceUrl,
        ReadingStatus, ChaptersRead, MyScore, Notes, SourceMangaId, PlaceKey, PlacePage, SourcePicked
        """;

    private const string SavedColumns = "Id, MangaId, Number, Name, SourceChapterId, FileName, Pages, Bytes";

    /// <summary>The whole shelf, newest first.</summary>
    public async Task<List<Manga>> GetAllAsync()
    {
        await using var connection = await OpenAsync(database.GetPathForReading());
        await using var command = Command(connection, $"SELECT {Columns} FROM Manga ORDER BY AddedAt DESC, Id DESC;");
        return await ReadAllAsync(command, ReadManga);
    }

    public async Task<Manga?> GetAsync(int id)
    {
        await using var connection = await OpenAsync(database.GetPathForReading());
        return await GetAsync(connection, id);
    }

    /// <summary>
    /// Adds a manga, or refreshes its AniList details if it is already on the shelf.
    /// Personal columns are left out of the update on purpose. Returns the shelf ID.
    /// </summary>
    public async Task<int> UpsertAsync(Manga manga)
    {
        await using var connection = await OpenAsync(database.GetPathForWriting());
        await using var command = Command(connection, """
            INSERT INTO Manga
                (AniListId, Title, AltTitles, Authors, Genres, Description, Format, PublishingStatus,
                 Chapters, Volumes, StartYear, Score, CoverImageUrl, SourceUrl, SourceMangaId, AddedAt)
            VALUES
                (@aniListId, @title, @altTitles, @authors, @genres, @description, @format, @publishingStatus,
                 @chapters, @volumes, @startYear, @score, @coverImageUrl, @sourceUrl, @sourceMangaId, @addedAt)
            ON CONFLICT(AniListId) DO UPDATE SET
                Title = excluded.Title,
                AltTitles = excluded.AltTitles,
                Authors = excluded.Authors,
                Genres = excluded.Genres,
                Description = excluded.Description,
                Format = excluded.Format,
                PublishingStatus = excluded.PublishingStatus,
                Chapters = excluded.Chapters,
                Volumes = excluded.Volumes,
                StartYear = excluded.StartYear,
                Score = excluded.Score,
                CoverImageUrl = excluded.CoverImageUrl,
                SourceUrl = excluded.SourceUrl
            RETURNING Id;
            """,
            ("@aniListId", manga.AniListId),
            ("@title", manga.Title),
            ("@altTitles", manga.AltTitles),
            ("@authors", manga.Authors),
            ("@genres", manga.Genres),
            ("@description", manga.Description),
            ("@format", manga.Format),
            ("@publishingStatus", manga.PublishingStatus),
            ("@chapters", manga.Chapters),
            ("@volumes", manga.Volumes),
            ("@startYear", manga.StartYear),
            ("@score", manga.Score),
            ("@coverImageUrl", manga.CoverImageUrl),
            ("@sourceUrl", manga.SourceUrl),
            ("@sourceMangaId", manga.SourceMangaId),
            ("@addedAt", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)));

        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    /// <summary>Saves the reader's own details. Returns false if the manga is not on the shelf.</summary>
    public Task<bool> UpdateTrackingAsync(int id, Tracking tracking) => ChangeAsync("""
        UPDATE Manga SET
            ReadingStatus = @status,
            ChaptersRead = CASE
                WHEN @status = 'Completed' AND Chapters IS NOT NULL THEN Chapters
                ELSE MAX(0, MIN(@chaptersRead, COALESCE(Chapters, @chaptersRead)))
            END,
            MyScore = @myScore,
            Notes = @notes
        WHERE Id = @id;
        """,
        ("@id", id),
        ("@status", tracking.Status.ToString()),
        ("@chaptersRead", tracking.ChaptersRead),
        ("@myScore", tracking.MyScore),
        ("@notes", tracking.Notes));

    /// <summary>Remembers the open page. Starting a planned manga moves it to Reading.</summary>
    public Task<bool> SetPlaceAsync(int id, ChapterKey chapter, int page) => ChangeAsync("""
        UPDATE Manga SET
            PlaceKey = @key,
            PlacePage = @page,
            ReadingStatus = CASE ReadingStatus WHEN 'Planned' THEN 'Reading' ELSE ReadingStatus END
        WHERE Id = @id;
        """,
        ("@id", id), ("@key", chapter.ToString()), ("@page", page));

    /// <summary>
    /// Marks a chapter read. Progress only ever goes up, so reading an old chapter again loses nothing.
    /// The manga is completed after its last chapter, when the total is known.
    /// </summary>
    public Task<bool> FinishChapterAsync(int id, double number, ChapterKey? next) => ChangeAsync("""
        UPDATE Manga SET
            ChaptersRead = MAX(ChaptersRead, MIN(@number, COALESCE(Chapters, @number))),
            ReadingStatus = CASE
                WHEN ReadingStatus = 'Completed' THEN 'Completed'
                WHEN @next = '' AND MAX(ChaptersRead, @number) >= Chapters THEN 'Completed'
                ELSE 'Reading'
            END,
            PlaceKey = @next,
            PlacePage = 1
        WHERE Id = @id;
        """,
        ("@id", id),
        ("@number", (int)Math.Clamp(Math.Floor(number), 0, 100_000)),
        ("@next", next?.ToString() ?? ""));

    /// <summary>Changes where chapters come from. Chapters differ per source, so the saved place is cleared.</summary>
    public Task<bool> SetSourceAsync(int id, int? sourceMangaId, bool isPicked = false) => ChangeAsync("""
        UPDATE Manga SET
            PlaceKey  = CASE WHEN SourceMangaId IS @source OR PlaceKey LIKE 'f%' THEN PlaceKey ELSE '' END,
            PlacePage = CASE WHEN SourceMangaId IS @source OR PlaceKey LIKE 'f%' THEN PlacePage ELSE 1 END,
            SourceMangaId = @source,
            SourcePicked = @isPicked
        WHERE Id = @id;
        """,
        ("@id", id), ("@source", sourceMangaId), ("@isPicked", isPicked));

    public Task<bool> DeleteAsync(int id) => ChangeAsync("DELETE FROM Manga WHERE Id = @id;", ("@id", id));

    // Chapter files.

    /// <summary>Files of one manga, or of all of them, including those still waiting to be saved.</summary>
    public async Task<List<SavedChapter>> GetSavedAsync(int? mangaId = null)
    {
        await using var connection = await OpenAsync(database.GetPathForReading());
        await using var command = Command(connection, $"""
            SELECT {SavedColumns} FROM SavedChapter
            WHERE @mangaId IS NULL OR MangaId = @mangaId
            ORDER BY MangaId, Number, Id;
            """, ("@mangaId", mangaId));
        return await ReadAllAsync(command, ReadSaved);
    }

    public async Task<SavedChapter?> GetSavedChapterAsync(int id)
    {
        await using var connection = await OpenAsync(database.GetPathForReading());
        await using var command = Command(
            connection, $"SELECT {SavedColumns} FROM SavedChapter WHERE Id = @id;", ("@id", id));
        return (await ReadAllAsync(command, ReadSaved)).FirstOrDefault();
    }

    /// <summary>Reserves a file's place in the list. Returns null if that source chapter is already there.</summary>
    public async Task<int?> AddSavedAsync(int mangaId, double number, string name, int? sourceChapterId)
    {
        await using var connection = await OpenAsync(database.GetPathForWriting());
        await using var command = Command(connection, """
            INSERT INTO SavedChapter (MangaId, Number, Name, SourceChapterId)
            VALUES (@mangaId, @number, @name, @sourceChapterId)
            ON CONFLICT DO NOTHING
            RETURNING Id;
            """,
            ("@mangaId", mangaId), ("@number", number), ("@name", name), ("@sourceChapterId", sourceChapterId));
        return await command.ExecuteScalarAsync() is long id ? (int)id : null;
    }

    /// <summary>The file takes over from the source's chapter, so a place saved in that chapter moves along.</summary>
    public async Task<bool> SetSavedFileAsync(int id, string fileName, int pages, long bytes)
    {
        var isSaved = await ChangeAsync(
            "UPDATE SavedChapter SET FileName = @fileName, Pages = @pages, Bytes = @bytes WHERE Id = @id;",
            ("@id", id), ("@fileName", fileName), ("@pages", pages), ("@bytes", bytes));
        await ChangeAsync("""
            UPDATE Manga SET PlaceKey = 'f' || @id
            WHERE PlaceKey = (SELECT 's' || SourceChapterId FROM SavedChapter WHERE Id = @id);
            """, ("@id", id));
        return isSaved;
    }

    /// <summary>A place saved in the file moves back to the source's chapter.</summary>
    public async Task<bool> DeleteSavedAsync(int id)
    {
        await ChangeAsync("""
            UPDATE Manga SET PlaceKey =
                COALESCE((SELECT 's' || SourceChapterId FROM SavedChapter WHERE Id = @id), '')
            WHERE PlaceKey = 'f' || @id;
            """, ("@id", id));
        return await ChangeAsync("DELETE FROM SavedChapter WHERE Id = @id;", ("@id", id));
    }

    private async Task<bool> ChangeAsync(string sql, params (string Name, object? Value)[] parameters)
    {
        await using var connection = await OpenAsync(database.GetPathForWriting());
        await using var command = Command(connection, sql, parameters);
        return await command.ExecuteNonQueryAsync() > 0;
    }

    private static async Task<SqliteConnection> OpenAsync(string path)
    {
        var connection = new SqliteConnection(DatabaseMigrator.ConnectionString(path));
        await connection.OpenAsync();
        return connection;
    }

    private static SqliteCommand Command(
        SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    private static async Task<List<T>> ReadAllAsync<T>(SqliteCommand command, Func<SqliteDataReader, T> read)
    {
        var items = new List<T>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            items.Add(read(reader));
        }

        return items;
    }

    private static async Task<Manga?> GetAsync(SqliteConnection connection, int id)
    {
        await using var command = Command(connection, $"SELECT {Columns} FROM Manga WHERE Id = @id;", ("@id", id));
        return (await ReadAllAsync(command, ReadManga)).FirstOrDefault();
    }

    private static Manga ReadManga(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt32(0),
        AniListId = ReadInt(reader, 1),
        Title = reader.GetString(2),
        AltTitles = reader.GetString(3),
        Authors = reader.GetString(4),
        Genres = reader.GetString(5),
        Description = reader.GetString(6),
        Format = reader.GetString(7),
        PublishingStatus = reader.GetString(8),
        Chapters = ReadInt(reader, 9),
        Volumes = ReadInt(reader, 10),
        StartYear = ReadInt(reader, 11),
        Score = reader.IsDBNull(12) ? null : reader.GetDouble(12),
        CoverImageUrl = reader.GetString(13),
        SourceUrl = reader.GetString(14),
        ReadingStatus = Enum.Parse<ReadingStatus>(reader.GetString(15)),
        ChaptersRead = reader.GetInt32(16),
        MyScore = ReadInt(reader, 17),
        Notes = reader.GetString(18),
        SourceMangaId = ReadInt(reader, 19),
        PlaceKey = reader.GetString(20),
        PlacePage = reader.GetInt32(21),
        IsSourcePicked = reader.GetBoolean(22)
    };

    private static SavedChapter ReadSaved(SqliteDataReader reader) => new(
        reader.GetInt32(0), reader.GetInt32(1), reader.GetDouble(2), reader.GetString(3), ReadInt(reader, 4),
        reader.GetString(5), reader.GetInt32(6), reader.GetInt64(7));

    private static int? ReadInt(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetInt32(column);
}
