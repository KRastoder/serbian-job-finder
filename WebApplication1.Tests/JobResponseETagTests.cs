using SerbianJobFinder.Models;
using SerbianJobFinder.Services;
using Xunit;

namespace WebApplication1.Tests;

public sealed class JobResponseETagTests
{
    private static readonly DateTimeOffset FetchedAt = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_IsStableForTheSameResponse()
    {
        var response = Response([Job("infostud:1", isNew: true)]);

        Assert.Equal(Create(response), Create(response));
    }

    [Fact]
    public void Create_ChangesWhenTheNewBadgeChanges()
    {
        Assert.NotEqual(
            Create(Response([Job("infostud:1", isNew: true)])),
            Create(Response([Job("infostud:1", isNew: false)])));
    }

    [Fact]
    public void Create_ChangesWithQueryParameters()
    {
        var response = Response([Job("infostud:1", isNew: false)]);

        Assert.NotEqual(
            Create(response),
            JobResponseETag.Create(response, 30, newestFirst: true, null, "sve", "sve"));
        Assert.NotEqual(
            Create(response),
            JobResponseETag.Create(response, 7, newestFirst: false, null, "sve", "sve"));
        Assert.NotEqual(
            Create(response),
            JobResponseETag.Create(response, 7, newestFirst: true, new HashSet<string> { "senior" }, "sve", "sve"));
        Assert.NotEqual(
            Create(response),
            JobResponseETag.Create(response, 7, newestFirst: true, null, "beograd", "sve"));
    }

    [Fact]
    public void Create_ChangesWhenRefreshStateChanges()
    {
        var idle = Response([Job("infostud:1", isNew: false)]);
        var refreshing = idle with { Refreshing = true };
        var cached = idle with { Cached = true };

        Assert.NotEqual(Create(idle), Create(refreshing));
        Assert.NotEqual(Create(idle), Create(cached));
    }

    [Fact]
    public void Create_UsesWeakTagFormat()
    {
        var etag = Create(Response([Job("infostud:1", isNew: false)]));

        Assert.StartsWith("W/\"", etag);
        Assert.EndsWith("\"", etag);
        Assert.Equal(20, etag.Length);
    }

    [Theory]
    [InlineData("*", true)]
    [InlineData("W/\"abc\"", true)]
    [InlineData("\"abc\"", true)]
    [InlineData("W/\"other\", W/\"abc\"", true)]
    [InlineData("W/\"other\"", false)]
    [InlineData("\"ab\"", false)]
    [InlineData("abc", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void MatchesIfNoneMatch_UsesWeakComparisonAndWildcard(string? header, bool expected)
    {
        Assert.Equal(expected, JobResponseETag.MatchesIfNoneMatch(header, "W/\"abc\""));
        Assert.False(JobResponseETag.MatchesIfNoneMatch(header, ""));
    }

    private static string Create(JobSearchResponse response) =>
        JobResponseETag.Create(response, 7, newestFirst: true, null, "sve", "sve");

    private static JobSearchResponse Response(IReadOnlyList<JobPosting> jobs) =>
        new("all", "Sve uloge", jobs, [], FetchedAt, Cached: false);

    private static JobPosting Job(string id, bool isNew) => new()
    {
        Id = id,
        Title = "Backend Engineer",
        Company = "Acme",
        Url = $"https://example.com/jobs/{id}",
        SourceId = "infostud",
        SourceLabel = "Infostud",
        PostedAt = FetchedAt.AddHours(-1),
        IsNew = isNew
    };
}
