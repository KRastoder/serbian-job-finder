using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using SerbianJobFinder.Roles;
using SerbianJobFinder.Services;
using Xunit;

namespace WebApplication1.Tests;

public sealed class InfostudSourceTests
{
    private static readonly JobRole AllRole = RoleCatalog.Resolve("all")!;
    private static readonly JobRole DesignRole = RoleCatalog.Resolve("design")!;

    [Fact]
    public void SearchUrlFor_UsesFreshWindowAndTargetCategory()
    {
        Assert.Equal(
            "https://poslovi.infostud.com/oglasi-za-posao?categories=5&vreme_postavljanja=365&sort=online_view_date&page=",
            InfostudSource.SearchUrlFor("5", fresh: false));
        Assert.Equal(
            "https://poslovi.infostud.com/oglasi-za-posao?categories=8&vreme_postavljanja=7&sort=online_view_date&page=",
            InfostudSource.SearchUrlFor("8", fresh: true));
    }

    [Theory]
    [InlineData("/oglas/123", true, "https://poslovi.infostud.com/oglas/123")]
    [InlineData("https://poslovi.infostud.com/oglas/123", true, "https://poslovi.infostud.com/oglas/123")]
    [InlineData("https://www.infostud.com/oglas/123", true, "https://www.infostud.com/oglas/123")]
    [InlineData("https://evilinfostud.com/oglas/123", false, "")]
    [InlineData("https://infostud.com.evil.example/oglas/123", false, "")]
    [InlineData("ftp://poslovi.infostud.com/oglas/123", false, "")]
    [InlineData("", false, "")]
    public void TryAbsoluteUrl_RestrictsLinksToInfostudHosts(string input, bool expected, string expectedUrl)
    {
        var accepted = InfostudSource.TryAbsoluteUrl(input, out var url);

        Assert.Equal(expected, accepted);
        Assert.Equal(expectedUrl, url);
    }

