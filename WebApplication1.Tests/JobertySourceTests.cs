using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using SerbianJobFinder.Roles;
using SerbianJobFinder.Services;
using Xunit;

namespace WebApplication1.Tests;

public sealed class JobertySourceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly JobRole AllRole = RoleCatalog.Resolve("all")!;

    [Fact]
    public void ParseJobs_ClampsEstimatedDateToFirstSeenInsteadOfDriftingForward()
    {
        var source = CreateSource(Now);
        var expiresFirst = Now.AddDays(25);

        var first = source.ParseJobs(
            Payload(1, "Senior Backend Engineer", expiresFirst),
            Now);

        var firstJob = Assert.Single(first);
        Assert.Equal(expiresFirst.AddDays(-30), firstJob.PostedAt);
        Assert.Equal(expiresFirst, firstJob.ValidThrough);

        // Two days later the expiry still implies a date newer than when we
        // first saw the listing; the estimate must stay at first-seen instead
        // of sliding forward on every refresh.
        var later = Now.AddDays(2);
        var expiresSecond = later.AddDays(35);
        var second = source.ParseJobs(
            Payload(1, "Senior Backend Engineer", expiresSecond),
            later);

        var secondJob = Assert.Single(second);
        Assert.Equal(Now, secondJob.PostedAt);
        Assert.Equal(expiresSecond, secondJob.ValidThrough);
    }

    [Fact]
    public void ParseJobs_SkipsForeignCitiesAndExpiredListings()
    {
        var source = CreateSource(Now);
        var json = JsonSerializer.Serialize(new
        {
            items = new object[]
            {
                new
                {
                    id = 1,
                    jobTitle = "Backend Engineer",
                    companyName = "Acme",
                    companyUrlName = "acme",
                    cities = new[] { "Beograd" },
                    expirationDate = Now.AddDays(20).ToUnixTimeMilliseconds(),
                    domains = new[] { "IT" },
                    technologies = new[] { "C#" }
                },
                new
                {
                    id = 2,
                    jobTitle = "Backend Engineer",
                    companyName = "Foreign",
                    companyUrlName = "foreign",
                    cities = new[] { "Zagreb" },
                    expirationDate = Now.AddDays(20).ToUnixTimeMilliseconds(),
                    domains = new[] { "IT" },
                    technologies = Array.Empty<string>()
                },
                new
                {
                    id = 3,
                    jobTitle = "Expired Engineer",
                    companyName = "Old",
                    companyUrlName = "old",
                    cities = new[] { "Beograd" },
                    expirationDate = Now.AddDays(-2).ToUnixTimeMilliseconds(),
                    domains = new[] { "IT" },
                    technologies = Array.Empty<string>()
                }
            }
        });

        var jobs = source.ParseJobs(json, Now);

        var job = Assert.Single(jobs);
        Assert.Equal(1, job.Id);
        Assert.Equal("Beograd", job.Location);
        Assert.Equal(["C#"], job.Tags);
    }

    [Fact]
    public async Task FetchAsync_MarksEstimatedPostedDateAndNeverNew()
    {
        var now = Now;
        var handler = new StubHttpMessageHandler(_ =>
            StubHttpMessageHandler.Json(Payload(7, "Senior Backend Engineer", now.AddDays(31))));
        var source = new JobertySource(
            new StubHttpClientFactory(handler),
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<JobertySource>.Instance,
            new FixedTimeProvider(now));

        var result = await source.FetchAsync(AllRole, CancellationToken.None);

        var job = Assert.Single(result.Jobs);
        Assert.Equal("joberty:7", job.Id);
        Assert.True(job.PostedAtEstimated);
        Assert.Equal(now, job.PostedAt);
        Assert.False(JobRules.IsNew(job, now));
        Assert.Equal("https://www.joberty.com/sr/job/acme/senior-backend-engineer/7", job.Url);
        Assert.Equal("Beograd", job.Location);
        Assert.Equal(["C#", "SQL"], job.Tags);
    }

    private static JobertySource CreateSource(DateTimeOffset now) =>
        new(
            null!,
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<JobertySource>.Instance,
            new FixedTimeProvider(now));

    private static string Payload(int id, string title, DateTimeOffset expires) =>
        JsonSerializer.Serialize(new
        {
            items = new object[]
            {
                new
                {
                    id,
                    jobTitle = title,
                    companyName = "Acme",
                    companyUrlName = "acme",
                    cities = new[] { "Beograd" },
                    expirationDate = expires.ToUnixTimeMilliseconds(),
                    seniority = "senior",
                    domains = new[] { "IT" },
                    technologies = new[] { "C#", "SQL" }
                }
            }
        });
}
