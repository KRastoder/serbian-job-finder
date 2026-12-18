using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;
using Xunit;

namespace WebApplication1.Tests;

public sealed class JobFiltersTests
{
    private static JobPosting Job(
        string? location = null,
        string? workMode = null,
        string sourceId = "infostud") => new()
    {
        Id = $"{sourceId}:1",
        Title = "Software Engineer",
        Company = "Acme",
        Location = location,
        WorkMode = workMode,
        Url = "https://example.com/job",
        SourceId = sourceId,
        SourceLabel = sourceId
    };

    [Theory]
    [InlineData("Beograd")]
    [InlineData("Belgrade")]
    [InlineData("Београд")]
    [InlineData("Belgrade, Serbia")]
    [InlineData("Novi Beograd")]
    public void Location_BeogradMatchesSerbianAndEnglishSpellings(string location)
    {
        Assert.True(JobLocationCatalog.Matches(Job(location), JobLocationCatalog.Beograd));
    }

    [Fact]
    public void Location_NoviSadMatches()
    {
        Assert.True(JobLocationCatalog.Matches(Job("Novi Sad"), "novi-sad"));
        Assert.True(JobLocationCatalog.Matches(Job("Нови Сад"), "novi-sad"));
        Assert.False(JobLocationCatalog.Matches(Job("Beograd"), "novi-sad"));
    }

    [Fact]
    public void Location_NisMatchesSerbianSpellingsButNotTunis()
    {
        Assert.True(JobLocationCatalog.Matches(Job("Niš"), "nis"));
        Assert.True(JobLocationCatalog.Matches(Job("Ниш"), "nis"));
        Assert.True(JobLocationCatalog.Matches(Job("Nis, Serbia"), "nis"));
        Assert.False(JobLocationCatalog.Matches(Job("Tunis"), "nis"));
    }

    [Fact]
    public void Location_KragujevacMatches()
    {
        Assert.True(JobLocationCatalog.Matches(Job("Kragujevac, Serbia"), "kragujevac"));
        Assert.True(JobLocationCatalog.Matches(Job("Крагујевац"), "kragujevac"));
        Assert.False(JobLocationCatalog.Matches(Job("Beograd"), "kragujevac"));
    }

    [Theory]
    [InlineData("Subotica", "subotica")]
    [InlineData("Суботица", "subotica")]
    [InlineData("Čačak", "cacak")]
    [InlineData("Cacak, Serbia", "cacak")]
    [InlineData("Чачак", "cacak")]
    [InlineData("Kraljevo", "kraljevo")]
    [InlineData("Краљево", "kraljevo")]
    [InlineData("Novi Pazar", "novi-pazar")]
    [InlineData("Нови Пазар", "novi-pazar")]
    [InlineData("Pančevo", "pancevo")]
    [InlineData("Pancevo", "pancevo")]
    [InlineData("Панчево", "pancevo")]
    [InlineData("Zrenjanin", "zrenjanin")]
    [InlineData("Зрењанин", "zrenjanin")]
    [InlineData("Šabac", "sabac")]
    [InlineData("Sabac, Serbia", "sabac")]
    [InlineData("Шабац", "sabac")]
    [InlineData("Užice", "uzice")]
    [InlineData("Uzice", "uzice")]
    [InlineData("Ужице", "uzice")]
    public void Location_ExtendedSerbianCitiesMatch(string location, string locationId)
    {
        Assert.True(JobLocationCatalog.Matches(Job(location), locationId));
        Assert.False(JobLocationCatalog.Matches(Job("Beograd"), locationId));
    }

    [Fact]
    public void Location_CatalogExposesAllCityOptions()
    {
        Assert.Equal(15, JobLocationCatalog.Options.Count);
        Assert.Equal(
            [
                "sve", "beograd", "novi-sad", "nis", "kragujevac", "subotica",
                "cacak", "kraljevo", "novi-pazar", "pancevo", "zrenjanin",
                "sabac", "uzice", "remote", "inostranstvo"
            ],
            JobLocationCatalog.Options.Select(option => option.Id));
        Assert.False(JobLocationCatalog.Matches(Job("Novi Sad"), "novi-pazar"));
    }

    [Theory]
    [InlineData(null, "Remote")]
    [InlineData("Remote", null)]
    [InlineData("Rad od kuće", null)]
    [InlineData("Beograd", "Remote")]
    public void Location_RemoteUsesWorkModeOrLocationText(string? location, string? workMode)
    {
        Assert.True(JobLocationCatalog.Matches(Job(location, workMode), JobLocationCatalog.Remote));
    }

