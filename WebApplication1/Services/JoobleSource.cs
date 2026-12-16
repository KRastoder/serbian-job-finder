using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using SerbianJobFinder.Formatting;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

public sealed class JoobleSource : IJobSource
{
    public string Id => "jooble";

    public string Label => "Jooble";

    private const string ErrorMessage =
        "Dodaj besplatan Jooble API ključ da uključiš Jooble rezultate. Vidi README.md.";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(90);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly IMemoryCache _cache;
    private readonly ILogger<JoobleSource> _logger;

    public JoobleSource(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        IMemoryCache cache,
        ILogger<JoobleSource> logger)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _cache = cache;
        _logger = logger;
    }

    public async Task<SourceFetchResult> FetchAsync(JobRole role, CancellationToken cancellationToken)
    {
        var apiKey = _configuration["Jooble:ApiKey"];

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            apiKey = Environment.GetEnvironmentVariable("JOOBLE_API_KEY");
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return SourceFetchResult.Empty(enabled: false, error: ErrorMessage);
        }

        var cacheKey = $"jooble:jobs:v1:{role.Id}";

        if (_cache.TryGetValue(cacheKey, out SourceFetchResult? cached) && cached is not null)
        {
            return cached;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(14));

            var payload = JsonSerializer.Serialize(new
            {
                keywords = role.JoobleQuery,
                location = "Serbia",
                page = "1"
            });

            var client = _httpClientFactory.CreateClient("jobs");
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(
                $"https://jooble.org/api/{Uri.EscapeDataString(apiKey)}",
                content,
                timeout.Token);

            var body = await response.Content.ReadAsStringAsync(timeout.Token);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Jooble returned {StatusCode}: {Body}",
                    (int)response.StatusCode,
                    body.Length > 300 ? body[..300] : body);

                return SourceFetchResult.Empty(error: "Jooble je odbio zahtev. Proveri API ključ.");
            }

            if (body.TrimStart().StartsWith('<'))
            {
                return SourceFetchResult.Empty(
                    error: "Jooble je blokirao zahtev (Cloudflare zaštita).");
            }

            var jobs = ParseJobs(body, role);
            var result = new SourceFetchResult(jobs);
            _cache.Set(cacheKey, result, CacheTtl);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Jooble fetch failed");
            return SourceFetchResult.Empty(error: "Jooble trenutno nije dostupan.");
        }
    }

    private static List<JobPosting> ParseJobs(string json, JobRole role)
    {
        using var document = JsonDocument.Parse(json);

        if (!document.RootElement.TryGetProperty("jobs", out var jobsElement)
            || jobsElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var jobs = new List<JobPosting>();
        var seenLinks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var element in jobsElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var title = Clean(GetString(element, "title"));
            var link = GetString(element, "link");

            if (string.IsNullOrWhiteSpace(title)
                || string.IsNullOrWhiteSpace(link)
                || !Uri.TryCreate(link, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || !role.Matches(title)
                || !TechRelevance.IsTech(title)
                || !seenLinks.Add(link))
            {
                continue;
            }

            var location = Clean(GetString(element, "location"));
            var company = Clean(GetString(element, "company"));
            var snippet = Clean(GetString(element, "snippet"));
            var salary = Clean(GetString(element, "salary"));
            var updated = ParseDate(GetString(element, "updated"));

            jobs.Add(new JobPosting
            {
                Id = $"jooble:{StableId(link)}",
                Title = title,
                Company = string.IsNullOrWhiteSpace(company) ? JobDedupe.UnlistedCompany : company,
                Location = string.IsNullOrWhiteSpace(location) ? null : location,
                WorkMode = WorkModeCatalog.DetectFromText($"{location} {snippet}"),
                Url = link,
                SourceId = "jooble",
                SourceLabel = "Jooble",
                PostedAt = updated,
                Salary = SalaryFormatter.NormalizeOrRaw(salary),
                Tags = [],
                Seniority = SeniorityClassifier.Detect(title)
            });
        }

        return jobs
            .OrderByDescending(job => job.PostedAt ?? DateTimeOffset.MinValue)
            .Take(20)
            .ToList();
    }

    private static string StableId(string link)
    {
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(link)))[..16].ToLowerInvariant();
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

    private static string Clean(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : System.Text.RegularExpressions.Regex.Replace(value, @"\s+", " ").Trim();
}
