using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;
using SerbianJobFinder.Services;
using Xunit;

namespace WebApplication1.Tests;

public sealed class HelloWorldSourceTests
{
    private const string ListingHtml = """
        <section>
          <div class="relative rounded-lg overflow-hidden">
            <div>
              <h3><a class="__ga4_job_title" data-job-id="771940" href="/posao/Senior-ArcFM-Developer/GridMod-d.o.o/771940?sort=p_vreme_postavljanja_sort&amp;cat=281">Senior ArcFM Developer &amp; Configuration Expert</a></h3>
              <h4><a>GridMod d.o.o.</a></h4>
            </div>
            <div>
              <i class="las la-map-marker text-lg leading-none"></i>
              <p class="text-sm font-semibold">Rad od kuće</p>
              <i class="las la-clock text-lg leading-none"></i>
              <p class="text-sm font-semibold">17.01.2027.</p>
            </div>
            <div>
              <i class="las la-coins"></i>
              <span>500.000,00 - 800.000,00 RSD (net)</span>
            </div>
            <a class="__ga4_job_tech_tag">SQL</a>
            <a class="__ga4_job_tech_tag">Python</a>
          </div>
          <div class="relative rounded-lg overflow-hidden">
            <h3><a class="__ga4_job_title" data-job-id="771941" href="/posao/Backend-Engineer/Acme/771941">Backend Engineer</a></h3>
            <h4>Acme</h4>
            <div>
              <i class="las la-map-marker"></i>
              <p class="text-sm font-semibold">Novi Sad | Hibrid</p>
            </div>
            <a class="__ga4_job_tech_tag">C#</a>
          </div>
          <div class="relative rounded-lg overflow-hidden">
            <h3><a class="__ga4_job_title" data-job-id="771940" href="/posao/Senior-ArcFM-Developer/GridMod-d.o.o/771940">Duplicate Card</a></h3>
            <h4>Duplicate</h4>
          </div>
          <div class="relative rounded-lg overflow-hidden">
            <h3><a class="__ga4_job_title" data-job-id="771942" href="/other/Invalid/NoSlash">Broken Link</a></h3>
            <h4>Broken</h4>
          </div>
        </section>
        """;

    private const string DetailHtml = """
        <html>
          <head>
            <script type="application/ld+json">
            {
              "@context": "http://schema.org/",
              "@type": "JobPosting",
              "title": "Senior ArcFM Developer & Configuration Expert",
              "datePosted": "2026-12-18",
              "validThrough": "2027-01-18T00:00:00",
              "hiringOrganization": { "@type": "Organization", "name": "GridMod d.o.o." },
              "salaryCurrency": "RSD",
              "baseSalary": {
                "@type": "MonetaryAmount",
                "currency": "RSD",
                "value": { "@type": "QuantitativeValue", "unitText": "MONTH", "minValue": "50000000", "maxValue": "80000000" }
              },
              "jobLocationType": "TELECOMMUTE"
            }
            </script>
          </head>
          <body>
            <div><i class="las la-coins"></i><span>500.000,00 - 800.000,00 RSD (net)</span></div>
          </body>
        </html>
        """;

    [Fact]
    public void ParseNextPageUrl_DecodesNextLinkAndRejectsForeignHosts()
    {
        var html = """
            <head>
              <link rel="next" href="https://www.helloworld.rs/oglasi-za-posao/stranica/30?sort=p_vreme_postavljanja_sort&amp;cat=281&amp;disable_saved_search=0">
            </head>
            """;

        Assert.Equal(
            "https://www.helloworld.rs/oglasi-za-posao/stranica/30?sort=p_vreme_postavljanja_sort&cat=281&disable_saved_search=0",
            HelloWorldSource.ParseNextPageUrl(html));
        Assert.Null(HelloWorldSource.ParseNextPageUrl(
            """<link rel="next" href="https://example.com/oglasi-za-posao/stranica/30">"""));
        Assert.Null(HelloWorldSource.ParseNextPageUrl("<html><body>no next link</body></html>"));
    }

