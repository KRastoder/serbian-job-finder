using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using SerbianJobFinder.Formatting;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

/// <summary>
/// Reads Jobicy's public remote jobs API. The default feed is mostly US-only,
/// so two geo-targeted queries (Europe and Anywhere) are merged instead. The
/// API's own level field is used as a hint when a title lacks seniority.
/// </summary>
public sealed class JobicySource : IJobSource
{
    public string Id => "jobicy";

    public string Label => "Jobicy";

    private const string ApiUrl = "https://jobicy.com/api/v2/remote-jobs";
    private static readonly string[] Geos = ["europe", "anywhere"];
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(90);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ILogger<JobicySource> _logger;

    public JobicySource(
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ILogger<JobicySource> logger)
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
                .Where(job => RemoteLocation.IsRelevant(job.Geo))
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
            _logger.LogWarning(exception, "Jobicy fetch failed");
            return SourceFetchResult.Empty(error: "Jobicy trenutno nije dostupan.");
        }
    }

    private async Task<List<JobicyJob>> GetAllJobsAsync(CancellationToken cancellationToken)
    {
        const string cacheKey = "jobicy:jobs:v2";

        if (_cache.TryGetValue(cacheKey, out List<JobicyJob>? cached) && cached is not null)
        {
            return cached;
        }

        var client = _httpClientFactory.CreateClient("jobs");
        var batches = await Task.WhenAll(
            Geos.Select(geo => LoadGeoAsync(client, geo, cancellationToken)));

        if (batches.All(batch => batch is null))
        {
            throw new InvalidOperationException("No Jobicy query responded.");
        }

        var jobs = MergeJobs(batches
            .Where(batch => batch is not null)
            .SelectMany(batch => batch!));

        _cache.Set(cacheKey, jobs, CacheTtl);
        return jobs;
    }

    private async Task<List<JobicyJob>?> LoadGeoAsync(
        HttpClient client,
        string geo,
        CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));

            var url = $"{ApiUrl}?count=100&industry=tech&geo={Uri.EscapeDataString(geo)}";
            using var response = await client.GetAsync(
                url,
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token);

            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(timeout.Token);
            return ParseJobs(json);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Jobicy geo {Geo} fetch failed", geo);
            return null;
        }
    }

    internal static List<JobicyJob> ParseJobs(string json)
    {
        using var document = JsonDocument.Parse(json);

        if (!document.RootElement.TryGetProperty("jobs", out var jobsElement)
            || jobsElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var jobs = new List<JobicyJob>();

        foreach (var element in jobsElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var title = Clean(GetString(element, "jobTitle"));
            var url = GetString(element, "url");
            var company = Clean(GetString(element, "companyName"));

            if (string.IsNullOrWhiteSpace(title)
                || string.IsNullOrWhiteSpace(url)
                || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                continue;
            }

            var postedAt = ParseDate(GetString(element, "pubDate"));

            if (postedAt is null)
            {
                continue;
            }

            jobs.Add(new JobicyJob(
                GetInt(element, "id"),
                title,
                company.Length > 0 ? company : JobDedupe.UnlistedCompany,
                Clean(GetString(element, "jobGeo")),
                GetString(element, "jobLevel"),
                url,
                postedAt.Value,
                FormatSalary(element),
                ReadTags(element)));
        }

        return jobs;
    }

    internal static List<JobicyJob> MergeJobs(IEnumerable<JobicyJob> jobs)
    {
        return jobs
            .GroupBy(job => job.Id)
            .Select(group => group
                .OrderByDescending(job => job.PostedAt)
                .ThenByDescending(job => job.Title, StringComparer.Ordinal)
                .First())
            .OrderByDescending(job => job.PostedAt)
            .ThenByDescending(job => job.Id)
            .ToList();
    }

    private static JobPosting Map(JobicyJob job)
    {
        return new JobPosting
        {
            Id = $"jobicy:{job.Id}",
            Title = job.Title,
            Company = job.Company,
            Location = job.Geo.Length > 0 ? job.Geo : "Remote",
            WorkMode = "Remote",
            Url = job.Url,
            SourceId = "jobicy",
            SourceLabel = "Jobicy",
            PostedAt = job.PostedAt,
            Salary = job.Salary,
            Tags = job.Tags,
            Seniority = SeniorityClassifier.Detect(job.Title, job.Level)
        };
    }

    private static IReadOnlyList<string> ReadTags(JsonElement element)
    {
        var tags = new List<string>();

        foreach (var property in new[] { "jobIndustry", "jobType" })
        {
            foreach (var value in ReadStringList(element, property))
            {
                if (value.Length > 0
                    && !value.Equals("Any", StringComparison.OrdinalIgnoreCase)
                    && !tags.Contains(value, StringComparer.OrdinalIgnoreCase))
                {
                    tags.Add(value);
                }
            }
        }

        return tags.Take(4).ToArray();
    }

    private static IEnumerable<string> ReadStringList(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return [];
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return [Clean(value.GetString())];
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return value.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => Clean(item.GetString()))
            .Where(item => item.Length > 0);
    }

    private static string? FormatSalary(JsonElement element)
    {
        var min = GetDecimal(element, "salaryMin");
        var max = GetDecimal(element, "salaryMax");

        if (min is null && max is null)
        {
            return null;
        }

        return SalaryFormatter.FormatRange(
            min,
            max,
            Clean(GetString(element, "salaryCurrency")),
            Clean(GetString(element, "salaryPeriod")));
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

    private static string? GetString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return value.GetString();
    }

    private static int GetInt(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return 0;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }

        return value.ValueKind == JsonValueKind.String
            && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : 0;
    }

    private static decimal? GetDecimal(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
        {
            return number;
        }

        if (value.ValueKind == JsonValueKind.String
            && decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    private static string Clean(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : Regex.Replace(value, @"\s+", " ").Trim();

    internal sealed record JobicyJob(
        int Id,
        string Title,
        string Company,
        string Geo,
        string? Level,
        string Url,
        DateTimeOffset PostedAt,
        string? Salary,
        IReadOnlyList<string> Tags);
}
