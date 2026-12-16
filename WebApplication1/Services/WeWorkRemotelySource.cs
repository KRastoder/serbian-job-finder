using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.Caching.Memory;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

/// <summary>
/// Reads the public We Work Remotely RSS feeds. Each feed is a curated tech
/// category, so titles and regions are enough to build a listing.
/// </summary>
public sealed class WeWorkRemotelySource : IJobSource, IFreshJobSource
{
    public string Id => "wwr";

    public string Label => "We Work Remotely";

    // The category feeds are good for depth, but several of them update
    // slowly. The main feed carries the newest listings across every category,
    // so the live lane reads only that one and keeps it very short-lived.
    private const string MainFeedUrl = "https://weworkremotely.com/remote-jobs.rss";

    private static readonly string[] FeedUrls =
    [
        "https://weworkremotely.com/categories/remote-programming-jobs.rss",
        "https://weworkremotely.com/categories/remote-full-stack-programming-jobs.rss",
        "https://weworkremotely.com/categories/remote-front-end-programming-jobs.rss",
        "https://weworkremotely.com/categories/remote-back-end-programming-jobs.rss",
        "https://weworkremotely.com/categories/remote-devops-sysadmin-jobs.rss",
        "https://weworkremotely.com/categories/remote-design-jobs.rss",
        "https://weworkremotely.com/categories/remote-product-jobs.rss",
        MainFeedUrl
    ];

    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan FreshCacheTtl = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(365);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ILogger<WeWorkRemotelySource> _logger;

    public WeWorkRemotelySource(
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ILogger<WeWorkRemotelySource> logger)
    {
        _httpClientFactory = httpClientFactory;
        _cache = cache;
        _logger = logger;
    }

    public Task<SourceFetchResult> FetchAsync(JobRole role, CancellationToken cancellationToken) =>
        FetchCoreAsync(role, fresh: false, cancellationToken);

    public Task<SourceFetchResult> FetchFreshAsync(JobRole role, CancellationToken cancellationToken) =>
        FetchCoreAsync(role, fresh: true, cancellationToken);

