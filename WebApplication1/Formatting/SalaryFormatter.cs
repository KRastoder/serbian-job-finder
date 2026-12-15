using System.Globalization;
using System.Text.RegularExpressions;

namespace SerbianJobFinder.Formatting;

/// <summary>
/// One salary format for every board: "neto 1.200–1.500 EUR / mesec",
/// "200.000–300.000 USD / god.". Structured feeds call FormatRange; Serbian
/// text salaries are parsed by Normalize.
/// </summary>
public static partial class SalaryFormatter
{
    private static readonly NumberFormatInfo Numbers = new()
    {
        NumberGroupSeparator = ".",
        NumberDecimalSeparator = ",",
        NumberGroupSizes = [3]
    };

    private static readonly Dictionary<string, string> Periods = new(StringComparer.OrdinalIgnoreCase)
    {
        ["month"] = "mesec", ["monthly"] = "mesec", ["mo"] = "mesec", ["mes"] = "mesec", ["mesec"] = "mesec", ["mesecno"] = "mesec",
        ["year"] = "god.", ["yearly"] = "god.", ["annual"] = "god.", ["annually"] = "god.", ["yr"] = "god.",
        ["godina"] = "god.", ["god"] = "god.", ["god."] = "god.", ["godisnje"] = "god.",
        ["week"] = "ned.", ["weekly"] = "ned.", ["wk"] = "ned.", ["ned"] = "ned.", ["ned."] = "ned.", ["nedelja"] = "ned.", ["nedeljno"] = "ned.",
        ["day"] = "dan", ["daily"] = "dan", ["dnevno"] = "dan",
        ["hour"] = "čas", ["hourly"] = "čas", ["hr"] = "čas", ["cas"] = "čas", ["casovno"] = "čas"
    };

