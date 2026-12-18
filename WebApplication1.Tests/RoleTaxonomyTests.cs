using SerbianJobFinder.Roles;
using Xunit;

namespace WebApplication1.Tests;

public sealed class RoleTaxonomyTests
{
    private const string NeutralTitle = "Xyzzy plugh";

    [Theory]
    [InlineData("Full stack developer", "full-stack")]
    [InlineData("Backend developer", "backend")]
    [InlineData("Python Developer", "backend")]
    [InlineData("PHP Developer", "backend")]
    [InlineData("C#/C++ Developer", "backend")]
    [InlineData("Embedded Software Developer", "backend")]
    [InlineData("Automation QA Engineer", "qa")]
    [InlineData("IT Test Developer", "qa")]
    [InlineData("Quality Assurance", "qa")]
    [InlineData("AI Engineer", "data")]
    [InlineData("Big Data Specialist", "data")]
    [InlineData("Data Warehouse / Business Intelligence Developer", "data")]
    [InlineData("Data Analyst", "data")]
    [InlineData("Database Administrator", "data")]
    [InlineData("Security Expert", "security")]
    [InlineData("UX / UI / WEB Designer", "design")]
    [InlineData("grafički dizajner", "design")]
    [InlineData("Product Manager", "product")]
    [InlineData("IT Project Manager", "product")]
    [InlineData("Delivery Manager", "product")]
    [InlineData("IT Manager", "product")]
    [InlineData("IT Analyst", "product")]
    [InlineData("Poslovni analitičar", "product")]
    [InlineData("Team Lead", "product")]
    [InlineData("DevOps System Administrator / Engineer", "devops")]
    [InlineData("Linux System Administrator", "devops")]
    [InlineData("System Engineer", "devops")]
    [InlineData("System Administrator", "devops")]
    [InlineData("Windows System Administrator", "devops")]
    [InlineData("IT Administrator", "devops")]
    public void InfostudPosition_MapsToExpectedRole(string position, string roleId)
    {
        var taxonomy = new JobTaxonomy(Position: position);
        var role = RoleCatalog.Resolve(roleId)!;

        Assert.True(RoleTaxonomy.IsVerifiedTech(taxonomy));
        Assert.True(RoleTaxonomy.IsTechRelevant(NeutralTitle, taxonomy));
        Assert.True(RoleTaxonomy.Matches(role, NeutralTitle, taxonomy));
    }

    [Theory]
    [InlineData("IT Help Desk / Support")]
    [InlineData("IT Technician")]
    [InlineData("Consultant for Business Software")]
    [InlineData("IT praktikant")]
    [InlineData("IT Technical Writer")]
    [InlineData("Microsoft Dynamics NAV Consultant")]
    [InlineData("IT Specialist")]
    [InlineData("ERP/SAP/ABAP Consultant")]
    [InlineData("Software Developer / Programmer / Engineer")]
    [InlineData("Technical Lead")]
    [InlineData("Solution Architect")]
    [InlineData("IT Architect")]
    public void InfostudPosition_ItOnlyConfirmsTechWithoutForcingASpecificRole(string position)
    {
        var taxonomy = new JobTaxonomy(Position: position);

        Assert.False(RoleTaxonomy.IsNonIt(taxonomy));
        Assert.True(RoleTaxonomy.IsVerifiedTech(taxonomy));
        Assert.True(RoleTaxonomy.IsTechRelevant(NeutralTitle, taxonomy));
        Assert.True(RoleTaxonomy.Matches(RoleCatalog.Resolve("all")!, NeutralTitle, taxonomy));

        foreach (var role in RoleCatalog.Roles.Where(role => role.Id != "all"))
        {
            Assert.False(RoleTaxonomy.Matches(role, NeutralTitle, taxonomy));
        }
    }

