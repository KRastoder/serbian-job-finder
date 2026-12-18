using System.Globalization;
using System.Text.RegularExpressions;

namespace SerbianJobFinder.Roles;

/// <summary>
/// Serbian boards publish local wall-clock dates without an offset. Treating
/// them as UTC shifts new postings into "yesterday" during CET/CEST, so every
/// source normalizes date-only or offset-less values through Europe/Belgrade.
/// </summary>
public static partial class SerbiaTime
{
    public static readonly TimeZoneInfo Zone = ResolveZone();

    public static DateTimeOffset FromLocal(DateTime local)
    {
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        var utc = TimeZoneInfo.ConvertTimeToUtc(unspecified, Zone);
        return new DateTimeOffset(utc, TimeSpan.Zero);
    }

    /// <summary>Local midnight (or 23:59) for a date-only Serbian deadline.</summary>
    public static DateTimeOffset AtLocal(int year, int month, int day, bool endOfDay = false)
    {
        var local = new DateTime(
            year,
            month,
            day,
            endOfDay ? 23 : 0,
            endOfDay ? 59 : 0,
            0,
            DateTimeKind.Unspecified);

        return FromLocal(local);
    }

    /// <summary>
    /// Parses ISO-8601/RFC values with an explicit offset or "Z" as absolute
    /// time; offset-less values (e.g. "2026-12-18", "2027-01-18T00:00:00")
    /// are treated as Serbia local time.
    /// </summary>
    public static DateTimeOffset? ParseLocalOrOffset(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();

        if (HasExplicitOffset().IsMatch(trimmed))
        {
            return DateTimeOffset.TryParse(
                trimmed,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var withOffset)
                ? withOffset
                : null;
        }

        if (DateTime.TryParse(
                trimmed,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var local))
        {
            try
            {
                return FromLocal(local);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>Parses an RFC 1123 timestamp (RSS pubDate) as an absolute instant.</summary>
    public static DateTimeOffset? ParseRssDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            value.Trim(),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;
    }

    private static TimeZoneInfo ResolveZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Belgrade");
        }
        catch (Exception exception) when (
            exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.CreateCustomTimeZone(
                "Europe/Belgrade",
                TimeSpan.FromHours(1),
                "Serbia",
                "Serbia Standard Time");
        }
    }

    [GeneratedRegex(@"(?:Z|[+-]\d{2}:?\d{2})$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex HasExplicitOffset();
}
