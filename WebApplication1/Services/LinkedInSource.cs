using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Microsoft.Extensions.Caching.Memory;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

/// <summary>
/// Reads LinkedIn's public guest job cards for Serbia. The guest endpoint
/// returns the same cards the logged-out jobs page shows, including the posted
/// date, without requiring an account. Requests are sequential and cached so a
/// personal, low-volume search does not look like a crawler.
/// </summary>
public sealed class LinkedInSource : IJobSource, IFreshJobSource
{
    public string Id => "linkedin";

    public string Label => "LinkedIn";

    private const string SearchUrl =
        "https://www.linkedin.com/jobs-guest/jobs/api/seeMoreJobPostings/search";

    // Five broad queries cover development, infrastructure, data, design and
    // product roles without asking LinkedIn for a separate search per role.
    private static readonly string[] Queries =
    [
        "developer",
        "engineer",
        "data",
        "designer",
        "manager"
    ];

    // The 24h lane asks once for every newest Serbian posting instead of
    // repeating five keyword searches that are much more likely to be
    // rate-limited. Role matching still happens locally after parsing.
    private const string FreshQuery = "";

    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(15);
    // The 24h lane asks LinkedIn for one day sorted by date, so it can refresh
    // much more often while staying within the guest endpoint's rate limits.
    private static readonly TimeSpan FreshCacheTtl = TimeSpan.FromMinutes(3);
    // A pass where some queries were rate-limited is cached only briefly, so
    // the missing queries get another chance without hammering LinkedIn.
    private static readonly TimeSpan PartialCacheTtl = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FreshPartialCacheTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan CooldownTtl = TimeSpan.FromMinutes(10);
    private static readonly SemaphoreSlim Gate = new(1);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ILogger<LinkedInSource> _logger;

