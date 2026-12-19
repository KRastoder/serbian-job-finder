using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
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

// Registration order is the display order: health endpoint and source
// metadata follow the order sources are added here.
builder.Services.AddSingleton<IJobSource, HelloWorldSource>();
builder.Services.AddSingleton<IJobSource, InfostudSource>();
builder.Services.AddSingleton<IJobSource, JobertySource>();
builder.Services.AddSingleton<IJobSource, LinkedInSource>();
builder.Services.AddSingleton<IJobSource, StartitPosloviSource>();
builder.Services.AddSingleton<IJobSource, JoobleSource>();
builder.Services.AddSingleton<IJobSource, WeWorkRemotelySource>();
builder.Services.AddSingleton<IJobSource, RemoteOkSource>();
builder.Services.AddSingleton<IJobSource, JobicySource>();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<JobSnapshotHub>();
builder.Services.AddSingleton<JobSearchService>();
builder.Services.AddHostedService<CacheWarmup>();

var app = builder.Build();

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers["Content-Security-Policy"] =
        "default-src 'self'; img-src 'self' data:; style-src 'self'; script-src 'self'; " +
        "connect-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    // The shell (served at "/", "/index.html" and via the SPA fallback) must
    // revalidate so a deploy is picked up immediately. Hashed asset names are
    // not used, so CSS/JS keep only a short cache window.
    context.Response.OnStarting(() =>
    {
        if (context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
        {
            context.Response.Headers.CacheControl = "no-cache";
        }

        return Task.CompletedTask;
    });

    await next();
});

app.UseResponseCompression();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        // The shell must revalidate on every deploy; fonts are content-stable
        // and get a year; CSS/JS keep a short window because names are not hashed.
        context.Context.Response.Headers.CacheControl =
            Path.GetExtension(context.File.Name).ToLowerInvariant() switch
            {
                ".html" => "no-cache",
                ".woff2" => "public, max-age=31536000, immutable",
                _ => "public, max-age=300"
            };
    }
});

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
    string? sort,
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
    var window = days is 0 or 1 or 7 or 14 or 30 or 365 ? days.Value : 7;
    // Newest-first is the default; "local" keeps the Serbia-first grouping.
    var newestFirst = sort is null
        || !(sort.Equals("local", StringComparison.OrdinalIgnoreCase)
            || sort.Equals("lokalno", StringComparison.OrdinalIgnoreCase));
    var result = await search.SearchAsync(
        resolved,
        levelFilter,
        locationId,
        workId,
        window,
        refresh == true,
        newestFirst,
        cancellationToken);

    // Polling must always reach the server so the live view can pick up new
    // postings and stale-while-revalidate refreshes immediately.
    http.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
    http.Response.Headers.Pragma = "no-cache";

    var etag = JobResponseETag.Create(
        result,
        window,
        newestFirst,
        levelFilter,
        locationId,
        workId);
    http.Response.Headers.ETag = etag;

    var ifNoneMatch = http.Request.Headers.IfNoneMatch.ToString();

    if (JobResponseETag.MatchesIfNoneMatch(ifNoneMatch, etag))
    {
        return Results.StatusCode(StatusCodes.Status304NotModified);
    }

    return Results.Ok(result);
});

app.MapGet("/api/jobs/stream", async (
    string? role,
    int? days,
    JobSearchService search,
    JobSnapshotHub hub,
    HttpContext http,
    CancellationToken cancellationToken) =>
{
    var resolved = RoleCatalog.Resolve(role);

    if (resolved is null)
    {
        http.Response.StatusCode = StatusCodes.Status400BadRequest;
        http.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        await http.Response.WriteAsJsonAsync(new
        {
            error = "Nepoznata uloga.",
            roles = RoleCatalog.Roles.Select(item => item.Id)
        }, cancellationToken);
        return;
    }

    var window = days is 0 or 1 or 7 or 14 or 30 or 365 ? days.Value : 7;
    var fresh = window <= 1;

    http.Response.StatusCode = StatusCodes.Status200OK;
    http.Response.ContentType = "text/event-stream; charset=utf-8";
    http.Response.Headers.CacheControl = "no-cache, no-transform";
    http.Response.Headers.Pragma = "no-cache";
    http.Response.Headers["X-Accel-Buffering"] = "no";
    http.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

    using var subscription = hub.Subscribe(resolved.Id, fresh);

    try
    {
        // Tell a newly connected client which snapshot it already has, so it
        // can fetch once only if a rebuild landed between fetch and subscribe.
        await WriteSseEventAsync(
            http.Response,
            "snapshot",
            new { fetchedAt = search.GetSnapshotFetchedAt(resolved, fresh) },
            cancellationToken);

        search.EnsureSnapshot(resolved, fresh);

        using var heartbeat = new PeriodicTimer(TimeSpan.FromSeconds(10));
        Task<bool>? waitToRead = null;
        Task<bool>? heartbeatTick = null;

        while (!cancellationToken.IsCancellationRequested)
        {
            waitToRead ??= subscription.Reader
                .WaitToReadAsync(cancellationToken)
                .AsTask();
            heartbeatTick ??= heartbeat.WaitForNextTickAsync(cancellationToken).AsTask();
            var completed = await Task.WhenAny(waitToRead, heartbeatTick);

            if (completed == waitToRead)
            {
                if (!await waitToRead)
                {
                    break;
                }

                waitToRead = null;

                while (subscription.Reader.TryRead(out var snapshot))
                {
                    await WriteSseEventAsync(
                        http.Response,
                        "snapshot",
                        new { fetchedAt = snapshot.FetchedAt },
                        cancellationToken);
                }

                continue;
            }

            if (!await heartbeatTick)
            {
                break;
            }

            heartbeatTick = null;

            // The heartbeat keeps the connection alive through proxies and also
            // moves the subscribed lane forward even when the browser is idle.
            search.EnsureSnapshot(resolved, fresh);
            await http.Response.WriteAsync(": ping\n\n", cancellationToken);
            await http.Response.Body.FlushAsync(cancellationToken);
        }
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        // The visitor navigated away or closed the tab.
    }
});

app.MapGet("/api/health", (JobSearchService search, HttpContext http) =>
{
    http.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
    http.Response.Headers.Pragma = "no-cache";
    return Results.Ok(search.GetHealth());
});

app.MapFallback("/api/{**path}", (HttpContext http) =>
{
    http.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
    return Results.NotFound(new { error = "Nepoznata API ruta." });
});

app.MapFallbackToFile("index.html");

app.Run();

static async Task WriteSseEventAsync(
    HttpResponse response,
    string eventName,
    object payload,
    CancellationToken cancellationToken)
{
    var json = JsonSerializer.Serialize(payload);
    await response.WriteAsync($"event: {eventName}\ndata: {json}\n\n", cancellationToken);
    await response.Body.FlushAsync(cancellationToken);
}
