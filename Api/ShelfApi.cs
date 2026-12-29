using MangaShelf.Data;
using MangaShelf.Models;
using MangaShelf.Reading;
using MangaShelf.Services;

namespace MangaShelf.Api;

/// <summary>The shelf, searching, and everything about one manga.</summary>
public static class ShelfApi
{
    private const int MaxSearchLength = 100;
    private const int MaxNoteLength = 5000;

    public record AddRequest(int? AniListId, int[]? SourceIds);
    public record PlaceRequest(string Key, int Page);
    public record FinishRequest(double Number, string? NextKey);
    public record SourceRequest(int SourceId);

    public static void MapShelfApi(this IEndpointRouteBuilder api)
    {
        api.MapGet("/shelf", (MangaRepository shelf) => shelf.GetAllAsync());
        api.MapPost("/shelf", AddAsync);
        api.MapPost("/shelf/sample", AddSampleAsync);
        api.MapPost("/shelf/reset", (IShelfDatabase database) =>
        {
            if (database is not GuestShelfDatabase guests)
            {
                return Results.NotFound();
            }

            guests.Reset();
            return Results.NoContent();
        });
        api.MapGet("/search", SearchAsync);

        var manga = api.MapGroup("/shelf/{id:int}");
        manga.MapPut("", TrackAsync);
        manga.MapDelete("", DeleteAsync);
        manga.MapPost("/refresh", RefreshAsync);
        manga.MapGet("/cover", CoverAsync);
        manga.MapPut("/place", async (int id, PlaceRequest place, MangaRepository shelf) =>
            ChapterKey.Parse(place.Key) is { } key && place.Page is > 0 and < 10_000
                ? await ReplyAsync(shelf, id, await shelf.SetPlaceAsync(id, key, place.Page))
                : Problem("That isn't a page."));
        manga.MapPost("/finish", async (int id, FinishRequest finish, MangaRepository shelf) =>
            await ReplyAsync(shelf, id, await shelf.FinishChapterAsync(id, finish.Number, ChapterKey.Parse(finish.NextKey))));
        manga.MapGet("/chapters", async (
            int id, MangaRepository shelf, Chapters chapters, AppMode mode, CancellationToken cancel) =>
            await shelf.GetAsync(id) is { } found
                ? Results.Ok(await chapters.GetAsync(found, rememberSource: !mode.IsGuest, cancel))
                : Results.NotFound());
        manga.MapGet("/sources", async (int id, MangaRepository shelf, Chapters chapters, CancellationToken cancel) =>
            await shelf.GetAsync(id) is { } found
                ? Results.Ok(await chapters.GetSourcesAsync(found, cancel))
                : Results.NotFound());
        manga.MapPut("/source", async (int id, SourceRequest source, MangaRepository shelf) =>
            await ReplyAsync(shelf, id, await shelf.SetSourceAsync(id, source.SourceId, isPicked: true)));
    }

    public static IResult Problem(string message, int status = StatusCodes.Status400BadRequest) =>
        Results.Json(new { error = message }, statusCode: status);

    private static async Task<IResult> ReplyAsync(MangaRepository shelf, int id, bool changed) =>
        changed && await shelf.GetAsync(id) is { } manga ? Results.Ok(manga) : Results.NotFound();

    /// <summary>Looks on AniList and in every reading source at once, and joins what belongs together.</summary>
    private static async Task<IResult> SearchAsync(
        string? q, AniListClient aniList, SourceFinder finder, MangaRepository shelf, CancellationToken cancel)
    {
        var text = q?.Trim() ?? "";
        if (text.Length is 0 or > MaxSearchLength)
        {
            return Problem("Type a title of up to 100 letters.");
        }

        // One side can fail while the other still helps.
        string? problem = null;
        async Task<IReadOnlyList<T>> TryAsync<T>(Func<Task<IReadOnlyList<T>>> search)
        {
            try
            {
                return await search();
            }
            catch (Exception exception) when (exception is AniListException or ReadingException)
            {
                problem = exception.Message;
                return [];
            }
        }

        var known = TryAsync(() => aniList.SearchAsync(text));
        var hits = finder.IsConfigured
            ? TryAsync(() => finder.SearchAsync(text, cancel))
            : Task.FromResult<IReadOnlyList<SourceManga>>([]);
        var results = Combine(await known, await hits, await shelf.GetAllAsync(), text);
        return results.Count == 0 && problem is not null
            ? Problem(problem, StatusCodes.Status502BadGateway)
            : Results.Ok(results);
    }

