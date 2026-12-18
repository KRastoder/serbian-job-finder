using System.Net;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using SerbianJobFinder.Roles;
using SerbianJobFinder.Services;
using Xunit;

namespace WebApplication1.Tests;

public sealed class StartitPosloviSourceTests
{
    private const string ListingHtml = """
        <div class="listing-oglas-standard">
          <div class="listing-oglas-standard-text">
            <h1><a href="https://startit.rs/poslovi/senior-backend-engineer/" target="_blank">Senior Backend Engineer</a></h1>
            <div class="listing-ime-firme"><a href="https://acme.rs" target="_blank">Acme d.o.o.</a></div>
            <div class="listing-ime-firme" style="color: #999;">do 19/12 · Beograd</div>
            <small><a href="https://startit.rs/poslovi/c-sharp/">c-sharp</a></small>
            <small><a href="https://startit.rs/poslovi/c/">c++</a></small>
            <small><a href="https://startit.rs/poslovi/c/">c</a></small>
            <small><a href="https://startit.rs/poslovi/ci-cd/">ci-cd</a></small>
          </div>
        </div>
        <div class="listing-oglas-standard">
          <div class="listing-oglas-standard-text">
            <h1><a href="https://startit.rs/poslovi/prodavac/" target="_blank">Prodavac</a></h1>
            <div class="listing-ime-firme">Firma</div>
            <div class="listing-ime-firme">do 25/12/2026 · Novi Sad</div>
            <small><a href="https://startit.rs/poslovi/sales/">sales</a></small>
          </div>
        </div>
        <div class="listing-oglas-standard">
          <div class="listing-oglas-standard-text">
            <h1><a href="https://startit.rs/poslovi/senior-backend-engineer/" target="_blank">Duplicate</a></h1>
          </div>
        </div>
        """;

    private const string PostsJson = """
        [
          {
            "id": 310565,
            "date": "2026-12-09T23:38:59",
            "date_gmt": "2026-12-09T21:38:59",
            "type": "post",
            "link": "https://startit.rs/poslovi/senior-backend-engineer/"
          },
          {
            "id": 310566,
            "date": "2026-12-04T17:36:47",
            "type": "post",
            "link": "https://startit.rs/poslovi/prodavac/"
          },
          {
            "id": 310567,
            "link": "https://startit.rs/poslovi/no-date/"
          }
        ]
        """;

    private const string FeedXml = """
        <?xml version="1.0" encoding="utf-8"?>
        <rss version="2.0">
          <channel>
            <item>
              <title>Senior Backend Engineer</title>
              <link>https://startit.rs/poslovi/senior-backend-engineer/</link>
              <pubDate>Wed, 09 Dec 2026 21:38:59 +0000</pubDate>
            </item>
          </channel>
        </rss>
        """;