    [Fact]
    public void Location_InostranstvoMatchesOnlyLocalAbroadListings()
    {
        var helloWorldAbroad = Job("Inostranstvo", "Remote", "helloworld");
        var helloWorldBelgrade = Job("Beograd", "On-site", "helloworld");
        var foreignBoard = Job("Worldwide", "Remote", "wwr");

        Assert.True(JobLocationCatalog.Matches(helloWorldAbroad, JobLocationCatalog.Inostranstvo));
        Assert.False(JobLocationCatalog.Matches(helloWorldBelgrade, JobLocationCatalog.Inostranstvo));
        Assert.False(JobLocationCatalog.Matches(foreignBoard, JobLocationCatalog.Inostranstvo));
    }

    [Fact]
    public void Location_AllMatchesEverything()
    {
        Assert.True(JobLocationCatalog.Matches(Job("Beograd"), "sve"));
        Assert.True(JobLocationCatalog.Matches(Job(), null));
        Assert.Equal("sve", JobLocationCatalog.NormalizeId("nepoznato"));
    }

    [Theory]
    [InlineData("Beograd", "Serbia")]
    [InlineData("Belgrade", "Serbia")]
    [InlineData("Niš", "Srbija")]
    [InlineData("Novi Sad, Vojvodina, Serbia", "Serbia")]
    [InlineData("Kraljevo", "Serbia")]
    [InlineData("Нови Пазар", "Serbia")]
    [InlineData("Панчево", "Serbia")]
    [InlineData("Rad od kuće", "Remote")]
    [InlineData("Remote", "Remote")]
    [InlineData(null, "Remote")]
    public void IsSerbiaRelated_KeepsSerbianAndRemoteCities(string? location, string? _)
    {
        Assert.True(JobLocationCatalog.IsSerbiaRelated(location));
    }

    [Theory]
    [InlineData("Zagreb, Croatia")]
    [InlineData("Bucharest, Romania")]
    [InlineData("Sofia, Bulgaria")]
    public void IsSerbiaRelated_DropsForeignCities(string location)
    {
        Assert.False(JobLocationCatalog.IsSerbiaRelated(location));
    }

    [Fact]
    public void WorkMode_RemoteMatchesExplicitAndTextual()
    {
        Assert.True(WorkModeCatalog.Matches(Job("Beograd", "Remote"), WorkModeCatalog.Remote));
        Assert.True(WorkModeCatalog.Matches(Job("Rad od kuće"), WorkModeCatalog.Remote));
        Assert.False(WorkModeCatalog.Matches(Job("Beograd", "On-site"), WorkModeCatalog.Remote));
    }

    [Fact]
    public void WorkMode_HybridMatches()
    {
        Assert.True(WorkModeCatalog.Matches(Job("Beograd", "Hybrid"), WorkModeCatalog.Hybrid));
        Assert.True(WorkModeCatalog.Matches(Job("Hibridno"), WorkModeCatalog.Hybrid));
        Assert.False(WorkModeCatalog.Matches(Job("Beograd", "On-site"), WorkModeCatalog.Hybrid));
    }

    [Fact]
    public void WorkMode_OnSiteMatchesExplicitAndLocalNullFallback()
    {
        Assert.True(WorkModeCatalog.Matches(Job("Beograd", "On-site"), WorkModeCatalog.OnSite));
        Assert.True(WorkModeCatalog.Matches(Job("Beograd"), WorkModeCatalog.OnSite));
        Assert.True(WorkModeCatalog.Matches(Job("Beograd", null, "jooble"), WorkModeCatalog.OnSite));
        Assert.False(WorkModeCatalog.Matches(Job("Beograd", null, "wwr"), WorkModeCatalog.OnSite));
        Assert.False(WorkModeCatalog.Matches(Job("Remote"), WorkModeCatalog.OnSite));
        Assert.False(WorkModeCatalog.Matches(Job("Beograd", "Remote"), WorkModeCatalog.OnSite));
    }

    [Theory]
    [InlineData("Rad od kuće", "Remote")]
    [InlineData("Work from home", "Remote")]
    [InlineData("Remote", "Remote")]
    [InlineData("Hibridno", "Hybrid")]
    [InlineData("Hybrid", "Hybrid")]
    [InlineData("Na lokaciji", "On-site")]
    [InlineData("Beograd", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void DetectFromText_ReadsWorkMode(string? text, string? expected)
    {
        Assert.Equal(expected, WorkModeCatalog.DetectFromText(text));
    }
}
