using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Microsoft.Extensions.Caching.Memory;
using SerbianJobFinder.Formatting;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

public sealed partial class HelloWorldSource : IJobSource, IFreshJobSource
{
    public string Id => "helloworld";

    public string Label => "HelloWorld";

    private const string BaseUrl = "https://www.helloworld.rs";
    private const string RssUrl = BaseUrl + "/rss/";
    private const int DetailLimit = 24;
    private const int FreshDetailLimit = 12;
    private const int MaxCategoryPages = 3;
    private const int MaxExtraListingPages = 4;
    private static readonly TimeSpan ListingTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan FreshListingTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RssTtl = TimeSpan.FromSeconds(60);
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
            var rssTask = fresh
                ? SafeGetRssAsync(cancellationToken)
                : Task.FromResult<List<Card>>([]);

            var listingTask = LoadListingCardsAsync(role, fresh, cancellationToken);
            await Task.WhenAll(rssTask, listingTask);

            var listingById = listingTask.Result
                .GroupBy(card => card.NumericId)
                .ToDictionary(group => group.Key, group => group.First());
            var cards = new List<Card>();
            var seen = new HashSet<long>();

            // RSS gives the freshest cards real pubDate values; enrich them
            // with the listing-page metadata instead of dropping either copy.
            foreach (var rssCard in rssTask.Result)
            {
                if (!seen.Add(rssCard.NumericId))
                {
                    continue;
                }

                cards.Add(listingById.TryGetValue(rssCard.NumericId, out var listing)
                    ? Merge(listing, rssCard)
                    : rssCard);
            }

            foreach (var listing in listingTask.Result)
            {
                if (seen.Add(listing.NumericId))
                {
                    cards.Add(listing);
                }
            }

            if (cards.Count == 0)
            {
                return SourceFetchResult.Empty(error: "HelloWorld nije vratio čitljive oglase.");
            }

            var selected = cards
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

    /// <summary>
    /// Loads category listing pages. Page one of every role category is fetched
    /// first; further pages are requested only while fewer than the detail
    /// budget of relevant cards has been collected, so wide roles do not pay
    /// for extra page downloads.
    /// </summary>
    private async Task<List<Card>> LoadListingCardsAsync(
        JobRole role,
        bool fresh,
        CancellationToken cancellationToken)
    {
        var categories = role.HelloWorldCategories;
        var lanes = categories
            .Select(category => new CategoryLane(category))
            .ToList();

        var firstPages = lanes.Select(async lane =>
        {
            var page = await SafeGetPageAsync(lane, pageNumber: 1, fresh, cancellationToken);
            lane.Apply(page, pageNumber: 1);
        });

        await Task.WhenAll(firstPages);

        var extraPages = 0;
        var maxCategoryPages = fresh ? 1 : MaxCategoryPages;
        var target = fresh ? FreshDetailLimit : DetailLimit;

        while (!fresh
            && extraPages < MaxExtraListingPages
            && CountEligible(CombineLanes(lanes), role) < target)
        {
            var next = lanes
                .Where(lane => lane.NextUrl is not null && lane.PagesLoaded < maxCategoryPages)
                .OrderBy(lane => lane.PagesLoaded)
                .Take(MaxExtraListingPages - extraPages)
                .ToList();

            if (next.Count == 0)
            {
                break;
            }

            var round = next.Select(async lane =>
            {
                var nextPageNumber = lane.PagesLoaded + 1;
                var page = await SafeGetPageAsync(lane, nextPageNumber, fresh, cancellationToken);
                lane.Apply(page, nextPageNumber);
            });

            await Task.WhenAll(round);
            extraPages += next.Count;
        }

        return CombineLanes(lanes);
    }

    private static int CountEligible(List<Card> cards, JobRole role) =>
        cards.Count(card => TechRelevance.IsTech(card.Title) && role.Matches(card.Title));

