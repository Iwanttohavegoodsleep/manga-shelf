using System.Net;
using MangaShelf.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace MangaShelf.Tests;

public class AniListClientTests
{
    private readonly FakeAniList _aniList = new();
    private readonly AniListClient _client;

    public AniListClientTests() => _client = CreateClient(guestMode: false);

    [Fact]
    public async Task Reads_every_detail()
    {
        var manga = (await _client.SearchAsync("titan"))[0];

        Assert.Equal((53390, "Attack on Titan"), (manga.AniListId, manga.Title));
        Assert.Equal(["Shingeki no Kyojin", "進撃の巨人", "SnK", "AoT"], manga.AltTitleList);
        Assert.Equal("Action, Drama", manga.Genres);
        Assert.Equal((141, 34, 2009, 8.4), (manga.Chapters, manga.Volumes, manga.StartYear, manga.Score));
        Assert.Equal(("MANGA", "FINISHED"), (manga.Format, manga.PublishingStatus));
        Assert.Equal("https://s4.anilist.co/cover.jpg", manga.CoverImageUrl);
    }

    [Fact]
    public async Task Creators_leave_out_letterers_assistants_and_translators()
    {
        Assert.Equal("Hajime Isayama", (await _client.SearchAsync("titan"))[0].Authors);
    }

    [Fact]
    public async Task Synopsis_becomes_plain_text_without_spoilers()
    {
        Assert.Equal(
            "Humanity hides behind walls & waits.\n\n(Source: Kodansha USA)\n\nNote: Includes two extra chapters.",
            (await _client.SearchAsync("titan"))[0].Description);
    }

    [Fact]
    public async Task Missing_details_are_allowed()
    {
        var manga = (await _client.SearchAsync("lost girls"))[1];

        Assert.Equal(("Lost Girls", "", "Unknown", ""), (manga.Title, manga.AltTitles, manga.Authors, manga.Description));
        Assert.Null(manga.Chapters);
        Assert.Null(manga.Score);
    }

    [Fact]
    public async Task Repeated_searches_and_adding_a_result_use_one_request()
    {
        await _client.SearchAsync("Titan");
        await _client.SearchAsync(" titan ");
        await _client.GetAsync(53390);

        Assert.Equal(1, _aniList.Calls);
    }

    [Fact]
    public async Task Unknown_id_gives_null()
    {
        Assert.Null(await _client.GetAsync(999));
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "{}", "Too many")]
    [InlineData(HttpStatusCode.InternalServerError, "", "unavailable")]
    [InlineData(HttpStatusCode.OK, "<html>", "doesn't understand")]
    [InlineData(HttpStatusCode.OK, """{ "errors": [{ "message": "no" }], "data": null }""", "doesn't understand")]
    [InlineData(HttpStatusCode.OK, """{ "data": null }""", "doesn't understand")]
    public async Task Bad_answers_become_a_clear_message(HttpStatusCode status, string body, string expected)
    {
        _aniList.Status = status;
        _aniList.Body = body;

        var exception = await Assert.ThrowsAsync<AniListException>(() => _client.SearchAsync("titan"));

        Assert.Contains(expected, exception.Message);
    }

    [Fact]
    public async Task Timeout_and_lost_connection_become_a_clear_message()
    {
        _aniList.Failure = new TaskCanceledException();
        Assert.Contains("too long", (await Assert.ThrowsAsync<AniListException>(() => _client.SearchAsync("a"))).Message);

        _aniList.Failure = new HttpRequestException();
        Assert.Contains("unavailable", (await Assert.ThrowsAsync<AniListException>(() => _client.SearchAsync("a"))).Message);
    }

    [Theory]
    [InlineData(false, 25)]
    [InlineData(true, 8)]
    public async Task Stops_before_reaching_the_AniList_limit(bool guestMode, int allowed)
    {
        var client = CreateClient(guestMode);
        for (var i = 0; i < allowed; i++)
        {
            await client.SearchAsync($"search {i}");
        }

        await Assert.ThrowsAsync<AniListException>(() => client.SearchAsync("one more"));
        Assert.Equal(allowed, _aniList.Calls);
    }

    private AniListClient CreateClient(bool guestMode)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new("GuestMode", guestMode.ToString())])
            .Build();
        return new AniListClient(
            new HttpClient(_aniList) { BaseAddress = new Uri("https://anilist.test/") },
            new MemoryCache(new MemoryCacheOptions()),
            new AniListRateLimiter(new HttpContextAccessor(), configuration));
    }
}
