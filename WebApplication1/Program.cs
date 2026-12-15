using System.IO.Compression;
using System.Net;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.ResponseCompression;
using SerbianJobFinder.Roles;
using SerbianJobFinder.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddMemoryCache();

builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(["application/json"]);
});

builder.Services.Configure<BrotliCompressionProviderOptions>(options =>
    options.Level = CompressionLevel.Fastest);

builder.Services.Configure<GzipCompressionProviderOptions>(options =>
    options.Level = CompressionLevel.Fastest);

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);

builder.Services
    .AddHttpClient("jobs", client =>
    {
        client.Timeout = TimeSpan.FromSeconds(20);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36 SerbianJobFinder/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd(
            "text/html,application/xhtml+xml,application/json;q=0.9,*/*;q=0.8");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("sr-RS,sr;q=0.9,en;q=0.8");
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(4),
        MaxConnectionsPerServer = 32,
        EnableMultipleHttp2Connections = true,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    });

builder.Services.AddSingleton<HelloWorldSource>();
builder.Services.AddSingleton<InfostudSource>();
builder.Services.AddSingleton<JobertySource>();
builder.Services.AddSingleton<LinkedInSource>();
builder.Services.AddSingleton<RemoteOkSource>();
builder.Services.AddSingleton<WeWorkRemotelySource>();
builder.Services.AddSingleton<JobicySource>();
builder.Services.AddSingleton<JoobleSource>();
builder.Services.AddSingleton<JobSearchService>();
builder.Services.AddHostedService<CacheWarmup>();

var app = builder.Build();

app.UseResponseCompression();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/roles", () => RoleCatalog.Roles.Select(role => new
{
    role.Id,
    role.Label
}));

app.MapGet("/api/jobs", async (
    string? role,
    string? levels,
    string? location,
    string? work,
    int? days,
    bool? refresh,
    JobSearchService search,
    HttpContext http,
    CancellationToken cancellationToken) =>
{
    var resolved = RoleCatalog.Resolve(role);

    if (resolved is null)
    {
        return Results.BadRequest(new
        {
            error = "Nepoznata uloga.",
            roles = RoleCatalog.Roles.Select(item => item.Id)
        });
    }

    var levelFilter = SeniorityClassifier.ParseFilter(levels);
    var locationId = JobLocationCatalog.NormalizeId(location);
    var workId = WorkModeCatalog.NormalizeId(work);
    var window = days is 1 or 7 or 14 or 30 or 365 ? days.Value : 30;
    var result = await search.SearchAsync(
        resolved,
        levelFilter,
        locationId,
        workId,
        window,
        refresh == true,
        cancellationToken);

    // Polling must always reach the server so the live view can pick up new
    // postings and stale-while-revalidate refreshes immediately.
    http.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
    http.Response.Headers.Pragma = "no-cache";

    return Results.Ok(result);
});

app.MapGet("/api/health", (JobSearchService search, HttpContext http) =>
{
    http.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
    http.Response.Headers.Pragma = "no-cache";
    return Results.Ok(search.GetHealth());
});

app.MapFallbackToFile("index.html");

app.Run();
