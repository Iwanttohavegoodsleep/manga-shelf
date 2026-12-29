using System.Threading.RateLimiting;
using MangaShelf.Api;
using MangaShelf.Data;
using MangaShelf.Reading;
using MangaShelf.Services;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

var mode = new AppMode(IsGuest: builder.Configuration.GetValue<bool>("GuestMode"));
var dataDirectory = AppMode.DataDirectory(builder.Configuration);
var databasePath = Path.Combine(dataDirectory, "manga-shelf.db");
Directory.CreateDirectory(dataDirectory);

builder.Services.AddSingleton(mode);
builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton(TimeProvider.System);

if (mode.IsGuest)
{
    builder.Services.AddSingleton(services => new GuestShelfDatabase(
        dataDirectory,
        services.GetRequiredService<IHttpContextAccessor>(),
        services.GetRequiredService<TimeProvider>()));
    builder.Services.AddSingleton<IShelfDatabase>(services => services.GetRequiredService<GuestShelfDatabase>());
}
else
{
    builder.Services.AddSingleton<IShelfDatabase>(new SingleShelfDatabase(databasePath));
}

builder.Services.AddSingleton<MangaRepository>();
builder.Services.AddSingleton<AniListRateLimiter>();
builder.Services.AddHttpClient<AniListClient>(client =>
{
    client.BaseAddress = new Uri("https://graphql.anilist.co/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("MangaShelf/3.0");
    client.Timeout = TimeSpan.FromSeconds(10);
});

builder.Services.AddSingleton(
    builder.Configuration.GetSection("Suwayomi").Get<SuwayomiOptions>() ?? new SuwayomiOptions());
builder.Services.AddHttpClient<SuwayomiClient>()
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient(Covers.ClientName, client =>
    {
        client.Timeout = TimeSpan.FromSeconds(20);
        client.MaxResponseContentBufferSize = 10 * 1024 * 1024;
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
builder.Services.AddTransient<SourceFinder>();
builder.Services.AddTransient<Chapters>();
builder.Services.AddTransient(services => ActivatorUtilities.CreateInstance<Covers>(services, dataDirectory));
builder.Services.AddSingleton(services => ActivatorUtilities.CreateInstance<ChapterFiles>(services, dataDirectory));
if (!mode.IsGuest)
{
    builder.Services.AddSingleton(services => ActivatorUtilities.CreateInstance<SaveQueue>(services, dataDirectory));
    builder.Services.AddHostedService(services => services.GetRequiredService<SaveQueue>());
}

builder.Services.AddHealthChecks().AddCheck<ShelfHealthCheck>("shelf");

// Guests share one small server, so nobody can take all of it.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        mode.IsGuest && context.Request.Path.StartsWithSegments("/api")
            ? RateLimitPartition.GetSlidingWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "",
                _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = 300, Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 6
                })
            : RateLimitPartition.GetNoLimiter(""));
});

var app = builder.Build();

if (mode.IsGuest)
{
    await app.Services.GetRequiredService<GuestShelfDatabase>()
        .InitializeAsync(await SampleShelf.ReadAsync(app.Environment.ContentRootPath));
}
else
{
    await DatabaseMigrator.MigrateAsync(databasePath);
}

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers.ContentSecurityPolicy =
        "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; " +
        "base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
    headers.XContentTypeOptions = "nosniff";
    headers["Referrer-Policy"] = "same-origin";
    await next();
});

app.UseDefaultFiles();
app.UseRouting(); // After the default file, so that "/" finds index.html.
app.UseRateLimiter();

var api = app.MapGroup("/api").AddEndpointFilter(async (context, next) =>
{
    // There is no login, so other websites must not be able to change the shelf through the owner's browser.
    // They can't send this header without permission, which this app never gives.
    var request = context.HttpContext.Request;
    if (!HttpMethods.IsGet(request.Method) && !request.Headers.ContainsKey("X-Manga-Shelf"))
    {
        return ShelfApi.Problem("This request didn't come from Manga Shelf.", StatusCodes.Status403Forbidden);
    }

    try
    {
        return await next(context);
    }
    catch (Exception exception) when (exception is ReadingException or AniListException)
    {
        return ShelfApi.Problem(exception.Message, StatusCodes.Status502BadGateway);
    }
});
api.MapShelfApi();
api.MapReadingApi();
if (!mode.IsGuest)
{
    api.MapSavingApi();
}

api.MapGet("/app", async (SourceFinder finder) => new
{
    isGuest = mode.IsGuest,
    canRead = finder.IsConfigured,
    songs = await Music.ListAsync(dataDirectory)
});
api.MapGet("/music/{file}", (string file, HttpResponse response) => Music.Get(dataDirectory, file, response));

app.MapHealthChecks("/health");
app.MapStaticAssets();

app.Run();
