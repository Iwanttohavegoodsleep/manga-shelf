using System.Collections.Concurrent;
using System.IO.Compression;
using System.Threading.Channels;
using MangaShelf.Data;
using MangaShelf.Models;

namespace MangaShelf.Reading;

public enum SaveState { Waiting, Working, Done, Failed }

/// <summary>Chapters being saved, either onto this server or into one file for the reader's own computer.</summary>
public class SaveJob(string id, string name, bool toServer, IReadOnlyList<SaveItem> items)
{
    public string Id => id;
    public string Name => name;
    public bool ToServer => toServer;
    public SaveState State { get; set; } = SaveState.Waiting;
    public int ChaptersDone { get; set; }
    public int ChapterCount => items.Count;
    public int PagesDone { get; set; }
    public int PageCount { get; set; }
    public string? Error { get; set; }

    internal IReadOnlyList<SaveItem> Items => items;
    internal string? File { get; set; }
    internal string FileName { get; set; } = "";
    internal DateTimeOffset FinishedAt { get; set; }
    internal CancellationTokenSource Cancel { get; } = new();
}

/// <param name="SavedId">The reserved place in the library, for chapters staying on this server.</param>
public record SaveItem(Manga Manga, ChapterKey Chapter, string Name, int? SavedId = null);

/// <summary>
/// Saves chapters one at a time, with a pause between pages to go easy on the sites.
/// Chapters for this server are also listed in the database, so they continue after a restart.
/// </summary>
public class SaveQueue(
    string dataDirectory, IServiceProvider services, ChapterFiles files, TimeProvider clock, ILogger<SaveQueue> logger)
    : BackgroundService
{
    private static readonly TimeSpan PageDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan KeepFinished = TimeSpan.FromHours(2);

    private readonly string _temporary = Path.Combine(dataDirectory, "temp");
    private readonly ConcurrentDictionary<string, SaveJob> _jobs = new();
    private readonly Channel<SaveJob> _queue = Channel.CreateUnbounded<SaveJob>();

    /// <summary>Newest first.</summary>
    public IReadOnlyList<SaveJob> Jobs => _jobs.Values.OrderByDescending(job => job.Id).ToList();

    public SaveJob? Find(string id) => _jobs.GetValueOrDefault(id);

    public SaveJob Add(string name, bool toServer, IReadOnlyList<SaveItem> items)
    {
        // Starts with the time, so sorting by ID gives the order they were added.
        var job = new SaveJob($"{clock.GetUtcNow().Ticks:x}{Guid.NewGuid():N}", name, toServer, items);
        _jobs[job.Id] = job;
        _queue.Writer.TryWrite(job);
        return job;
    }

    /// <summary>Stops a job, or clears it from the list if it has finished.</summary>
    public async Task RemoveAsync(SaveJob job)
    {
        await job.Cancel.CancelAsync();
        _jobs.TryRemove(job.Id, out _);
        DeleteFile(job);
        await ForgetWaitingAsync(job);
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        if (Directory.Exists(_temporary))
        {
            Directory.Delete(_temporary, recursive: true);
        }

        Directory.CreateDirectory(_temporary);
        await ContinueAfterRestartAsync();

        await foreach (var job in _queue.Reader.ReadAllAsync(stopping))
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stopping, job.Cancel.Token);
            try
            {
                cancel.Token.ThrowIfCancellationRequested();
                job.State = SaveState.Working;
                await SaveAsync(job, cancel.Token);
                job.State = SaveState.Done;
            }
            catch (OperationCanceledException)
            {
                DeleteFile(job);
                if (stopping.IsCancellationRequested)
                {
                    return;
                }
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Saving {Name} failed", job.Name);
                job.Error = exception is ReadingException ? exception.Message : "Saving stopped because of a problem.";
                job.State = SaveState.Failed;
                DeleteFile(job);
                await ForgetWaitingAsync(job);
            }

            job.FinishedAt = clock.GetUtcNow();
            RemoveOld();
        }
    }

    private async Task SaveAsync(SaveJob job, CancellationToken cancel)
    {
        // More than one chapter for the reader's computer becomes a ZIP of CBZ files.
        var asZip = !job.ToServer && job.Items.Count > 1;
        var target = Path.Combine(_temporary, job.Id);
        if (asZip)
        {
            job.File = target;
            job.FileName = $"{ChapterFiles.SafeName(job.Name, 100)}.zip";
        }

        await using var zip = asZip ? new ZipArchive(File.Create(target), ZipArchiveMode.Create) : null;
        foreach (var item in job.Items)
        {
            files.CheckSpace();
            var chapter = $"{target}.cbz";
            try
            {
                await WriteChapterAsync(job, item, chapter, cancel);
                if (zip is not null)
                {
                    await zip.CreateEntryFromFileAsync(
                        chapter, $"{ChapterFiles.SafeName(item.Name, 100)}.cbz", CompressionLevel.NoCompression, cancel);
                }
                else if (item.SavedId is int savedId)
                {
                    await files.KeepAsync(item.Manga, savedId, item.Name, chapter);
                }
                else
                {
                    File.Move(chapter, target);
                    job.File = target;
                    job.FileName = $"{ChapterFiles.SafeName(job.Name, 100)}.cbz";
                }
            }
            finally
            {
                File.Delete(chapter);
            }

            job.ChaptersDone++;
        }
    }

    private async Task WriteChapterAsync(SaveJob job, SaveItem item, string path, CancellationToken cancel)
    {
        await using var scope = services.CreateAsyncScope();
        var chapters = scope.ServiceProvider.GetRequiredService<Chapters>();
        job.PagesDone = 0;
        job.PageCount = await chapters.CountPagesAsync(item.Chapter, cancel) ?? 0;
        if (job.PageCount == 0)
        {
            throw new ReadingException($"{item.Name} has no pages.");
        }

        await using var archive = new ZipArchive(File.Create(path), ZipArchiveMode.Create);
        for (var number = 1; number <= job.PageCount; number++)
        {
            var page = await chapters.GetPageAsync(item.Chapter, number, cancel)
                ?? throw new ReadingException($"Page {number} of {item.Name} is missing.");

            // Pictures are already compressed.
            var entry = archive.CreateEntry($"{number:000}.{Images.ExtensionOf(page)}", CompressionLevel.NoCompression);
            await using (var stream = await entry.OpenAsync(cancel))
            {
                await stream.WriteAsync(page, cancel);
            }

            job.PagesDone = number;
            if (!item.Chapter.IsFile)
            {
                await Task.Delay(PageDelay, cancel);
            }
        }
    }

    private async Task ContinueAfterRestartAsync()
    {
        await using var scope = services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<MangaRepository>();
        foreach (var waiting in (await repository.GetSavedAsync()).Where(saved => !saved.IsReady).GroupBy(saved => saved.MangaId))
        {
            if (await repository.GetAsync(waiting.Key) is not { } manga)
            {
                continue;
            }

            var items = new List<SaveItem>();
            foreach (var saved in waiting)
            {
                if (saved.SourceChapterId is int chapter)
                {
                    items.Add(new SaveItem(manga, new ChapterKey(false, chapter), saved.Name, saved.Id));
                }
                else
                {
                    await repository.DeleteSavedAsync(saved.Id); // An upload that never finished.
                }
            }

            if (items.Count > 0)
            {
                Add(manga.Title, toServer: true, items);
            }
        }
    }

    // A chapter that wasn't saved must not look as if it is still on its way.
    private async Task ForgetWaitingAsync(SaveJob job)
    {
        await using var scope = services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<MangaRepository>();
        foreach (var id in job.Items.Select(item => item.SavedId).OfType<int>())
        {
            if (await repository.GetSavedChapterAsync(id) is { IsReady: false })
            {
                await repository.DeleteSavedAsync(id);
            }
        }
    }

    private void RemoveOld()
    {
        foreach (var job in _jobs.Values.Where(job =>
            job.State is SaveState.Done or SaveState.Failed && clock.GetUtcNow() - job.FinishedAt > KeepFinished))
        {
            _jobs.TryRemove(job.Id, out _);
            DeleteFile(job);
        }
    }

    private static void DeleteFile(SaveJob job)
    {
        if (job.File is { } file)
        {
            File.Delete(file);
        }
    }
}
