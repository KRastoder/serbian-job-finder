using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

/// <summary>
/// Reads Joberty's public job API. Joberty is an IT-only Serbian community, so
/// most listings are local. The API exposes an application deadline rather than
/// a posted date; Joberty runs 30-day listings, so the deadline is used to
/// estimate when the role went live.
/// </summary>
public sealed class JobertySource : IJobSource
{
    public string Id => "joberty";

    public string Label => "Joberty";

    private const string ApiUrl =
        "https://backend.joberty.com/api/v1/jobs?page=0&pageSize=100&sort=created";
    private const int ListingDays = 30;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(90);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ILogger<JobertySource> _logger;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<int, DateTimeOffset> _firstSeen = new();
    private readonly ConcurrentDictionary<int, DateTimeOffset> _lastSeen = new();

    public JobertySource(
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ILogger<JobertySource> logger,
        TimeProvider? time = null)
    {
        _httpClientFactory = httpClientFactory;
        _cache = cache;
        _logger = logger;
        _time = time ?? TimeProvider.System;
    }

    public async Task<SourceFetchResult> FetchAsync(JobRole role, CancellationToken cancellationToken)
    {
        try
        {
            var allJobs = await GetAllJobsAsync(cancellationToken);

            var jobs = allJobs
                .Select(job => (Job: job, Taxonomy: BuildTaxonomy(job)))
                .Where(item => RoleTaxonomy.IsTechRelevant(item.Job.Title, item.Taxonomy))
                .Where(item => RoleTaxonomy.Matches(role, item.Job.Title, item.Taxonomy))
                .Select(item => Map(item.Job, RoleTaxonomy.IsVerifiedTech(item.Taxonomy)))
                .ToList();

            return new SourceFetchResult(jobs);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Joberty fetch failed");
            return SourceFetchResult.Empty(error: "Joberty trenutno nije dostupan.");
        }
    }

    private async Task<List<JobertyJob>> GetAllJobsAsync(CancellationToken cancellationToken)
    {
        const string cacheKey = "joberty:jobs:v1";

        if (_cache.TryGetValue(cacheKey, out List<JobertyJob>? cached) && cached is not null)
        {
            return cached;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));