    [Fact]
    public void ParseCards_ReadsListingMetadataAndDeduplicatesById()
    {
        var cards = HelloWorldSource.ParseCards(ListingHtml);

        Assert.Equal(2, cards.Count);

        var first = cards[0];
        Assert.Equal(771940, first.NumericId);
        Assert.Equal("Senior ArcFM Developer & Configuration Expert", first.Title);
        Assert.Equal("GridMod d.o.o.", first.Company);
        Assert.Null(first.Location);
        Assert.Equal("Remote", first.WorkMode);
        Assert.Equal("https://www.helloworld.rs/posao/Senior-ArcFM-Developer/GridMod-d.o.o/771940", first.Url);
        Assert.Equal(new DateTimeOffset(2027, 1, 17, 22, 59, 0, TimeSpan.Zero), first.ValidThrough);
        Assert.Equal("500.000,00 - 800.000,00 RSD (net)", first.SalaryText);
        Assert.Equal(["SQL", "Python"], first.Tags);

        var second = cards[1];
        Assert.Equal(771941, second.NumericId);
        Assert.Equal("Backend Engineer", second.Title);
        Assert.Equal("Acme", second.Company);
        Assert.Equal("Novi Sad", second.Location);
        Assert.Equal("Hybrid", second.WorkMode);
        Assert.Equal(["C#"], second.Tags);
        Assert.Null(second.PostedAt);
    }

