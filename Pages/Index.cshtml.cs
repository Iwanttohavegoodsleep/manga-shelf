using System.Text.Json;
using MangaShelf.Data;
using MangaShelf.Models;
using MangaShelf.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MangaShelf.Pages;

public class IndexModel : PageModel
{
    private readonly MangaRepository _repository;
    private readonly AniListClient _aniListClient;

    public IndexModel(MangaRepository repository, AniListClient aniListClient)
    {
        _repository = repository;
        _aniListClient = aniListClient;
    }

    public IReadOnlyList<Manga> MangaList { get; private set; } = Array.Empty<Manga>();
    public string Search { get; private set; } = "";

    [BindProperty]
    public string ImportQuery { get; set; } = "";

    public string? Message { get; private set; }
    public bool IsError { get; private set; }

    public async Task OnGetAsync(string? search)
    {
        Search = search?.Trim() ?? "";
        MangaList = await _repository.SearchAsync(Search);
    }

    public async Task OnPostImportAsync()
    {
        ImportQuery = ImportQuery?.Trim() ?? "";

        if (string.IsNullOrWhiteSpace(ImportQuery))
        {
            IsError = true;
            Message = "Enter a manga title to import from AniList.";
            MangaList = await _repository.SearchAsync(null);
            return;
        }

        try
        {
            var importedManga = await _aniListClient.SearchAsync(ImportQuery);
            if (importedManga.Count == 0)
            {
                Message = $"No AniList results were found for “{ImportQuery}”.";
                MangaList = await _repository.SearchAsync(null);
                return;
            }

            await _repository.UpsertManyAsync(importedManga);
            Search = ImportQuery;
            MangaList = await _repository.SearchAsync(Search);
            Message = $"Imported or updated {importedManga.Count} manga records.";
        }
        catch (HttpRequestException)
        {
            await ShowImportErrorAsync("AniList is currently unavailable. Your locally saved manga are still available below.");
        }
        catch (TaskCanceledException)
        {
            await ShowImportErrorAsync("The AniList request timed out. Your locally saved manga are still available below.");
        }
        catch (JsonException)
        {
            await ShowImportErrorAsync("AniList returned an unexpected response. Your locally saved manga were not changed.");
        }
    }

    private async Task ShowImportErrorAsync(string message)
    {
        IsError = true;
        Message = message;
        MangaList = await _repository.SearchAsync(null);
    }
}
