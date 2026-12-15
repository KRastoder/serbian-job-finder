using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

/// <summary>
/// Reads Jobicy's public remote jobs API. Jobicy exposes its own level field,
/// which is used as a hint when a title does not mention seniority.
/// </summary>
public sealed class JobicySource
{
    private const string ApiUrl = "https://jobicy.com/api/v2/remote-jobs?count=100&industry=tech";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(10);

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
            return SourceFetchResult.Empty(error: "Jobicy could not be reached right now.");
        }
    }

    private async Task<List<JobicyJob>> GetAllJobsAsync(CancellationToken cancellationToken)
    {
        const string cacheKey = "jobicy:jobs:v1";

        if (_cache.TryGetValue(cacheKey, out List<JobicyJob>? cached) && cached is not null)
        {
            return cached;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));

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

    private static List<JobicyJob> ParseJobs(string json)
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
                company.Length > 0 ? company : "Company not listed",
                Clean(GetString(element, "jobGeo")),
                GetString(element, "jobLevel"),
                url,
                postedAt.Value,
                FormatSalary(element),
                ReadTags(element)));
        }

        return jobs;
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

        var currency = Clean(GetString(element, "salaryCurrency"));
        var symbol = currency.ToUpperInvariant() switch
        {
            "USD" => "$",
            "EUR" => "€",
            "GBP" => "£",
            "" => "",
            _ => currency + " "
        };

        var period = Clean(GetString(element, "salaryPeriod")).ToLowerInvariant() switch
        {
            "yearly" or "annual" => " / yr",
            "monthly" => " / mo",
            "weekly" => " / wk",
            "daily" => " / day",
            "hourly" => " / hr",
            _ => ""
        };

        var low = min is > 0 ? FormatAmount(min.Value) : null;
        var high = max is > 0 ? FormatAmount(max.Value) : null;

        if (low is not null && high is not null)
        {
            return $"{symbol}{low}–{symbol}{high}{period}";
        }

        if (low is not null)
        {
            return $"{symbol}{low}+{period}";
        }

        return $"up to {symbol}{high}{period}";
    }

    private static string FormatAmount(decimal value) =>
        value >= 1000
            ? (value / 1000).ToString("0.#", CultureInfo.InvariantCulture) + "k"
            : value.ToString("0", CultureInfo.InvariantCulture);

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

    private sealed record JobicyJob(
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
