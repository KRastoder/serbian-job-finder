using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using SerbianJobFinder.Formatting;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

/// <summary>
/// Reads Infostud's IT and design categories. Its Next.js payload already
/// contains the posted date, salary, tags and work mode, so no detail requests
/// are needed. The design category is filtered through the shared taxonomy
/// because it also carries non-IT creative and retail roles.
/// </summary>
public sealed partial class InfostudSource : IJobSource, IFreshJobSource
{
    public string Id => "infostud";

    public string Label => "Infostud";

    private const string BaseUrl = "https://poslovi.infostud.com";
    private const int PageSize = 30;
    private const int MaxPages = 5;
    private const string ItCategory = "5";
    private static readonly string[] CategoryIds = [ItCategory, "8"];
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan FreshCacheTtl = TimeSpan.FromSeconds(60);
    private static readonly SemaphoreSlim Gate = new(3);
    private static readonly HashSet<string> RemoteOnlyLocations = new(StringComparer.Ordinal)
    {
        "rad od kuce", "remote", "na daljinu", "udaljeno", "work from home", "wfh"
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ILogger<InfostudSource> _logger;

    public InfostudSource(
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ILogger<InfostudSource> logger)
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
            return new SourceFetchResult(FilterForRole(role, allJobs));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Infostud fetch failed");
            return SourceFetchResult.Empty(error: "Infostud trenutno nije dostupan.");
        }
    }

    public async Task<SourceFetchResult> FetchFreshAsync(JobRole role, CancellationToken cancellationToken)
    {
        try
        {
            var jobs = await GetFreshJobsAsync(cancellationToken);
            return new SourceFetchResult(FilterForRole(role, jobs));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Infostud fresh fetch failed");
            return SourceFetchResult.Empty(error: "Infostud trenutno nije dostupan.");
        }
    }

    private static List<JobPosting> FilterForRole(JobRole role, List<InfostudJob> allJobs) =>
        allJobs
            .Select(job => (Job: job, Taxonomy: BuildTaxonomy(job)))
            .Where(item => RoleTaxonomy.IsTechRelevant(item.Job.Title, item.Taxonomy))
            .Where(item => RoleTaxonomy.Matches(role, item.Job.Title, item.Taxonomy))
            .Select(item => Map(item.Job, RoleTaxonomy.IsVerifiedTech(item.Taxonomy)))
            .ToList();

    private async Task<List<InfostudJob>> GetFreshJobsAsync(CancellationToken cancellationToken)
    {
        const string cacheKey = "infostud:fresh:jobs:v2";

        if (_cache.TryGetValue(cacheKey, out List<InfostudJob>? cached) && cached is not null)
        {
            return cached;
        }

        var pages = await Task.WhenAll(
            CategoryIds.Select(category =>
                LoadCategoryAsync(category, fresh: true, required: category == ItCategory, cancellationToken)));

        var jobs = Dedupe(pages.SelectMany(page => page.Jobs).ToList());

        if (pages.All(page => page.Loaded))
        {
            _cache.Set(cacheKey, jobs, FreshCacheTtl);
        }

        return jobs;
    }

    private async Task<List<InfostudJob>> GetAllJobsAsync(CancellationToken cancellationToken)
    {
        const string cacheKey = "infostud:jobs:v2";

        if (_cache.TryGetValue(cacheKey, out List<InfostudJob>? cached) && cached is not null)
        {
            return cached;
        }

        var pages = await Task.WhenAll(
            CategoryIds.Select(category =>
                LoadCategoryAsync(category, fresh: false, required: category == ItCategory, cancellationToken)));

        var jobs = Dedupe(pages.SelectMany(page => page.Jobs).ToList());

        // Only cache a clean pass; a partial failure should not stick around.
        if (pages.All(page => page.Loaded))
        {
            _cache.Set(cacheKey, jobs, CacheTtl);
        }

        return jobs;
    }

    private async Task<InfostudPage> LoadCategoryAsync(
        string category,
        bool fresh,
        bool required,
        CancellationToken cancellationToken)
    {
        var searchUrl = SearchUrlFor(category, fresh);
        var first = await LoadPageAsync(category, searchUrl, 1, required, cancellationToken);

        if (!first.Loaded || first.Total <= PageSize)
        {
            return first with { Jobs = Dedupe(first.Jobs) };
        }

        // Paginate when a lane exceeds one page, including the fresh window, so
        // newly posted listings are never hidden behind page one.
        var pageCount = Math.Clamp(
            (int)Math.Ceiling(first.Total / (double)PageSize),
            1,
            MaxPages);

        InfostudPage[] rest;

        if (pageCount <= 1)
        {
            rest = [];
        }
        else
        {
            rest = await Task.WhenAll(
                Enumerable.Range(2, pageCount - 1)
                    .Select(page => LoadPageAsync(category, searchUrl, page, required: false, cancellationToken)));
        }

        var jobs = Dedupe(first.Jobs
            .Concat(rest.SelectMany(page => page.Jobs))
            .ToList());

        return new InfostudPage(jobs, first.Total, rest.All(page => page.Loaded));
    }

    private static List<InfostudJob> Dedupe(IReadOnlyList<InfostudJob> jobs) =>
        jobs
            .GroupBy(job => job.Url, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();

    internal static string SearchUrlFor(string category, bool fresh)
    {
        var window = fresh ? "7" : "365";
        return $"{BaseUrl}/oglasi-za-posao?categories={category}&vreme_postavljanja={window}&sort=online_view_date&page=";
    }

    private async Task<InfostudPage> LoadPageAsync(
        string category,
        string searchUrl,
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
                searchUrl + page.ToString(CultureInfo.InvariantCulture),
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token);

            response.EnsureSuccessStatusCode();
            var html = await response.Content.ReadAsStringAsync(timeout.Token);
            var payload = NextDataPattern().Match(html);

            if (!payload.Success)
            {
                throw new InvalidOperationException("Infostud page had no Next.js payload.");
            }

            using var document = JsonDocument.Parse(payload.Groups["json"].Value);

            if (!TryNavigate(
                    document.RootElement,
                    out var results,
                    "props",
                    "pageProps",
                    "initialSearchResults")
                || !results.TryGetProperty("jobs", out var jobs)
                || !jobs.TryGetProperty("primary", out var primary)
                || primary.ValueKind != JsonValueKind.Array)
            {
                return new InfostudPage([], 0, true);
            }

            var total = results.TryGetProperty("totalPrimaryItems", out var totalElement)
                && totalElement.TryGetInt32(out var totalValue)
                    ? totalValue
                    : 0;

            var parsed = new List<InfostudJob>();

            foreach (var element in primary.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var title = Clean(GetString(element, "title"));
                var url = GetString(element, "url");

                if (string.IsNullOrWhiteSpace(title)
                    || string.IsNullOrWhiteSpace(url)
                    || !TryAbsoluteUrl(url, out var absoluteUrl))
                {
                    continue;
                }

                var company = Clean(GetString(element, "companyName"));
                var location = Clean(GetString(element, "location"));
                var salary = Clean(GetString(element, "salary"));

                parsed.Add(new InfostudJob(
                    GetInt(element, "id"),
                    title,
                    company.Length > 0 ? company : JobDedupe.UnlistedCompany,
                    location.Length > 0 ? location : null,
                    absoluteUrl,
                    ParseDate(GetString(element, "onlineViewDate"), endOfDay: false),
                    ParseDate(GetString(element, "expirationDate"), endOfDay: true),
                    salary.Length > 0 ? salary : null,
                    ReadTags(element),
                    GetStandardizedPosition(element),
                    GetBool(element, "workFromHome"),
                    GetBool(element, "hybridWork")));
            }

            return new InfostudPage(parsed, total, true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Infostud category {Category} page {Page} failed", category, page);

            if (required)
            {
                throw;
            }

            return new InfostudPage([], 0, false);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static JobTaxonomy BuildTaxonomy(InfostudJob job) =>
        new(Position: job.StandardizedPosition, Tags: job.Tags);

    private static JobPosting Map(InfostudJob job, bool techVerified)
    {
        var workMode = job.WorkFromHome
            ? "Remote"
            : job.Hybrid
                ? "Hybrid"
                : WorkModeCatalog.DetectFromText(job.Location);

        var location = StripWorkMode(job.Location);

        // "Rad od kuće" is a work mode, not a city; once it is stored as
        // WorkMode = Remote, showing it again as the location is redundant.
        if (location is not null && RemoteOnlyLocations.Contains(SerbianText.Normalize(location)))
        {
            location = null;
        }

        return new JobPosting
        {
            Id = $"infostud:{job.Id}",
            Title = job.Title,
            Company = job.Company,
            Location = location,
            WorkMode = workMode,
            Url = job.Url,
            SourceId = "infostud",
            SourceLabel = "Infostud",
            PostedAt = job.PostedAt,
            ValidThrough = job.ValidThrough,
            Salary = SalaryFormatter.NormalizeOrRaw(job.Salary),
            Tags = job.Tags,
            Seniority = SeniorityClassifier.Detect(job.Title),
            TechVerified = techVerified
        };
    }

    private static string? StripWorkMode(string? location)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return location;
        }

        // Infostud appends the work mode to the city ("Beograd | Hibrid"),
        // while the same posting on HelloWorld keeps them apart.
        var cleaned = WorkModeSuffixPattern().Replace(location, string.Empty).Trim();

        return cleaned.Length > 0 ? cleaned : location;
    }

    private static IReadOnlyList<string> ReadTags(JsonElement element)
    {
        var tags = new List<string>();

        foreach (var property in new[] { "itTags", "tags" })
        {
            if (!element.TryGetProperty(property, out var array)
                || array.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String
                    && Clean(item.GetString()) is { Length: > 0 } tag
                    && !tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                {
                    tags.Add(tag);
                }
            }
        }

        return tags.Take(5).ToArray();
    }

    private static string? GetStandardizedPosition(JsonElement element)
    {
        if (!element.TryGetProperty("standardizedPosition", out var position)
            || position.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var name = Clean(GetString(position, "name"));
        return name.Length > 0 ? name : null;
    }

    private static bool TryNavigate(JsonElement element, out JsonElement target, params string[] path)
    {
        target = element;

        foreach (var segment in path)
        {
            if (target.ValueKind != JsonValueKind.Object
                || !target.TryGetProperty(segment, out target))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool TryAbsoluteUrl(string value, out string absolute)
    {
        absolute = string.Empty;
        var candidate = value.StartsWith('/') ? BaseUrl + value : value;

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            || !SourceHost.IsAllowed(uri, "infostud.com"))
        {
            return false;
        }

        absolute = candidate;
        return true;
    }

    internal static DateTimeOffset? ParseDate(string? value, bool endOfDay)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();

        if (DateTime.TryParseExact(
                trimmed,
                "dd.MM.yyyy",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
        {
            try
            {
                return SerbiaTime.AtLocal(date.Year, date.Month, date.Day, endOfDay);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        // Offset-aware values stay absolute; offset-less values are Serbia
        // local time (CET/CEST), matching the board's published wall clock.
        var parsed = SerbiaTime.ParseLocalOrOffset(trimmed);

        if (parsed is null)
        {
            return null;
        }

        if (endOfDay && trimmed.Length <= 10)
        {
            var local = TimeZoneInfo.ConvertTime(parsed.Value, SerbiaTime.Zone);
            return SerbiaTime.AtLocal(local.Year, local.Month, local.Day, endOfDay: true);
        }

        return parsed;
    }

    private static string? GetString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static int GetInt(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var number)
                ? number
                : 0;
    }

    private static bool GetBool(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.True;
    }

    private static string Clean(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : Regex.Replace(value, @"\s+", " ").Trim();

    [GeneratedRegex(
        @"<script id=""__NEXT_DATA__"" type=""application/json"">(?<json>[\s\S]*?)</script>",
        RegexOptions.Compiled)]
    private static partial Regex NextDataPattern();

    [GeneratedRegex(
        @"\s*\|\s*(Hibrid|Remote|Na daljinu|On-?site|Uživo|Uzivo)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex WorkModeSuffixPattern();

    private sealed record InfostudJob(
        int Id,
        string Title,
        string Company,
        string? Location,
        string Url,
        DateTimeOffset? PostedAt,
        DateTimeOffset? ValidThrough,
        string? Salary,
        IReadOnlyList<string> Tags,
        string? StandardizedPosition,
        bool WorkFromHome,
        bool Hybrid);

    private sealed record InfostudPage(
        IReadOnlyList<InfostudJob> Jobs,
        int Total,
        bool Loaded);
}