    private static List<SearchResult> Combine(
        IReadOnlyList<Manga> known, IReadOnlyList<SourceManga> hits, List<Manga> shelf, string text)
    {
        var comics = known.Where(manga => manga.Format != "NOVEL").ToList();
        var matches = comics.ToDictionary(manga => manga, _ => new List<SourceManga>());
        var others = new Dictionary<string, List<SourceManga>>();
        foreach (var hit in hits)
        {
            // An exact name first, so "Naruto" isn't mistaken for "Naruto: The Seventh Hokage".
            var name = SourceFinder.Plain(hit.Title);
            var owner = comics.FirstOrDefault(manga => Names(manga).Any(known => SourceFinder.Plain(known) == name))
                ?? comics.FirstOrDefault(manga => Names(manga).Any(known => SourceFinder.IsSameTitle(known, hit.Title)));
            if (owner is not null)
            {
                matches[owner].Add(hit);
            }
            else if (name != "")
            {
                others.TryAdd(name, []);
                others[name].Add(hit);
            }
        }

        var wanted = SourceFinder.Plain(text);
        return matches
            .Select(match => new SearchResult(
                match.Key.Title, match.Key.Authors, match.Key.StartYear, match.Key.AniListId, match.Value,
                shelf.Find(manga => manga.AniListId == match.Key.AniListId)?.Id))
            .Concat(others.Values.Select(group => new SearchResult(
                group[0].Title, "", null, null, group,
                shelf.Find(manga => group.Any(hit => hit.Id == manga.SourceMangaId))?.Id)))
            .OrderByDescending(result => result.Sources.Count > 0)
            .ThenByDescending(result => SourceFinder.Plain(result.Title) == wanted)
            .ThenByDescending(result => SourceFinder.Plain(result.Title).StartsWith(wanted))
            .ThenByDescending(result => result.AniListId is not null)
            .Take(30)
            .ToList();

        static IEnumerable<string> Names(Manga manga) => manga.AltTitleList.Prepend(manga.Title);
    }

    private static async Task<IResult> AddAsync(
        AddRequest request, AniListClient aniList, SourceFinder finder, MangaRepository shelf, CancellationToken cancel)
    {
        // Details always come from AniList or the source, never from the browser.
        var manga = request.AniListId is int aniListId ? await aniList.GetAsync(aniListId) : null;
        if (request.AniListId is not null && manga is null)
        {
            return Problem("AniList doesn't have this manga any more.");
        }

        int? source = null;
        if (request.SourceIds is { Length: > 0 } sourceIds)
        {
            var hits = await Task.WhenAll(sourceIds.Take(8).Select(id => finder.MangaAsync(id, cancel)));
            var (best, blocked) = await finder.PickBestAsync(hits, manga?.Authors ?? "", cancel);
            if (best is null && manga is null)
            {
                return Problem(blocked.Count > 0
                    ? "This manga is listed, but its pages don't open. Try another result."
                    : "This one has no chapters in English that open.");
            }

            source = best?.Manga.Id;
            manga ??= new Manga
            {
                Title = best!.Manga.Title,
                Authors = best.Authors == "" ? "Unknown" : best.Authors,
                Description = best.Description
            };
        }

        if (manga is null)
        {
            return Problem("Choose a manga to add.");
        }

        var existing = (await shelf.GetAllAsync()).Find(item =>
            manga.AniListId is not null ? item.AniListId == manga.AniListId : item.SourceMangaId == source);
        int shelfId;
        if (existing is not null && manga.AniListId is null)
        {
            shelfId = existing.Id;
        }
        else
        {
            shelfId = await shelf.UpsertAsync(manga);
        }

        if (source is not null && existing?.SourceMangaId is null)
        {
            await shelf.SetSourceAsync(shelfId, source);
        }

        return Results.Ok(await shelf.GetAsync(shelfId));
    }

    /// <summary>Fills an empty shelf with well-known titles, without anyone's progress.</summary>
    private static async Task<IResult> AddSampleAsync(MangaRepository shelf, IWebHostEnvironment environment)
    {
        foreach (var manga in Enumerable.Reverse(await SampleShelf.ReadAsync(environment.ContentRootPath)))
        {
            await shelf.UpsertAsync(manga);
        }

        return Results.Ok(await shelf.GetAllAsync());
    }

    private static async Task<IResult> TrackAsync(int id, Tracking tracking, MangaRepository shelf)
    {
        if (tracking.MyScore is < 1 or > 10)
        {
            return Problem("A score goes from 1 to 10.");
        }

        if (tracking.ChaptersRead is < 0 or > 100_000)
        {
            return Problem("Chapters read must be 0 or more.");
        }

        var notes = tracking.Notes?.Trim() ?? "";
        return notes.Length > MaxNoteLength
            ? Problem("This note is too long.")
            : await ReplyAsync(shelf, id, await shelf.UpdateTrackingAsync(id, tracking with { Notes = notes }));
    }

    private static async Task<IResult> DeleteAsync(int id, MangaRepository shelf, ChapterFiles files, AppMode mode)
    {
        if (!mode.IsGuest)
        {
            foreach (var saved in await shelf.GetSavedAsync(id))
            {
                await files.DeleteAsync(saved);
            }
        }

        return await shelf.DeleteAsync(id) ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> RefreshAsync(int id, MangaRepository shelf, AniListClient aniList)
    {
        if (await shelf.GetAsync(id) is not { } manga)
        {
            return Results.NotFound();
        }

        if (manga.AniListId is not int aniListId || await aniList.GetAsync(aniListId) is not { } latest)
        {
            return Problem("AniList doesn't know this manga.");
        }

        await shelf.UpsertAsync(latest);
        return Results.Ok(await shelf.GetAsync(id));
    }

    private static async Task<IResult> CoverAsync(
        int id, MangaRepository shelf, Covers covers, HttpResponse response, CancellationToken cancel)
    {
        if (await shelf.GetAsync(id) is not { } manga || await covers.GetAsync(manga, cancel) is not { } image)
        {
            return Results.NotFound();
        }

        response.Headers.CacheControl = "private, max-age=86400";
        return Results.Bytes(image, Images.TypeOf(image));
    }
}
