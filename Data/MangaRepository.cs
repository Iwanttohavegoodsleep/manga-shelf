using MangaShelf.Models;
using Microsoft.Data.Sqlite;

namespace MangaShelf.Data;

public class MangaRepository
{
    private readonly string _connectionString;

    public MangaRepository(IWebHostEnvironment environment)
    {
        var dataDirectory = Path.Combine(environment.ContentRootPath, "data");
        Directory.CreateDirectory(dataDirectory);

        var databasePath = Path.Combine(dataDirectory, "manga-shelf.db");
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath
        }.ToString();
    }

    public async Task InitializeAsync()
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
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
            """;
        await command.ExecuteNonQueryAsync();
    }

    public async Task<IReadOnlyList<Manga>> SearchAsync(string? search)
    {
        var searchText = search?.Trim() ?? "";
        var results = new List<Manga>();

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, AniListId, Title, Authors, Genres, Score, CoverImageUrl, SourceUrl
            FROM Manga
            WHERE @search = ''
               OR Title LIKE @searchLike
               OR Authors LIKE @searchLike
               OR Genres LIKE @searchLike
            ORDER BY Score DESC, Title COLLATE NOCASE
            LIMIT 100;
            """;
        command.Parameters.AddWithValue("@search", searchText);
        command.Parameters.AddWithValue("@searchLike", $"%{searchText}%");

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(new Manga
            {
                Id = reader.GetInt32(0),
                AniListId = reader.GetInt32(1),
                Title = reader.GetString(2),
                Authors = reader.GetString(3),
                Genres = reader.GetString(4),
                Score = reader.IsDBNull(5) ? null : reader.GetDouble(5),
                CoverImageUrl = reader.GetString(6),
                SourceUrl = reader.GetString(7)
            });
        }

        return results;
    }

    public async Task UpsertManyAsync(IEnumerable<Manga> manga)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        await using var transaction = connection.BeginTransaction();

        foreach (var item in manga)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO Manga
                    (AniListId, Title, Authors, Genres, Score, CoverImageUrl, SourceUrl)
                VALUES
                    (@aniListId, @title, @authors, @genres, @score, @coverImageUrl, @sourceUrl)
                ON CONFLICT(AniListId) DO UPDATE SET
                    Title = excluded.Title,
                    Authors = excluded.Authors,
                    Genres = excluded.Genres,
                    Score = excluded.Score,
                    CoverImageUrl = excluded.CoverImageUrl,
                    SourceUrl = excluded.SourceUrl;
                """;
            command.Parameters.AddWithValue("@aniListId", item.AniListId);
            command.Parameters.AddWithValue("@title", item.Title);
            command.Parameters.AddWithValue("@authors", item.Authors);
            command.Parameters.AddWithValue("@genres", item.Genres);
            command.Parameters.AddWithValue("@score", (object?)item.Score ?? DBNull.Value);
            command.Parameters.AddWithValue("@coverImageUrl", item.CoverImageUrl);
            command.Parameters.AddWithValue("@sourceUrl", item.SourceUrl);

            await command.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }
}
