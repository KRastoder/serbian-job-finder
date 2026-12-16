using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using SerbianJobFinder.Formatting;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

public sealed class RemoteOkSource : IJobSource
{
    public string Id => "remoteok";

    public string Label => "Remote OK";

    private const string ApiUrl = "https://remoteok.com/api";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ILogger<RemoteOkSource> _logger;

    public RemoteOkSource(
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ILogger<RemoteOkSource> logger)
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
                .Where(job => RemoteLocation.IsRelevant(job.Location))
                // Tags on Remote OK are noisy ("testing", "analyst", "web dev"),
                // so only the title decides whether a listing is an IT role.
                .Where(job => TechRelevance.IsTech(job.Position))
                .Where(job => role.Matches(job.Position))
                .OrderByDescending(job => job.PostedAt)
                .Take(20)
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
            _logger.LogWarning(exception, "Remote OK fetch failed");
            return SourceFetchResult.Empty(error: "Remote OK trenutno nije dostupan.");
        }
    }

    private async Task<List<RemoteJob>> GetAllJobsAsync(CancellationToken cancellationToken)
    {
        const string cacheKey = "remoteok:jobs";

        if (_cache.TryGetValue(cacheKey, out List<RemoteJob>? cached) && cached is not null)
        {
            return cached;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(14));

        var client = _httpClientFactory.CreateClient("jobs");
        using var response = await client.GetAsync(
            ApiUrl,
            HttpCompletionOption.ResponseHeadersRead,
            timeout.Token);

        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(timeout.Token);
        var jobs = ParseJobs(json);

        _cache.Set(cacheKey, jobs, CacheTtl);
        return jobs;
    }

    private static List<RemoteJob> ParseJobs(string json)
    {
        using var document = JsonDocument.Parse(json);
        var jobs = new List<RemoteJob>();

        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object
                || !element.TryGetProperty("position", out var positionElement)
                || positionElement.ValueKind != JsonValueKind.String)
            {
                // The first array element is the API terms/attribution notice.
                continue;
            }

            var position = positionElement.GetString();
            var company = Clean(GetString(element, "company"));
            company = company.Length > 0 ? company : JobDedupe.UnlistedCompany;
            var location = GetString(element, "location");
            var slug = GetString(element, "slug");
            var url = GetString(element, "url") ?? GetString(element, "apply_url");

            if (string.IsNullOrWhiteSpace(position) || string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var parsedUri)
                || (parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps))
            {
                if (string.IsNullOrWhiteSpace(slug))
                {
                    continue;
                }

                url = $"https://remoteok.com/remote-jobs/{slug}";
            }

            var tags = new List<string>();

            if (element.TryGetProperty("tags", out var tagsElement) && tagsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var tag in tagsElement.EnumerateArray())
                {
                    if (tag.ValueKind == JsonValueKind.String
                        && tag.GetString() is { Length: > 0 } tagValue)
                    {
                        tags.Add(tagValue);
                    }
                }
            }

            var postedAt = ParseDate(GetString(element, "date"));
            // Remote OK reports annual USD ranges.
            var salary = SalaryFormatter.FormatRange(
                GetDecimal(element, "salary_min"),
                GetDecimal(element, "salary_max"),
                "USD",
                "year");

            jobs.Add(new RemoteJob(
                position,
                company,
                Clean(location) is { Length: > 0 } cleanLocation ? cleanLocation : "Remote",
                url,
                postedAt,
                salary,
                tags.Take(5).ToArray()));
        }

        return jobs;
    }

    private static JobPosting Map(RemoteJob job)
    {
        return new JobPosting
        {
            Id = $"remoteok:{StableId(job)}",
            Title = job.Position,
            Company = job.Company,
            Location = job.Location,
            WorkMode = "Remote",
            Url = job.Url,
            SourceId = "remoteok",
            SourceLabel = "Remote OK",
            PostedAt = job.PostedAt,
            Salary = job.Salary,
            Tags = job.Tags,
            Seniority = SeniorityClassifier.Detect(job.Position)
        };
    }

    private static string StableId(RemoteJob job)
    {
        var value = $"{job.Company}|{job.Position}|{job.Url}";
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(value)))[..16].ToLowerInvariant();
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
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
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
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

    private sealed record RemoteJob(
        string Position,
        string Company,
        string Location,
        string Url,
        DateTimeOffset? PostedAt,
        string? Salary,
        IReadOnlyList<string> Tags);
}
