using System.IO.Compression;
using System.Net;
using System.Text.Json;
using MangaShelf.Data;
using MangaShelf.Reading;
using Microsoft.Extensions.DependencyInjection;

namespace MangaShelf.Tests;

public sealed class ReadingTests : IDisposable
{
    private readonly SiteFactory _site = new();
    private readonly Visitor _me;

    public ReadingTests() => _me = _site.NewVisitor();

    public void Dispose() => _site.Dispose();

    private Task<JsonElement> ChaptersAsync(int id) => _me.GetAsync($"/shelf/{id}/chapters");

    private async Task<JsonElement> MangaAsync() => (await _me.GetAsync("/shelf"))[0];

    [Fact]
    public async Task Locked_chapters_are_left_out()
    {
        var id = await _me.AddTitanAsync();
        await _me.SendAsync(HttpMethod.Put, $"/shelf/{id}/source", new { sourceId = 12 });

        var list = await ChaptersAsync(id);
        Assert.Equal("Shop", list.Text("source"));
        Assert.Equal(["Chapter 1"], list.GetProperty("chapters").Texts("name"));
    }

    [Fact]
    public async Task A_source_whose_pages_do_not_open_is_never_chosen_by_itself()
    {
        var id = await _me.AddTitanAsync();

        // Blocked has five chapters and Shop only one, but Blocked's pages give an error.
        Assert.Equal("Shop", (await ChaptersAsync(id)).Text("source"));

        var sources = await _me.GetAsync($"/shelf/{id}/sources");
        Assert.Equal(["Shop", "Blocked"], sources.Texts("source"));
        Assert.Equal(["True", "False"], sources.Texts("opens"));
        Assert.Equal("True", sources[0].Text("isCurrent"));
    }

    [Fact]
    public async Task A_better_source_replaces_an_automatic_one_but_never_a_picked_one()
    {
        var id = await _me.AddTitanAsync();
        var shelf = _site.Services.GetRequiredService<MangaRepository>();

        await shelf.SetSourceAsync(id, 14); // Not even the right manga, and blocked ones don't count.
        Assert.Equal("Free", (await ChaptersAsync(id)).Text("source"));

        await shelf.SetSourceAsync(id, 16); // An empty listing.
        Assert.Equal("Shop", (await ChaptersAsync(id)).Text("source"));

        await _me.SendAsync(HttpMethod.Put, $"/shelf/{id}/source", new { sourceId = 16 });
        Assert.Equal("Free", (await ChaptersAsync(id)).Text("source"));
    }

    [Theory]
    [InlineData("Naruto", "Naruto", true)]
    [InlineData("Frieren: Beyond Journey’s End", "Frieren", true)]
    [InlineData("Chobits", "Chobits 20th Anniversary Edition", true)]
    [InlineData("Attack on Titan", "ATTACK ON TITAN!", true)]
    [InlineData("Naruto", "Naruto: The Seventh Hokage", false)]
    [InlineData("Attack on Titan", "Attack on Titan (Official Colored)", false)]
    [InlineData("Nana", "Nana Edition Something", false)]
    [InlineData("進撃の巨人", "進撃の巨人", true)]
    [InlineData("!!!", "???", false)]
    public void Compares_titles(string known, string found, bool isSame) =>
        Assert.Equal(isSame, SourceFinder.IsSameTitle(known, found));

    [Theory]
    [InlineData("Hajime Isayama", "ISAYAMA Hajime", true)]
    [InlineData("Hajime Isayama", "Someone Else", false)]
    [InlineData("Unknown", "Someone Else", true)]
    [InlineData("CLAMP", "", true)]
    public void Compares_authors(string known, string found, bool isSame) =>
        Assert.Equal(isSame, SourceFinder.IsSameAuthor(known, found));

    [Fact]
    public async Task Pages_come_through_this_server_and_the_password_stays_there()
    {
        var id = await _me.AddTitanAsync();
        var key = (await ChaptersAsync(id)).GetProperty("chapters")[0].Text("key");

        Assert.Equal(2, (await _me.GetAsync($"/chapters/{key}/pages")).Int("count"));
        var page = await _me.Client.GetAsync($"/api/chapters/{key}/pages/2");

        Assert.Equal(FakeSuwayomi.Picture, await page.Content.ReadAsByteArrayAsync());
        Assert.Contains(_site.Reader.Requests, request => request.StartsWith("http://reader.test/api/page/1201/2 Basic "));
        Assert.Equal(HttpStatusCode.NotFound, (await _me.Client.GetAsync($"/api/chapters/{key}/pages/3")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _me.Client.GetAsync("/api/chapters/x1/pages")).StatusCode);
        Assert.DoesNotContain("secret", await _me.Client.GetStringAsync("/api/app"));
    }

