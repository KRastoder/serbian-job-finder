using SerbianJobFinder.Models;

namespace SerbianJobFinder.Roles;

public sealed record FilterOption(string Id, string Label);

/// <summary>
/// Serbia-first location filter. Cities are matched against both Latin and
/// Cyrillic spellings (Beograd = Belgrade, Niš = Nis) on the cached snapshot.
/// </summary>
public static class JobLocationCatalog
{
    public const string All = "sve";
    public const string Beograd = "beograd";
    public const string NoviSad = "novi-sad";
    public const string Nis = "nis";
    public const string Kragujevac = "kragujevac";
    public const string Remote = "remote";
    public const string Inostranstvo = "inostranstvo";

    public static readonly IReadOnlyList<FilterOption> Options =
    [
        new(All, "Sve lokacije"),
        new(Beograd, "Beograd"),
        new(NoviSad, "Novi Sad"),
        new(Nis, "Niš"),
        new(Kragujevac, "Kragujevac"),
        new(Remote, "Remote"),
        new(Inostranstvo, "Inostranstvo")
    ];

    private static readonly string[] SerbiaPlaces =
    [
        "serbia", "srbija", "remote", "rad od kuce", "na daljinu", "udaljeno",
        "work from home", "wfh",
        "beograd", "belgrade", "novi sad", "kragujevac", "subotica", "nis",
        "cacak", "uzice", "zrenjanin", "pancevo", "sabac", "kraljevo",
        "smederevo", "novi pazar", "indjija", "jagodina", "simanovci",
        "stara pazova", "vrsac", "sombor", "backa topola", "kikinda",
        "vranje", "leskovac", "pirot", "zajecar", "bor", "pozarevac",
        "valjevo", "loznica", "krusevac", "prokuplje"
    ];

    public static FilterOption Resolve(string? id)
    {
        var key = string.IsNullOrWhiteSpace(id) ? All : id.Trim().ToLowerInvariant();
        return Options.FirstOrDefault(option => option.Id == key) ?? Options[0];
    }

    public static string NormalizeId(string? id) => Resolve(id).Id;

    public static bool Matches(JobPosting job, string? locationId)
    {
        return NormalizeId(locationId) switch
        {
            Beograd => HasPlace(job, "beograd", "belgrade"),
            NoviSad => HasPlace(job, "novi sad"),
            Nis => HasPlace(job, "nis"),
            Kragujevac => HasPlace(job, "kragujevac"),
            Remote => WorkModeCatalog.IsRemote(job),
            Inostranstvo => IsAbroad(job),
            _ => true
        };
    }

    public static bool IsAbroad(JobPosting job)
    {
        if (!JobSourceCatalog.IsLocal(job.SourceId))
        {
            return false;
        }

        var normalized = SerbianText.Normalize(job.Location);
        return HasPhrase(normalized, "inostranstvo")
            || HasPhrase(normalized, "abroad");
    }

    /// <summary>
    /// Used by the Serbian boards to drop regional listings that are neither in
    /// Serbia nor remote. Word-boundary checks avoid matching "Tunis" as "Niš".
    /// </summary>
    public static bool IsSerbiaRelated(string? location)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return true;
        }

        var normalized = SerbianText.Normalize(location);
        return SerbiaPlaces.Any(place => HasPhrase(normalized, place));
    }

    private static bool HasPlace(JobPosting job, params string[] names)
    {
        var normalized = SerbianText.Normalize(job.Location);
        return HasAnyPhrase(normalized, names);
    }

    private static bool HasAnyPhrase(string normalized, params string[] phrases) =>
        phrases.Any(phrase => HasPhrase(normalized, phrase));

    private static bool HasPhrase(string normalized, string phrase)
    {
        if (normalized.Length == 0 || phrase.Length == 0)
        {
            return false;
        }

        return $" {normalized} ".Contains($" {phrase} ", StringComparison.Ordinal);
    }
}

/// <summary>
/// Work-mode filter. Serbian boards often leave the mode empty when a role is
/// office-based, so an empty mode on a local board counts as on-site.
/// </summary>
public static class WorkModeCatalog
{
    public const string All = "sve";
    public const string Remote = "remote";
    public const string Hybrid = "hybrid";
    public const string OnSite = "onsite";

    public static readonly IReadOnlyList<FilterOption> Options =
    [
        new(All, "Svi načini"),
        new(Remote, "Remote"),
        new(Hybrid, "Hibrid"),
        new(OnSite, "Na lokaciji")
    ];

    private static readonly string[] RemotePhrases =
    [
        "remote", "rad od kuce", "work from home", "wfh", "na daljinu",
        "daljinski", "udaljeno", "od kuce"
    ];

    private static readonly string[] HybridPhrases =
        ["hibrid", "hibridno", "hibridni", "hibridan", "hybrid"];
    private static readonly string[] OnSitePhrases = ["on site", "onsite", "na lokaciji", "kancelarija", "office"];

    /// <summary>
    /// Reads a work mode out of free-form location or description text. Used by
    /// boards that do not expose a structured work-mode field.
    /// </summary>
    public static string? DetectFromText(string? text)
    {
        var normalized = SerbianText.Normalize(text);

        if (normalized.Length == 0)
        {
            return null;
        }

        if (HasAnyPhrase(normalized, RemotePhrases))
        {
            return "Remote";
        }

        if (HasAnyPhrase(normalized, HybridPhrases))
        {
            return "Hybrid";
        }

        if (HasAnyPhrase(normalized, OnSitePhrases))
        {
            return "On-site";
        }

        return null;
    }

    public static FilterOption Resolve(string? id)
    {
        var key = string.IsNullOrWhiteSpace(id) ? All : id.Trim().ToLowerInvariant();
        return Options.FirstOrDefault(option => option.Id == key) ?? Options[0];
    }

    public static string NormalizeId(string? id) => Resolve(id).Id;

    public static bool Matches(JobPosting job, string? workModeId)
    {
        return NormalizeId(workModeId) switch
        {
            Remote => IsRemote(job),
            Hybrid => IsHybrid(job),
            OnSite => IsOnSite(job),
            _ => true
        };
    }

    public static bool IsRemote(JobPosting job)
    {
        if (string.Equals(job.WorkMode, "Remote", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var location = SerbianText.Normalize(job.Location);
        return HasAnyPhrase(location, RemotePhrases);
    }

    public static bool IsHybrid(JobPosting job)
    {
        if (string.Equals(job.WorkMode, "Hybrid", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var location = SerbianText.Normalize(job.Location);
        return HasAnyPhrase(location, HybridPhrases);
    }

    private static bool IsOnSite(JobPosting job)
    {
        if (IsRemote(job) || IsHybrid(job))
        {
            return false;
        }

        if (string.Equals(job.WorkMode, "On-site", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var location = SerbianText.Normalize(job.Location);
        if (HasAnyPhrase(location, OnSitePhrases))
        {
            return true;
        }

        // Local boards publish office roles without an explicit work-mode flag.
        // Jooble is a general board with Serbia-scoped results, so treat its
        // unknown work mode the same way instead of hiding those jobs.
        return string.IsNullOrWhiteSpace(job.WorkMode)
            && (JobSourceCatalog.IsLocal(job.SourceId)
                || string.Equals(job.SourceId, "jooble", StringComparison.Ordinal));
    }

    private static bool HasAnyPhrase(string normalized, params string[] phrases)
    {
        if (normalized.Length == 0)
        {
            return false;
        }

        var padded = $" {normalized} ";

        return phrases.Any(phrase => padded.Contains($" {phrase} ", StringComparison.Ordinal));
    }
}
