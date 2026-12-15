using SerbianJobFinder.Formatting;
using Xunit;

namespace WebApplication1.Tests;

public sealed class SalaryFormatterTests
{
    [Theory]
    [InlineData(1200, 1500, "EUR", "month", "neto", "neto 1.200–1.500 EUR / mesec")]
    [InlineData(200000, 400000, "RSD", "monthly", "neto", "neto 200.000–400.000 RSD / mesec")]
    [InlineData(4000, 4300, "EUR", "monthly", "bruto", "bruto 4.000–4.300 EUR / mesec")]
    [InlineData(90000, 120000, "USD", "year", null, "90.000–120.000 USD / god.")]
    [InlineData(500, 700, "EUR", "weekly", null, "500–700 EUR / ned.")]
    [InlineData(100, 150, "EUR", "daily", null, "100–150 EUR / dan")]
    [InlineData(25, 35, "EUR", "hourly", null, "25–35 EUR / čas")]
    [InlineData(1200, 1200, "EUR", "month", "neto", "neto 1.200 EUR / mesec")]
    public void FormatRange_FormatsRangeInSerbian(
        decimal min, decimal max, string currency, string period, string? qualifier, string expected)
    {
        Assert.Equal(expected, SalaryFormatter.FormatRange(min, max, currency, period, qualifier));
    }

    [Fact]
    public void FormatRange_SingleBounds()
    {
        Assert.Equal("od 1.200 EUR / mesec", SalaryFormatter.FormatRange(1200, null, "EUR", "month"));
        Assert.Equal("do 1.500 EUR / mesec", SalaryFormatter.FormatRange(null, 1500, "EUR", "month"));
        Assert.Null(SalaryFormatter.FormatRange(null, null, "EUR", "month"));
        Assert.Null(SalaryFormatter.FormatRange(0, 0, "EUR", "month"));
    }

    [Fact]
    public void FormatRange_MapsCurrencySymbolsAndUnknownCurrency()
    {
        Assert.Equal("1.000–2.000 EUR / mesec", SalaryFormatter.FormatRange(1000, 2000, "€", "monthly"));
        Assert.Equal("1.000–2.000 USD / mesec", SalaryFormatter.FormatRange(1000, 2000, "$", "monthly"));
        Assert.Equal("1.000–2.000 GBP / mesec", SalaryFormatter.FormatRange(1000, 2000, "£", "monthly"));
        Assert.Equal("1.000–2.000 CHF / mesec", SalaryFormatter.FormatRange(1000, 2000, "chf", "month"));
    }

    [Theory]
    [InlineData("neto 1.200 - 1.500 EUR (mesečno) ", "neto 1.200–1.500 EUR / mesec")]
    [InlineData("neto 200.000 - 400.000 RSD (mesečno) ", "neto 200.000–400.000 RSD / mesec")]
    [InlineData("neto 85.000 RSD (mesečno) ", "neto 85.000 RSD / mesec")]
    [InlineData("bruto 4.000 - 4.300 EUR (mesečno)", "bruto 4.000–4.300 EUR / mesec")]
    [InlineData("neto 50.000 - 60.000 RSD (mesečno)", "neto 50.000–60.000 RSD / mesec")]
    [InlineData("1.200 - 1.500 EUR mesečno", "1.200–1.500 EUR / mesec")]
    [InlineData("1.200 - 1.500 EUR / mesec", "1.200–1.500 EUR / mesec")]
    [InlineData("2.500 EUR mesečno", "2.500 EUR / mesec")]
    [InlineData("1.000 EUR godišnje", "1.000 EUR / god.")]
    [InlineData("15 EUR časovno", "15 EUR / čas")]
    [InlineData("1.000 - 1.500 EUR", "1.000–1.500 EUR")]
    [InlineData("€1.200–€1.500", "1.200–1.500 EUR")]
    public void Normalize_ParsesSerbianTextSalaries(string raw, string? expected)
    {
        Assert.Equal(expected, SalaryFormatter.Normalize(raw));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("Konkurentna plata")]
    [InlineData("Po dogovoru")]
    public void NormalizeOrRaw_FallsBackToRawOrNull(string? raw)
    {
        var expected = string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
        Assert.Equal(expected, SalaryFormatter.NormalizeOrRaw(raw));
    }

    [Fact]
    public void NormalizeOrRaw_PrefersNormalizedText()
    {
        Assert.Equal(
            "neto 1.200–1.500 EUR / mesec",
            SalaryFormatter.NormalizeOrRaw("neto 1.200 - 1.500 EUR (mesečno) "));
    }

    [Fact]
    public void Normalize_HandlesThousandsAndDecimals()
    {
        Assert.Equal("1.200,5–1.500 EUR / mesec", SalaryFormatter.Normalize("1.200,5 do 1.500 EUR mesečno"));
        Assert.Equal("12,5–15 EUR / čas", SalaryFormatter.Normalize("12,5 - 15 EUR časovno"));
    }
}
