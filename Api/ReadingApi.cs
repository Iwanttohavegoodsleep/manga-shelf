using MangaShelf.Data;
using MangaShelf.Models;
using MangaShelf.Reading;
using Microsoft.AspNetCore.Http.Features;

namespace MangaShelf.Api;

/// <summary>Pages, saving chapters, and the reader's own files.</summary>
public static class ReadingApi
{
    private const int MaxChaptersAtOnce = 200;
    private const long MaxUploadBytes = 2L * 1024 * 1024 * 1024;

    public record SaveRequest(int MangaId, string[] Keys, bool ToServer);

    public static void MapReadingApi(this IEndpointRouteBuilder api)
    {
        api.MapGet("/chapters/{key}/pages", async (string key, Chapters chapters, CancellationToken cancel) =>
            ChapterKey.Parse(key) is { } chapter && await chapters.CountPagesAsync(chapter, cancel) is int count
                ? Results.Ok(new { count })
                : Results.NotFound());
        api.MapGet("/chapters/{key}/pages/{number:int}", PageAsync);
    }

    /// <summary>Saving fills the disk, so guests on a sharing link don't get these at all.</summary>
    public static void MapSavingApi(this IEndpointRouteBuilder api)
    {
        api.MapGet("/saves", ListAsync);
        api.MapPost("/saves", SaveAsync);
        api.MapGet("/saves/{id}/file", (string id, SaveQueue queue) =>
            queue.Find(id) is { State: SaveState.Done, File: { } file } job && File.Exists(file)
                ? Results.File(file, "application/octet-stream", job.FileName)
                : Results.NotFound());
        api.MapDelete("/saves/{id}", async (string id, SaveQueue queue) =>
        {
            if (queue.Find(id) is not { } job)
            {
                return Results.NotFound();
            }

            await queue.RemoveAsync(job);
            return Results.NoContent();
        });
        api.MapDelete("/shelf/{id:int}/files", DeleteFilesAsync);
        api.MapPost("/shelf/{id:int}/files", UploadAsync);
    }

    private static async Task<IResult> PageAsync(
        string key, int number, Chapters chapters, HttpResponse response, CancellationToken cancel)
    {
        if (ChapterKey.Parse(key) is not { } chapter
            || await chapters.GetPageAsync(chapter, number, cancel) is not { } page
            || Images.TypeOf(page) is not { } type)
        {
            return Results.NotFound();
        }

        response.Headers.CacheControl = "private, max-age=3600";
        return Results.Bytes(page, type);
    }

    private static async Task<IResult> ListAsync(SaveQueue queue, ChapterFiles files, MangaRepository shelf)
    {
        var titles = (await shelf.GetAllAsync()).ToDictionary(manga => manga.Id, manga => manga.Title);
        return Results.Ok(new
        {
            jobs = queue.Jobs.Select(job => new
            {
                job.Id, job.Name, job.ToServer, state = job.State.ToString(), job.ChaptersDone, job.ChapterCount,
                job.PagesDone, job.PageCount, job.Error
            }),
            library = (await shelf.GetSavedAsync())
                .Where(saved => saved.IsReady && titles.ContainsKey(saved.MangaId))
                .GroupBy(saved => saved.MangaId)
                .Select(group => new
                {
                    mangaId = group.Key,
                    title = titles[group.Key],
                    chapters = group.Count(),
                    bytes = group.Sum(saved => saved.Bytes)
                }),
            freeBytes = Math.Max(0, files.FreeBytes - files.KeepFree)
        });
    }

    private static async Task<IResult> SaveAsync(
        SaveRequest request, MangaRepository shelf, Chapters chapters, SaveQueue queue, ChapterFiles files,
        CancellationToken cancel)
    {
        if (await shelf.GetAsync(request.MangaId) is not { } manga)
        {
            return Results.NotFound();
        }

        if (request.Keys is not { Length: > 0 and <= MaxChaptersAtOnce })
        {
            return ShelfApi.Problem($"Choose up to {MaxChaptersAtOnce} chapters at a time.");
        }

        files.CheckSpace();

        // Names and numbers come from the chapter list, so only chapters of this manga can be saved.
        var wanted = request.Keys.ToHashSet();
        var lines = (await chapters.GetAsync(manga, rememberSource: true, cancel)).Chapters
            .Where(line => wanted.Contains(line.Key))
            .ToList();
        var items = new List<SaveItem>();
        foreach (var line in lines)
        {
            var chapter = ChapterKey.Parse(line.Key)!.Value;
            if (!request.ToServer)
            {
                items.Add(new SaveItem(manga, chapter, line.Name));
            }
            else if (!chapter.IsFile
                && await shelf.AddSavedAsync(manga.Id, line.Number, line.Name, chapter.Id) is int savedId)
            {
                items.Add(new SaveItem(manga, chapter, line.Name, savedId));
            }
        }

        if (items.Count == 0)
        {
            return ShelfApi.Problem(request.ToServer
                ? "Those chapters are already saved or on their way."
                : "There's no chapter to save there.");
        }

        var name = items.Count == 1
            ? $"{manga.Title} - {items[0].Name}"
            : $"{manga.Title} - {items[0].Name} to {items[^1].Name}";
        return Results.Ok(new { id = queue.Add(name, request.ToServer, items).Id });
    }

    /// <summary>Adds one CBZ file. It is sent as the request itself, so large files never sit in memory.</summary>
    private static async Task<IResult> UploadAsync(
        int id, string? name, HttpContext context, MangaRepository shelf, ChapterFiles files, IConfiguration configuration)
    {
        if (await shelf.GetAsync(id) is not { } manga)
        {
            return Results.NotFound();
        }

        files.CheckSpace();
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = MaxUploadBytes;
        }

        var fileName = Path.GetFileNameWithoutExtension(name ?? "");
        var title = ChapterFiles.SafeName(fileName, 80);
        var savedId = (await shelf.AddSavedAsync(id, ChapterFiles.NumberFrom(name ?? ""), title, null))!.Value;
        var temporary = Path.Combine(AppMode.DataDirectory(configuration), $"upload-{Guid.NewGuid():N}");
        try
        {
            await using (var file = File.Create(temporary))
            {
                await context.Request.Body.CopyToAsync(file, context.RequestAborted);
            }

            await files.KeepAsync(manga, savedId, title, temporary);
            return Results.NoContent();
        }
        catch
        {
            await shelf.DeleteSavedAsync(savedId);
            throw;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Deletes a manga's files, all of them or just one chapter. The manga stays on the shelf.</summary>
    private static async Task<IResult> DeleteFilesAsync(int id, string? key, MangaRepository shelf, ChapterFiles files)
    {
        var chapter = ChapterKey.Parse(key);
        if (key is not null && chapter is not { IsFile: true })
        {
            return Results.NotFound();
        }

        foreach (var saved in (await shelf.GetSavedAsync(id))
            .Where(saved => saved.IsReady && (chapter is null || saved.Id == chapter.Value.Id)))
        {
            await files.DeleteAsync(saved);
        }

        return Results.NoContent();
    }
}
