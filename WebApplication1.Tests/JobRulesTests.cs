using SerbianJobFinder.Models;
using SerbianJobFinder.Services;
using Xunit;

namespace WebApplication1.Tests;

public sealed class JobRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    private static JobPosting Job(
        DateTimeOffset? postedAt,
        DateTimeOffset? validThrough = null,
        bool estimated = false) => new()
    {
        Id = "infostud:1",
        Title = "Software Engineer",
        Company = "Acme",
        Url = "https://example.com/job",
        SourceId = "infostud",
        SourceLabel = "Infostud",
        PostedAt = postedAt,
        ValidThrough = validThrough,
        PostedAtEstimated = estimated
    };

    [Fact]
    public void IsActive_HidesExpiredListings()
    {
        var expired = Job(Now.AddDays(-2), validThrough: Now.AddMinutes(-1));
        var expiringNow = Job(Now.AddDays(-2), validThrough: Now);

        Assert.False(JobRules.IsActive(expired, Now));
        Assert.True(JobRules.IsActive(expiringNow, Now));
    }

    [Fact]
    public void IsActive_KeepsFutureOrOpenDeadlines()
    {
        Assert.True(JobRules.IsActive(Job(Now.AddDays(-2), Now.AddDays(2)), Now));
        Assert.True(JobRules.IsActive(Job(Now.AddDays(-2)), Now));
    }

    [Fact]
    public void IsActive_RequiresPostedDateAndRespectsCutoff()
    {
        Assert.False(JobRules.IsActive(Job(null), Now));

        var old = Job(Now.AddDays(-40));
        Assert.False(JobRules.IsActive(old, Now, Now.AddDays(-30)));
        Assert.True(JobRules.IsActive(old, Now, Now.AddDays(-365)));
        Assert.True(JobRules.IsActive(Job(Now.AddDays(-30)), Now, Now.AddDays(-30)));
    }

    [Fact]
    public void IsNew_RealDateWithinLast24HoursCounts()
    {
        Assert.True(JobRules.IsNew(Job(Now.AddHours(-1)), Now));
        Assert.True(JobRules.IsNew(Job(Now.AddHours(-24)), Now));
    }

    [Fact]
    public void IsNew_EstimatedDateNeverCounts()
    {
        Assert.False(JobRules.IsNew(Job(Now.AddHours(-2), estimated: true), Now));
    }

    [Fact]
    public void IsNew_OlderThan24HoursOrMissingDateDoesNotCount()
    {
        Assert.False(JobRules.IsNew(Job(Now.AddHours(-24).AddMinutes(-1)), Now));
        Assert.False(JobRules.IsNew(Job(Now.AddDays(-3)), Now));
        Assert.False(JobRules.IsNew(Job(null), Now));
    }
}
