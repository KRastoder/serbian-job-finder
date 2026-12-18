using SerbianJobFinder.Services;
using Xunit;

namespace WebApplication1.Tests;

public sealed class LinkedInSourceTests
{
    [Fact]
    public void BuildSearchUrl_FreshUsesSingleBroadNewestQuery()
    {
        var url = LinkedInSource.BuildSearchUrl("", fresh: true);

        Assert.Equal(
            "https://www.linkedin.com/jobs-guest/jobs/api/seeMoreJobPostings/search?keywords=&location=Serbia&f_TPR=r86400&sortBy=DD&start=0",
            url);
        Assert.DoesNotContain("start=10", url);
    }

    [Fact]
    public void BuildSearchUrl_FullUsesThirtyDayWindowAndEscapesKeyword()
    {
        var url = LinkedInSource.BuildSearchUrl("c# developer", fresh: false);

        Assert.Contains("keywords=c%23%20developer", url, StringComparison.Ordinal);
        Assert.Contains("location=Serbia", url, StringComparison.Ordinal);
        Assert.Contains("f_TPR=r2592000", url, StringComparison.Ordinal);
        Assert.Contains("sortBy=DD", url, StringComparison.Ordinal);
        Assert.EndsWith("start=0", url, StringComparison.Ordinal);
    }
}
