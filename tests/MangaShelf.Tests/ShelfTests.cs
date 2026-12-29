using System.Net;

namespace MangaShelf.Tests;

public sealed class ShelfTests : IDisposable
{
    private readonly SiteFactory _site = new();
    private readonly Visitor _me;

    public ShelfTests() => _me = _site.NewVisitor();

    public void Dispose() => _site.Dispose();

    [Fact]
    public async Task Page_loads_with_strict_security_headers()
    {
        var response = await _me.Client.GetAsync("/");

        Assert.Contains("<title>Manga Shelf</title>", await response.Content.ReadAsStringAsync());
        var policy = string.Join("", response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("default-src 'self'", policy);
        Assert.DoesNotContain("script-src", policy);
        Assert.Equal("Healthy", await _me.Client.GetStringAsync("/health"));
    }

    [Fact]
    public async Task Other_websites_cannot_change_the_shelf()
    {
        _me.Client.DefaultRequestHeaders.Remove("X-Manga-Shelf");

        var response = await _me.TrySendAsync(HttpMethod.Post, "/shelf/sample");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, (await _me.GetAsync("/shelf")).GetArrayLength());
    }

    [Fact]
    public async Task Search_joins_AniList_with_the_sources()
    {
        var results = await _me.GetAsync("/search?q=attack on titan");

        var titan = results[0];
        Assert.Equal(("Attack on Titan", 53390), (titan.Text("title"), titan.Int("aniListId")));
        Assert.Equal(["Shop", "Blocked"], titan.GetProperty("sources").Texts("source"));
        Assert.Contains("Attack on Titan (Fan Colored)", results.Texts("title"));
        Assert.DoesNotContain("Lost Girls", results.Texts("title")); // A novel.
    }

    [Fact]
    public async Task Search_still_helps_when_one_side_is_down()
    {
        _site.Reader.IsDown = true;
        Assert.Contains("Attack on Titan", (await _me.GetAsync("/search?q=titan")).Texts("title"));

        _site.AniList.Failure = new HttpRequestException();
        var response = await _me.TrySendAsync(HttpMethod.Get, "/search?q=another");
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.NotEmpty(await Visitor.ErrorAsync(response));
    }

    [Fact]
    public async Task Adding_twice_keeps_one_entry_and_its_record()
    {
        var id = await _me.AddTitanAsync();
        await _me.SendAsync(HttpMethod.Put, $"/shelf/{id}", new { status = "Reading", chaptersRead = 7, myScore = 9, notes = " Good " });

        Assert.Equal(id, await _me.AddTitanAsync());

        var manga = Assert.Single((await _me.GetAsync("/shelf")).EnumerateArray());
        Assert.Equal(("Reading", 7, 9, "Good"),
            (manga.Text("readingStatus"), manga.Int("chaptersRead"), manga.Int("myScore"), manga.Text("notes")));
    }

    [Fact]
    public async Task Manga_that_AniList_does_not_know_can_be_added_once()
    {
        var first = await _me.SendAsync(HttpMethod.Post, "/shelf", new { sourceIds = new[] { 15 } });
        var second = await _me.SendAsync(HttpMethod.Post, "/shelf", new { sourceIds = new[] { 15 } });

        Assert.Equal(("Only Here", "New Author, New Artist", "A story"), (first.Text("title"), first.Text("authors"), first.Text("description")));
        Assert.Equal(first.Int("id"), second.Int("id"));
    }

    [Theory]
    [InlineData("""{ "status": "Reading", "chaptersRead": 1, "myScore": 11, "notes": "" }""")]
    [InlineData("""{ "status": "Reading", "chaptersRead": -1, "myScore": null, "notes": "" }""")]
    [InlineData("""{ "status": "Nonsense", "chaptersRead": 1, "myScore": null, "notes": "" }""")]
    public async Task Impossible_records_are_refused(string body)
    {
        var id = await _me.AddTitanAsync();

        var response = await _me.TrySendAsync(HttpMethod.Put, $"/shelf/{id}",
            new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Removes_a_manga()
    {
        var id = await _me.AddTitanAsync();

        await _me.SendAsync(HttpMethod.Delete, $"/shelf/{id}");

        Assert.Equal(0, (await _me.GetAsync("/shelf")).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await _me.TrySendAsync(HttpMethod.Delete, $"/shelf/{id}")).StatusCode);
    }

    [Fact]
    public async Task Sample_fills_the_shelf_without_anyones_progress()
    {
        var shelf = await _me.SendAsync(HttpMethod.Post, "/shelf/sample");

        Assert.Equal(25, shelf.GetArrayLength());
        Assert.Equal("Chobits", shelf[0].Text("title"));
        Assert.All(shelf.EnumerateArray(), manga => Assert.Equal((0, "Planned"), (manga.Int("chaptersRead"), manga.Text("readingStatus"))));
    }

    [Fact]
    public async Task Covers_are_pictures_and_are_kept()
    {
        var id = await _me.AddTitanAsync();

        var response = await _me.Client.GetAsync($"/api/shelf/{id}/cover");
        await _me.Client.GetAsync($"/api/shelf/{id}/cover");

        Assert.Equal("image/png", response.Content.Headers.ContentType!.MediaType);
        Assert.Single(_site.Reader.Requests, request => request.StartsWith("https://s4.anilist.co/"));
    }

    [Theory]
    [InlineData("/music/..%2Fmanga-shelf.db")]
    [InlineData("/music/songs.json")]
    public async Task Only_songs_are_served_from_the_music_folder(string path)
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _me.TrySendAsync(HttpMethod.Get, path)).StatusCode);
    }
}
