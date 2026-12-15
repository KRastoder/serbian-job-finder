using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

/// <summary>
/// Cross-board dedupe key. The same role is syndicated with different company
/// suffixes (d.o.o., doo, a.d., LLC, GmbH) and Latin/Cyrillic spellings, so the
/// key folds both and strips trailing legal forms.
/// </summary>
public static class JobDedupe
{
    public const string UnlistedCompany = "Firma nije navedena";

    private static readonly HashSet<string> LegalSuffixes = new(StringComparer.Ordinal)
    {
        "doo", "ad", "dd", "llc", "inc", "gmbh", "ltd", "limited", "corp",
        "corporation", "plc", "co", "kg", "rs", "srbija", "serbia"
    };

    private static readonly HashSet<string> GenericCompanyKeys = new(StringComparer.Ordinal)
    {
        "company not listed", "firma nije navedena", "nepoznata firma",
        "nepoznata kompanija", "unknown company", "unknown"
    };

    public static string Key(JobPosting job)
    {
        var title = SerbianText.Normalize(job.Title);
        var company = CompanyKey(job.Company);

        // Two different companies can post the same generic title. Without a
        // real company name there is no safe way to call them duplicates.
        return company.Length == 0
            ? $"{title}|id:{job.Id}"
            : $"{title}|{company}";
    }

    public static string CompanyKey(string? company)
    {
        var normalized = SerbianText.Normalize(company);

        if (normalized.Length == 0 || GenericCompanyKeys.Contains(normalized))
        {
            return string.Empty;
        }

        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

        while (tokens.Count > 1)
        {
            // Dots are preserved by normalization, so "d.o.o." arrives as one
            // token and "a.d." as one token; compact them before comparing.
            var compact = tokens[^1].Replace(".", string.Empty);

            if (tokens.Count >= 3
                && tokens[^3] == "d" && tokens[^2] == "o" && tokens[^1] == "o")
            {
                tokens.RemoveRange(tokens.Count - 3, 3);
                continue;
            }

            if (tokens.Count >= 2 && tokens[^2] == "a" && tokens[^1] == "d")
            {
                tokens.RemoveRange(tokens.Count - 2, 2);
                continue;
            }

            if (compact.Length > 0 && LegalSuffixes.Contains(compact))
            {
                tokens.RemoveAt(tokens.Count - 1);
                continue;
            }

            break;
        }

        return tokens.Count > 0 ? string.Join(' ', tokens) : normalized;
    }
}
