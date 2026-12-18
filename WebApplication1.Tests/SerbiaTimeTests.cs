using SerbianJobFinder.Roles;
using Xunit;

namespace WebApplication1.Tests;

public sealed class SerbiaTimeTests
{
    [Fact]
    public void AtLocal_MidnightAndEndOfDayUseBelgradeOffset()
    {
        var midnight = SerbiaTime.AtLocal(2026, 12, 18);
        var endOfDay = SerbiaTime.AtLocal(2026, 12, 18, endOfDay: true);

        Assert.Equal(new DateTimeOffset(2026, 12, 17, 23, 0, 0, TimeSpan.Zero), midnight);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 22, 59, 0, TimeSpan.Zero), endOfDay);
    }

    [Theory]
    [InlineData("2026-12-18", "2026-12-17T23:00:00Z")]
    [InlineData("2026-12-18T00:00:00", "2026-12-17T23:00:00Z")]
    [InlineData("2026-12-18T23:38:59", "2026-12-18T22:38:59Z")]
    [InlineData("2026-07-01T12:00:00", "2026-07-01T10:00:00Z")]
    [InlineData("2026-12-18T00:00:00+01:00", "2026-12-17T23:00:00Z")]
    [InlineData("2026-12-18T00:00:00Z", "2026-12-18T00:00:00Z")]
    public void ParseLocalOrOffset_UsesZoneForOffsetlessValues(string input, string expected)
    {
        Assert.Equal(DateTimeOffset.Parse(expected), SerbiaTime.ParseLocalOrOffset(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("nije datum")]
    public void ParseLocalOrOffset_InvalidInputReturnsNull(string? input)
    {
        Assert.Null(SerbiaTime.ParseLocalOrOffset(input));
    }

    [Fact]
    public void ParseRssDate_ReadsAbsoluteRssTimestamp()
    {
        var parsed = SerbiaTime.ParseRssDate("Fri, 18 Dec 2026 00:00:00 +0100");

        Assert.Equal(new DateTimeOffset(2026, 12, 17, 23, 0, 0, TimeSpan.Zero), parsed);
        Assert.Null(SerbiaTime.ParseRssDate("nije datum"));
    }
}
