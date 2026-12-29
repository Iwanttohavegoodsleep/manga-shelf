using MangaShelf.Data;
using MangaShelf.Models;
using Microsoft.Data.Sqlite;

namespace MangaShelf.Tests;

public sealed class DatabaseTests : IAsyncLifetime
{
    private readonly string _directory = Directory.CreateTempSubdirectory("manga-shelf-").FullName;
    private string DatabasePath => Path.Combine(_directory, "shelf.db");
    private MangaRepository Repository => new(new SingleShelfDatabase(DatabasePath));

    public Task InitializeAsync() => DatabaseMigrator.MigrateAsync(DatabasePath);

    public Task DisposeAsync()
    {
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Old_database_is_upgraded_and_keeps_its_rows()
    {
        var oldPath = Path.Combine(_directory, "old.db");
        await using (var connection = new SqliteConnection(DatabaseMigrator.ConnectionString(oldPath)))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            // The table exactly as version 1 of the app created it.
            command.CommandText = """
                CREATE TABLE Manga (
                    Id            INTEGER PRIMARY KEY AUTOINCREMENT,
                    AniListId     INTEGER NOT NULL UNIQUE,
                    Title         TEXT NOT NULL,
                    Authors       TEXT NOT NULL,
                    Genres        TEXT NOT NULL,
                    Score         REAL NULL,
                    CoverImageUrl TEXT NOT NULL,
                    SourceUrl     TEXT NOT NULL
                );
                INSERT INTO Manga VALUES (7, 30013, 'One Piece', 'Eiichirou Oda', 'Action, Adventure', 9.1, 'cover', 'source');
                """;
            await command.ExecuteNonQueryAsync();
        }

        await DatabaseMigrator.MigrateAsync(oldPath);
        await DatabaseMigrator.MigrateAsync(oldPath); // Running again changes nothing.

        var repository = new MangaRepository(new SingleShelfDatabase(oldPath));
        var manga = Assert.Single(await repository.GetAllAsync());
        Assert.Equal((7, "One Piece", 9.1), (manga.Id, manga.Title, manga.Score));
        Assert.Equal(ReadingStatus.Planned, manga.ReadingStatus);
    }

    [Fact]
    public async Task Version_2_database_keeps_the_readers_record()
    {
        var oldPath = Path.Combine(_directory, "v2.db");
        await DatabaseMigrator.MigrateAsync(oldPath, version: 2);
        await using (var connection = new SqliteConnection(DatabaseMigrator.ConnectionString(oldPath)))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO Manga (AniListId, Title, Authors, Genres, CoverImageUrl, SourceUrl, ReadingStatus, ChaptersRead, MyScore, Notes, AddedAt)
                VALUES (30028, 'Nana', 'Ai Yazawa', 'Drama', '', '', 'Paused', 42, 10, 'So good', '2026-01-01');
                """;
            await command.ExecuteNonQueryAsync();
        }

        await DatabaseMigrator.MigrateAsync(oldPath);

        var manga = Assert.Single(await new MangaRepository(new SingleShelfDatabase(oldPath)).GetAllAsync());
        Assert.Equal((ReadingStatus.Paused, 42, 10, "So good", "", 1),
            (manga.ReadingStatus, manga.ChaptersRead, manga.MyScore, manga.Notes, manga.PlaceKey, manga.PlacePage));
    }

    [Fact]
    public async Task Refreshing_a_manga_keeps_personal_data()
    {
        var id = await Repository.UpsertAsync(Sample(1, "Old title", chapters: 50));
        await Repository.UpdateTrackingAsync(id, new Tracking(ReadingStatus.Reading, 12, 9, "Great"));

        var sameId = await Repository.UpsertAsync(Sample(1, "New title", chapters: 60));

        var manga = (await Repository.GetAsync(id))!;
        Assert.Equal(id, sameId);
        Assert.Equal(("New title", 60), (manga.Title, manga.Chapters));
        Assert.Equal((ReadingStatus.Reading, 12, 9, "Great"),
            (manga.ReadingStatus, manga.ChaptersRead, manga.MyScore, manga.Notes));
    }

    [Theory]
    [InlineData(ReadingStatus.Reading, 5, 100, 5)]
    [InlineData(ReadingStatus.Reading, 500, 100, 100)]    // no further than the last chapter
    [InlineData(ReadingStatus.Reading, 500, null, 500)]   // total unknown
    [InlineData(ReadingStatus.Reading, -3, 100, 0)]
    [InlineData(ReadingStatus.Completed, 5, 100, 100)]    // completed fills in the total
    [InlineData(ReadingStatus.Completed, 5, null, 5)]
    public async Task Progress_stays_within_the_known_chapters(ReadingStatus status, int read, int? chapters, int expected)
    {
        var id = await Repository.UpsertAsync(Sample(1, "A", chapters: chapters));

        await Repository.UpdateTrackingAsync(id, new Tracking(status, read, null, ""));

        Assert.Equal(expected, (await Repository.GetAsync(id))!.ChaptersRead);
    }

    [Fact]
    public async Task Deletes_a_manga()
    {
        var id = await Repository.UpsertAsync(Sample(1, "A"));

        Assert.True(await Repository.DeleteAsync(id));
        Assert.False(await Repository.DeleteAsync(id));
        Assert.Null(await Repository.GetAsync(id));
    }

    private static Manga Sample(int aniListId, string title, int? chapters = null) => new()
    {
        AniListId = aniListId,
        Title = title,
        Authors = "Someone",
        Genres = "Drama",
        Chapters = chapters
    };
}
