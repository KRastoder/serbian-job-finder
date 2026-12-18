namespace SerbianJobFinder.Roles;

/// <summary>
/// Curated signals supplied by a source's own job taxonomy: Infostud's
/// standardized position and IT tags, Joberty's domains and technologies.
/// </summary>
public sealed record JobTaxonomy(
    string? Position = null,
    IReadOnlyList<string>? Domains = null,
    IReadOnlyList<string>? Tags = null);

/// <summary>
/// Classifies a listing by its title first and then by curated source
/// taxonomy. A standardized position or domain can add a role the title
/// missed, mark a listing as IT when its title is not in English tech wording,
/// and exclude known non-IT listings. Tags are only a last-resort fallback
/// when neither the title nor a standardized position/domain decides the role.
/// </summary>
public static class RoleTaxonomy
{
    private const string NonItDomainKey = "non it";

    private static readonly Dictionary<string, string[]> PositionRoles = BuildMap(
        // Infostud standardizedPosition.name values (observed on the live IT
        // category). Positions mapped to an empty role list still confirm the
        // listing is IT, but do not belong to one specific role filter.
        ("IT Help Desk / Support", []),
        ("IT Technician", []),
        ("Quality Assurance", ["qa"]),
        ("Consultant for Business Software", []),
        ("IT Analyst", ["product"]),
        ("AI Engineer", ["data"]),
        ("Product Manager", ["product"]),
        ("IT Project Manager", ["product"]),
        ("Poslovni analitičar", ["product"]),
        ("IT Administrator", ["devops"]),
        ("Data Warehouse / Business Intelligence Developer", ["data"]),
        ("Big Data Specialist", ["data"]),
        ("System Engineer", ["devops"]),
        ("Linux System Administrator", ["devops"]),
        ("IT Manager", ["product"]),
        ("projekt menadžer", ["product"]),
        ("IT praktikant", []),
        ("Security Expert", ["security"]),
        ("DevOps System Administrator / Engineer", ["devops"]),
        ("C#/C++ Developer", ["backend"]),
        ("Microsoft Dynamics NAV Consultant", []),
        ("IT Test Developer", ["qa"]),
        ("System Administrator", ["devops"]),
        ("Full stack developer", ["full-stack"]),
        ("Windows System Administrator", ["devops"]),
        ("Delivery Manager", ["product"]),
        ("Data Analyst", ["data"]),
        ("IT Technical Writer", []),
        ("UX / UI / WEB Designer", ["design"]),
        ("grafički dizajner", ["design"]),
        ("Game Designer", ["design"]),
        ("IT Specialist", []),
        ("Embedded Software Developer", ["backend"]),
        ("ERP/SAP/ABAP Consultant", []),
        ("Software Developer / Programmer / Engineer", []),
        ("Python Developer", ["backend"]),
        ("Database Administrator", ["data"]),
        ("Technical Lead", []),
        ("Team Lead", ["product"]),
        ("Solution Architect", []),
        ("Automation QA Engineer", ["qa"]),
        ("Backend developer", ["backend"]),
        ("IT Architect", []),
        ("PHP Developer", ["backend"]));

    // Standardized positions that Infostud's broad IT category occasionally
    // carries even though the job itself is not in IT (sales, HR, marketing,
    // electrical/PLC work, hospitality, media, etc.).
    private static readonly HashSet<string> NonItPositions = BuildSet(
        "krupije",
        "elektroinženjer",
        "službenik za prijem i pomoć klijentima",
        "majstor",
        "SEO Specialist",
        "Referent za ljudske resurse",
        "marketing menadžer",
        "marketing referent",
        "Prodajni savetnik",
        "serviser",
        "diplomirani matematičar",
        "administrativni radnik",
        "Menadžer prodaje",
        "praktikant u ekonomiji",
        "Servisni inženjer u elektrotehnici",
        "asistent u medijima",
        // Infostud's adjacent design category (categories=8) also carries
        // retail, print-shop, furniture-sales and packaging roles.
        "prodavac",
        "radnik na pripremi za štampu",
        "Dizajner nameštaja",
        "tehnolog za ambalažu i materijale",
        "content manager");

