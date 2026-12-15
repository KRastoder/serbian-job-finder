using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Microsoft.Extensions.Caching.Memory;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

/// <summary>
/// Reads PosloviInfo.com public IT job listings.
/// </summary>
public sealed class PosloviInfoSource
{
    private const string BaseUrl = "https://www.posloviinfo.com";
    private const string SearchUrl = BaseUrl + "/poslovi/it?sort=date&page=";
    private const int MaxPages = 5;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);
    private static readonly SemaphoreSlim Gate = new(3);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ILogger<PosloviInfoSource> _logger;

    public PosloviInfoSource(
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ILogger<PosloviInfoSource> logger)
    {
        _httpClientFactory = httpClientFactory;
        _cache = cache;
        _logger = logger;
    }

    public async Task<SourceFetchResult> FetchAsync(JobRole role, CancellationToken cancellationToken)
    {
        try
        {
            var allJobs = await GetAllJobsAsync(cancellationToken);
            var jobs = allJobs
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
            _logger.LogWarning(exception, "PosloviInfo fetch failed");
            return SourceFetchResult.Empty(error: "PosloviInfo could not be reached right now.");
        }
    }

    private async Task<List<PosloviInfoJob>> GetAllJobsAsync(CancellationToken cancellationToken)
    {
        const string cacheKey = "poslovinfo:jobs:v1";

        if (_cache.TryGetValue(cacheKey, out List<PosloviInfoJob>? cached) && cached is not null)
        {
            return cached;
        }

        var first = await LoadPageAsync(1, required: true, cancellationToken);
        var pageCount = Math.Clamp(first.TotalPages, 1, MaxPages);

        PosloviInfoPage[] rest;

        if (pageCount <= 1)
        {
            rest = [];
        }
        else
        {
            rest = await Task.WhenAll(
                Enumerable.Range(2, pageCount - 1)
                    .Select(page => LoadPageAsync(page, required: false, cancellationToken)));
        }

        var jobs = first.Jobs
            .Concat(rest.SelectMany(page => page.Jobs))
            .GroupBy(job => job.Url, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();

        if (rest.All(page => page.Loaded))
        {
            _cache.Set(cacheKey, jobs, CacheTtl);
        }

        return jobs;
    }

    private async Task<PosloviInfoPage> LoadPageAsync(
        int page,
        bool required,
        CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));

            var client = _httpClientFactory.CreateClient("jobs");
            using var response = await client.GetAsync(
                SearchUrl + page.ToString(CultureInfo.InvariantCulture),
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token);

            response.EnsureSuccessStatusCode();
            var html = await response.Content.ReadAsStringAsync(timeout.Token);
            var document = new HtmlParser().ParseDocument(html);
            var parsed = new List<PosloviInfoJob>();
            var totalPages = 1;

            var pagination = document.QuerySelector("nav.pagination, ul.pagination, [class*='pagination']");
            if (pagination != null)
            {
                var pageLinks = pagination.QuerySelectorAll("a[href*='page=']");
                foreach (var link in pageLinks)
                {
                    var href = link.GetAttribute("href");
                    var match = Regex.Match(href ?? "", @"page=(\d+)");
                    if (match.Success && int.TryParse(match.Groups[1].Value, out var p))
                    {
                        totalPages = Math.Max(totalPages, p);
                    }
                }
            }

            var jobCards = document.QuerySelectorAll("article.job-item, div.job-card, div[class*='job-item'], li.job-listing");
            foreach (var card in jobCards)
            {
                var titleElement = card.QuerySelector("h2 a, h3 a, a.job-title, [class*='title'] a");
                var title = Clean(titleElement?.TextContent);
                var href = titleElement?.GetAttribute("href");

                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(href))
                {
                    continue;
                }

                var url = "";
                if (!TryAbsoluteUrl(href, out url))
                {
                    continue;
                }
                var company = Clean(card.QuerySelector("[class*='company'], [class*='employer']")?.TextContent);
                var location = Clean(card.QuerySelector("[class*='location'], [class*='city']")?.TextContent);
                var salary = Clean(card.QuerySelector("[class*='salary']")?.TextContent);
                var postedAt = ParseDate(card.QuerySelector("time")?.GetAttribute("datetime") ?? card.QuerySelector("[class*='date']")?.TextContent);

                parsed.Add(new PosloviInfoJob(
                    title,
                    company.Length > 0 ? company : "Company not listed",
                    location.Length > 0 ? location : null,
                    url,
                    postedAt,
                    salary.Length > 0 ? salary : null,
                    ReadTags(card)));
            }

            return new PosloviInfoPage(parsed, totalPages, true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "PosloviInfo page {Page} failed", page);

            if (required)
            {
                throw;
            }

            return new PosloviInfoPage([], 1, false);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static JobPosting Map(PosloviInfoJob job)
    {
        var workMode = DetectWorkMode(job.Location, job.Tags);

        return new JobPosting
        {
            Id = $"poslovinfo:{StableId(job.Url)}",
            Title = job.Title,
            Company = job.Company,
            Location = StripWorkMode(job.Location),
            WorkMode = workMode,
            Url = job.Url,
            SourceId = "poslovinfo",
            SourceLabel = "PosloviInfo",
            PostedAt = job.PostedAt,
            Salary = job.Salary,
            Tags = job.Tags,
            Seniority = SeniorityClassifier.Detect(job.Title)
        };
    }

    private static string? DetectWorkMode(string? location, IReadOnlyList<string> tags)
    {
        var haystack = $"{(location ?? "").ToLowerInvariant()} {string.Join(" ", tags).ToLowerInvariant()}";

        if (haystack.Contains("remote") || haystack.Contains("daljinski") || haystack.Contains("od kuće") || haystack.Contains("od kuce"))
        {
            return "Remote";
        }

        if (haystack.Contains("hibrid") || haystack.Contains("hybrid"))
        {
            return "Hybrid";
        }

        if (haystack.Contains("on-site") || haystack.Contains("on site") || haystack.Contains("na lokaciji") || haystack.Contains("kancelarija"))
        {
            return "On-site";
        }

        return null;
    }

    private static string? StripWorkMode(string? location)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return location;
        }

        var cleaned = Regex.Replace(location, @"\s*\|\s*(Remote|Hibrid|Hybrid|On-site|On site|Na lokaciji|Kancelarija|Od kuće|Od kuce)$", string.Empty, RegexOptions.IgnoreCase).Trim();

        return cleaned.Length > 0 ? cleaned : location;
    }

    private static IReadOnlyList<string> ReadTags(IElement card)
    {
        var tags = new List<string>();

        var tagElements = card.QuerySelectorAll("[class*='tag'], [class*='skill'], [class*='technology']");
        foreach (var tag in tagElements)
        {
            var text = Clean(tag.TextContent);
            if (text.Length is > 1 and < 28 && !tags.Contains(text, StringComparer.OrdinalIgnoreCase))
            {
                tags.Add(text);
            }
        }

        return tags.Take(5).ToArray();
    }

    private static bool TryAbsoluteUrl(string value, out string absolute)
    {
        absolute = value;

        if (value.StartsWith('/'))
        {
            absolute = BaseUrl + value;
        }

        return Uri.TryCreate(absolute, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private static DateTimeOffset? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var formats = new[]
        {
            "dd.MM.yyyy",
            "yyyy-MM-dd",
            "dd.MM.yyyy HH:mm",
            "yyyy-MM-ddTHH:mm:ss",
            "yyyy-MM-ddTHH:mm:ssZ"
        };

        foreach (var format in formats)
        {
            if (DateTime.TryParseExact(value.Trim(), format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                return new DateTimeOffset(date, TimeSpan.FromHours(1));
            }
        }

        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    private static string Clean(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : Regex.Replace(value, @"\s+", " ").Trim();

    private static string StableId(string url)
    {
        return Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url)))[..16]
            .ToLowerInvariant();
    }

    private sealed record PosloviInfoJob(
        string Title,
        string Company,
        string? Location,
        string Url,
        DateTimeOffset? PostedAt,
        string? Salary,
        IReadOnlyList<string> Tags);

    private sealed record PosloviInfoPage(
        IReadOnlyList<PosloviInfoJob> Jobs,
        int TotalPages,
        bool Loaded);
}