    private async Task<SourceFetchResult> FetchCoreAsync(
        JobRole role,
        bool fresh,
        CancellationToken cancellationToken)
    {
        try
        {
            var allJobs = await GetAllJobsAsync(fresh, cancellationToken);

            var jobs = allJobs
                .Where(job => TechRelevance.IsTech(job.Title))
                .Where(job => role.Matches(job.Title))
                .OrderByDescending(job => job.PostedAt)
                .Take(60)
                .Select(Map)
                .ToList();

            return new SourceFetchResult(jobs);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "We Work Remotely fetch failed");
            return SourceFetchResult.Empty(error: "We Work Remotely trenutno nije dostupan.");
        }
    }

    private async Task<List<RemoteJob>> GetAllJobsAsync(
        bool fresh,
        CancellationToken cancellationToken)
    {
        var cacheKey = fresh ? "wwr:fresh:jobs:v1" : "wwr:jobs:v2";

        if (_cache.TryGetValue(cacheKey, out List<RemoteJob>? cached) && cached is not null)
        {
            return cached;
        }

        string[] feedUrls = fresh ? [MainFeedUrl] : FeedUrls;
        var feeds = await Task.WhenAll(
            feedUrls.Select(url => LoadFeedAsync(url, cancellationToken)));

        if (feeds.All(feed => !feed.Loaded))
        {
            throw new InvalidOperationException("No We Work Remotely feed responded.");
        }

        var cutoff = DateTimeOffset.UtcNow - MaxAge;

        var jobs = feeds
            .SelectMany(feed => feed.Jobs)
            .Where(job => job.PostedAt >= cutoff)
            .GroupBy(job => job.Url, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderByDescending(job => job.PostedAt)
            .ToList();

        _cache.Set(cacheKey, jobs, fresh ? FreshCacheTtl : CacheTtl);
        return jobs;
    }

    private async Task<FeedResult> LoadFeedAsync(string feedUrl, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));

            var client = _httpClientFactory.CreateClient("jobs");
            using var response = await client.GetAsync(
                feedUrl,
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token);

            response.EnsureSuccessStatusCode();
            var xml = await response.Content.ReadAsStringAsync(timeout.Token);
            var document = XDocument.Parse(xml);
            var jobs = new List<RemoteJob>();

            foreach (var item in document.Descendants("item"))
            {
                var rawTitle = Clean(item.Element("title")?.Value);
                var link = Clean(item.Element("link")?.Value);

                if (string.IsNullOrWhiteSpace(rawTitle)
                    || string.IsNullOrWhiteSpace(link)
                    || !TryCleanUrl(link, out var url))
                {
                    continue;
                }

                var postedAt = ParseDate(item.Element("pubDate")?.Value);

                if (postedAt is null)
                {
                    continue;
                }

                var region = Clean(item.Element("region")?.Value);
                var category = Clean(item.Element("category")?.Value);

                if (!RemoteLocation.IsRelevant(region))
                {
                    continue;
                }

                var (company, jobTitle) = SplitTitle(rawTitle);
                var (title, titleRegion) = RemoteTitleRegion.Extract(jobTitle);

                if (titleRegion is not null)
                {
                    if (!RemoteLocation.IsRelevant(titleRegion))
                    {
                        continue;
                    }

                    // The title region is more precise than a worldwide feed
                    // region; keep an explicit regional feed region otherwise.
                    if (region.Length == 0 || RemoteLocation.Classify(region) == RemoteEligibility.Worldwide)
                    {
                        region = titleRegion;
                    }
                }

                var tags = new List<string>();

                if (category.Length > 0)
                {
                    tags.Add(category);
                }

                jobs.Add(new RemoteJob(
                    title,
                    company,
                    region.Length > 0 ? region : "Remote",
                    url,
                    postedAt.Value,
                    tags.Take(3).ToArray()));
            }

            return new FeedResult(jobs, true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "We Work Remotely feed {Feed} failed", feedUrl);
            return new FeedResult([], false);
        }
    }

    private static JobPosting Map(RemoteJob job)
    {
        return new JobPosting
        {
            Id = $"wwr:{StableId(job.Url)}",
            Title = job.Title,
            Company = job.Company,
            Location = job.Location,
            WorkMode = "Remote",
            Url = job.Url,
            SourceId = "wwr",
            SourceLabel = "We Work Remotely",
            PostedAt = job.PostedAt,
            Tags = job.Tags,
            Seniority = SeniorityClassifier.Detect(job.Title)
        };
    }

    private static (string Company, string Title) SplitTitle(string value)
    {
        var separator = value.IndexOf(':');

        if (separator <= 0 || separator >= value.Length - 1)
        {
            return (JobDedupe.UnlistedCompany, value);
        }

        var company = value[..separator].Trim();
        var title = value[(separator + 1)..].Trim();

        return (company.Length > 0 ? company : JobDedupe.UnlistedCompany,
            title.Length > 0 ? title : value);
    }

    private static bool TryCleanUrl(string value, out string url)
    {
        url = value;

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        url = uri.GetLeftPart(UriPartial.Path);
        return true;
    }

    private static string StableId(string url)
    {
        return Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16]
            .ToLowerInvariant();
    }

    private static DateTimeOffset? ParseDate(string? value)
    {
        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;
    }

    private static string Clean(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : Regex.Replace(value, @"\s+", " ").Trim();

    private sealed record RemoteJob(
        string Title,
        string Company,
        string Location,
        string Url,
        DateTimeOffset PostedAt,
        IReadOnlyList<string> Tags);

    private sealed record FeedResult(
        IReadOnlyList<RemoteJob> Jobs,
        bool Loaded);
}