    [Fact]
    public void ParseRss_ReadsPubDatesCompaniesAndSkipsForeignLinks()
    {
        var xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <rss version="2.0">
              <channel>
                <item>
                  <title>Billing Data Analyst</title>
                  <link>https://www.helloworld.rs/posao/Billing-Data-Analyst/Ruby-Labs/771876?utm_source=last_jobs&amp;utm_medium=rss</link>
                  <description>Ruby Labs - </description>
                  <pubDate>Fri, 18 Dec 2026 00:00:00 +0100</pubDate>
                </item>
                <item>
                  <title>Senior Backend Engineer</title>
                  <link>https://www.helloworld.rs/posao/Senior-Backend-Engineer/Acme/771875?utm_source=last_jobs</link>
                  <description>Acme d.o.o. - </description>
                  <pubDate>Thu, 17 Dec 2026 00:00:00 +0100</pubDate>
                </item>
                <item>
                  <title>Foreign Job</title>
                  <link>https://example.com/posao/Foreign/1</link>
                  <description>Foreign - </description>
                  <pubDate>Fri, 18 Dec 2026 00:00:00 +0100</pubDate>
                </item>
                <item>
                  <title>No Date</title>
                  <link>https://www.helloworld.rs/posao/No-Date/Acme/771874</link>
                  <description>Acme - </description>
                </item>
              </channel>
            </rss>
            """;

        var cards = HelloWorldSource.ParseRss(xml);

        Assert.Equal(2, cards.Count);
        Assert.Equal(771876, cards[0].NumericId);
        Assert.Equal("Billing Data Analyst", cards[0].Title);
        Assert.Equal("Ruby Labs", cards[0].Company);
        Assert.Equal("https://www.helloworld.rs/posao/Billing-Data-Analyst/Ruby-Labs/771876", cards[0].Url);
        Assert.Equal(new DateTimeOffset(2026, 12, 17, 23, 0, 0, TimeSpan.Zero), cards[0].PostedAt);
        Assert.Equal(771875, cards[1].NumericId);
        Assert.Equal("Acme d.o.o.", cards[1].Company);
        Assert.Equal(TimeSpan.FromHours(24), (cards[0].PostedAt - cards[1].PostedAt)!.Value);
        Assert.Empty(HelloWorldSource.ParseRss("<rss><broken"));
    }

    [Fact]
    public void ParseCards_SkipsForeignAndLookalikeHosts()
    {
        var html = """
            <section>
              <div class="relative rounded-lg overflow-hidden">
                <h3><a class="__ga4_job_title" data-job-id="1" href="https://evilhelloworld.rs/posao/Evil/Acme/1">Evil Job</a></h3>
                <h4>Acme</h4>
              </div>
              <div class="relative rounded-lg overflow-hidden">
                <h3><a class="__ga4_job_title" data-job-id="2" href="https://helloworld.rs.evil.example/posao/Evil/Acme/2">Evil Job 2</a></h3>
                <h4>Acme</h4>
              </div>
              <div class="relative rounded-lg overflow-hidden">
                <h3><a class="__ga4_job_title" data-job-id="3" href="https://helloworld.rs/posao/Good/Acme/3">Good Job</a></h3>
                <h4>Acme</h4>
              </div>
            </section>
            """;

        var card = Assert.Single(HelloWorldSource.ParseCards(html));

        Assert.Equal(3, card.NumericId);
        Assert.Equal("https://helloworld.rs/posao/Good/Acme/3", card.Url);
    }

    [Fact]
    public void ParseRss_RejectsLookalikeHosts()
    {
        var xml = """
            <rss><channel>
              <item>
                <title>Evil</title>
                <link>https://evilhelloworld.rs/posao/Evil/Acme/1</link>
                <description>Acme - </description>
                <pubDate>Fri, 18 Dec 2026 00:00:00 +0100</pubDate>
              </item>
              <item>
                <title>Evil 2</title>
                <link>https://helloworld.rs.evil.example/posao/Evil/Acme/2</link>
                <description>Acme - </description>
                <pubDate>Fri, 18 Dec 2026 00:00:00 +0100</pubDate>
              </item>
              <item>
                <title>Good</title>
                <link>https://helloworld.rs/posao/Good/Acme/3</link>
                <description>Acme - </description>
                <pubDate>Fri, 18 Dec 2026 00:00:00 +0100</pubDate>
              </item>
            </channel></rss>
            """;

        var card = Assert.Single(HelloWorldSource.ParseRss(xml));

        Assert.Equal(3, card.NumericId);
    }

    [Fact]
    public void ParseDetail_FallsBackToInlinePostedDateWhenJsonLdOmitsIt()
    {
        var html = """
            <html>
              <head>
                <script type="application/ld+json">
                {
                  "@type": "JobPosting",
                  "hiringOrganization": { "name": "Acme" }
                }
                </script>
                <script>window.__STATE__ = {"datePosted":"2026-12-18"};</script>
              </head>
              <body>
                <div><i class="las la-map-marker"></i><span>Novi Sad | Hibrid</span></div>
              </body>
            </html>
            """;

        var detail = HelloWorldSource.ParseDetail(html);

        Assert.NotNull(detail);
        Assert.Equal(new DateTimeOffset(2026, 12, 17, 23, 0, 0, TimeSpan.Zero), detail.PostedAt);
        Assert.Equal("Acme", detail.Company);
        Assert.Equal("Novi Sad | Hibrid", detail.Location);
        Assert.Equal("Hybrid", detail.WorkMode);
    }

    [Fact]
    public void ParseDetail_ReadsJsonLdSalaryInCentsAndSerbiaLocalDates()
    {
        var detail = HelloWorldSource.ParseDetail(DetailHtml);

        Assert.NotNull(detail);
        Assert.Equal(
            new DateTimeOffset(2026, 12, 17, 23, 0, 0, TimeSpan.Zero),
            detail.PostedAt);
        Assert.Equal(
            new DateTimeOffset(2027, 1, 17, 23, 0, 0, TimeSpan.Zero),
            detail.ValidThrough);
        Assert.Equal("Remote", detail.WorkMode);
        Assert.Equal("GridMod d.o.o.", detail.Company);
        Assert.Equal("500.000,00 - 800.000,00 RSD (net)", detail.SalaryText);
        Assert.NotNull(detail.Salary);
        Assert.Equal(500000m, detail.Salary.Min);
        Assert.Equal(800000m, detail.Salary.Max);
        Assert.Equal("RSD", detail.Salary.Currency);
        Assert.Equal("MONTH", detail.Salary.Period);
    }

    [Fact]
    public void Map_UsesStructuredDetailSalaryAndFallbacksForMissingDetail()
    {
        var card = new HelloWorldSource.Card(
            771940,
            "Senior ArcFM Developer",
            "GridMod d.o.o.",
            Location: null,
            WorkMode: "Remote",
            Url: "https://www.helloworld.rs/posao/Senior-ArcFM-Developer/GridMod-d.o.o/771940",
            PostedAt: null,
            ValidThrough: null,
            SalaryText: "500.000,00 - 800.000,00 RSD (net)",
            Tags: ["SQL", "Python"]);
        var detail = HelloWorldSource.ParseDetail(DetailHtml);

        var mapped = HelloWorldSource.Map(card, detail);

        Assert.Equal("hw:771940", mapped.Id);
        Assert.Equal("Senior ArcFM Developer", mapped.Title);
        Assert.Equal("GridMod d.o.o.", mapped.Company);
        Assert.Equal("helloworld", mapped.SourceId);
        Assert.Equal("HelloWorld", mapped.SourceLabel);
        Assert.Equal("Remote", mapped.WorkMode);
        Assert.Equal(detail!.PostedAt, mapped.PostedAt);
        Assert.Equal(detail.ValidThrough, mapped.ValidThrough);
        Assert.Equal("neto 500.000–800.000 RSD / mesec", mapped.Salary);
        Assert.Equal(["SQL", "Python"], mapped.Tags);

        var fromCardOnly = HelloWorldSource.Map(card, null);

        Assert.Equal(card.PostedAt, fromCardOnly.PostedAt);
        Assert.Equal(card.ValidThrough, fromCardOnly.ValidThrough);
        Assert.Equal("Remote", fromCardOnly.WorkMode);
        Assert.Equal("neto 500.000–800.000 RSD / mesec", fromCardOnly.Salary);
    }

    [Theory]
    [InlineData("500.000,00 - 800.000,00 RSD (net)", 500000, 800000, "RSD", "month", "net")]
    [InlineData("1.200 - 1.500 EUR", 1200, 1500, "EUR", "month", null)]
    [InlineData("2.500 EUR / mesec (bruto)", 2500, 2500, "EUR", "mesec", "bruto")]
    [InlineData("1.000 USD / month (neto)", 1000, 1000, "USD", "month", "neto")]
    public void TryParseSalaryText_ReadsLocalFormats(
        string raw,
        decimal min,
        decimal max,
        string currency,
        string period,
        string? qualifier)
    {
        var salary = HelloWorldSource.TryParseSalaryText(raw);

        Assert.NotNull(salary);
        Assert.Equal(min, salary.Min);
        Assert.Equal(max, salary.Max);
        Assert.Equal(currency, salary.Currency);
        Assert.Equal(period, salary.Period);
        Assert.Equal(qualifier, salary.Qualifier);
        Assert.Null(HelloWorldSource.TryParseSalaryText("dogovor"));
    }

    [Theory]
    [InlineData("Beograd", "Beograd", null)]
    [InlineData("Rad od kuće", null, "Remote")]
    [InlineData("Beograd | Hibrid", "Beograd", "Hybrid")]
    [InlineData("Novi Sad, Novi Sad | Na lokaciji", "Novi Sad", "On-site")]
    [InlineData("Beograd | Rad od kuće", "Beograd", "Remote")]
    [InlineData(null, null, null)]
    public void ParseLocation_SplitsCityAndWorkMode(string? input, string? location, string? workMode)
    {
        Assert.Equal((location, workMode), HelloWorldSource.ParseLocation(input));
    }

    [Fact]
    public void ParseDeadline_ReadsSerbianDateAtEndOfLocalDay()
    {
        Assert.Equal(
            new DateTimeOffset(2027, 1, 17, 22, 59, 0, TimeSpan.Zero),
            HelloWorldSource.ParseDeadline("Rok za prijavu 17.01.2027."));
        Assert.Null(HelloWorldSource.ParseDeadline("nema roka"));
        Assert.Null(HelloWorldSource.ParseDeadline("31.02.2027."));
    }

    [Fact]
    public void RoleRelevance_RssAndListingCardsFilterByRole()
    {
        // Guard the shape the fresh lane depends on: RSS cards have a real
        // posted date and enrich listing metadata when both contain the job.
        var card = HelloWorldSource.ParseCards(ListingHtml)[0];
        var rss = HelloWorldSource.ParseRss("""
            <rss><channel><item>
              <title>Senior ArcFM Developer</title>
              <link>https://www.helloworld.rs/posao/Senior-ArcFM-Developer/GridMod-d.o.o/771940</link>
              <description>GridMod d.o.o. - </description>
              <pubDate>Fri, 18 Dec 2026 00:00:00 +0100</pubDate>
            </item></channel></rss>
            """)[0];

        Assert.NotNull(rss.PostedAt);
        Assert.Null(card.PostedAt);
        Assert.True(TechRelevance.IsTech(rss.Title));
        Assert.True(RoleCatalog.Resolve("all")!.Matches("Backend Engineer"));
        Assert.False(RoleCatalog.Resolve("design")!.Matches("Backend Engineer"));
    }
}
