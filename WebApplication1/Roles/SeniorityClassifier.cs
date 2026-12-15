using System.Text.RegularExpressions;

namespace SerbianJobFinder.Roles;

/// <summary>
/// Guesses a listing's level from its title. Some boards expose their own
/// level field; that is used as a hint when the title does not say.
/// Generic titles fall back to "medior", the most common level on the boards.
/// Titles and hints are folded to Latin first so Serbian Cyrillic and Latin
/// spellings classify the same way.
/// </summary>
public static partial class SeniorityClassifier
{
    public static readonly string[] Levels = ["intern", "junior", "medior", "senior"];

    [GeneratedRegex(@"\b(intern|internship|praksa|praktikant|student)\b", RegexOptions.IgnoreCase)]
    private static partial Regex InternPattern();

    [GeneratedRegex(@"\b(junior|jr|entry|graduate|trainee|pocetnik|pripravnik|mladji)\b", RegexOptions.IgnoreCase)]
    private static partial Regex JuniorPattern();

    [GeneratedRegex(@"\b(senior|sr|lead|staff|principal|architect|arhitekta|head|chief|director|direktor|vp|cto|manager|menadzer|stariji|glavni|vodja|rukovodilac)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SeniorPattern();

    [GeneratedRegex(@"\b(medior|mid|intermediate|midweight|srednji)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MediorPattern();

    public static string Detect(string? title, string? hint = null)
    {
        var foldedTitle = SerbianText.Normalize(title);

        if (foldedTitle.Length > 0)
        {
            if (InternPattern().IsMatch(foldedTitle))
            {
                return "intern";
            }

            if (JuniorPattern().IsMatch(foldedTitle))
            {
                return "junior";
            }

            if (SeniorPattern().IsMatch(foldedTitle))
            {
                return "senior";
            }

            if (MediorPattern().IsMatch(foldedTitle))
            {
                return "medior";
            }
        }

        if (!string.IsNullOrWhiteSpace(hint))
        {
            var normalized = SerbianText.Normalize(hint);

            if (normalized.Contains("intern") || normalized.Contains("praksa") || normalized.Contains("praktikant"))
            {
                return "intern";
            }

            if (normalized.Contains("junior") || normalized.Contains("entry") || normalized.Contains("pocetnik")
                || normalized.Contains("pripravnik") || normalized.Contains("mladji"))
            {
                return "junior";
            }

            if (normalized.Contains("senior") || normalized.Contains("lead") || normalized.Contains("stariji")
                || normalized.Contains("glavni"))
            {
                return "senior";
            }

            if (normalized.Contains("mid") || normalized.Contains("medior") || normalized.Contains("srednji"))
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
