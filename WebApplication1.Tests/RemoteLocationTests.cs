using SerbianJobFinder.Roles;
using Xunit;

namespace WebApplication1.Tests;

public sealed class RemoteLocationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Worldwide")]
    [InlineData("Anywhere in the World")]
    [InlineData("Global")]
    [InlineData("Remote")]
    [InlineData("Fully Remote")]
    [InlineData("Remote only")]
    [InlineData("Work from home")]
    [InlineData("Rad od kuće")]
    [InlineData("Europe")]
    [InlineData("Europe Only")]
    [InlineData("EMEA")]
    [InlineData("EMEA Only")]
    [InlineData("Serbia")]
    [InlineData("Balkan")]
    [InlineData("European timezones")]
    public void IsRelevant_KeepsWorldwideEuropeAndPureRemote(string? location)
    {
        Assert.True(RemoteLocation.IsRelevant(location));
        Assert.NotEqual(RemoteEligibility.Restricted, RemoteLocation.Classify(location));
    }

    [Theory]
    [InlineData("USA Only")]
    [InlineData("US Only")]
    [InlineData("Canada Only")]
    [InlineData("UK Only")]
    [InlineData("Asia Only")]
    [InlineData("Africa Only")]
    [InlineData("Oceania Only")]
    [InlineData("Latin America Only")]
    [InlineData("Americas Only")]
    [InlineData("North America Only")]
    [InlineData("California")]
    [InlineData("EU Only")]
    [InlineData("EU work authorization required")]
    [InlineData("Must be authorized to work in the US")]
    [InlineData("Must be based in the United Kingdom")]
    [InlineData("Remote in USA")]
    [InlineData("Only in India")]
    [InlineData("Citizens of Canada")]
    [InlineData("European Union")]
    public void IsRelevant_RejectsCountryLockedAndEuOnlyRoles(string location)
    {
        Assert.False(RemoteLocation.IsRelevant(location));
        Assert.Equal(RemoteEligibility.Restricted, RemoteLocation.Classify(location));
    }

    [Fact]
    public void Classify_MixedListWithEmeaIsKept()
    {
        Assert.Equal(RemoteEligibility.Europe, RemoteLocation.Classify("EMEA, LATAM, Canada, USA"));
    }

    [Fact]
    public void Classify_DistinguishesWorldwideAndEurope()
    {
        Assert.Equal(RemoteEligibility.Worldwide, RemoteLocation.Classify("Anywhere in the World"));
        Assert.Equal(RemoteEligibility.Worldwide, RemoteLocation.Classify("Remote"));
        Assert.Equal(RemoteEligibility.Europe, RemoteLocation.Classify("Europe Only"));
        Assert.Equal(RemoteEligibility.Europe, RemoteLocation.Classify("EMEA Only"));
        Assert.Equal(RemoteEligibility.Restricted, RemoteLocation.Classify("USA Only"));
    }
}
