using SerbianJobFinder.Roles;
using Xunit;

namespace WebApplication1.Tests;

public sealed class RemoteTitleRegionTests
{
    [Theory]
    [InlineData(
        "Senior Backend Engineer - Databases - Analytics | US | Remote",
        "Senior Backend Engineer - Databases - Analytics",
        "US")]
    [InlineData(
        "AI Staff Application Security Engineer | UK | Remote",
        "AI Staff Application Security Engineer",
        "UK")]
    [InlineData(
        "Principal Technical Marketing Engineer  | Sweden | Remote",
        "Principal Technical Marketing Engineer",
        "Sweden")]
    [InlineData(
        "Engineering Manager - Grafana Infrastructure | USA | Remote",
        "Engineering Manager - Grafana Infrastructure",
        "USA")]
    [InlineData(
        "Platform Engineer | Europe | remote",
        "Platform Engineer",
        "Europe")]
    [InlineData(
        "Manager, Solutions Engineering | West Coast | Remote",
        "Manager, Solutions Engineering",
        "West Coast")]
    public void Extract_SplitsRegionSuffixFromTitle(string input, string expectedTitle, string expectedRegion)
    {
        var (title, region) = RemoteTitleRegion.Extract(input);

        Assert.Equal(expectedTitle, title);
        Assert.Equal(expectedRegion, region);
    }

    [Theory]
    [InlineData("Senior Backend Engineer")]
    [InlineData("Senior Backend Engineer | Remote")]
    [InlineData("Senior Backend Engineer | US")]
    [InlineData("Remote High-End Automotive AI Retoucher | South Africa | R700 per hour or project fee | Ad hoc work in 2027")]
    [InlineData("Senior Shopify Developer (Remote + Flexible)")]
    [InlineData("")]
    [InlineData(null)]
    public void Extract_LeavesTitlesWithoutRegionSuffixUntouched(string? input)
    {
        var (title, region) = RemoteTitleRegion.Extract(input);

        Assert.Equal((input ?? string.Empty).Trim(), title);
        Assert.Null(region);
    }
}
