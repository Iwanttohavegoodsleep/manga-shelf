using System.Net;
using MangaShelf.Data;
using Microsoft.AspNetCore.Http;

namespace MangaShelf.Tests;

public sealed class GuestTests : IDisposable
{
    private readonly SiteFactory _site = new(guestMode: true);

    private string[] Copies => Directory.GetFiles(Path.Combine(_site.DataDirectory, "guests"));

    public void Dispose() => _site.Dispose();

    [Fact]
    public async Task Sample_shelf_is_ready_and_browsing_makes_no_copy()
    {
        var guest = _site.NewVisitor();

        Assert.Equal(25, (await guest.GetAsync("/shelf")).GetArrayLength());
        Assert.Equal("True", (await guest.GetAsync("/app")).Text("isGuest"));
        Assert.Empty(Copies);
    }

    [Fact]
    public async Task Guests_never_see_each_others_changes()
    {
        var (first, second) = (_site.NewVisitor(), _site.NewVisitor());
        var id = (await first.GetAsync("/shelf"))[0].Int("id");

        await first.SendAsync(HttpMethod.Delete, $"/shelf/{id}");
        await second.SendAsync(HttpMethod.Put, $"/shelf/{id}/place", new { key = "s5", page = 3 });

        Assert.Equal(24, (await first.GetAsync("/shelf")).GetArrayLength());
        Assert.Equal("s5", (await second.GetAsync("/shelf"))[0].Text("placeKey"));
        Assert.Equal("", (await _site.NewVisitor().GetAsync("/shelf"))[0].Text("placeKey"));
        Assert.Equal(2, Copies.Length);
    }

    [Fact]
    public async Task Reset_brings_the_sample_back()
    {
        var guest = _site.NewVisitor();
        var id = (await guest.GetAsync("/shelf"))[0].Int("id");
        await guest.SendAsync(HttpMethod.Delete, $"/shelf/{id}");

        await guest.SendAsync(HttpMethod.Post, "/shelf/reset");

        Assert.Equal(25, (await guest.GetAsync("/shelf")).GetArrayLength());
        Assert.Empty(Copies);
    }

    [Theory]
    [InlineData("GET", "/saves")]
    [InlineData("POST", "/saves")]
    [InlineData("POST", "/shelf/1/files?name=a.cbz")]
    [InlineData("DELETE", "/shelf/1/files")]
    public async Task Guests_cannot_use_the_servers_disk(string method, string path)
    {
        var response = await _site.NewVisitor().TrySendAsync(new HttpMethod(method), path, method == "POST" ? new { } : null);

        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed);
    }

    [Theory]
    [InlineData("../sample")]
    [InlineData("../../etc/passwd")]
    [InlineData("0f8fad5bd9cb469fa16570867728950e")] // right format, but no such copy
    public async Task Made_up_cookies_get_the_sample_shelf(string cookie)
    {
        var guest = _site.NewVisitor();
        guest.Client.DefaultRequestHeaders.Add("Cookie", $"{GuestShelfDatabase.CookieName}={cookie}");

        Assert.Equal(25, (await guest.GetAsync("/shelf")).GetArrayLength());
        Assert.Empty(Copies);
    }

    [Fact]
    public async Task One_guest_cannot_flood_the_server()
    {
        var guest = _site.NewVisitor();
        HttpStatusCode status = default;
        for (var i = 0; i <= 300; i++)
        {
            status = (await guest.Client.GetAsync("/api/app")).StatusCode;
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, status);
    }

    [Fact]
    public void Old_copies_are_deleted_and_the_total_is_capped()
    {
        _site.NewVisitor(); // Starts the site.
        var clock = new FixedClock(new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero));
        var accessor = new HttpContextAccessor();
        var database = new GuestShelfDatabase(_site.DataDirectory, accessor, clock);

        var paths = new List<string>();
        foreach (var hoursAgo in new[] { 30, 5, 3, 1 })
        {
            accessor.HttpContext = new DefaultHttpContext();
            var path = database.GetPathForWriting();
            File.SetLastWriteTimeUtc(path, clock.GetUtcNow().UtcDateTime.AddHours(-hoursAgo));
            paths.Add(path);
        }

        database.RemoveOldCopies();
        Assert.Equal([false, true, true, true], paths.Select(File.Exists));

        database.RemoveOldCopies(keep: 2);
        Assert.Equal([false, false, true, true], paths.Select(File.Exists));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
