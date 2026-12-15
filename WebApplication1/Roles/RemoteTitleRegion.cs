using System.Text.RegularExpressions;

namespace SerbianJobFinder.Roles;

/// <summary>
/// We Work Remotely sometimes marks the region inside the job title instead of
/// the feed's region field: "Senior Backend Engineer | US | Remote". The
/// suffix is parsed so country-locked roles can be rejected and the title
/// shown to the user stays clean.
/// </summary>
public static partial class RemoteTitleRegion
{
    [GeneratedRegex(
        @"\s*\|\s*(?<region>[^|]+?)\s*\|\s*remote\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex TitleRegionPattern();

    public static (string Title, string? Region) Extract(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return (title ?? string.Empty, null);
        }

        var cleaned = title.Trim();

        if (cleaned.IndexOf('|') < 0)
        {
            return (cleaned, null);
        }

        var match = TitleRegionPattern().Match(cleaned);

        if (!match.Success)
        {
            return (cleaned, null);
        }

        var region = match.Groups["region"].Value.Trim();
        var baseTitle = cleaned[..match.Index].Trim();

        if (region.Length == 0 || baseTitle.Length == 0)
        {
            return (cleaned, null);
        }

        return (baseTitle, region);
    }
}
