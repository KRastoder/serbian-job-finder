using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Microsoft.Extensions.Caching.Memory;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

public sealed class HelloWorldSource : IJobSource, IFreshJobSource
{
    public string Id => "helloworld";

    public string Label => "HelloWorld";

    private const string BaseUrl = "https://www.helloworld.rs";
    private const int DetailLimit = 24;
    private const int FreshDetailLimit = 12;
    private static readonly TimeSpan ListingTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan FreshListingTtl = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan DetailTtl = TimeSpan.FromHours(12);
    private static readonly SemaphoreSlim ListingGate = new(4);
    private static readonly SemaphoreSlim DetailGate = new(10);
    private static readonly Regex DeadlinePattern = new(@"\b(\d{2})\.(\d{2})\.(\d{4})\.");

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ILogger<HelloWorldSource> _logger;

    public HelloWorldSource(
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ILogger<HelloWorldSource> logger)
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
            var listingTasks = role.HelloWorldCategories.Select(async category =>
            {
                try
                {
                    return await GetCardsAsync(category, fresh, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    _logger.LogWarning(exception, "HelloWorld category {Category} failed", category);
                    return new List<Card>();
                }
            });

            var listings = await Task.WhenAll(listingTasks);
            var allCards = listings
                .SelectMany(cards => cards)
                .GroupBy(card => card.NumericId)
                .Select(group => group.First())
                .ToList();

            if (allCards.Count == 0)
            {
                return SourceFetchResult.Empty(error: "HelloWorld nije vratio čitljive oglase.");
            }

            // The category pages are already sorted by posting time, so keep
            // that order instead of trusting numeric IDs to be chronological.
            var selected = allCards
                .Where(card => TechRelevance.IsTech(card.Title))
                .Where(card => role.Matches(card.Title))
                .Take(fresh ? FreshDetailLimit : DetailLimit)
                .ToList();

            if (selected.Count == 0)
            {
                return SourceFetchResult.Empty();
            }

            var detailTasks = selected.Select(async card =>
            {
                await DetailGate.WaitAsync(cancellationToken);

                try
                {
                    var detail = await GetDetailAsync(card, cancellationToken);
                    return Map(card, detail);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    _logger.LogDebug(exception, "HelloWorld detail failed for {Url}", card.Url);
                    return Map(card, null);
                }
                finally
                {
                    DetailGate.Release();
                }
            });

            var jobs = await Task.WhenAll(detailTasks);
            return new SourceFetchResult(jobs);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "HelloWorld fetch failed");
            return SourceFetchResult.Empty(error: "HelloWorld trenutno nije dostupan.");
        }
    }

    private async Task<IReadOnlyList<Card>> GetCardsAsync(
        string category,
        bool fresh,
        CancellationToken cancellationToken)
    {
        var cacheKey = fresh ? $"hw:fresh-list:{category}" : $"hw:list:{category}";

        if (_cache.TryGetValue(cacheKey, out List<Card>? cached) && cached is not null)
        {
            return cached;
        }

        // Limit concurrent listing requests so a cold role search does not
        // burst HelloWorld and trigger throttling.
        await ListingGate.WaitAsync(cancellationToken);

        try
        {
            if (_cache.TryGetValue(cacheKey, out cached) && cached is not null)
            {
                return cached;
            }

            var url = $"{BaseUrl}/oglasi-za-posao/{category}?sort=p_vreme_postavljanja_sort";
            var html = await GetStringAsync(url, cancellationToken, timeoutSeconds: 5);
            var cards = ParseCards(html);

            _cache.Set(cacheKey, cards, fresh ? FreshListingTtl : ListingTtl);
            return cards;
        }
        finally
        {
            ListingGate.Release();
        }
    }

    private async Task<string> GetStringAsync(
        string url,
        CancellationToken cancellationToken,
        int timeoutSeconds)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        var client = _httpClientFactory.CreateClient("jobs");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Referrer = new Uri($"{BaseUrl}/");

        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            timeout.Token);

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(timeout.Token);
    }

    private static List<Card> ParseCards(string html)
    {
        var document = new HtmlParser().ParseDocument(html);
        var cards = new List<Card>();

        foreach (var anchor in document.QuerySelectorAll("a.__ga4_job_title[data-job-id]"))
        {
            var href = anchor.GetAttribute("href");
            var jobId = anchor.GetAttribute("data-job-id");
            var title = Clean(anchor.TextContent);

            if (string.IsNullOrWhiteSpace(href)
                || string.IsNullOrWhiteSpace(title)
                || !long.TryParse(jobId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericId)
                || !href.Contains("/posao/", StringComparison.Ordinal))
            {
                continue;
            }

            var container = FindCard(anchor);

            // The company name sits in the <h4> of the same title block. Some
            // cards omit the class on that link, so never rely on the class.
            var titleBlock = anchor.ParentElement?.ParentElement;
            var company = Clean(
                titleBlock?.QuerySelector("h4")?.TextContent
                ?? container?.QuerySelector("h4")?.TextContent);

            if (string.IsNullOrWhiteSpace(company))
            {
                // Fallback for cards without a company link: the slug is
                // /posao/{title}/{company}/{id}.
                var segments = href.Split('/', StringSplitOptions.RemoveEmptyEntries);

                if (segments.Length >= 4)
                {
                    company = Clean(segments[^2].Replace('-', ' ').Replace('+', ' '));
                }
            }

            var locationText = Clean(container?
                .QuerySelector("i.las.la-map-marker")?
                .NextElementSibling?
                .TextContent);

            if (string.IsNullOrWhiteSpace(locationText))
            {
                locationText = container?
                    .QuerySelectorAll("p.text-sm.font-semibold")
                    .Select(element => Clean(element.TextContent))
                    .FirstOrDefault(text => text.Length > 0
                        && !DeadlinePattern.IsMatch(text)
                        && !text.Contains("intervju", StringComparison.OrdinalIgnoreCase));
            }

            var (location, workMode) = ParseLocation(locationText);
            var cardText = Clean(container?.TextContent);
            var validThrough = ParseDeadline(cardText);

            var tags = container?
                .QuerySelectorAll("a.__ga4_job_tech_tag")
                .Select(tag => Clean(tag.TextContent))
                .Where(tag => tag.Length is > 1 and < 28)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(6)
                .ToList() ?? [];

            Uri fullUri;
            try
            {
                fullUri = new Uri(new Uri(BaseUrl), href);
            }
            catch (UriFormatException)
            {
                continue;
            }

            cards.Add(new Card(
                numericId,
                title,
                string.IsNullOrWhiteSpace(company) ? JobDedupe.UnlistedCompany : company,
                location,
                workMode,
                fullUri.GetLeftPart(UriPartial.Path),
                validThrough,
                tags));
        }

        return cards
            .GroupBy(card => card.NumericId)
            .Select(group => group.First())
            .ToList();
    }

    private async Task<JobDetail?> GetDetailAsync(Card card, CancellationToken cancellationToken)
    {
        var cacheKey = $"hw:detail:{card.NumericId}";

        if (_cache.TryGetValue(cacheKey, out JobDetail? cached))
        {
            return cached;
        }

        var html = await GetStringAsync(card.Url, cancellationToken, timeoutSeconds: 6);
        var detail = ParseDetail(html);

        _cache.Set(cacheKey, detail, DetailTtl);
        return detail;
    }

    private static JobDetail? ParseDetail(string html)
    {
        var document = new HtmlParser().ParseDocument(html);

        foreach (var script in document.QuerySelectorAll("script[type='application/ld+json']"))
        {
            try
            {
                using var json = JsonDocument.Parse(script.TextContent);
                var detail = TryReadJobPosting(json.RootElement);

                if (detail is not null)
                {
                    return detail;
                }
            }
            catch (JsonException)
            {
                // Some pages contain additional, non-JSON script blocks.
            }
        }

        var fallback = Regex.Match(html, @"""datePosted""\s*:\s*""(?<date>[^""]+)""");

        return fallback.Success
            ? new JobDetail(ParseDate(fallback.Groups["date"].Value), null, null)
            : null;
    }

    private static JobDetail? TryReadJobPosting(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var nested = TryReadJobPosting(item);

                if (nested is not null)
                {
                    return nested;
                }
            }

            return null;
        }

        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty("@type", out var type))
        {
            return null;
        }

        var isJobPosting = type.ValueKind switch
        {
            JsonValueKind.String => type.GetString() == "JobPosting",
            JsonValueKind.Array => type.EnumerateArray()
                .Any(item => item.ValueKind == JsonValueKind.String && item.GetString() == "JobPosting"),
            _ => false
        };

        if (!isJobPosting)
        {
            return null;
        }

        var postedAt = ParseDate(GetString(element, "datePosted"));
        var validThrough = ParseDate(GetString(element, "validThrough"));
        var workMode = GetString(element, "jobLocationType")?.Contains("TELECOMMUTE", StringComparison.OrdinalIgnoreCase) == true
            ? "Remote"
            : null;

        return new JobDetail(postedAt, validThrough, workMode);
    }

    private static JobPosting Map(Card card, JobDetail? detail)
    {
        return new JobPosting
        {
            Id = $"hw:{card.NumericId}",
            Title = card.Title,
            Company = card.Company,
            Location = card.Location,
            WorkMode = detail?.WorkMode ?? card.WorkMode,
            Url = card.Url,
            SourceId = "helloworld",
            SourceLabel = "HelloWorld",
            PostedAt = detail?.PostedAt,
            ValidThrough = detail?.ValidThrough ?? card.ValidThrough,
            Tags = card.Tags,
            Seniority = SeniorityClassifier.Detect(card.Title)
        };
    }

    private static IElement? FindCard(IElement anchor)
    {
        var current = anchor.ParentElement;

        while (current is not null)
        {
            if (current.ClassList.Contains("relative")
                && current.ClassList.Contains("rounded-lg")
                && current.ClassList.Contains("overflow-hidden"))
            {
                return current;
            }

            current = current.ParentElement;
        }

        return null;
    }

    private static (string? Location, string? WorkMode) ParseLocation(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return (null, null);
        }

        var parts = value.Split('|', 2, StringSplitOptions.TrimEntries);

        if (parts.Length == 1)
        {
            var onlyMode = MapWorkMode(parts[0]);

            return onlyMode is "Remote" or "Hybrid" or "On-site"
                ? (null, onlyMode)
                : (Clean(parts[0]), null);
        }

        var segments = parts[0]
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var location = segments.Length == 0 ? null : string.Join(", ", segments);
        return (location, MapWorkMode(parts[1]));
    }

    private static string? MapWorkMode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = SerbianText.Fold(value);

        if (normalized.Contains("kuce") || normalized.Contains("remote") || normalized.Contains("daljinski"))
        {
            return "Remote";
        }

        if (normalized.Contains("hibrid") || normalized.Contains("hybrid"))
        {
            return "Hybrid";
        }

        if (normalized.Contains("kancelarij") || normalized.Contains("lokacij") || normalized.Contains("office"))
        {
            return "On-site";
        }

        return Clean(value);
    }

    private static DateTimeOffset? ParseDeadline(string text)
    {
        var match = DeadlinePattern.Match(text);

        if (!match.Success
            || !int.TryParse(match.Groups[1].Value, out var day)
            || !int.TryParse(match.Groups[2].Value, out var month)
            || !int.TryParse(match.Groups[3].Value, out var year))
        {
            return null;
        }

        try
        {
            return new DateTimeOffset(year, month, day, 23, 59, 0, TimeSpan.FromHours(1));
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static DateTimeOffset? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            return parsed;
        }

        if (DateTime.TryParseExact(
                value,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var dateOnly))
        {
            return new DateTimeOffset(dateOnly, TimeSpan.Zero);
        }

        return null;
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static string Clean(string? value) =>
        Regex.Replace(value ?? string.Empty, @"\s+", " ").Trim();

    private sealed record Card(
        long NumericId,
        string Title,
        string Company,
        string? Location,
        string? WorkMode,
        string Url,
        DateTimeOffset? ValidThrough,
        IReadOnlyList<string> Tags);

    private sealed record JobDetail(
        DateTimeOffset? PostedAt,
        DateTimeOffset? ValidThrough,
        string? WorkMode);
}