    [Fact]
    public void ParsePosts_ReadsWpDatesAndFallsBackToLocalDate()
    {
        var posts = StartitPosloviSource.ParsePosts(PostsJson);

        Assert.Equal(2, posts.Count);
        var gmt = posts["startit.rs/poslovi/senior-backend-engineer"];
        Assert.Equal(310565, gmt.PostId);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 21, 38, 59, TimeSpan.Zero), gmt.PostedAt);

        var localOnly = posts["startit.rs/poslovi/prodavac"];
        Assert.Equal(310566, localOnly.PostId);
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 16, 36, 47, TimeSpan.Zero), localOnly.PostedAt);
        Assert.Empty(StartitPosloviSource.ParsePosts("{\"not\":\"an array\"}"));
    }

    [Fact]
    public void ParseFeed_ReadsRssLinksAndPubDates()
    {
        var feed = StartitPosloviSource.ParseFeed(FeedXml);

        var item = Assert.Single(feed);
        Assert.Equal("startit.rs/poslovi/senior-backend-engineer", item.Key);
        Assert.Null(item.Value.PostId);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 21, 38, 59, TimeSpan.Zero), item.Value.PostedAt);
        Assert.Empty(StartitPosloviSource.ParseFeed("<rss><broken"));
    }

    [Fact]
    public void ParseListing_ReadsCardsMetaTagsAndDeduplicates()
    {
        var cards = StartitPosloviSource.ParseListing(ListingHtml);

        Assert.Equal(2, cards.Count);

        var backend = cards[0];
        Assert.Equal("senior-backend-engineer", backend.Slug);
        Assert.Equal("Senior Backend Engineer", backend.Title);
        Assert.Equal("Acme d.o.o.", backend.Company);
        Assert.Equal("Beograd", backend.Location);
        Assert.Equal("https://startit.rs/poslovi/senior-backend-engineer/", backend.Url);
        Assert.Equal("do 19/12", backend.Deadline);
        Assert.Equal(["C#", "c++", "C", "ci cd"], backend.Tags);

        var sales = cards[1];
        Assert.Equal("Prodavac", sales.Title);
        Assert.Equal("Novi Sad", sales.Location);
        Assert.Equal("do 25/12/2026", sales.Deadline);
    }

    [Theory]
    [InlineData("do 19/12 · Beograd", "do 19/12", "Beograd")]
    [InlineData("do 31/12/2026 • Novi Sad", "do 31/12/2026", "Novi Sad")]
    [InlineData("do 19/12", "do 19/12", null)]
    [InlineData("Beograd", null, "Beograd")]
    [InlineData(null, null, null)]
    public void ParseMeta_SplitsDeadlineAndLocation(string? meta, string? deadline, string? location)
    {
        Assert.Equal((deadline, location), StartitPosloviSource.ParseMeta(meta));
    }

    [Fact]
    public void ParseWpDate_PrefersGmtAndTreatsOffsetlessLocalAsBelgradeTime()
    {
        Assert.Equal(
            new DateTimeOffset(2026, 12, 9, 21, 38, 59, TimeSpan.Zero),
            StartitPosloviSource.ParseWpDate("2026-12-09T21:38:59", "2026-12-09T23:38:59"));
        Assert.Equal(
            new DateTimeOffset(2026, 12, 9, 22, 38, 59, TimeSpan.Zero),
            StartitPosloviSource.ParseWpDate(null, "2026-12-09T23:38:59"));
        Assert.Equal(
            new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero),
            StartitPosloviSource.ParseWpDate(null, "2026-07-01T12:00:00"));
        Assert.Null(StartitPosloviSource.ParseWpDate("bad", "bad"));
    }

    [Fact]
    public void ResolveDeadline_HandlesYearRolloverAndExplicitYear()
    {
        var posted = new DateTimeOffset(2026, 12, 9, 21, 38, 59, TimeSpan.Zero);
        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

        Assert.Equal(
            new DateTimeOffset(2026, 12, 19, 22, 59, 0, TimeSpan.Zero),
            StartitPosloviSource.ResolveDeadline("do 19/12", posted, now));
        Assert.Equal(
            new DateTimeOffset(2027, 1, 5, 22, 59, 0, TimeSpan.Zero),
            StartitPosloviSource.ResolveDeadline(
                "do 05/01",
                new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero),
                now));
        Assert.Equal(
            new DateTimeOffset(2027, 1, 5, 22, 59, 0, TimeSpan.Zero),
            StartitPosloviSource.ResolveDeadline(
                "do 05/01/27",
                new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero),
                now));
        // An explicit expired year must not silently roll forward.
        Assert.Null(StartitPosloviSource.ResolveDeadline(
            "do 01/01/2026",
            new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero),
            now));
        Assert.Null(StartitPosloviSource.ResolveDeadline("do 31/02/2026", posted, now));
        Assert.Null(StartitPosloviSource.ResolveDeadline("nema roka", posted, now));
        Assert.Null(StartitPosloviSource.ResolveDeadline(null, posted, now));
    }

    [Fact]
    public async Task FetchAsync_MapsListingWithWpPostDateAndSkipsNonTech()
    {
        var handler = new StubHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;

            if (path.Contains("wp-json", StringComparison.Ordinal))
            {
                return StubHttpMessageHandler.Json(PostsJson);
            }

            if (path == "/poslovi/")
            {
                return StubHttpMessageHandler.Text(ListingHtml);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var source = CreateSource(handler);

        var result = await source.FetchAsync(RoleCatalog.Resolve("backend")!, CancellationToken.None);

        var job = Assert.Single(result.Jobs);
        Assert.Equal("startit:310565", job.Id);
        Assert.Equal("Senior Backend Engineer", job.Title);
        Assert.Equal("Acme d.o.o.", job.Company);
        Assert.Equal("Beograd", job.Location);
        Assert.Equal("startit", job.SourceId);
        Assert.Equal("Startit", job.SourceLabel);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 21, 38, 59, TimeSpan.Zero), job.PostedAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 19, 22, 59, 0, TimeSpan.Zero), job.ValidThrough);
        Assert.Equal(["C#", "c++", "C", "ci cd"], job.Tags);
        Assert.False(job.PostedAtEstimated);
    }

    [Fact]
    public async Task FetchAsync_FallsBackToRssAndSlugIdWhenPostsApiFails()
    {
        var handler = new StubHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;

            if (path.Contains("wp-json", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            if (path == "/poslovi/feed/")
            {
                return StubHttpMessageHandler.Text(FeedXml);
            }

            if (path == "/poslovi/")
            {
                return StubHttpMessageHandler.Text(ListingHtml);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var source = CreateSource(handler);

        var result = await source.FetchAsync(RoleCatalog.Resolve("backend")!, CancellationToken.None);

        var job = Assert.Single(result.Jobs);
        Assert.Equal("startit:senior-backend-engineer", job.Id);
        Assert.Equal(
            new DateTimeOffset(2026, 12, 9, 21, 38, 59, TimeSpan.Zero),
            job.PostedAt);
        Assert.Equal(
            new DateTimeOffset(2026, 12, 19, 22, 59, 0, TimeSpan.Zero),
            job.ValidThrough);
        Assert.Contains(handler.Requests, uri => uri.AbsolutePath == "/poslovi/feed/");
    }

    [Fact]
    public async Task FetchAsync_NoPostDatesReturnsSerbianError()
    {
        var handler = new StubHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;

            if (path == "/poslovi/")
            {
                return StubHttpMessageHandler.Text(ListingHtml);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var source = CreateSource(handler);

        var result = await source.FetchAsync(RoleCatalog.Resolve("all")!, CancellationToken.None);

        Assert.Empty(result.Jobs);
        Assert.Equal("Startit trenutno nije dostupan.", result.Error);
    }

    private static StartitPosloviSource CreateSource(StubHttpMessageHandler handler) =>
        new(
            new StubHttpClientFactory(handler),
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<StartitPosloviSource>.Instance);
}