    [Theory]
    [InlineData("majstor", "Hotelski majstor - tehničar")]
    [InlineData("elektroinženjer", "PLC Programmer Beckhoff TwinCAT3")]
    [InlineData("krupije", "Roulette Experience Lead")]
    [InlineData("marketing menadžer", "International Affiliate Marketing Manager (iGaming)")]
    [InlineData("marketing referent", "Marketing Specialist (German required)")]
    [InlineData("Prodajni savetnik", "Sales - Business Development Manager (Srbija, EU, SAD)")]
    [InlineData("Referent za ljudske resurse", "HR & Office Coordinator")]
    [InlineData("SEO Specialist", "SEO & GEO Specialist")]
    [InlineData("serviser", "Tehničar - serviser i instalater računarske opreme")]
    [InlineData("diplomirani matematičar", "Game Mathematician")]
    [InlineData("administrativni radnik", "Guided Transcription Operator")]
    [InlineData("Menadžer prodaje", "Menadžer prodaje - Enterprise ICT")]
    [InlineData("praktikant u ekonomiji", "Praktikant u oblasti implementacije digitalnih rešenja")]
    [InlineData("Servisni inženjer u elektrotehnici", "Commissioning Engineer")]
    [InlineData("asistent u medijima", "Assistant Editor")]
    [InlineData("službenik za prijem i pomoć klijentima", "Customer Support Representative")]
    [InlineData("prodavac", "Prodavac u knjižari")]
    [InlineData("radnik na pripremi za štampu", "Radnik na pripremi za štampu")]
    [InlineData("Dizajner nameštaja", "Dizajner nameštaja")]
    [InlineData("tehnolog za ambalažu i materijale", "Tehnolog za ambalažu i materijale")]
    [InlineData("content manager", "Content Manager")]
    public void InfostudNonItPositions_AreExcludedFromEveryRole(string position, string title)
    {
        var taxonomy = new JobTaxonomy(Position: position);

        Assert.True(RoleTaxonomy.IsNonIt(taxonomy));
        Assert.False(RoleTaxonomy.IsVerifiedTech(taxonomy));
        Assert.False(RoleTaxonomy.IsTechRelevant(title, taxonomy));

        foreach (var role in RoleCatalog.Roles)
        {
            Assert.False(RoleTaxonomy.Matches(role, title, taxonomy));
        }
    }

    [Theory]
    [InlineData("Backend", "backend")]
    [InlineData("QA", "qa")]
    [InlineData("Fullstack", "full-stack")]
    [InlineData("Mobile", "mobile")]
    [InlineData("Data Science", "data")]
    [InlineData("Cyber security", "security")]
    [InlineData("DevOps", "devops")]
    [InlineData("Product Management", "product")]
    [InlineData("IT Management", "product")]
    public void JobertyDomain_MapsToExpectedRole(string domain, string roleId)
    {
        var taxonomy = new JobTaxonomy(Domains: [domain]);
        var role = RoleCatalog.Resolve(roleId)!;

        Assert.True(RoleTaxonomy.IsVerifiedTech(taxonomy));
        Assert.True(RoleTaxonomy.IsTechRelevant(NeutralTitle, taxonomy));
        Assert.True(RoleTaxonomy.Matches(role, NeutralTitle, taxonomy));
    }

    [Fact]
    public void JobertyNonItDomain_IsExcludedFromAllRolesEvenWhenTitleOrTagsMatch()
    {
        var taxonomy = new JobTaxonomy(
            Domains: ["Non-IT"],
            Tags: ["SQL", "Java", "Jira"]);

        Assert.True(RoleTaxonomy.IsNonIt(taxonomy));
        Assert.False(RoleTaxonomy.IsVerifiedTech(taxonomy));
        Assert.False(RoleTaxonomy.IsTechRelevant("HR IT Solutions Analyst", taxonomy));

        foreach (var role in RoleCatalog.Roles)
        {
            Assert.False(RoleTaxonomy.Matches(role, "HR IT Solutions Analyst", taxonomy));
            Assert.False(RoleTaxonomy.Matches(role, "Data Analyst", taxonomy));
        }
    }

    [Fact]
    public void JobertyDomain_ConfirmsTechWhenTitleAloneDoesNot()
    {
        var taxonomy = new JobTaxonomy(Domains: ["DevOps"]);

        Assert.False(TechRelevance.IsTech("Wordpress Advanced support guide"));
        Assert.True(RoleTaxonomy.IsTechRelevant("Wordpress Advanced support guide", taxonomy));
        Assert.True(RoleTaxonomy.Matches(
            RoleCatalog.Resolve("devops")!,
            "Wordpress Advanced support guide",
            taxonomy));
        Assert.True(RoleTaxonomy.Matches(
            RoleCatalog.Resolve("all")!,
            "Wordpress Advanced support guide",
            taxonomy));
    }