    private static readonly Dictionary<string, string> Currencies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["eur"] = "EUR", ["€"] = "EUR",
        ["usd"] = "USD", ["$"] = "USD", ["us$"] = "USD",
        ["gbp"] = "GBP", ["£"] = "GBP",
        ["rsd"] = "RSD", ["din"] = "RSD", ["din."] = "RSD", ["dinara"] = "RSD"
    };

    [GeneratedRegex(
        @"^(?<kind>neto|bruto|net|gross)?\s*(?<cur1>[$€£])?\s*(?<min>\d[\d.,]*)(?:\s*(?:-|–|—|do|to)\s*(?<cur2>[$€£])?\s*(?<max>\d[\d.,]*))?\s*(?<cur3>RSD|EUR|USD|GBP|din\.?|dinara?|[$€£])?\s*(?<period>\([^)]*\)|/\s*[a-zA-Zčćšžđ.]+|\b(?:mesečno|mesecno|godišnje|godisnje|nedeljno|dnevno|časovno|casovno|hourly|monthly|yearly|annual|annually|weekly|daily)\b)?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex TextSalaryPattern();

    public static string? FormatRange(
        decimal? min,
        decimal? max,
        string? currency,
        string? period,
        string? qualifier = null)
    {
        var low = min is > 0 ? min.Value : (decimal?)null;
        var high = max is > 0 ? max.Value : (decimal?)null;

        if (low is null && high is null)
        {
            return null;
        }

        var kind = NormalizeQualifier(qualifier);
        var money = NormalizeCurrency(currency);
        var periodLabel = NormalizePeriod(period);
        var suffix = string.IsNullOrEmpty(periodLabel) ? string.Empty : $" / {periodLabel}";
        var prefix = string.IsNullOrEmpty(kind) ? string.Empty : $"{kind} ";

        string amount;

        if (low is not null && high is not null)
        {
            amount = low.Value == high.Value
                ? FormatMoney(low.Value, money)
                : $"{FormatNumber(low.Value)}–{FormatMoney(high.Value, money)}";
        }
        else if (low is not null)
        {
            amount = $"od {FormatMoney(low.Value, money)}";
        }
        else
        {
            amount = $"do {FormatMoney(high!.Value, money)}";
        }

        return $"{prefix}{amount}{suffix}".Trim();
    }

    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var cleaned = Regex.Replace(raw, @"\s+", " ").Trim();
        var match = TextSalaryPattern().Match(cleaned);

        if (!match.Success)
        {
            return null;
        }

        var min = ParseAmount(match.Groups["min"].Value);
        var maxGroup = match.Groups["max"];

        if (min is null)
        {
            return null;
        }

        // A single figure in the ad ("neto 85.000 RSD") is the amount itself,
        // not an open-ended "od ..." range.
        decimal? max = maxGroup.Success ? ParseAmount(maxGroup.Value) : min;
        var currency = match.Groups["cur3"].Success
            ? match.Groups["cur3"].Value
            : match.Groups["cur2"].Success
                ? match.Groups["cur2"].Value
                : match.Groups["cur1"].Value;
        var period = match.Groups["period"].Success
            ? match.Groups["period"].Value.Trim('(', ')', '/', ' ')
            : null;

        return FormatRange(min, max, currency, period, match.Groups["kind"].Value);
    }

    public static string? NormalizeOrRaw(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var cleaned = Regex.Replace(raw, @"\s+", " ").Trim();
        return Normalize(cleaned) ?? cleaned;
    }

    private static decimal? ParseAmount(string value)
    {
        var text = value.Replace(" ", string.Empty);
        var lastDot = text.LastIndexOf('.');
        var lastComma = text.LastIndexOf(',');

        if (lastDot >= 0 && lastComma >= 0)
        {
            var decimalSeparator = lastDot > lastComma ? '.' : ',';
            var groupSeparator = decimalSeparator == '.' ? ',' : '.';
            text = text.Replace(groupSeparator.ToString(), string.Empty);
            text = text.Replace(decimalSeparator, '.');
        }
        else if (lastDot >= 0)
        {
            text = NormalizeSingleSeparator(text, '.');
        }
        else if (lastComma >= 0)
        {
            text = NormalizeSingleSeparator(text, ',');
        }

        return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
            ? amount
            : null;
    }

    private static string NormalizeSingleSeparator(string text, char separator)
    {
        var parts = text.Split(separator);

        // "1.200" and "50,000" are thousands; "12.50" and "1,5" are decimals.
        if (parts.Length > 1 && parts.Skip(1).All(part => part.Length == 3))
        {
            return string.Concat(parts);
        }

        if (parts.Length == 2)
        {
            return $"{parts[0]}.{parts[1]}";
        }

        // Multiple separators where only the last group is not three digits.
        if (parts.Length > 2)
        {
            var last = parts[^1];
            var head = string.Concat(parts[..^1]);
            return $"{head}.{last}";
        }

        return text;
    }

    private static string FormatMoney(decimal value, string currency) =>
        string.IsNullOrEmpty(currency)
            ? FormatNumber(value)
            : $"{FormatNumber(value)} {currency}";

    private static string FormatNumber(decimal value)
    {
        var rounded = value == decimal.Truncate(value)
            ? value
            : Math.Round(value, 2, MidpointRounding.AwayFromZero);

        return rounded == decimal.Truncate(rounded)
            ? rounded.ToString("N0", Numbers)
            : rounded.ToString("N2", Numbers).TrimEnd('0').TrimEnd(',');
    }

    private static string? NormalizeQualifier(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "net" or "neto" => "neto",
            "gross" or "bruto" => "bruto",
            _ => null
        };
    }

    private static string NormalizeCurrency(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var cleaned = value.Trim();
        return Currencies.TryGetValue(cleaned, out var mapped)
            ? mapped
            : cleaned.ToUpperInvariant();
    }

    private static string? NormalizePeriod(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var key = SerbianJobFinder.Roles.SerbianText.Normalize(value)
            .Replace(" ", string.Empty)
            .TrimEnd('.');

        if (key.Length == 0)
        {
            return null;
        }

        return Periods.TryGetValue(key, out var mapped) ? mapped : null;
    }
}
