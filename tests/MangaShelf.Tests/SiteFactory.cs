using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MangaShelf.Reading;
using MangaShelf.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace MangaShelf.Tests;

/// <summary>Runs the whole site in memory with its own data folder, a fake AniList and a fake manga server.</summary>
public sealed class SiteFactory(bool guestMode = false, string? dataDirectory = null) : WebApplicationFactory<Program>
{
    public string DataDirectory { get; } = dataDirectory ?? Directory.CreateTempSubdirectory("manga-shelf-").FullName;
    public FakeAniList AniList { get; } = new();
    public FakeSuwayomi Reader { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("DataDirectory", DataDirectory);
        builder.UseSetting("GuestMode", guestMode.ToString());
        builder.UseSetting("KeepFreeGigabytes", "0");
        builder.UseSetting("Suwayomi:Url", "http://reader.test");
        builder.UseSetting("Suwayomi:User", "me");
        builder.UseSetting("Suwayomi:Password", "secret");
        builder.ConfigureServices(services =>
        {
            services.AddHttpClient<AniListClient>().ConfigurePrimaryHttpMessageHandler(() => AniList);
            services.AddHttpClient<SuwayomiClient>().ConfigurePrimaryHttpMessageHandler(() => Reader);
            services.AddHttpClient(Covers.ClientName).ConfigurePrimaryHttpMessageHandler(() => Reader);
        });
    }

    /// <summary>A new visitor, with their own cookies.</summary>
    public Visitor NewVisitor()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add("X-Manga-Shelf", "1");
        return new Visitor(client);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && dataDirectory is null && Directory.Exists(DataDirectory))
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
    }
}

/// <summary>Calls the site the way its own pages do.</summary>
public class Visitor(HttpClient client)
{
    public HttpClient Client => client;

    public Task<JsonElement> GetAsync(string path) => client.GetFromJsonAsync<JsonElement>($"/api{path}");

    public async Task<JsonElement> SendAsync(HttpMethod method, string path, object? body = null)
    {
        var response = await TrySendAsync(method, path, body);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return response.StatusCode == HttpStatusCode.NoContent
            ? default
            : await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public Task<HttpResponseMessage> TrySendAsync(HttpMethod method, string path, object? body = null) =>
        client.SendAsync(new HttpRequestMessage(method, $"/api{path}")
        {
            Content = body as HttpContent ?? (body is null ? null : JsonContent.Create(body))
        });

    public static async Task<string> ErrorAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;

    /// <summary>Puts Attack on Titan on the shelf and returns its ID.</summary>
    public async Task<int> AddTitanAsync() =>
        (await SendAsync(HttpMethod.Post, "/shelf", new { aniListId = 53390 })).Int("id");

    /// <summary>Waits until nothing is being saved any more and returns the saves.</summary>
    public async Task<JsonElement> WaitForSavesAsync()
    {
        for (var i = 0; i < 100; i++)
        {
            var saves = await GetAsync("/saves");
            if (saves.GetProperty("jobs").EnumerateArray().All(job => job.Text("state") is "Done" or "Failed"))
            {
                return saves;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException("Saving never finished.");
    }
}

public static class JsonExtensions
{
    public static string Text(this JsonElement element, string name) => element.GetProperty(name).ToString();
    public static int Int(this JsonElement element, string name) => element.GetProperty(name).GetInt32();
    public static List<string> Texts(this JsonElement array, string name) =>
        array.EnumerateArray().Select(item => item.Text(name)).ToList();
}
