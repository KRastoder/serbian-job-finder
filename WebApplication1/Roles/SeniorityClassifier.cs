using System.Text.RegularExpressions;

namespace SerbianJobFinder.Roles;

/// <summary>
/// Guesses a listing's level from its title. Some boards expose their own
/// level field; that is used as a hint when the title does not say.
/// Generic titles fall back to "medior", the most common level on the boards.
/// </summary>
public static partial class SeniorityClassifier
{
    public static readonly string[] Levels = ["intern", "junior", "medior", "senior"];

    [GeneratedRegex(@"\b(intern|internship|praksa|praktikant|student)\b", RegexOptions.IgnoreCase)]
    private static partial Regex InternPattern();

    [GeneratedRegex(@"\b(junior|jr|entry|graduate|trainee|pocetnik|početnik)\b", RegexOptions.IgnoreCase)]
    private static partial Regex JuniorPattern();

    [GeneratedRegex(@"\b(senior|sr|lead|staff|principal|architect|head|chief|director|vp|cto|manager)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SeniorPattern();

    [GeneratedRegex(@"\b(medior|mid|intermediate|midweight)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MediorPattern();

    public static string Detect(string? title, string? hint = null)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            if (InternPattern().IsMatch(title))
            {
                return "intern";
            }

            if (JuniorPattern().IsMatch(title))
            {
                return "junior";
            }

            if (SeniorPattern().IsMatch(title))
            {
                return "senior";
            }

            if (MediorPattern().IsMatch(title))
            {
                return "medior";
            }
        }

        if (!string.IsNullOrWhiteSpace(hint))
        {
            var normalized = hint.ToLowerInvariant();

            if (normalized.Contains("intern"))
            {
                return "intern";
            }

            if (normalized.Contains("junior") || normalized.Contains("entry"))
            {
                return "junior";
            }

            if (normalized.Contains("senior") || normalized.Contains("lead"))
            {
                return "senior";
            }

            if (normalized.Contains("mid") || normalized.Contains("medior"))
            {
                return "medior";
            }
        }

        return "medior";
    }

    /// <summary>
    /// Turns the "levels" query value into a filter set. Missing, empty or all
    /// four levels means "no filter"; unknown values are ignored.
    /// </summary>
    public static IReadOnlySet<string>? ParseFilter(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var requested = value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(item => item.ToLowerInvariant())
            .Where(item => Levels.Contains(item))
            .ToHashSet(StringComparer.Ordinal);

        return requested.Count is 0 || requested.Count == Levels.Length ? null : requested;
    }
}
