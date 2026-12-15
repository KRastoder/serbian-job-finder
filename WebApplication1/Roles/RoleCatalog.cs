using System.Text.RegularExpressions;

namespace SerbianJobFinder.Roles;

public sealed record JobRole(
    string Id,
    string Label,
    string[] Keywords,
    string[] HelloWorldCategories,
    string JoobleQuery)
{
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

        var normalized = SerbianText.Normalize(text);

        foreach (var keyword in Keywords)
        {
            var normalizedKeyword = SerbianText.Normalize(keyword);

            if (normalizedKeyword.Length == 0)
            {
                continue;
            }

            if (MatchesKeyword(normalized, normalizedKeyword))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesKeyword(string normalized, string keyword)
    {
        // Technical tokens such as "c#", ".net" and "node.js" do not behave
        // well with word boundaries, so match those directly.
        if (keyword.Contains('#') || keyword.Contains('+') || keyword.Contains('.'))
        {
            return normalized.Contains(keyword, StringComparison.Ordinal);
        }

        // Two- and three-letter tokens ("qa", "ui", "soc", "sre", "ml") stay
        // whole-word matches so they do not catch unrelated words like
        // "social" or "Qatar".
        if (keyword.Length <= 3)
        {
            return Regex.IsMatch(
                normalized,
                $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(keyword)}(?![\p{{L}}\p{{N}}])");
        }

        // Longer alphabetic keywords must start at a word boundary, but may
        // carry an inflection suffix: "programer" matches "programera" and
        // "test" matches "testiranje". A plain substring check made "scala"
        // land inside "escalation", so a preceding letter is never allowed.
        var start = 0;

        while (start <= normalized.Length - keyword.Length)
        {
            var index = normalized.IndexOf(keyword, start, StringComparison.Ordinal);

            if (index < 0)
            {
                return false;
            }

            var atWordStart = index == 0 || !char.IsLetterOrDigit(normalized[index - 1]);

            if (atWordStart)
            {
                // "Java" must not match "JavaScript": they are different roles.
                var afterKeyword = index + keyword.Length;

                if (keyword != "java"
                    || afterKeyword >= normalized.Length
                    || !normalized.AsSpan(afterKeyword).StartsWith("script", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            start = index + 1;
        }

        return false;
    }
}

public static class RoleCatalog
{
    public static readonly IReadOnlyList<JobRole> Roles =
    [
        new(
            "all",
            "Svi IT poslovi",
            [],
            ["programiranje", "aiml", "sistemska-administracija", "kategorija-qa", "ux-dizajn", "menadzment"],
            "IT"),

        new(
            "full-stack",
            "Full Stack programer",
            ["full stack", "fullstack", "full-stack", "mean stack", "mern"],
            ["programiranje", "javascript"],
            "full stack developer"),

        new(
            "frontend",
            "Frontend programer",
            [
                "frontend", "front end", "react", "angular", "vue", "javascript", "typescript",
                "next.js", "web programer", "web developer"
            ],
            ["programiranje", "javascript", "typescript", "css"],
            "frontend developer"),

        new(
            "backend",
            "Backend programer",
            [
                "backend", "back end", "bekend", "bek end", "java", "c#", ".net", "python", "node",
                "golang", "php", "ruby", "rust", "scala", "elixir", "kotlin", "django", "spring",
                "server side", "server strana", "serverska strana", "baza podataka", "baze podataka"
            ],
            ["programiranje", "java", "python", "dotnet"],
            "backend developer"),

        new(
            "mobile",
            "Mobile programer",
            [
                "mobile developer", "mobile engineer", "mobile app", "android", "ios", "flutter",
                "react native", "swift", "kotlin", "mobilni programer", "mobilni developer",
                "mobilni inzenjer", "mobilne aplikacije", "mobilna aplikacija", "mobilna igra"
            ],
            ["programiranje", "ios", "android", "react-native"],
            "mobile developer"),

        new(
            "devops",
            "DevOps / SRE",
            [
                "devops", "sre", "site reliability", "platform engineer", "cloud", "infrastructure",
                "sysadmin", "system administrator", "system engineer", "kubernetes", "aws", "azure",
                "sistem administrator", "sistemski administrator", "sistemski inzenjer",
                "infrastruktura", "oblak", "mrezni administrator", "mrezni inzenjer"
            ],
            ["sistemska-administracija", "programiranje", "devops", "kubernetes"],
            "devops engineer"),

        new(
            "qa",
            "QA / testiranje",
            [
                "qa", "test", "tester", "testing", "quality assurance", "automation engineer", "sdet",
                "testiranj", "test inzenjer", "test automatizacija", "kontrola kvaliteta",
                "osiguranje kvaliteta", "rucno testiranje"
            ],
            ["kategorija-qa", "programiranje"],
            "qa engineer"),

        new(
            "data",
            "Podaci / AI / ML",
            [
                "data", "database", "machine learning", "ml engineer", "mlops", "ai engineer",
                "ai developer", "ai researcher", "artificial intelligence", "analytics", "scientist",
                "llm", "nlp", "computer vision", "generative ai", "genai", "big data",
                "podaci", "podataka", "analiza podataka", "analiticar podataka", "naucnik podataka",
                "masinsko ucenje", "masinskog ucenja", "duboko ucenje", "vestacka inteligencija",
                "vestacke inteligencije", "baza podataka", "obrada podataka"
            ],
            ["aiml", "programiranje", "python"],
            "data scientist machine learning"),

        new(
            "security",
            "Bezbednost",
            [
                "security", "cyber", "secops", "soc", "pentest", "infosec", "firewall", "cryptography",
                "bezbednost", "sigurnost", "informaciona bezbednost", "sajber", "sajber bezbednost",
                "mrezna bezbednost", "penetraciono testiranje", "kriptografija"
            ],
            ["sistemska-administracija", "programiranje", "devops"],
            "security engineer"),

        new(
            "design",
            "UX / UI dizajn",
            [
                "designer", "design", "ux", "ui", "product designer", "graphic", "visual",
                "dizajner", "dizajn", "grafik", "graficki dizajner", "korisnicko iskustvo",
                "korisnicki interfejs", "produkt dizajner", "ui dizajner", "ux dizajner"
            ],
            ["ux-dizajn", "figma"],
            "ux ui designer"),

        new(
            "product",
            "Proizvod / projektni menadžment",
            [
                "product manager", "project manager", "program manager", "product owner", "scrum",
                "business analyst", "delivery manager", "manager", "analyst", "agile",
                "projektni menadzer", "projektnog menadzera", "produkt menadzer", "produkt menadzera",
                "proizvod menadzer", "proizvod menadzera", "menadzer proizvoda", "menadzer projekta",
                "vlasnik proizvoda", "poslovni analiticar", "analiticar", "menadzer",
                "vodja projekta", "rukovodilac projekta", "rukovodi", "skram", "vodja tima", "vodje tima"
            ],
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
/// HelloWorld is already an IT board; Jooble and Remote OK are not. Serbian
/// keywords are matched on folded Latin text, so Cyrillic titles such as
/// „Софтверски инжењер” pass as well.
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
            "solutions architect", "solution architect", "staff engineer", "staff software engineer",
            // Serbian (Latin and Cyrillic fold to the same keys).
            "softversk", "softver", "programer", "programiranje", "programiranja", "razvoj softvera",
            "razvijac softvera", "web programer", "web developer", "mobilni programer",
            "mobilne aplikacije", "mobilna aplikacija", "mobilni developer", "mobilni inzenjer",
            "sistem administrator", "sistemski administrator", "sistemski inzenjer",
            "mrezni administrator", "mrezni inzenjer", "mrezni tehnicar", "it podrska",
            "it podrska korisnicima", "tehnicka podrska", "podrska korisnicima", "helpdesk",
            "racunarstvo", "racunarski", "racunarski inzenjer", "inzenjer racunarstva",
            "informatika", "informaticar", "hardver", "odrzavanje racunara",
            "testiranj", "test inzenjer", "test automatizacija", "rucno testiranje",
            "kontrola kvaliteta", "osiguranje kvaliteta", "automatizacija testiranja",
            "podaci", "podataka", "analiza podataka", "analiticar podataka", "naucnik podataka",
            "masinsko ucenje", "masinskog ucenja", "duboko ucenje", "vestacka inteligencija",
            "vestacke inteligencije", "obrada podataka", "baza podataka", "baze podataka",
            "bezbednost", "informaciona bezbednost", "sajber", "sajber bezbednost",
            "mrezna bezbednost", "kriptografija",
            "dizajner", "dizajn", "korisnicko iskustvo", "korisnicki interfejs",
            "produkt menadzer", "produkt menadzera", "projektni menadzer", "projektnog menadzera",
            "proizvod menadzer", "proizvod menadzera", "menadzer proizvoda", "menadzer projekta",
            "vlasnik proizvoda", "poslovni analiticar", "sistemski analiticar", "vodja projekta",
            "rukovodilac projekta", "rukovodi", "vodja tima", "vodje tima", "skram", "agile",
            "infrastruktura", "oblak"
        ],
        [],
        "");

    public static bool IsTech(string? text) => Filter.Matches(text);
}