    [Fact]
    public async Task Reading_saves_the_place_and_finishing_moves_on()
    {
        var id = await _me.AddTitanAsync();

        await _me.SendAsync(HttpMethod.Put, $"/shelf/{id}/place", new { key = "s1201", page = 5 });
        var manga = await MangaAsync();
        Assert.Equal(("Reading", "s1201", 5), (manga.Text("readingStatus"), manga.Text("placeKey"), manga.Int("placePage")));

        await _me.SendAsync(HttpMethod.Post, $"/shelf/{id}/finish", new { number = 1.5, nextKey = "s1202" });
        manga = await MangaAsync();
        Assert.Equal((1, "s1202", 1), (manga.Int("chaptersRead"), manga.Text("placeKey"), manga.Int("placePage")));

        // The last of 141 chapters completes it, and reading an old one again loses nothing.
        await _me.SendAsync(HttpMethod.Post, $"/shelf/{id}/finish", new { number = 141 });
        await _me.SendAsync(HttpMethod.Post, $"/shelf/{id}/finish", new { number = 3, nextKey = "s1204" });
        manga = await MangaAsync();
        Assert.Equal(("Completed", 141), (manga.Text("readingStatus"), manga.Int("chaptersRead")));
    }

    [Fact]
    public async Task Says_so_when_the_manga_server_is_down()
    {
        var id = await _me.AddTitanAsync();
        _site.Reader.IsDown = true;

        var list = await ChaptersAsync(id);

        Assert.Equal(0, list.GetProperty("chapters").GetArrayLength());
        Assert.Contains("didn't answer", list.Text("error"));
    }

    // Saving.

    [Fact]
    public async Task One_chapter_downloads_as_CBZ_and_several_as_ZIP()
    {
        var id = await _me.AddTitanAsync();
        await _me.SendAsync(HttpMethod.Put, $"/shelf/{id}/source", new { sourceId = 11 });

        var one = await SaveAsync(id, toServer: false, "s1101");
        Assert.Equal("Attack on Titan - Chapter 1.cbz", one.Name);
        Assert.Equal(["001.png", "002.png"], one.Archive.Entries.Select(entry => entry.Name));

        var several = await SaveAsync(id, toServer: false, "s1101", "s1103");
        Assert.Equal("Attack on Titan - Chapter 1 to Chapter 3.zip", several.Name);
        Assert.Equal(["Chapter 1.cbz", "Chapter 3.cbz"], several.Archive.Entries.Select(entry => entry.Name));
        using var inner = new ZipArchive(several.Archive.Entries[1].Open());
        Assert.Equal(2, inner.Entries.Count);
    }

