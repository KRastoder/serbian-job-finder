using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AngleSharp.Html.Parser;
using Microsoft.Extensions.Caching.Memory;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

/// <summary>
/// Reads Startit Poslovi, a smaller Serbian IT job board. Active listings live
/// on the listing page, while the WordPress REST API supplies the published
/// date (the listing and detail pages carry only the application deadline).
/// </summary>
public sealed partial class StartitPosloviSource : IJobSource
{
    public string Id => "startit";

    public string Label => "Startit";

    private const string BaseUrl = "https://startit.rs";
    private const string ListingUrl = BaseUrl + "/poslovi/";
    private const string PostsUrl =
        BaseUrl + "/poslovi/wp-json/wp/v2/posts?per_page=100&_fields=id,date,date_gmt,link,title,type";
    private const string FeedUrl = BaseUrl + "/poslovi/feed/";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(2);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ILogger<StartitPosloviSource> _logger;

    public StartitPosloviSource(
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ILogger<StartitPosloviSource> logger)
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
            _logger.LogWarning(exception, "Startit fetch failed");
            return SourceFetchResult.Empty(error: "Startit trenutno nije dostupan.");
        }
    }

    private async Task<List<StartitJob>> GetAllJobsAsync(CancellationToken cancellationToken)
    {
        const string cacheKey = "startit:jobs:v1";

        if (_cache.TryGetValue(cacheKey, out List<StartitJob>? cached) && cached is not null)
        {
            return cached;
        }

        var listingHtml = await GetStringAsync(ListingUrl, cancellationToken);
        var cards = ParseListing(listingHtml);

        if (cards.Count == 0)
        {
            return [];
        }

        var now = DateTimeOffset.UtcNow;
        var posts = await SafeGetPostsAsync(cancellationToken);

        if (posts.Count == 0)
        {
            posts = await SafeGetFeedAsync(cancellationToken);
        }

        if (posts.Count == 0)
        {
            throw new InvalidOperationException("Startit nije vratio datume oglasa.");
        }

        var jobs = cards
            .Select(card =>
            {
                posts.TryGetValue(NormalizeLink(card.Url), out var post);
                var postedAt = post?.PostedAt;
                var validThrough = ResolveDeadline(card.Deadline, postedAt, now);

                return new StartitJob(
                    post?.PostId,
                    card.Slug,
                    card.Title,
                    card.Company,
                    card.Location,
                    WorkModeCatalog.DetectFromText(card.Location),
                    card.Url,
                    postedAt,
                    validThrough,
                    card.Tags);
            })
            .Where(job => job.PostedAt is not null)
            .ToList();

        if (jobs.Count > 0)
        {
            _cache.Set(cacheKey, jobs, CacheTtl);
        }

        return jobs;
    }

    private async Task<Dictionary<string, PostDate>> SafeGetPostsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var json = await GetStringAsync(PostsUrl, cancellationToken);
            return ParsePosts(json);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Startit posts API failed; trying RSS feed");
            return new Dictionary<string, PostDate>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private async Task<Dictionary<string, PostDate>> SafeGetFeedAsync(CancellationToken cancellationToken)
    {
        try
        {
            var xml = await GetStringAsync(FeedUrl, cancellationToken);
            return ParseFeed(xml);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Startit RSS feed failed");
            return new Dictionary<string, PostDate>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private async Task<string> GetStringAsync(string url, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));

        var client = _httpClientFactory.CreateClient("jobs");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Referrer = new Uri(BaseUrl + "/");

        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            timeout.Token);

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(timeout.Token);
    }

    internal static Dictionary<string, PostDate> ParsePosts(string json)
    {
        var result = new Dictionary<string, PostDate>(StringComparer.OrdinalIgnoreCase);

        using var document = JsonDocument.Parse(json);

        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var link = GetString(element, "link");
            var postedAt = ParseWpDate(
                GetString(element, "date_gmt"),
                GetString(element, "date"));

            if (string.IsNullOrWhiteSpace(link) || postedAt is null)
            {
                // A few WordPress posts are pages or drafts without dates.
                continue;
            }

            var id = element.TryGetProperty("id", out var idElement)
                && idElement.ValueKind == JsonValueKind.Number
                && idElement.TryGetInt64(out var numericId)
                    ? numericId
                    : (long?)null;

            result[NormalizeLink(link)] = new PostDate(id, postedAt.Value);
        }

        return result;
    }

    internal static Dictionary<string, PostDate> ParseFeed(string xml)
    {
        var result = new Dictionary<string, PostDate>(StringComparer.OrdinalIgnoreCase);

        XDocument document;

        try
        {
            document = XDocument.Parse(xml);
        }
        catch (System.Xml.XmlException)
        {
            return result;
        }

        foreach (var item in document.Descendants("item"))
        {
            var link = Clean((string?)item.Element("link"));
            var postedAt = SerbiaTime.ParseRssDate((string?)item.Element("pubDate"));

            if (link.Length > 0 && postedAt is not null)
            {
                result[NormalizeLink(link)] = new PostDate(null, postedAt.Value);
            }
        }

        return result;
    }

    internal static List<Card> ParseListing(string html)
    {
        var document = new HtmlParser().ParseDocument(html);
        var cards = new List<Card>();

        foreach (var block in document.QuerySelectorAll("div.listing-oglas-standard-text"))
        {
            var anchor = block.QuerySelector("h1 a[href]");
            var href = anchor?.GetAttribute("href");
            var title = Clean(anchor?.TextContent);

            if (string.IsNullOrWhiteSpace(href)
                || title.Length == 0
                || !Uri.TryCreate(new Uri(BaseUrl), href, out var uri)
                || !uri.Host.Equals("startit.rs", StringComparison.OrdinalIgnoreCase)
                || !uri.AbsolutePath.StartsWith("/poslovi/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var url = uri.GetLeftPart(UriPartial.Path);
            var slug = uri.AbsolutePath.Trim('/').Split('/').LastOrDefault() ?? string.Empty;

            if (slug.Length == 0)
            {
                continue;
            }

            var metaBlocks = block.QuerySelectorAll("div.listing-ime-firme")
                .Select(element => Clean(element.TextContent))
                .ToList();
            var company = metaBlocks.Count > 0 ? metaBlocks[0] : string.Empty;
            var meta = metaBlocks.Count > 1 ? metaBlocks[1] : string.Empty;

            var (deadline, location) = ParseMeta(meta);
            var tags = block.QuerySelectorAll("small a")
                .Select(tag => FormatTag(Clean(tag.TextContent)))
                .Where(tag => tag.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(8)
                .ToList();

            cards.Add(new Card(
                slug,
                title,
                company.Length > 0 ? company : JobDedupe.UnlistedCompany,
                location,
                url,
                deadline,
                tags));
        }

        return cards
            .GroupBy(card => card.Url, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
    }

    internal static (string? Deadline, string? Location) ParseMeta(string? meta)
    {
        if (string.IsNullOrWhiteSpace(meta))
        {
            return (null, null);
        }

        var cleaned = Clean(meta);
        var separator = cleaned.IndexOf('·');

        if (separator < 0)
        {
            separator = cleaned.IndexOf('•');
        }

        var deadlinePart = separator >= 0 ? cleaned[..separator].Trim() : cleaned;
        var location = separator >= 0 ? cleaned[(separator + 1)..].Trim() : string.Empty;

        var deadlineMatch = DeadlinePattern().Match(deadlinePart);
        var deadline = deadlineMatch.Success ? deadlineMatch.Value : null;

        if (location.Length == 0 && !DeadlinePattern().IsMatch(cleaned))
        {
            location = cleaned;
        }

        return (deadline, location.Length > 0 ? location : null);
    }

    internal static DateTimeOffset? ParseWpDate(string? dateGmt, string? localDate)
    {
        if (!string.IsNullOrWhiteSpace(dateGmt)
            && DateTimeOffset.TryParse(
                dateGmt.Trim(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var utc))
        {
            return utc;
        }

        return SerbiaTime.ParseLocalOrOffset(localDate);
    }

    internal static DateTimeOffset? ResolveDeadline(
        string? deadline,
        DateTimeOffset? postedAt,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(deadline))
        {
            return null;
        }

        var match = DeadlineDigits().Match(deadline);

        if (!match.Success
            || !int.TryParse(match.Groups["day"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var day)
            || !int.TryParse(match.Groups["month"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var month))
        {
            return null;
        }

        int? explicitYear = null;

        if (match.Groups["year"].Success
            && int.TryParse(match.Groups["year"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var yearValue))
        {
            explicitYear = yearValue < 100 ? 2000 + yearValue : yearValue;
        }

        var baseYear = explicitYear
            ?? (postedAt is not null
                ? TimeZoneInfo.ConvertTime(postedAt.Value, SerbiaTime.Zone).Year
                : TimeZoneInfo.ConvertTime(now, SerbiaTime.Zone).Year);
        var attempts = explicitYear is not null ? 1 : 2;

        for (var attempt = 0; attempt < attempts; attempt += 1)
        {
            try
            {
                var candidate = SerbiaTime.AtLocal(baseYear + attempt, month, day, endOfDay: true);
                var reference = postedAt ?? now;

                if (candidate >= reference.AddDays(-1))
                {
                    return candidate;
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        return null;
    }

    private static JobPosting Map(StartitJob job)
    {
        var id = job.PostId is not null
            ? job.PostId.Value.ToString(CultureInfo.InvariantCulture)
            : job.Slug;

        return new JobPosting
        {
            Id = $"startit:{id}",
            Title = job.Title,
            Company = job.Company,
            Location = job.Location,
            WorkMode = job.WorkMode,
            Url = job.Url,
            SourceId = "startit",
            SourceLabel = "Startit",
            PostedAt = job.PostedAt,
            ValidThrough = job.ValidThrough,
            Tags = job.Tags,
            Seniority = SeniorityClassifier.Detect(job.Title)
        };
    }

    private static string FormatTag(string value)
    {
        if (value.Equals("c-sharp", StringComparison.OrdinalIgnoreCase))
        {
            return "C#";
        }

        if (value.Equals("c", StringComparison.OrdinalIgnoreCase))
        {
            return "C";
        }

        return Regex.Replace(value, @"[-_]+", " ").Trim();
    }

    private static string NormalizeLink(string url)
    {
        var trimmed = url.Trim();

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return $"{uri.Host}{uri.AbsolutePath.TrimEnd('/')}".ToLowerInvariant();
        }

        return trimmed.TrimEnd('/').ToLowerInvariant();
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
            : Regex.Replace(value, @"\s+", " ").Trim();

    [GeneratedRegex(@"do\s+\d{1,2}/\d{1,2}(?:/\d{2,4})?", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DeadlinePattern();

    [GeneratedRegex(@"do\s+(?<day>\d{1,2})/(?<month>\d{1,2})(?:/(?<year>\d{2,4}))?", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DeadlineDigits();

    internal sealed record PostDate(long? PostId, DateTimeOffset PostedAt);

    internal sealed record Card(
        string Slug,
        string Title,
        string Company,
        string? Location,
        string Url,
        string? Deadline,
        IReadOnlyList<string> Tags);

    private sealed record StartitJob(
        long? PostId,
        string Slug,
        string Title,
        string Company,
        string? Location,
        string? WorkMode,
        string Url,
        DateTimeOffset? PostedAt,
        DateTimeOffset? ValidThrough,
        IReadOnlyList<string> Tags);
}
