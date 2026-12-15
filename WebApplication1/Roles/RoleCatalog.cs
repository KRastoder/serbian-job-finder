using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SerbianJobFinder.Roles;

public sealed record JobRole(
    string Id,
    string Label,
    string[] Keywords,
    string[] HelloWorldCategories,
    string JoobleQuery)
{
    private static readonly Regex Separators = new(@"[\s\-_/]+", RegexOptions.Compiled);
    private static readonly Regex Junk = new(@"[^a-z0-9#+.\s]", RegexOptions.Compiled);
    private static readonly Regex ExtraWhitespace = new(@"\s+", RegexOptions.Compiled);

    public bool Matches(string? text)
    {
        if (Keywords.Length == 0)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var normalized = Normalize(text);

        foreach (var keyword in Keywords)
        {
            var normalizedKeyword = Normalize(keyword);

            if (normalizedKeyword.Length == 0)
            {
                continue;
            }

            // Technical tokens such as "c#", ".net" and "node.js" do not behave
            // well with word boundaries, so match those directly.
            if (normalizedKeyword.Contains('#')
                || normalizedKeyword.Contains('+')
                || normalizedKeyword.Contains('.')
                || normalizedKeyword.Length > 4)
            {
                if (normalized.Contains(normalizedKeyword, StringComparison.Ordinal))
                {
                    return true;
                }

                continue;
            }

            if (Regex.IsMatch(
                    normalized,
                    $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(normalizedKeyword)}(?![\p{{L}}\p{{N}}])"))
            {
                return true;
            }
        }

        return false;
    }

    private static string Normalize(string value)
    {
        var decomposed = value.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);

        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(character);
            }
        }

        var separated = Separators.Replace(builder.ToString(), " ");
        var cleaned = Junk.Replace(separated, " ");
        return ExtraWhitespace.Replace(cleaned, " ").Trim();
    }
}

public static class RoleCatalog
{
    public static readonly IReadOnlyList<JobRole> Roles =
    [
        new(
            "all",
            "All IT jobs",
            [],
            ["programiranje", "aiml", "sistemska-administracija", "kategorija-qa", "ux-dizajn"],
            "IT"),

        new(
            "full-stack",
            "Full Stack Developer",
            ["full stack", "fullstack"],
            ["programiranje", "javascript"],
            "full stack developer"),

        new(
            "frontend",
            "Frontend Developer",
            ["frontend", "front end", "react", "angular", "vue", "javascript", "typescript", "next.js"],
            ["programiranje", "javascript", "typescript", "css"],
            "frontend developer"),

        new(
            "backend",
            "Backend Developer",
            ["backend", "back end", "java", "c#", ".net", "python", "node", "golang", "php", "ruby", "rust", "scala", "elixir", "kotlin", "django", "spring"],
            ["programiranje", "java", "python", "dotnet"],
            "backend developer"),

        new(
            "mobile",
            "Mobile Developer",
            ["mobile developer", "mobile engineer", "mobile app", "android", "ios", "flutter", "react native", "swift", "kotlin"],
            ["programiranje", "ios", "android", "react-native"],
            "mobile developer"),

        new(
            "devops",
            "DevOps / SRE",
            ["devops", "sre", "site reliability", "platform engineer", "cloud", "infrastructure", "sysadmin", "system administrator", "system engineer", "kubernetes", "aws", "azure"],
            ["sistemska-administracija", "programiranje", "devops", "kubernetes"],
            "devops engineer"),

        new(
            "qa",
            "QA / Testing",
            ["qa", "test", "tester", "testing", "quality assurance", "automation engineer", "sdet"],
            ["kategorija-qa", "programiranje"],
            "qa engineer"),

        new(
            "data",
            "Data / AI / ML",
            ["data", "machine learning", "ml engineer", "mlops", "ai engineer", "ai developer", "ai researcher", "artificial intelligence", "analytics", "scientist", "llm", "nlp", "computer vision", "generative ai", "genai"],
            ["aiml", "programiranje", "python"],
            "data scientist machine learning"),

        new(
            "security",
            "Security",
            ["security", "cyber", "secops", "soc", "pentest", "infosec", "firewall", "cryptography"],
            ["sistemska-administracija", "programiranje", "devops"],
            "security engineer"),

        new(
            "design",
            "UX / UI Design",
            ["designer", "design", "ux", "ui", "product designer", "graphic", "visual"],
            ["ux-dizajn", "figma"],
            "ux ui designer"),

        new(
            "product",
            "Product / Project Management",
            ["product manager", "project manager", "program manager", "product owner", "scrum", "business analyst", "delivery manager", "manager", "analyst"],
            ["menadzment", "agile", "programiranje"],
            "product manager")
    ];

    public static JobRole? Resolve(string? id)
    {
        var key = string.IsNullOrWhiteSpace(id) ? "all" : id.Trim().ToLowerInvariant();
        return Roles.FirstOrDefault(role => role.Id == key);
    }
}

/// <summary>
/// Keeps the aggregators from mixing non-IT jobs into the IT-only results.
/// HelloWorld is already an IT board; Jooble and Remote OK are not.
/// </summary>
public static class TechRelevance
{
    private static readonly JobRole Filter = new(
        "tech",
        "Tech",
        [
            "developer", "engineer", "programmer", "dev", "software", "frontend", "front end",
            "backend", "back end", "full stack", "fullstack", "devops", "sre", "site reliability",
            "qa", "quality assurance", "tester", "testing", "test automation", "sdet",
            "programming", "machine learning", "ml", "artificial intelligence", "data engineer",
            "data scientist", "data analyst", "data architect", "data platform", "data science",
            "database", "security", "cyber", "sysadmin", "system administrator", "systems administrator",
            "system engineer", "it administrator", "cloud", "infrastructure", "platform engineer",
            "architect", "salesforce", "crm", "erp", "sap", "mobile", "android",
            "ios", "flutter", "react native", "ux", "ui design", "product designer", "designer",
            "product manager", "project manager", "program manager", "product owner", "scrum",
            "business analyst", "systems analyst", "technical support", "it support", "help desk",
            "network engineer", "network administrator", "linux", "kubernetes", "aws", "azure",
            "technical staff", "reinforcement learning", "deep learning", "computer vision", "nlp",
            "engineering manager", "engineering lead", "tech lead", "technical lead",
            "head of engineering", "head of technology", "vp of engineering", "director of engineering",
            "solutions architect", "solution architect", "staff engineer", "staff software engineer"
        ],
        [],
        "");

    public static bool IsTech(string? text) => Filter.Matches(text);
}