    [Fact]
    public async Task Locked_chapters_and_other_mangas_chapters_are_not_saved()
    {
        var id = await _me.AddTitanAsync();
        await _me.SendAsync(HttpMethod.Put, $"/shelf/{id}/source", new { sourceId = 12 });

        var response = await _me.TrySendAsync(
            HttpMethod.Post, "/saves", new { mangaId = id, keys = new[] { "s1202", "s1501" }, toServer = false });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Chapters_on_the_server_open_without_the_source_and_keep_the_place()
    {
        var id = await _me.AddTitanAsync();
        await _me.SendAsync(HttpMethod.Put, $"/shelf/{id}/source", new { sourceId = 11 });
        await _me.SendAsync(HttpMethod.Put, $"/shelf/{id}/place", new { key = "s1102", page = 2 });

        await _me.SendAsync(HttpMethod.Post, "/saves", new { mangaId = id, keys = new[] { "s1102" }, toServer = true });
        var saves = await _me.WaitForSavesAsync();
        Assert.Equal(("Attack on Titan", 1), (saves.GetProperty("library")[0].Text("title"), saves.GetProperty("library")[0].Int("chapters")));

        var chapters = (await ChaptersAsync(id)).GetProperty("chapters");
        Assert.Equal(["False", "True", "False"], chapters.Texts("isSaved"));
        var key = chapters[1].Text("key");
        Assert.Equal((key, 2), ((await MangaAsync()).Text("placeKey"), (await MangaAsync()).Int("placePage")));

        _site.Reader.IsDown = true;
        var page = await _me.Client.GetByteArrayAsync($"/api/chapters/{key}/pages/1");
        Assert.Equal(FakeSuwayomi.Picture, page);
        _site.Reader.IsDown = false;

        await _me.SendAsync(HttpMethod.Delete, $"/shelf/{id}/files");
        Assert.Equal("s1102", (await MangaAsync()).Text("placeKey"));
        Assert.Empty(Directory.GetFiles(Path.Combine(_site.DataDirectory, "library"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Own_files_appear_in_order_with_their_pages_sorted()
    {
        var id = await _me.AddTitanAsync();

        await UploadAsync(id, "Titan c010.cbz", Cbz("p10.png", "p2.png", "notes.txt"));

        var file = (await ChaptersAsync(id)).GetProperty("chapters").EnumerateArray().Last();
        Assert.Equal((10, "Titan c010", "True"), (file.Int("number"), file.Text("name"), file.Text("isSaved")));
        Assert.Equal(2, (await _me.GetAsync($"/chapters/{file.Text("key")}/pages")).Int("count"));
        var first = await _me.Client.GetByteArrayAsync($"/api/chapters/{file.Text("key")}/pages/1");
        Assert.Equal(2, first[^1]); // p2 comes before p10.
    }

    [Fact]
    public async Task Files_that_are_not_comics_are_refused_and_leave_nothing_behind()
    {
        var id = await _me.AddTitanAsync();

        foreach (var file in new[] { "not a zip"u8.ToArray(), Cbz("readme.txt") })
        {
            var response = await _me.TrySendAsync(HttpMethod.Post, $"/shelf/{id}/files?name=x.cbz", new ByteArrayContent(file));
            Assert.Contains("isn't a CBZ", await Visitor.ErrorAsync(response));
        }

        Assert.Equal(0, (await _me.GetAsync("/saves")).GetProperty("library").GetArrayLength());
        Assert.Empty(Directory.GetFiles(_site.DataDirectory, "upload-*"));
    }

    [Fact]
    public async Task File_names_cannot_leave_the_library()
    {
        var id = await _me.AddTitanAsync();

        await UploadAsync(id, "../../../evil 1.cbz", Cbz("1.png"));

        var file = Assert.Single(Directory.GetFiles(_site.DataDirectory, "*.cbz", SearchOption.AllDirectories));
        Assert.StartsWith(Path.Combine(_site.DataDirectory, "library"), file);
    }

    [Theory]
    [InlineData("Chobits v01 c003.5.cbz", 3.5)]
    [InlineData("Chapter 12.cbz", 12)]
    [InlineData("Vol 2 - 007.zip", 7)]
    [InlineData("Oneshot.cbz", -1)]
    public void Reads_chapter_numbers_from_file_names(string name, double number) =>
        Assert.Equal(number, ChapterFiles.NumberFrom(name));

    private async Task<(string Name, ZipArchive Archive)> SaveAsync(int id, bool toServer, params string[] keys)
    {
        var job = (await _me.SendAsync(HttpMethod.Post, "/saves", new { mangaId = id, keys, toServer })).Text("id");
        await _me.WaitForSavesAsync();
        var response = await _me.Client.GetAsync($"/api/saves/{job}/file");
        response.EnsureSuccessStatusCode();
        return (response.Content.Headers.ContentDisposition!.FileNameStar!, new ZipArchive(await response.Content.ReadAsStreamAsync()));
    }

    private Task UploadAsync(int id, string name, byte[] file) => _me.SendAsync(
        HttpMethod.Post, $"/shelf/{id}/files?name={Uri.EscapeDataString(name)}", new ByteArrayContent(file));

    /// <summary>A comic whose pictures end in a different number each: the first number in the name.</summary>
    private static byte[] Cbz(params string[] names)
    {
        using var file = new MemoryStream();
        using (var archive = new ZipArchive(file, ZipArchiveMode.Create))
        {
            foreach (var name in names)
            {
                using var entry = archive.CreateEntry(name).Open();
                var number = string.Concat(name.Where(char.IsDigit));
                entry.Write([.. FakeSuwayomi.Picture, number == "" ? (byte)0 : byte.Parse(number)]);
            }
        }

        return file.ToArray();
    }
}