    [Theory]
    [InlineData("09.12.2026", false, "2026-12-08T23:00:00Z")]
    [InlineData("09.12.2026", true, "2026-12-09T22:59:00Z")]
    [InlineData("09.07.2026", false, "2026-07-08T22:00:00Z")]
    [InlineData("2026-12-09T23:38:59", false, "2026-12-09T22:38:59Z")]
    [InlineData("2026-12-09T23:38:59+02:00", false, "2026-12-09T21:38:59Z")]
    public void ParseDate_NormalizesSerbianLocalDatesThroughBelgradeZone(
        string input,
        bool endOfDay,
        string expected)
    {
        Assert.Equal(DateTimeOffset.Parse(expected), InfostudSource.ParseDate(input, endOfDay));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nije datum")]
    public void ParseDate_InvalidInputReturnsNull(string? input)
    {
        Assert.Null(InfostudSource.ParseDate(input, endOfDay: false));
    }

    [Fact]
    public async Task FetchFreshAsync_PaginatesCategoryFiveAndFiltersDesignCategory()
    {
        var handler = new StubHttpMessageHandler(request =>
        {
            var uri = request.RequestUri!;
            var query = uri.Query;

            if (query.Contains("categories=5", StringComparison.Ordinal))
            {
                if (query.EndsWith("page=1", StringComparison.Ordinal))
                {
                    return StubHttpMessageHandler.Text(Page(45,
                        Job(1, "Senior Backend Engineer", "/oglas/1", position: "Backend Developer")));
                }

                if (query.EndsWith("page=2", StringComparison.Ordinal))
                {
                    return StubHttpMessageHandler.Text(Page(45,
                        Job(2, "Frontend Engineer", "/oglas/2", position: "Frontend Developer")));
                }
            }

            if (query.Contains("categories=8", StringComparison.Ordinal))
            {
                return StubHttpMessageHandler.Text(Page(2,
                    Job(3, "Senior UX / UI Designer", "/oglas/3", position: "UX / UI / WEB Designer"),
                    Job(4, "Prodavac", "/oglas/4", position: "prodavac")));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var source = CreateSource(handler);

        var result = await source.FetchFreshAsync(DesignRole, CancellationToken.None);

        var job = Assert.Single(result.Jobs);
        Assert.Equal("infostud:3", job.Id);
        Assert.Equal("Senior UX / UI Designer", job.Title);
        Assert.True(job.TechVerified);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 23, 0, 0, TimeSpan.Zero), job.PostedAt);
        Assert.Equal(new DateTimeOffset(2027, 1, 9, 22, 59, 0, TimeSpan.Zero), job.ValidThrough);

        var requests = handler.Requests;
        Assert.Equal(3, requests.Count);
        Assert.All(requests, uri =>
            Assert.Contains("vreme_postavljanja=7", uri.Query, StringComparison.Ordinal));
        Assert.Contains(requests, uri =>
            uri.Query.Contains("categories=5", StringComparison.Ordinal)
            && uri.Query.EndsWith("page=1", StringComparison.Ordinal));
        Assert.Contains(requests, uri =>
            uri.Query.Contains("categories=5", StringComparison.Ordinal)
            && uri.Query.EndsWith("page=2", StringComparison.Ordinal));
        Assert.Contains(requests, uri =>
            uri.Query.Contains("categories=8", StringComparison.Ordinal)
            && uri.Query.EndsWith("page=1", StringComparison.Ordinal));

        // A clean pass is cached; repeating the fresh fetch must not hit HTTP.
        var cached = await source.FetchFreshAsync(DesignRole, CancellationToken.None);
        Assert.Equal(["infostud:3"], cached.Jobs.Select(item => item.Id));
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task FetchAsync_DesignCategoryFailureIsToleratedAndNotCached()
    {
        var handler = new StubHttpMessageHandler(request =>
        {
            var query = request.RequestUri!.Query;

            if (query.Contains("categories=5", StringComparison.Ordinal))
            {
                return StubHttpMessageHandler.Text(Page(1,
                    Job(10, "Backend Engineer", "/oglas/10", position: "Backend Developer")));
            }

            if (query.Contains("categories=8", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var source = CreateSource(handler);

        var first = await source.FetchAsync(AllRole, CancellationToken.None);

        Assert.Equal(["infostud:10"], first.Jobs.Select(job => job.Id));
        Assert.Null(first.Error);
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, uri =>
            Assert.Contains("vreme_postavljanja=365", uri.Query, StringComparison.Ordinal));

        var second = await source.FetchAsync(AllRole, CancellationToken.None);

        Assert.Equal(["infostud:10"], second.Jobs.Select(job => job.Id));
        Assert.Equal(4, handler.Requests.Count);
    }

    [Fact]
    public async Task FetchAsync_RequiredCategoryFailureReturnsSerbianError()
    {
        var handler = new StubHttpMessageHandler(request =>
        {
            var query = request.RequestUri!.Query;

            if (query.Contains("categories=5", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            return StubHttpMessageHandler.Text(Page(0));
        });
        var source = CreateSource(handler);

        var result = await source.FetchAsync(AllRole, CancellationToken.None);

        Assert.Empty(result.Jobs);
        Assert.Equal("Infostud trenutno nije dostupan.", result.Error);
    }

    private static InfostudSource CreateSource(StubHttpMessageHandler handler) =>
        new(
            new StubHttpClientFactory(handler),
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<InfostudSource>.Instance);

    private static string Page(int total, params object[] jobs) =>
        $"<script id=\"__NEXT_DATA__\" type=\"application/json\">{JsonSerializer.Serialize(new
        {
            props = new
            {
                pageProps = new
                {
                    initialSearchResults = new
                    {
                        totalPrimaryItems = total,
                        jobs = new { primary = jobs }
                    }
                }
            }
        })}</script>";

    private static object Job(
        int id,
        string title,
        string url,
        string? location = "Beograd",
        string? online = "2026-12-09",
        string? expiration = "2027-01-09",
        string? position = null,
        bool workFromHome = false,
        bool hybrid = false,
        string[]? tags = null) => new
    {
        id,
        title,
        url,
        companyName = "Acme",
        location,
        salary = (string?)null,
        onlineViewDate = online,
        expirationDate = expiration,
        itTags = tags ?? [],
        standardizedPosition = position is null ? null : new { name = position },
        workFromHome,
        hybridWork = hybrid
    };
}
