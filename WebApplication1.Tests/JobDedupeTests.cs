using SerbianJobFinder.Models;
using SerbianJobFinder.Services;
using Xunit;

namespace WebApplication1.Tests;

public sealed class JobDedupeTests
{
    private static JobPosting Job(string title, string company, string id = "src:1") => new()
    {
        Id = id,
        Title = title,
        Company = company,
        Url = "https://example.com/job",
        SourceId = "helloworld",
        SourceLabel = "HelloWorld"
    };

    [Theory]
    [InlineData("Acme d.o.o.", "acme")]
    [InlineData("Acme DOO", "acme")]
    [InlineData("Acme d o o", "acme")]
    [InlineData("Acme a.d.", "acme")]
    [InlineData("Acme A.D.", "acme")]
    [InlineData("Acme a d", "acme")]
    [InlineData("Acme LLC", "acme")]
    [InlineData("Acme Inc.", "acme")]
    [InlineData("Acme GmbH", "acme")]
    [InlineData("Acme Ltd", "acme")]
    [InlineData("Acme Limited", "acme")]
    [InlineData("Acme Corp", "acme")]
    [InlineData("Acme Corporation", "acme")]
    [InlineData("Acme PLC", "acme")]
    [InlineData("Acme Co", "acme")]
    [InlineData("Acme KG", "acme")]
    [InlineData("Acme RS", "acme")]
    [InlineData("Acme Srbija", "acme")]
    [InlineData("Acme Serbia", "acme")]
    [InlineData("Acme d.o.o. Beograd", "acme d.o.o. beograd")]
    public void CompanyKey_StripsTrailingLegalSuffixes(string input, string expected)
    {
        Assert.Equal(expected, JobDedupe.CompanyKey(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Company not listed")]
    [InlineData("Firma nije navedena")]
    [InlineData("Nepoznata firma")]
    [InlineData("Unknown company")]
    public void CompanyKey_GenericOrMissingCompanyIsEmpty(string input)
    {
        Assert.Equal(string.Empty, JobDedupe.CompanyKey(input));
    }

    [Fact]
    public void Key_SameRoleAndCompanyWithDifferentSuffixesMatches()
    {
        var first = Job("Senior Software Engineer", "Acme d.o.o.", "infostud:1");
        var second = Job("Senior Software Engineer", "Acme LLC", "linkedin:2");

        Assert.Equal(JobDedupe.Key(first), JobDedupe.Key(second));
    }

    [Fact]
    public void Key_FoldsCyrillicAndLatinCompanyAndTitle()
    {
        var latin = Job("Softverski inženjer", "Firma d.o.o.", "helloworld:1");
        var cyrillic = Job("Софтверски инжењер", "Фирма", "joberty:2");

        Assert.Equal(JobDedupe.Key(latin), JobDedupe.Key(cyrillic));
    }

    [Fact]
    public void Key_DifferentCompaniesDoNotMatch()
    {
        var first = Job("Software Engineer", "Acme", "helloworld:1");
        var second = Job("Software Engineer", "Globex", "helloworld:2");

        Assert.NotEqual(JobDedupe.Key(first), JobDedupe.Key(second));
    }

    [Fact]
    public void Key_GenericCompanyFallsBackToJobId()
    {
        var first = Job("Software Engineer", "Company not listed", "wwr:1");
        var second = Job("Software Engineer", JobDedupe.UnlistedCompany, "remoteok:2");

        Assert.NotEqual(JobDedupe.Key(first), JobDedupe.Key(second));
        Assert.Contains("id:wwr:1", JobDedupe.Key(first));
    }

    [Fact]
    public void UnlistedCompany_IsSerbian()
    {
        Assert.Equal("Firma nije navedena", JobDedupe.UnlistedCompany);
    }
}
