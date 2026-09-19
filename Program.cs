using MangaShelf.Data;
using MangaShelf.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddSingleton<MangaRepository>();
builder.Services.AddHttpClient<AniListClient>(client =>
{
    client.BaseAddress = new Uri("https://graphql.anilist.co/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("MangaShelf/1.0");
});

var app = builder.Build();

var repository = app.Services.GetRequiredService<MangaRepository>();
await repository.InitializeAsync();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
    .WithStaticAssets();

app.Run();