        var client = _httpClientFactory.CreateClient("jobs");
        using var request = new HttpRequestMessage(HttpMethod.Get, ApiUrl);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Referrer = new Uri("https://www.joberty.com/");

        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            timeout.Token);

        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(timeout.Token);
        var jobs = ParseJobs(json, _time.GetUtcNow());

        _cache.Set(cacheKey, jobs, CacheTtl);
        return jobs;
    }

    internal List<JobertyJob> ParseJobs(string json, DateTimeOffset now)
    {
        using var document = JsonDocument.Parse(json);

        if (!document.RootElement.TryGetProperty("items", out var items)
            || items.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var oldest = now.AddDays(-365);
        var jobs = new List<JobertyJob>();

        foreach (var element in items.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var id = GetInt(element, "id");
            var title = Clean(GetString(element, "jobTitle"));

            if (id <= 0 || string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var expiresAt = ParseUnixDate(element, "expirationDate");

            if (expiresAt is null || expiresAt < now.AddDays(-1))
            {
                continue;
            }

            var cities = ReadStringList(element, "cities");

            // A Serbian board occasionally carries regional listings that do
            // not include a Serbian city. Keep genuinely remote roles and jobs
            // that mention Serbia, Belgrade, Novi Sad and similar local hubs.
            if (!IsSerbiaRelevant(cities))
            {
                continue;
            }

            // Joberty exposes no posted date, so keep the estimate derived
            // from the 30-day expiry window. Remember when this listing was
            // first observed so a shorter window never drifts into the future
            // or keeps looking freshly posted on every refresh.
            var firstSeen = _firstSeen.GetOrAdd(id, now);
            _lastSeen[id] = now;
            var postedAt = expiresAt.Value.AddDays(-ListingDays);

            if (postedAt > firstSeen)
            {
                postedAt = firstSeen;
            }

            if (postedAt < oldest)
            {
                continue;
            }

            var company = Clean(GetString(element, "companyName"));
            var companySlug = Clean(GetString(element, "companyUrlName"));
            var domains = ReadStringList(element, "domains");
            var technologies = ReadStringList(element, "technologies");

            jobs.Add(new JobertyJob(
                id,
                title,
                company.Length > 0 ? company : JobDedupe.UnlistedCompany,
                FormatLocation(cities),
                WorkMode(cities),
                BuildUrl(id, companySlug, title),
                postedAt,
                expiresAt.Value,
                Clean(GetString(element, "seniority")),
                ReadTags(technologies, domains),
                domains,
                technologies));
        }

        PruneFirstSeen(now);

        return jobs
            .GroupBy(job => job.Id)
            .Select(group => group.First())
            .ToList();
    }

    private void PruneFirstSeen(DateTimeOffset now)
    {
        if (_firstSeen.Count < 2000)
        {
            return;
        }

        var cutoff = now.AddDays(-400);

        foreach (var entry in _firstSeen)
        {
            if (entry.Value < cutoff
                || !_lastSeen.TryGetValue(entry.Key, out var lastSeen)
                || lastSeen < cutoff)
            {
                _firstSeen.TryRemove(entry.Key, out _);
                _lastSeen.TryRemove(entry.Key, out _);
            }
        }
    }

    private static JobTaxonomy BuildTaxonomy(JobertyJob job) =>
        new(Domains: job.Domains, Tags: job.Technologies);

    private static JobPosting Map(JobertyJob job, bool techVerified)
    {
        return new JobPosting
        {
            Id = $"joberty:{job.Id}",
            Title = job.Title,
            Company = job.Company,
            Location = job.Location,
            WorkMode = job.WorkMode,
            Url = job.Url,
            SourceId = "joberty",
            SourceLabel = "Joberty",
            PostedAt = job.PostedAt,
            // Joberty exposes only an expiry date, so the posted date is
            // derived from it and must be shown as approximate.
            PostedAtEstimated = true,
            ValidThrough = job.ValidThrough,
            Tags = job.Tags,
            Seniority = SeniorityClassifier.Detect(job.Title, job.Seniority),
            TechVerified = techVerified
        };
    }

    private static bool IsSerbiaRelevant(IReadOnlyList<string> cities)
    {
        if (cities.Count == 0)
        {
            return true;
        }

        return cities.Any(JobLocationCatalog.IsSerbiaRelated);
    }

    private static string? FormatLocation(IReadOnlyList<string> cities)
    {
        if (cities.Count == 0)
        {
            return "Serbia";
        }

        var local = cities
            .Where(JobLocationCatalog.IsSerbiaRelated)
            .Select(StripCountry)
            .Where(city => city.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(2)
            .ToArray();

        if (local.Length == 0)
        {
            local = cities.Take(2).Select(StripCountry).ToArray();
        }

        return local.Length > 0 ? string.Join(", ", local) : "Serbia";
    }

    private static string StripCountry(string city)
    {
        var cleaned = Regex.Replace(city, @"\s*\([^)]*\)\s*$", string.Empty).Trim();
        return cleaned.Length > 0 ? cleaned : city.Trim();
    }

    private static string? WorkMode(IReadOnlyList<string> cities)
    {
        return cities.Any(city => city.Contains("remote", StringComparison.OrdinalIgnoreCase))
            ? "Remote"
            : null;
    }

    private static string BuildUrl(int id, string companySlug, string title)
    {
        var company = string.IsNullOrWhiteSpace(companySlug) ? "job" : companySlug;
        var slug = Slugify(title);

        return slug.Length > 0
            ? $"https://www.joberty.com/sr/job/{company}/{slug}/{id}"
            : $"https://www.joberty.com/sr/job/{company}/{id}";
    }

    private static string Slugify(string value)
    {
        var decomposed = value.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        var lastWasDash = false;

        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(character))
            {
                builder.Append(character);
                lastWasDash = false;
            }
            else if (!lastWasDash && builder.Length > 0)
            {
                builder.Append('-');
                lastWasDash = true;
            }
        }

        return builder.ToString().Trim('-');
    }

    private static IReadOnlyList<string> ReadTags(
        IReadOnlyList<string> technologies,
        IReadOnlyList<string> domains)
    {
        var tags = new List<string>();

        foreach (var value in technologies.Concat(domains))
        {
            if (value.Length > 0
                && !value.Equals("IT", StringComparison.OrdinalIgnoreCase)
                && !tags.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                tags.Add(value);
            }
        }

        return tags.Take(5).ToArray();
    }

    private static IReadOnlyList<string> ReadStringList(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)
            || value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return value.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => Clean(item.GetString()))
            .Where(item => item.Length > 0)
            .ToArray();
    }

    private static DateTimeOffset? ParseUnixDate(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        long milliseconds = 0;

        if (value.ValueKind == JsonValueKind.Number)
        {
            value.TryGetInt64(out milliseconds);
        }
        else if (value.ValueKind == JsonValueKind.String)
        {
            long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out milliseconds);
        }

        if (milliseconds <= 0)
        {
            return null;
        }

        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static int GetInt(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var number)
                ? number
                : 0;
    }

    private static string Clean(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : Regex.Replace(value, @"\s+", " ").Trim();

    internal sealed record JobertyJob(
        int Id,
        string Title,
        string Company,
        string? Location,
        string? WorkMode,
        string Url,
        DateTimeOffset PostedAt,
        DateTimeOffset ValidThrough,
        string? Seniority,
        IReadOnlyList<string> Tags,
        IReadOnlyList<string> Domains,
        IReadOnlyList<string> Technologies);
}