    private static Card Merge(Card listing, Card rss) => listing with
    {
        Company = listing.Company == JobDedupe.UnlistedCompany
            && rss.Company != JobDedupe.UnlistedCompany
                ? rss.Company
                : listing.Company,
        Location = listing.Location ?? rss.Location,
        WorkMode = listing.WorkMode ?? rss.WorkMode,
        PostedAt = listing.PostedAt ?? rss.PostedAt,
        ValidThrough = listing.ValidThrough ?? rss.ValidThrough,
        SalaryText = listing.SalaryText ?? rss.SalaryText,
        Tags = listing.Tags.Count > 0 ? listing.Tags : rss.Tags
    };

    private static List<Card> CombineLanes(IReadOnlyList<CategoryLane> lanes)
    {
        // Round-robin across categories so one high-volume category cannot
        // fill the whole detail budget with its own (possibly older) cards.
        var cards = new List<Card>();
        var seen = new HashSet<long>();
        var max = lanes.Count == 0 ? 0 : lanes.Max(lane => lane.Cards.Count);

        for (var index = 0; index < max; index += 1)
        {
            foreach (var lane in lanes)
            {
                if (index < lane.Cards.Count && seen.Add(lane.Cards[index].NumericId))
                {
                    cards.Add(lane.Cards[index]);
                }
            }
        }

        return cards;
    }

    private async Task<PageResult> SafeGetPageAsync(
        CategoryLane lane,
        int pageNumber,
        bool fresh,
        CancellationToken cancellationToken)
    {
        try
        {
            var url = pageNumber == 1
                ? $"{BaseUrl}/oglasi-za-posao/{lane.Category}?sort=p_vreme_postavljanja_sort"
                : lane.NextUrl;

            if (string.IsNullOrWhiteSpace(url))
            {
                return PageResult.Empty;
            }

            return await GetPageAsync(lane.Category, pageNumber, url, fresh, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "HelloWorld category {Category} page {Page} failed", lane.Category, pageNumber);
            return PageResult.Empty;
        }
    }