    public LinkedInSource(
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ILogger<LinkedInSource> logger)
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
            _logger.LogWarning(exception, "LinkedIn fetch failed");
            var message = exception is InvalidOperationException
                ? "LinkedIn ograničava broj zahteva. Pokušaće ponovo za nekoliko minuta."
                : "LinkedIn trenutno nije dostupan.";
            return SourceFetchResult.Empty(error: message);
        }
    }

    private async Task<List<LinkedInJob>> GetAllJobsAsync(
        bool fresh,
        CancellationToken cancellationToken)
    {
        var cacheKey = fresh ? "linkedin:fresh:jobs:v1" : "linkedin:jobs:v1";
        const string cooldownKey = "linkedin:cooldown:v1";

        bool InCooldown() =>
            _cache.TryGetValue(cooldownKey, out DateTimeOffset retryAt)
            && retryAt > DateTimeOffset.UtcNow;

        if (_cache.TryGetValue(cacheKey, out List<LinkedInJob>? cached) && cached is not null)
        {
            return cached;
        }

        // When LinkedIn blocks the guest endpoint, stop asking for every role.
        // A short cooldown avoids turning one rate limit into dozens of calls.
        if (InCooldown())
        {
            throw new InvalidOperationException("LinkedIn is in a rate-limit cooldown.");
        }

        await Gate.WaitAsync(cancellationToken);

        try
        {
            if (_cache.TryGetValue(cacheKey, out cached) && cached is not null)
            {
                return cached;
            }

            // A waiter that passed the pre-check above must not start a fresh
            // round of queries after another caller triggered the cooldown.
            if (InCooldown())
            {
                throw new InvalidOperationException("LinkedIn is in a rate-limit cooldown.");
            }

            var queries = fresh ? [FreshQuery] : Queries;
            var jobs = new List<LinkedInJob>();
            var loaded = 0;

            for (var index = 0; index < queries.Length; index += 1)
            {
                var result = await LoadQueryAsync(queries[index], fresh, cancellationToken);

                if (result.Loaded)
                {
                    loaded += 1;
                    jobs.AddRange(result.Jobs);
                }

                if (index < queries.Length - 1)
                {
                    // Space the guest searches out; LinkedIn rate-limits bursts.
                    await Task.Delay(900, cancellationToken);
                }
            }

            if (loaded == 0)
            {
                _cache.Set(cooldownKey, DateTimeOffset.UtcNow.Add(CooldownTtl), CooldownTtl);
                throw new InvalidOperationException("LinkedIn returned no guest job cards.");
            }

            var cutoff = DateTimeOffset.UtcNow.AddDays(fresh ? -2 : -32);

            var combined = jobs
                .Where(job => job.PostedAt >= cutoff)
                .GroupBy(job => job.Id, StringComparer.Ordinal)
                .Select(group => group.First())
                .OrderByDescending(job => job.PostedAt)
                .ToList();

            var ttl = loaded == queries.Length
                ? fresh ? FreshCacheTtl : CacheTtl
                : fresh ? FreshPartialCacheTtl : PartialCacheTtl;

            if (loaded < queries.Length)
            {
                _logger.LogInformation(
                    "LinkedIn loaded {Loaded}/{Total} guest queries; caching partial {Lane} results for {Seconds} s",
                    loaded,
                    queries.Length,
                    fresh ? "fresh" : "full",
                    (int)ttl.TotalSeconds);
            }

            _cache.Set(cacheKey, combined, ttl);
            return combined;
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<QueryResult> LoadQueryAsync(
        string query,
        bool fresh,
        CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));

            var url = BuildSearchUrl(query, fresh);

            var client = _httpClientFactory.CreateClient("jobs");
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Referrer = new Uri("https://www.linkedin.com/jobs/search/?location=Serbia");

            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogInformation(
                    "LinkedIn query {Query} returned HTTP {Status}",
                    query,
                    (int)response.StatusCode);
                return new QueryResult([], false);
            }

            var html = await response.Content.ReadAsStringAsync(timeout.Token);
            var jobs = ParseCards(html);

            if (jobs.Count == 0)
            {
                _logger.LogInformation("LinkedIn query {Query} returned no guest cards", query);
            }

            return new QueryResult(jobs, jobs.Count > 0);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "LinkedIn query {Query} failed", query);
            return new QueryResult([], false);
        }
    }

    internal static string BuildSearchUrl(string query, bool fresh)
    {
        var postedWithin = fresh ? "r86400" : "r2592000";
        return $"{SearchUrl}?keywords={Uri.EscapeDataString(query)}"
            + $"&location=Serbia&f_TPR={postedWithin}&sortBy=DD&start=0";
    }

    private static List<LinkedInJob> ParseCards(string html)
    {
        var document = new HtmlParser().ParseDocument(html);
        var jobs = new List<LinkedInJob>();

        foreach (var card in document.QuerySelectorAll("li"))
        {
            var titleElement = card.QuerySelector(".base-search-card__title");

            if (titleElement is null)
            {
                continue;
            }

            var title = Clean(titleElement.TextContent);

            if (title.Length == 0)
            {
                continue;
            }

            var link = card.QuerySelector("a.base-card__full-link")
                ?? card.QuerySelector("a[href*='/jobs/view/']");

            if (!TryCleanUrl(link?.GetAttribute("href"), out var url))
            {
                continue;
            }

            var company = Clean(
                card.QuerySelector(".base-search-card__subtitle")?.TextContent);

            var location = Clean(
                card.QuerySelector(".job-search-card__location")?.TextContent);

            if (!IsSerbiaRelevant(location))
            {
                continue;
            }

            var postedAt = ParseDate(
                card.QuerySelector("time[datetime]")?.GetAttribute("datetime"));

            if (postedAt is null)
            {
                continue;
            }

            var urn = card.QuerySelector("[data-entity-urn]")?.GetAttribute("data-entity-urn");
            var id = ExtractPostingId(urn) ?? StableId(url);

            jobs.Add(new LinkedInJob(
                id,
                title,
                company.Length > 0 ? company : JobDedupe.UnlistedCompany,
                location.Length > 0 ? location : "Serbia",
                WorkMode(location),
                url,
                postedAt.Value));
        }

        return jobs
            .GroupBy(job => job.Id)
            .Select(group => group.First())
            .ToList();
    }

    private static JobPosting Map(LinkedInJob job)
    {
        return new JobPosting
        {
            Id = $"linkedin:{job.Id}",
            Title = job.Title,
            Company = job.Company,
            Location = job.Location,
            WorkMode = job.WorkMode,
            Url = job.Url,
            SourceId = "linkedin",
            SourceLabel = "LinkedIn",
            PostedAt = job.PostedAt,
            Seniority = SeniorityClassifier.Detect(job.Title)
        };
    }

    private static bool IsSerbiaRelevant(string location) =>
        JobLocationCatalog.IsSerbiaRelated(location);

    private static string? WorkMode(string location) =>
        WorkModeCatalog.DetectFromText(location);

    internal static bool TryCleanUrl(string? value, out string url)
    {
        url = string.Empty;

        if (string.IsNullOrWhiteSpace(value)
            || !Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || !SourceHost.IsAllowed(uri, "linkedin.com"))
        {
            return false;
        }

        url = uri.GetLeftPart(UriPartial.Path);
        return true;
    }

    private static string? ExtractPostingId(string? urn)
    {
        if (string.IsNullOrWhiteSpace(urn))
        {
            return null;
        }

        var separator = urn.LastIndexOf(':');

        if (separator < 0 || separator >= urn.Length - 1)
        {
            return null;
        }

        var value = urn[(separator + 1)..];

        return value.All(char.IsDigit) ? value : null;
    }

    private static string StableId(string url)
    {
        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16]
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

    private sealed record LinkedInJob(
        string Id,
        string Title,
        string Company,
        string Location,
        string? WorkMode,
        string Url,
        DateTimeOffset PostedAt);

    private sealed record QueryResult(
        IReadOnlyList<LinkedInJob> Jobs,
        bool Loaded);
}
