using System.Text.RegularExpressions;

namespace SerbianJobFinder.Roles;

/// <summary>
/// Keeps remote-only feeds useful for someone searching from Serbia. A role
/// that can only be done from the US, Canada or a single other country is not
/// a realistic match here.
/// </summary>
public static partial class RemoteLocation
{
    [GeneratedRegex(@"\b(us|usa|u\.s\.)\b", RegexOptions.IgnoreCase)]
    private static partial Regex UsPattern();

    public static bool IsRelevant(string? location)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return true;
        }

        var normalized = location.ToLowerInvariant();

        // Clearly Serbia-friendly regions.
        if (normalized.Contains("worldwide")
            || normalized.Contains("anywhere")
            || normalized.Contains("global")
            || normalized.Contains("europe")
            || normalized.Contains("emea")
            || normalized.Contains("serbia")
            || normalized.Contains("balkan")
            || normalized.Contains("remote"))
        {
            // "Remote - US" and similar still need the exclusion checks below.
            if (!IsRestricted(normalized))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsRestricted(string normalized)
    {
        return normalized.Contains("us only")
            || normalized.Contains("usa only")
            || normalized.Contains("united states")
            || normalized.Contains("canada")
            || normalized.Contains("uk only")
            || normalized.Contains("united kingdom")
            || normalized.Contains("americas")
            || normalized.Contains("north america")
            || normalized.Contains("latam")
            || normalized.Contains("latin america")
            || normalized.Contains("apac")
            || normalized.Contains("australia")
            || normalized.Contains("new zealand")
            || normalized.Contains("philippines")
            || normalized.Contains("india")
            || UsPattern().IsMatch(normalized);
    }
}