    private async Task<PageResult> GetPageAsync(
        string category,
        int pageNumber,
        string url,
        bool fresh,
        CancellationToken cancellationToken)
    {
        // Page one gets a semantic cache key; later pages use their URL so the
        // cat/tag parameters contained in the next-link stay part of the key.
        var cacheKey = pageNumber == 1
            ? $"hw:{(fresh ? "fresh-list" : "list")}:{category}"
            : $"hw:{(fresh ? "fresh-page" : "page")}:{category}:{pageNumber}:{url}";

        if (_cache.TryGetValue(cacheKey, out PageResult? cached) && cached is not null)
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

            var html = await GetStringAsync(url, cancellationToken, timeoutSeconds: 5);
            var page = new PageResult(ParseCards(html), ParseNextPageUrl(html));

            _cache.Set(cacheKey, page, fresh ? FreshListingTtl : ListingTtl);
            return page;
        }
        finally
        {
            ListingGate.Release();
        }
    }

    private async Task<List<Card>> SafeGetRssAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_cache.TryGetValue("hw:rss:v1", out List<Card>? cached) && cached is not null)
            {
                return cached;
            }

            var xml = await GetStringAsync(RssUrl, cancellationToken, timeoutSeconds: 5);
            var cards = ParseRss(xml);

            if (cards.Count > 0)
            {
                _cache.Set("hw:rss:v1", cards, RssTtl);
            }

            return cards;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "HelloWorld RSS failed");
            return [];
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

    internal static string? ParseNextPageUrl(string html)
    {
        var document = new HtmlParser().ParseDocument(html);

        foreach (var link in document.QuerySelectorAll("link[rel='next'][href], a[rel='next'][href]"))
        {
            var value = WebUtility.HtmlDecode(link.GetAttribute("href") ?? string.Empty).Trim();

            if (Uri.TryCreate(new Uri(BaseUrl), value, out var uri)
                && uri.Host.Equals("www.helloworld.rs", StringComparison.OrdinalIgnoreCase)
                && uri.AbsolutePath.StartsWith("/oglasi-za-posao/", StringComparison.OrdinalIgnoreCase))
            {
                return uri.ToString();
            }
        }

        return null;
    }

    internal static List<Card> ParseCards(string html)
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
            var salaryText = FindSalaryText(container);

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

            if (!SourceHost.IsAllowed(fullUri, "helloworld.rs"))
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
                PostedAt: null,
                validThrough,
                salaryText,
                tags));
        }

        return cards
            .GroupBy(card => card.NumericId)
            .Select(group => group.First())
            .ToList();
    }

    internal static List<Card> ParseRss(string xml)
    {
        XDocument document;

        try
        {
            document = XDocument.Parse(xml);
        }
        catch (System.Xml.XmlException)
        {
            return [];
        }

        var cards = new List<Card>();

        foreach (var item in document.Descendants("item"))
        {
            var title = Clean((string?)item.Element("title"));
            var link = Clean((string?)item.Element("link"));
            var description = Clean((string?)item.Element("description"));
            var postedAt = SerbiaTime.ParseRssDate((string?)item.Element("pubDate"));

            if (title.Length == 0
                || link.Length == 0
                || postedAt is null
                || !Uri.TryCreate(link, UriKind.Absolute, out var uri)
                || !SourceHost.IsAllowed(uri, "helloworld.rs")
                || !uri.AbsolutePath.Contains("/posao/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

            if (segments.Length == 0
                || !long.TryParse(segments[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericId))
            {
                continue;
            }

            var company = description;
            var separator = description.IndexOf(" -", StringComparison.Ordinal);

            if (separator >= 0)
            {
                company = description[..separator].Trim();
            }

            if (company.Length == 0)
            {
                company = segments.Length >= 2
                    ? Clean(segments[^2].Replace('-', ' ').Replace('+', ' '))
                    : JobDedupe.UnlistedCompany;
            }

            cards.Add(new Card(
                numericId,
                title,
                company,
                Location: null,
                WorkMode: null,
                Url: uri.GetLeftPart(UriPartial.Path),
                PostedAt: postedAt,
                ValidThrough: null,
                SalaryText: null,
                Tags: []));
        }

        return cards
            .GroupBy(card => card.NumericId)
            .Select(group => group.First())
            .OrderByDescending(card => card.PostedAt ?? DateTimeOffset.MinValue)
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

    internal static JobDetail? ParseDetail(string html)
    {
        var document = new HtmlParser().ParseDocument(html);
        var detailLocation = ParseDetailLocation(document);
        var detailWorkMode = ParseLocation(detailLocation).WorkMode;

        foreach (var script in document.QuerySelectorAll("script[type='application/ld+json']"))
        {
            try
            {
                using var json = JsonDocument.Parse(script.TextContent);
                var detail = TryReadJobPosting(json.RootElement);

                if (detail is not null)
                {
                    return detail with
                    {
                        PostedAt = detail.PostedAt ?? ParseFallbackPostedAt(html),
                        Location = detail.Location ?? detailLocation,
                        SalaryText = detail.SalaryText ?? FindSalaryText(document),
                        WorkMode = detail.WorkMode ?? detailWorkMode
                    };
                }
            }
            catch (JsonException)
            {
                // Some pages contain additional, non-JSON script blocks.
            }
        }

        var postedAt = ParseFallbackPostedAt(html);

        return postedAt is null
            ? null
            : new JobDetail(
                postedAt,
                ValidThrough: null,
                WorkMode: detailWorkMode,
                Location: detailLocation,
                SalaryText: FindSalaryText(document),
                Salary: null,
                Company: null);
    }

    private static DateTimeOffset? ParseFallbackPostedAt(string html)
    {
        var fallback = Regex.Match(html, @"""datePosted""\s*:\s*""(?<date>[^""]+)""");
        return fallback.Success ? SerbiaTime.ParseLocalOrOffset(fallback.Groups["date"].Value) : null;
    }

    private static string? ParseDetailLocation(IDocument document)
    {
        var text = Clean(document.QuerySelector("i.las.la-map-marker")?.NextElementSibling?.TextContent);

        if (text.Length > 0)
        {
            return text;
        }

        return document.QuerySelectorAll("p.text-sm.font-semibold")
            .Select(element => Clean(element.TextContent))
            .FirstOrDefault(value => value.Length > 0
                && !DeadlinePattern.IsMatch(value)
                && !value.Contains("intervju", StringComparison.OrdinalIgnoreCase));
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

        var postedAt = SerbiaTime.ParseLocalOrOffset(GetString(element, "datePosted"));
        var validThrough = SerbiaTime.ParseLocalOrOffset(GetString(element, "validThrough"));
        var workMode = GetString(element, "jobLocationType")?.Contains("TELECOMMUTE", StringComparison.OrdinalIgnoreCase) == true
            ? "Remote"
            : null;
        var salary = ReadSalary(element);
        var company = element.TryGetProperty("hiringOrganization", out var org)
            && org.ValueKind == JsonValueKind.Object
                ? Clean(GetString(org, "name"))
                : string.Empty;

        return new JobDetail(
            postedAt,
            validThrough,
            workMode,
            Location: null,
            SalaryText: null,
            salary,
            company.Length > 0 ? company : null);
    }

    internal static SalaryAmount? ReadSalary(JsonElement element)
    {
        if (!element.TryGetProperty("baseSalary", out var baseSalary)
            || baseSalary.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var currency = Clean(GetString(baseSalary, "currency"));

        if (currency.Length == 0)
        {
            currency = Clean(GetString(element, "salaryCurrency"));
        }

        if (!baseSalary.TryGetProperty("value", out var value))
        {
            return null;
        }

        decimal? min = null;
        decimal? max = null;
        string? unit = null;

        if (value.ValueKind == JsonValueKind.Object)
        {
            min = ReadDecimal(value, "minValue");
            max = ReadDecimal(value, "maxValue");
            unit = Clean(GetString(value, "unitText"));

            if (min is null && max is null)
            {
                min = ReadDecimal(value, "value");
            }
        }
        else
        {
            min = ReadDecimalValue(value);
            max = min;
        }

        if (min is null && max is null)
        {
            return null;
        }

        // HelloWorld publishes salary values in cents/minor units in JSON-LD.
        if (min is not null)
        {
            min /= 100m;
        }

        if (max is not null)
        {
            max /= 100m;
        }

        return new SalaryAmount(
            min,
            max,
            currency.Length > 0 ? currency : null,
            unit is { Length: > 0 } ? unit : null);
    }

    private static decimal? ReadDecimal(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) ? ReadDecimalValue(value) : null;
    }

    private static decimal? ReadDecimalValue(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
            JsonValueKind.String => decimal.TryParse(
                value.GetString(),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out var parsed)
                    ? parsed
                    : null,
            _ => null
        };
    }

    internal static SalaryAmount? TryParseSalaryText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var match = SalaryTextPattern().Match(Clean(raw));

        if (!match.Success)
        {
            return null;
        }

        var min = ParseLocalAmount(match.Groups["min"].Value);
        var max = match.Groups["max"].Success
            ? ParseLocalAmount(match.Groups["max"].Value)
            : min;

        if (min is null && max is null)
        {
            return null;
        }

        var qualifier = match.Groups["qual"].Success ? match.Groups["qual"].Value : null;

        return new SalaryAmount(
            min,
            max,
            match.Groups["currency"].Value.ToUpperInvariant(),
            match.Groups["period"].Success ? match.Groups["period"].Value : "month",
            qualifier);
    }

    private static decimal? ParseLocalAmount(string value)
    {
        var cleaned = value.Replace(".", string.Empty).Replace(',', '.');

        return decimal.TryParse(
            cleaned,
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out var amount)
                ? amount
                : null;
    }

    private static string? FindSalaryText(IParentNode? container)
    {
        var icon = container?.QuerySelector("i.las.la-coins");

        if (icon is not null)
        {
            var text = Clean(icon.NextElementSibling?.TextContent);

            if (text.Length > 0)
            {
                return text;
            }

            text = Clean(icon.ParentElement?.TextContent);

            if (text.Length > 0)
            {
                return text;
            }
        }

        return null;
    }

    internal static JobPosting Map(Card card, JobDetail? detail)
    {
        var location = card.Location ?? detail?.Location;
        var workMode = detail?.WorkMode
            ?? card.WorkMode
            ?? ParseLocation(detail?.Location ?? card.Location).WorkMode
            ?? WorkModeCatalog.DetectFromText(location);

        var salary = MapSalary(detail, card.SalaryText);

        return new JobPosting
        {
            Id = $"hw:{card.NumericId}",
            Title = card.Title,
            Company = card.Company == JobDedupe.UnlistedCompany && !string.IsNullOrWhiteSpace(detail?.Company)
                ? detail!.Company
                : card.Company,
            Location = location,
            WorkMode = workMode,
            Url = card.Url,
            SourceId = "helloworld",
            SourceLabel = "HelloWorld",
            PostedAt = detail?.PostedAt ?? card.PostedAt,
            ValidThrough = detail?.ValidThrough ?? card.ValidThrough,
            Salary = salary,
            Tags = card.Tags,
            Seniority = SeniorityClassifier.Detect(card.Title)
        };
    }

    private static string? MapSalary(JobDetail? detail, string? cardSalaryText)
    {
        var rawText = detail?.SalaryText ?? cardSalaryText;
        var rawParsed = TryParseSalaryText(rawText) ?? TryParseSalaryText(cardSalaryText);
        var structured = detail?.Salary;

        if (structured is not null)
        {
            var qualifier = rawParsed?.Qualifier;
            var formatted = SalaryFormatter.FormatRange(
                structured.Min,
                structured.Max,
                structured.Currency,
                structured.Period,
                qualifier);

            if (formatted is not null)
            {
                return formatted;
            }
        }

        if (rawParsed is not null)
        {
            var formatted = SalaryFormatter.FormatRange(
                rawParsed.Min,
                rawParsed.Max,
                rawParsed.Currency,
                rawParsed.Period,
                rawParsed.Qualifier);

            if (formatted is not null)
            {
                return formatted;
            }
        }

        return SalaryFormatter.NormalizeOrRaw(rawText ?? cardSalaryText);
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

    internal static (string? Location, string? WorkMode) ParseLocation(string? value)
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

    internal static DateTimeOffset? ParseDeadline(string text)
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
            return SerbiaTime.AtLocal(year, month, day, endOfDay: true);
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

    private static string Clean(string? value) =>
        Regex.Replace(value ?? string.Empty, @"\s+", " ").Trim();

    [GeneratedRegex(
        @"^(?<min>\d[\d.,]*)(?:\s*(?:-|–|—|do|to)\s*(?<max>\d[\d.,]*))?\s*(?<currency>RSD|EUR|USD|GBP)\s*(?:/\s*(?<period>[A-Za-z]+))?\s*(?:\((?<qual>neto?|bruto|gross|net)\))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SalaryTextPattern();

    internal sealed record Card(
        long NumericId,
        string Title,
        string Company,
        string? Location,
        string? WorkMode,
        string Url,
        DateTimeOffset? PostedAt,
        DateTimeOffset? ValidThrough,
        string? SalaryText,
        IReadOnlyList<string> Tags);

    internal sealed record SalaryAmount(
        decimal? Min,
        decimal? Max,
        string? Currency,
        string? Period,
        string? Qualifier = null);

    internal sealed record JobDetail(
        DateTimeOffset? PostedAt,
        DateTimeOffset? ValidThrough,
        string? WorkMode,
        string? Location,
        string? SalaryText,
        SalaryAmount? Salary,
        string? Company);

    private sealed record PageResult(
        List<Card> Cards,
        string? NextUrl)
    {
        public static readonly PageResult Empty = new([], null);
    }

    private sealed class CategoryLane
    {
        public CategoryLane(string category)
        {
            Category = category;
        }

        public string Category { get; }

        public List<Card> Cards { get; } = [];

        public string? NextUrl { get; private set; }

        public int PagesLoaded { get; private set; }

        public void Apply(PageResult page, int pageNumber)
        {
            if (page.Cards.Count > 0)
            {
                Cards.AddRange(page.Cards);
            }

            NextUrl = page.NextUrl;
            PagesLoaded = pageNumber;
        }
    }
}