    [Fact]
    public void InfostudPosition_ConfirmsTechWhenTitleIsSerbianWithoutEnglishKeywords()
    {
        var taxonomy = new JobTaxonomy(Position: "IT Technician");

        Assert.False(TechRelevance.IsTech("IT tehničar"));
        Assert.True(RoleTaxonomy.IsTechRelevant("IT tehničar", taxonomy));
        Assert.True(RoleTaxonomy.Matches(RoleCatalog.Resolve("all")!, "IT tehničar", taxonomy));
    }

    [Fact]
    public void TitleIsCheckedFirst_AndTaxonomyCanAddAnotherRole()
    {
        var taxonomy = new JobTaxonomy(Position: "Product Manager");

        Assert.True(RoleTaxonomy.Matches(
            RoleCatalog.Resolve("backend")!,
            "Senior Backend Engineer",
            taxonomy));
        Assert.True(RoleTaxonomy.Matches(
            RoleCatalog.Resolve("product")!,
            "Senior Backend Engineer",
            taxonomy));
    }

    [Fact]
    public void Tags_AreFallbackForGenericDeveloperPositions()
    {
        var taxonomy = new JobTaxonomy(
            Position: "Software Developer / Programmer / Engineer",
            Tags: ["Java", "SQL", "Programiranje"]);

        Assert.True(RoleTaxonomy.IsVerifiedTech(taxonomy));
        Assert.True(RoleTaxonomy.Matches(RoleCatalog.Resolve("backend")!, NeutralTitle, taxonomy));
        Assert.False(RoleTaxonomy.Matches(RoleCatalog.Resolve("frontend")!, NeutralTitle, taxonomy));
        Assert.False(RoleTaxonomy.Matches(RoleCatalog.Resolve("data")!, NeutralTitle, taxonomy));
    }

    [Fact]
    public void Tags_DoNotOverrideAStrongPositionOrDomainSignal()
    {
        var taxonomy = new JobTaxonomy(
            Position: "Product Manager",
            Tags: ["Node", "React Native", "AWS", "TypeScript"]);

        Assert.True(RoleTaxonomy.Matches(
            RoleCatalog.Resolve("product")!,
            "Product Manager (Mobile) - Remote",
            taxonomy));
        Assert.False(RoleTaxonomy.Matches(
            RoleCatalog.Resolve("backend")!,
            "Product Manager (Mobile) - Remote",
            taxonomy));
        Assert.False(RoleTaxonomy.Matches(
            RoleCatalog.Resolve("mobile")!,
            "Product Manager (Mobile) - Remote",
            taxonomy));
        Assert.False(RoleTaxonomy.Matches(
            RoleCatalog.Resolve("devops")!,
            "Product Manager (Mobile) - Remote",
            taxonomy));
        Assert.False(RoleTaxonomy.Matches(
            RoleCatalog.Resolve("frontend")!,
            "Product Manager (Mobile) - Remote",
            taxonomy));
    }

    [Fact]
    public void Tags_MapUnambiguousTechnologiesWhenNothingStrongerExists()
    {
        Assert.True(RoleTaxonomy.Matches(
            RoleCatalog.Resolve("design")!,
            NeutralTitle,
            new JobTaxonomy(Tags: ["Figma", "Sketch"])));
        Assert.True(RoleTaxonomy.Matches(
            RoleCatalog.Resolve("qa")!,
            NeutralTitle,
            new JobTaxonomy(Tags: ["Cypress"])));
        Assert.True(RoleTaxonomy.Matches(
            RoleCatalog.Resolve("frontend")!,
            NeutralTitle,
            new JobTaxonomy(Tags: ["React"])));
        Assert.True(RoleTaxonomy.Matches(
            RoleCatalog.Resolve("mobile")!,
            NeutralTitle,
            new JobTaxonomy(Tags: ["React Native"])));
        Assert.False(RoleTaxonomy.Matches(
            RoleCatalog.Resolve("frontend")!,
            NeutralTitle,
            new JobTaxonomy(Tags: ["React Native"])));
        Assert.False(RoleTaxonomy.IsVerifiedTech(new JobTaxonomy(Tags: ["Figma"])));
    }
}