    private static readonly Dictionary<string, string[]> DomainRoles = BuildMap(
        ("Backend", ["backend"]),
        ("QA", ["qa"]),
        ("Data Science", ["data"]),
        ("Cyber security", ["security"]),
        ("DevOps", ["devops"]),
        ("Fullstack", ["full-stack"]),
        ("Mobile", ["mobile"]),
        ("Product Management", ["product"]),
        ("IT Management", ["product"]),
        ("Frontend", ["frontend"]),
        ("Design", ["design"]),
        ("UX/UI", ["design"]),
        ("UI/UX", ["design"]));

    // Conservative tag fallback: only tags that point at one role family.
    // Ambiguous tags (SQL, Git, Linux, Agile, Jira...) are deliberately absent.
    private static readonly Dictionary<string, string[]> TagRoles = BuildMap(
        ("Java", ["backend"]),
        ("Python", ["backend"]),
        ("C#", ["backend"]),
        ("C Sharp", ["backend"]),
        (".NET", ["backend"]),
        ("ASP.NET", ["backend"]),
        ("PHP", ["backend"]),
        ("Ruby", ["backend"]),
        ("Golang", ["backend"]),
        ("Rust", ["backend"]),
        ("Scala", ["backend"]),
        ("C++", ["backend"]),
        ("Django", ["backend"]),
        ("Spring", ["backend"]),
        ("Spring Boot", ["backend"]),
        ("Laravel", ["backend"]),
        ("Node", ["backend"]),
        ("Node.js", ["backend"]),
        ("Nodejs", ["backend"]),
        ("Express", ["backend"]),
        ("JavaScript", ["frontend"]),
        ("TypeScript", ["frontend"]),
        ("React", ["frontend"]),
        ("Angular", ["frontend"]),
        ("AngularJS", ["frontend"]),
        ("Vue", ["frontend"]),
        ("Vue.js", ["frontend"]),
        ("Next.js", ["frontend"]),
        ("HTML", ["frontend"]),
        ("CSS", ["frontend"]),
        ("SASS", ["frontend"]),
        ("Android", ["mobile"]),
        ("iOS", ["mobile"]),
        ("Flutter", ["mobile"]),
        ("React Native", ["mobile"]),
        ("Swift", ["mobile"]),
        ("Docker", ["devops"]),
        ("Kubernetes", ["devops"]),
        ("AWS", ["devops"]),
        ("Azure", ["devops"]),
        ("GCP", ["devops"]),
        ("Terraform", ["devops"]),
        ("Ansible", ["devops"]),
        ("Jenkins", ["devops"]),
        ("DevOps", ["devops"]),
        ("CI/CD", ["devops"]),
        ("Sistemska administracija", ["devops"]),
        ("QA", ["qa"]),
        ("Selenium", ["qa"]),
        ("Cypress", ["qa"]),
        ("Playwright", ["qa"]),
        ("Test Automation", ["qa"]),
        ("Manual Testing", ["qa"]),
        ("Appium", ["qa"]),
        ("RestAssured", ["qa"]),
        ("Machine Learning", ["data"]),
        ("Deep Learning", ["data"]),
        ("TensorFlow", ["data"]),
        ("PyTorch", ["data"]),
        ("Pandas", ["data"]),
        ("NumPy", ["data"]),
        ("Spark", ["data"]),
        ("Hadoop", ["data"]),
        ("Power BI", ["data"]),
        ("Tableau", ["data"]),
        ("ETL", ["data"]),
        ("Data Science", ["data"]),
        ("Big Data", ["data"]),
        ("Databricks", ["data"]),
        ("AI/ML", ["data"]),
        ("LLM", ["data"]),
        ("NLP", ["data"]),
        ("Computer Vision", ["data"]),
        ("SIEM", ["security"]),
        ("OWASP", ["security"]),
        ("Penetration Testing", ["security"]),
        ("Cybersecurity", ["security"]),
        ("InfoSec", ["security"]),
        ("Burp Suite", ["security"]),
        ("Figma", ["design"]),
        ("Sketch", ["design"]),
        ("Adobe XD", ["design"]),
        ("Photoshop", ["design"]),
        ("Illustrator", ["design"]),
        ("UX Design", ["design"]),
        ("UI Design", ["design"]),
        ("UI", ["design"]),
        ("UX Dizajn", ["design"]),
        ("Wireframing", ["design"]),
        ("Prototyping", ["design"]),
        ("Scrum", ["product"]),
        ("Product Management", ["product"]),
        ("Project Management", ["product"]),
        ("Menadzment", ["product"]),
        ("Full Stack", ["full-stack"]),
        ("Fullstack", ["full-stack"]),
        ("MERN", ["full-stack"]),
        ("MEAN Stack", ["full-stack"]));

