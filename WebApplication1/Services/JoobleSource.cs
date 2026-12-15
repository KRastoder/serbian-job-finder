using System.Globalization;
using System.Text;
using System.Text.Json;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

public sealed class JoobleSource
{
    private const string ErrorMessage =
        "Add a free Jooble API key to include Jooble results. See README.md.";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<JoobleSource> _logger;

    public JoobleSource(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<JoobleSource> logger)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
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

                return SourceFetchResult.Empty(error: "Jooble rejected the request. Check the API key.");
            }

            if (body.TrimStart().StartsWith('<'))
            {
                return SourceFetchResult.Empty(
                    error: "Jooble blocked the request (Cloudflare challenge).");
            }

            var jobs = ParseJobs(body, role);
            return new SourceFetchResult(jobs);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Jooble fetch failed");
            return SourceFetchResult.Empty(error: "Jooble could not be reached right now.");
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
                Company = string.IsNullOrWhiteSpace(company) ? "Company not listed" : company,
                Location = string.IsNullOrWhiteSpace(location) ? null : location,
                WorkMode = DetectWorkMode(location, snippet),
                Url = link,
                SourceId = "jooble",
                SourceLabel = "Jooble",
                PostedAt = updated,
                Salary = string.IsNullOrWhiteSpace(salary) ? null : salary,
                Tags = [],
                Seniority = SeniorityClassifier.Detect(title)
            });

            if (jobs.Count >= 20)
            {
                break;
            }
        }

        return jobs;
    }

    private static string? DetectWorkMode(string location, string snippet)
    {
        var haystack = $"{location} {snippet}".ToLowerInvariant();

        if (haystack.Contains("remote") || haystack.Contains("rad od kuce") || haystack.Contains("rad od kuće"))
        {
            return "Remote";
        }

        if (haystack.Contains("hybrid") || haystack.Contains("hibrid"))
        {
            return "Hybrid";
        }

        if (haystack.Contains("on-site") || haystack.Contains("on site") || haystack.Contains("na lokaciji"))
        {
            return "On-site";
        }

        return null;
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
