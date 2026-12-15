using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;
using SerbianJobFinder.Services;
using Xunit;

namespace WebApplication1.Tests;

public sealed class JobicySourceTests
{
    private const string SampleJson = """
        {
          "jobs": [
            {
              "id": 101,
              "jobTitle": "Senior Backend Engineer",
              "companyName": "Acme",
              "jobGeo": "Europe",
              "jobLevel": "Senior",
              "url": "https://jobicy.com/jobs/101",
              "pubDate": "2026-12-01 10:00:00",
              "salaryMin": 4000,
              "salaryMax": 5500,
              "salaryCurrency": "EUR",
              "salaryPeriod": "monthly",
              "jobIndustry": ["Engineering"],
              "jobType": ["Full-Time"]
            },
            {
              "id": 102,
              "jobTitle": "No Company Role",
              "companyName": "",
              "jobGeo": "Anywhere",
              "url": "https://jobicy.com/jobs/102",
              "pubDate": "2026-12-02 08:00:00"
            },
            {
              "id": 103,
              "jobTitle": "Missing URL",
              "companyName": "Acme",
              "jobGeo": "Europe",
              "pubDate": "2026-12-01 10:00:00"
            },
            {
              "id": 104,
              "jobTitle": "Missing Date",
              "companyName": "Acme",
              "jobGeo": "Europe",
              "url": "https://jobicy.com/jobs/104"
            },
            {
              "id": 105,
              "jobTitle": "Bad URL Scheme",
              "companyName": "Acme",
              "jobGeo": "Europe",
              "url": "ftp://jobicy.com/jobs/105",
              "pubDate": "2026-12-01 10:00:00"
            }
          ]
        }
        """;

    [Fact]
    public void ParseJobs_ReadsValidJobsAndDropsIncompleteOnes()
    {
        var jobs = JobicySource.ParseJobs(SampleJson);

        Assert.Equal(2, jobs.Count);

        var senior = jobs[0];
        Assert.Equal(101, senior.Id);
        Assert.Equal("Senior Backend Engineer", senior.Title);
        Assert.Equal("Europe", senior.Geo);
        Assert.Equal("Senior", senior.Level);
        Assert.Equal("senior", SeniorityClassifier.Detect(senior.Title, senior.Level));
        Assert.NotNull(senior.Salary);
        Assert.Contains("4.000", senior.Salary);
        Assert.Equal("https://jobicy.com/jobs/101", senior.Url);

        var unlisted = jobs[1];
        Assert.Equal(102, unlisted.Id);
        Assert.Equal(JobDedupe.UnlistedCompany, unlisted.Company);
        Assert.Equal("Anywhere", unlisted.Geo);
    }

    [Fact]
    public void MergeJobs_DeduplicatesByIdAndOrdersNewestFirst()
    {
        var europe = JobicySource.ParseJobs(SampleJson);
        var anywhere = new List<JobicySource.JobicyJob>
        {
            new(101, "Senior Backend Engineer (updated)", "Acme", "Europe", "Senior",
                "https://jobicy.com/jobs/101", DateTimeOffset.Parse("2026-12-05T10:00:00Z"),
                null, []),
            new(201, "Frontend Engineer", "Globex", "Anywhere", null,
                "https://jobicy.com/jobs/201", DateTimeOffset.Parse("2026-12-03T10:00:00Z"),
                null, []),
            new(102, "No Company Role", JobDedupe.UnlistedCompany, "Anywhere", null,
                "https://jobicy.com/jobs/102", DateTimeOffset.Parse("2026-12-02T08:00:00Z"),
                null, [])
        };

        var merged = JobicySource.MergeJobs(europe.Concat(anywhere));

        Assert.Equal(3, merged.Count);
        Assert.Equal(101, merged[0].Id);
        Assert.Equal("Senior Backend Engineer (updated)", merged[0].Title);
        Assert.Equal(201, merged[1].Id);
        Assert.Equal(102, merged[2].Id);
        Assert.Equal(merged.Count, merged.Select(job => job.Id).Distinct().Count());
    }

    [Fact]
    public void GeoRelevance_KeepsEuropeAndAnywhereAndDropsCountryLocked()
    {
        var jobs = JobicySource.ParseJobs("""
            {
              "jobs": [
                {"id": 1, "jobTitle": "A", "companyName": "X", "jobGeo": "Europe", "url": "https://jobicy.com/jobs/1", "pubDate": "2026-12-01 10:00:00"},
                {"id": 2, "jobTitle": "B", "companyName": "X", "jobGeo": "Anywhere", "url": "https://jobicy.com/jobs/2", "pubDate": "2026-12-01 10:00:00"},
                {"id": 3, "jobTitle": "C", "companyName": "X", "jobGeo": "USA Only", "url": "https://jobicy.com/jobs/3", "pubDate": "2026-12-01 10:00:00"},
                {"id": 4, "jobTitle": "D", "companyName": "X", "jobGeo": "UK", "url": "https://jobicy.com/jobs/4", "pubDate": "2026-12-01 10:00:00"},
                {"id": 5, "jobTitle": "E", "companyName": "X", "jobGeo": "EMEA,  LATAM,  Canada,  USA", "url": "https://jobicy.com/jobs/5", "pubDate": "2026-12-01 10:00:00"}
              ]
            }
            """);

        var relevant = jobs.Where(job => RemoteLocation.IsRelevant(job.Geo)).Select(job => job.Id).ToList();

        Assert.Equal([1, 2, 5], relevant);
    }
}