    /// <summary>
    /// True when the source taxonomy explicitly says the listing is not IT.
    /// Such listings are excluded from every role, including "all".
    /// </summary>
    public static bool IsNonIt(JobTaxonomy? taxonomy)
    {
        if (taxonomy is null)
        {
            return false;
        }

        if (taxonomy.Position is not null
            && NonItPositions.Contains(SerbianText.Normalize(taxonomy.Position)))
        {
            return true;
        }

        return taxonomy.Domains is not null
            && taxonomy.Domains.Any(domain =>
                SerbianText.Normalize(domain) == NonItDomainKey);
    }

    /// <summary>
    /// True when a curated standardized position or domain confirms the
    /// listing is IT, even if the title alone lacks tech wording.
    /// </summary>
    public static bool IsVerifiedTech(JobTaxonomy? taxonomy)
    {
        if (taxonomy is null || IsNonIt(taxonomy))
        {
            return false;
        }

        if (taxonomy.Position is not null
            && PositionRoles.ContainsKey(SerbianText.Normalize(taxonomy.Position)))
        {
            return true;
        }

        return taxonomy.Domains is not null
            && taxonomy.Domains.Any(domain =>
                DomainRoles.ContainsKey(SerbianText.Normalize(domain)));
    }

    /// <summary>
    /// A listing is IT when its title reads like a tech role or when a curated
    /// source signal confirms it; explicit non-IT signals always win.
    /// </summary>
    public static bool IsTechRelevant(string? title, JobTaxonomy? taxonomy = null)
    {
        if (IsNonIt(taxonomy))
        {
            return false;
        }

        return TechRelevance.IsTech(title) || IsVerifiedTech(taxonomy);
    }

    /// <summary>
    /// Role match for a single listing: explicit non-IT taxonomies are
    /// rejected, then the title decides, then curated position/domain signals,
    /// and finally conservative tags when no stronger role signal exists.
    /// </summary>
    public static bool Matches(JobRole role, string? title, JobTaxonomy? taxonomy = null)
    {
        if (IsNonIt(taxonomy))
        {
            return false;
        }

        if (role.Matches(title))
        {
            return true;
        }

        if (taxonomy is null)
        {
            return false;
        }

        var hasStrongRoleSignal = false;

        if (taxonomy.Position is not null
            && PositionRoles.TryGetValue(SerbianText.Normalize(taxonomy.Position), out var positionRoles))
        {
            if (positionRoles.Contains(role.Id, StringComparer.Ordinal))
            {
                return true;
            }

            hasStrongRoleSignal = positionRoles.Length > 0;
        }

        if (taxonomy.Domains is not null)
        {
            foreach (var domain in taxonomy.Domains)
            {
                if (DomainRoles.TryGetValue(SerbianText.Normalize(domain), out var domainRoles))
                {
                    if (domainRoles.Contains(role.Id, StringComparer.Ordinal))
                    {
                        return true;
                    }

                    hasStrongRoleSignal = true;
                }
            }
        }

        if (hasStrongRoleSignal || taxonomy.Tags is null)
        {
            return false;
        }

        foreach (var tag in taxonomy.Tags)
        {
            if (TagRoles.TryGetValue(SerbianText.Normalize(tag), out var tagRoles)
                && tagRoles.Contains(role.Id, StringComparer.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<string, string[]> BuildMap(
        params (string Key, string[] Roles)[] entries)
    {
        var map = new Dictionary<string, string[]>(StringComparer.Ordinal);

        foreach (var (key, roles) in entries)
        {
            map[SerbianText.Normalize(key)] = roles;
        }

        return map;
    }

    private static HashSet<string> BuildSet(params string[] values) =>
        values.Select(SerbianText.Normalize).ToHashSet(StringComparer.Ordinal);
}
