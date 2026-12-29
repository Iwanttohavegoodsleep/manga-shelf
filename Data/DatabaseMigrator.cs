using Microsoft.Data.Sqlite;

namespace MangaShelf.Data;

/// <summary>
/// Brings a database up to the latest version. SQLite's user_version records how many
/// migrations have run. Only ever append to the list; released entries must not change.
/// </summary>
public static class DatabaseMigrator
{
    private static readonly string[] Migrations =
    [
        // 1: the original table. Databases from before versioning already have it.
        """
        CREATE TABLE IF NOT EXISTS Manga (
            Id            INTEGER PRIMARY KEY AUTOINCREMENT,
            AniListId     INTEGER NOT NULL UNIQUE,
            Title         TEXT NOT NULL,
            Authors       TEXT NOT NULL,
            Genres        TEXT NOT NULL,
            Score         REAL NULL,
            CoverImageUrl TEXT NOT NULL,
            SourceUrl     TEXT NOT NULL
        );
        """,

        // 2: fuller AniList details and personal reading progress.
        """
        ALTER TABLE Manga ADD COLUMN AltTitles        TEXT NOT NULL DEFAULT '';
        ALTER TABLE Manga ADD COLUMN Description      TEXT NOT NULL DEFAULT '';
        ALTER TABLE Manga ADD COLUMN Format           TEXT NOT NULL DEFAULT '';
        ALTER TABLE Manga ADD COLUMN PublishingStatus TEXT NOT NULL DEFAULT '';
        ALTER TABLE Manga ADD COLUMN Chapters         INTEGER NULL;
        ALTER TABLE Manga ADD COLUMN Volumes          INTEGER NULL;
        ALTER TABLE Manga ADD COLUMN StartYear        INTEGER NULL;
        ALTER TABLE Manga ADD COLUMN ReadingStatus    TEXT NOT NULL DEFAULT 'Planned';
        ALTER TABLE Manga ADD COLUMN ChaptersRead     INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE Manga ADD COLUMN MyScore          INTEGER NULL;
        ALTER TABLE Manga ADD COLUMN Notes            TEXT NOT NULL DEFAULT '';
        ALTER TABLE Manga ADD COLUMN AddedAt          TEXT NOT NULL DEFAULT '';
        CREATE INDEX IX_Manga_ReadingStatus ON Manga (ReadingStatus);
        """,

        // 3: reading in the app. A manga can come from a reading source that AniList doesn't know, so
        // AniListId becomes optional, which SQLite can only do by rebuilding the table.
        """
        CREATE TABLE NewManga (
            Id               INTEGER PRIMARY KEY AUTOINCREMENT,
            AniListId        INTEGER NULL UNIQUE,
            Title            TEXT NOT NULL,
            AltTitles        TEXT NOT NULL DEFAULT '',
            Authors          TEXT NOT NULL,
            Genres           TEXT NOT NULL,
            Description      TEXT NOT NULL DEFAULT '',
            Format           TEXT NOT NULL DEFAULT '',
            PublishingStatus TEXT NOT NULL DEFAULT '',
            Chapters         INTEGER NULL,
            Volumes          INTEGER NULL,
            StartYear        INTEGER NULL,
            Score            REAL NULL,
            CoverImageUrl    TEXT NOT NULL,
            SourceUrl        TEXT NOT NULL,
            ReadingStatus    TEXT NOT NULL DEFAULT 'Planned',
            ChaptersRead     INTEGER NOT NULL DEFAULT 0,
            MyScore          INTEGER NULL,
            Notes            TEXT NOT NULL DEFAULT '',
            AddedAt          TEXT NOT NULL DEFAULT '',
            SourceMangaId    INTEGER NULL,
            PlaceKey         TEXT NOT NULL DEFAULT '',
            PlacePage        INTEGER NOT NULL DEFAULT 1
        );
        INSERT INTO NewManga
            (Id, AniListId, Title, AltTitles, Authors, Genres, Description, Format, PublishingStatus, Chapters,
             Volumes, StartYear, Score, CoverImageUrl, SourceUrl, ReadingStatus, ChaptersRead, MyScore, Notes, AddedAt)
        SELECT
             Id, AniListId, Title, AltTitles, Authors, Genres, Description, Format, PublishingStatus, Chapters,
             Volumes, StartYear, Score, CoverImageUrl, SourceUrl, ReadingStatus, ChaptersRead, MyScore, Notes, AddedAt
        FROM Manga;
        DROP TABLE Manga;
        ALTER TABLE NewManga RENAME TO Manga;

        CREATE TABLE SavedChapter (
            Id              INTEGER PRIMARY KEY AUTOINCREMENT,
            MangaId         INTEGER NOT NULL,
            Number          REAL NOT NULL,
            Name            TEXT NOT NULL,
            SourceChapterId INTEGER NULL,
            FileName        TEXT NOT NULL DEFAULT '',
            Pages           INTEGER NOT NULL DEFAULT 0,
            Bytes           INTEGER NOT NULL DEFAULT 0,
            UNIQUE (MangaId, SourceChapterId)
        );
        """,

        // 4: remember whether the reader picked the source.
        "ALTER TABLE Manga ADD COLUMN SourcePicked INTEGER NOT NULL DEFAULT 0;"
    ];

    /// <param name="version">Where to stop, for tests that need an older database.</param>
    public static async Task MigrateAsync(string databasePath, int? version = null)
    {
        await using var connection = new SqliteConnection(ConnectionString(databasePath));
        await connection.OpenAsync();

        await using var versionCommand = connection.CreateCommand();
        versionCommand.CommandText = "PRAGMA user_version;";
        var current = Convert.ToInt32(await versionCommand.ExecuteScalarAsync());

        for (var next = current; next < (version ?? Migrations.Length); next++)
        {
            await using var transaction = connection.BeginTransaction();
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"{Migrations[next]}\nPRAGMA user_version = {next + 1};";
            await command.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
        }
    }

    // Pooling is off so that a deleted guest shelf is never kept open by an idle connection.
    public static string ConnectionString(string databasePath) => new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        Pooling = false
    }.ToString();
}
