using System.Text.RegularExpressions;

namespace SerbianJobFinder.Roles;

public enum RemoteEligibility
{
    Restricted,
    Worldwide,
    Europe
}

/// <summary>
/// Keeps remote-only feeds useful for someone searching from Serbia.
/// Worldwide/anywhere, Europe (Serbia is in Europe) and EMEA roles pass;
/// country-locked roles and EU-only / EU-work-authorization roles do not,
/// because Serbia is not an EU member.
/// </summary>
public static partial class RemoteLocation
{
    private static readonly string[] WorldwideHints =
        ["worldwide", "world wide", "anywhere", "global", "everywhere"];

    private static readonly string[] EuropeHints =
        ["europe", "european", "emea", "serbia", "srbija", "balkan"];

    private static readonly HashSet<string> PureRemote = new(StringComparer.Ordinal)
    {
        "remote", "remote only", "remote work", "remote job", "remote role",
        "fully remote", "remote first", "work from home", "wfh",
        "rad od kuce", "na daljinu", "udaljeno"
    };

    [GeneratedRegex(
        @"\b(us|usa|u s|u s a|united states(?: of america)?|canada|uk|u k|united kingdom|england|great britain|australia|new zealand|india|philippines|singapore|asia|africa|oceania|americas|north america|south america|latin america|latam|apac|eu|eea|european union)\s+(?:only|work authorization|work authorisation|working rights|right to work|citizenship|citizens?|residency|residents?|based)\b",
        RegexOptions.Compiled)]
    private static partial Regex LockedRegionPattern();

    [GeneratedRegex(
        @"\bonly\s+(?:in\s+|from\s+)?(?:the\s+)?(us|usa|u s|u s a|united states|canada|uk|u k|united kingdom|australia|new zealand|india|philippines|singapore|asia|africa|latam|apac|americas|eu|eea|european union)\b",
        RegexOptions.Compiled)]
    private static partial Regex OnlyInRegionPattern();

    [GeneratedRegex(
        @"\bremote\s+(?:in\s+|from\s+)?(?:the\s+)?(us|usa|u s|u s a|united states|canada|uk|u k|united kingdom|australia|new zealand|india|philippines|singapore|asia|africa|latam|apac|americas|eu|eea|european union)\b",
        RegexOptions.Compiled)]
    private static partial Regex RemoteInLockedRegionPattern();

    [GeneratedRegex(
        @"\b(authorized|authorised|eligible|must be authorized|must be authorised|must be able)\s+to\s+work\s+in\s+(?:the\s+)?(us|usa|u s|united states|canada|uk|u k|united kingdom|eu|eea|european union)\b",
        RegexOptions.Compiled)]
    private static partial Regex WorkAuthorizationPattern();

    [GeneratedRegex(
        @"\b(must|need to|required to|have to)\s+(?:be\s+)?(?:based|reside|residing|live|living|located)\s+in\s+(?:the\s+)?(us|usa|u s|united states|canada|uk|u k|united kingdom|eu|eea|european union)\b",
        RegexOptions.Compiled)]
    private static partial Regex MustResidePattern();

    [GeneratedRegex(
        @"\b(citizens?|residents?)\s+of\s+(?:the\s+)?(us|usa|u s|united states|canada|uk|u k|united kingdom|eu|eea|european union)\b",
        RegexOptions.Compiled)]
    private static partial Regex CitizensOfPattern();

    [GeneratedRegex(@"\beu\b|\beea\b|\beuropean union\b", RegexOptions.Compiled)]
    private static partial Regex EuropeanUnionPattern();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespacePattern();

    public static RemoteEligibility Classify(string? location)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return RemoteEligibility.Worldwide;
        }

        var normalized = WhitespacePattern()
            .Replace(SerbianText.Normalize(location).Replace('.', ' '), " ")
            .Trim();

        if (IsRestricted(normalized))
        {
            return RemoteEligibility.Restricted;
        }

        if (HasAnyPhrase(normalized, WorldwideHints))
        {
            return RemoteEligibility.Worldwide;
        }

        if (HasAnyPhrase(normalized, EuropeHints))
        {
            return RemoteEligibility.Europe;
        }

        return PureRemote.Contains(normalized)
            ? RemoteEligibility.Worldwide
            : RemoteEligibility.Restricted;
    }

    public static bool IsRelevant(string? location) =>
        Classify(location) != RemoteEligibility.Restricted;

    private static bool IsRestricted(string normalized)
    {
        return LockedRegionPattern().IsMatch(normalized)
            || OnlyInRegionPattern().IsMatch(normalized)
            || RemoteInLockedRegionPattern().IsMatch(normalized)
            || WorkAuthorizationPattern().IsMatch(normalized)
            || MustResidePattern().IsMatch(normalized)
            || CitizensOfPattern().IsMatch(normalized)
            || EuropeanUnionPattern().IsMatch(normalized);
    }

    private static bool HasAnyPhrase(string normalized, params string[] phrases)
    {
        var padded = $" {normalized} ";

        return phrases.Any(phrase => padded.Contains($" {phrase} ", StringComparison.Ordinal));
    }
}
