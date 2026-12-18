using SerbianJobFinder.Roles;
using Xunit;

namespace WebApplication1.Tests;

public sealed class RoleCatalogTests
{
    public static TheoryData<string> RoleIds()
    {
        var data = new TheoryData<string>();
        foreach (var role in RoleCatalog.Roles)
        {
            data.Add(role.Id);
        }

        return data;
    }

    [Fact]
    public void Roles_HaveSerbianLabelsAndElevenEntries()
    {
        Assert.Equal(11, RoleCatalog.Roles.Count);
        Assert.Equal("Svi IT poslovi", RoleCatalog.Resolve("all")!.Label);
        Assert.Equal("Full Stack programer", RoleCatalog.Resolve("full-stack")!.Label);
        Assert.Equal("QA / testiranje", RoleCatalog.Resolve("qa")!.Label);
        Assert.Equal("Podaci / AI / ML", RoleCatalog.Resolve("data")!.Label);
        Assert.Equal("Bezbednost", RoleCatalog.Resolve("security")!.Label);
        Assert.Equal("Proizvod / projektni menadžment", RoleCatalog.Resolve("product")!.Label);
    }

    [Theory]
    [MemberData(nameof(RoleIds))]
    public void Resolve_IsCaseInsensitiveForEveryRole(string id)
    {
        Assert.NotNull(RoleCatalog.Resolve(id.ToUpperInvariant()));
    }

    [Fact]
    public void Resolve_DefaultsAndUnknown()
    {
        Assert.Equal("all", RoleCatalog.Resolve(null)!.Id);
        Assert.Equal("all", RoleCatalog.Resolve("")!.Id);
        Assert.Null(RoleCatalog.Resolve("nepostojeca-uloga"));
    }

    [Theory]
    [InlineData("frontend", "Frontend програмер")]
    [InlineData("frontend", "React developer")]
    [InlineData("backend", "Python програмер")]
    [InlineData("backend", "Senior .NET Engineer")]
    [InlineData("backend", "C# Developer")]
    [InlineData("full-stack", "Full Stack програмер")]
    [InlineData("mobile", "Android програмер")]
    [InlineData("mobile", "Flutter Developer")]
    [InlineData("devops", "Систем администратор")]
    [InlineData("devops", "DevOps Engineer")]
    [InlineData("qa", "Тестирање софтвера")]
    [InlineData("qa", "QA Engineer")]
    [InlineData("data", "Машинско учење инжењер")]
    [InlineData("data", "Data Scientist")]
    [InlineData("security", "Сајбер безбедност аналитичар")]
    [InlineData("design", "UX/UI дизајнер")]
    [InlineData("product", "Пројектни менаџер")]
    public void Matches_RecognizesLatinAndCyrillicTitles(string roleId, string title)
    {
        var role = RoleCatalog.Resolve(roleId)!;
        Assert.True(role.Matches(title));
    }

    [Fact]
    public void Matches_AllRoleMatchesEverything()
    {
        Assert.True(RoleCatalog.Resolve("all")!.Matches("Bilo šta"));
        Assert.True(RoleCatalog.Resolve("all")!.Matches(null));
    }

    [Fact]
    public void Matches_FrontendDoesNotMatchUnrelatedBackendTitle()
    {
        var frontend = RoleCatalog.Resolve("frontend")!;
        Assert.False(frontend.Matches("Senior Java Backend Engineer"));
    }

    [Theory]
    [InlineData("backend", "Program Manager, Escalation Management", false)]
    [InlineData("backend", "Scala Developer", true)]
    [InlineData("backend", "Senior Java Developer", true)]
    [InlineData("backend", "JavaScript Developer", false)]
    [InlineData("backend", "Node.js Developer", true)]
    [InlineData("frontend", "JavaScript Developer", true)]
    [InlineData("frontend", "React Native Developer", true)]
    [InlineData("security", "Social Media Manager", false)]
    [InlineData("security", "SOC Analyst", true)]
    [InlineData("qa", "QA Engineer", true)]
    [InlineData("qa", "Testiranje softvera", true)]
    [InlineData("qa", "Qatar Ambassador", false)]
    [InlineData("design", "UI/UX Designer", true)]
    [InlineData("design", "Build Engineer", false)]
    [InlineData("product", "Program Manager, Escalation Management", true)]
    [InlineData("product", "Senior Product Manager", true)]
    public void Matches_UsesWordStartBoundariesWithoutEscalationFalsePositives(
        string roleId,
        string title,
        bool expected)
    {
        var role = RoleCatalog.Resolve(roleId)!;
        Assert.Equal(expected, role.Matches(title));
    }

    [Fact]
    public void AllRole_FetchesVerifiedManagementCategory()
    {
        var all = RoleCatalog.Resolve("all")!;

        Assert.Contains("menadzment", all.HelloWorldCategories);
        Assert.DoesNotContain("it-menadzment", all.HelloWorldCategories);
        Assert.DoesNotContain("product-management", all.HelloWorldCategories);
        Assert.DoesNotContain("css", all.HelloWorldCategories);
        Assert.DoesNotContain("dotnet", all.HelloWorldCategories);
        Assert.DoesNotContain("kubernetes", all.HelloWorldCategories);
    }

    [Theory]
    [InlineData("Senior Software Engineer")]
    [InlineData("Софтверски инжењер")]
    [InlineData("Развој софтвера")]
    [InlineData("IT подршка корисницима")]
    [InlineData("Мрежни администратор")]
    [InlineData("Тестирање софтвера")]
    [InlineData("Data Engineer")]
    [InlineData("Product Designer")]
    [InlineData("Project Manager")]
    [InlineData("Programeri softvera")]
    [InlineData("Softverski programera")]
    public void TechRelevance_AcceptsTechTitlesInLatinAndCyrillic(string title)
    {
        Assert.True(TechRelevance.IsTech(title));
    }

    [Theory]
    [InlineData("Commercial Manager")]
    [InlineData("Продавац у продавници")]
    [InlineData("Warehouse Worker")]
    [InlineData("Accountant")]
    [InlineData("")]
    [InlineData(null)]
    public void TechRelevance_RejectsNonTechTitles(string? title)
    {
        Assert.False(TechRelevance.IsTech(title));
    }
}
