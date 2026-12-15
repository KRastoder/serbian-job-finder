using SerbianJobFinder.Roles;
using Xunit;

namespace WebApplication1.Tests;

public sealed class SeniorityClassifierTests
{
    [Theory]
    [InlineData("Software Engineering Intern", "intern")]
    [InlineData("Internship – Backend", "intern")]
    [InlineData("Praksa – Softverski inženjer", "intern")]
    [InlineData("Практикант", "intern")]
    [InlineData("Студент програмер", "intern")]
    public void Detect_Intern(string title, string expected)
    {
        Assert.Equal(expected, SeniorityClassifier.Detect(title));
    }

    [Theory]
    [InlineData("Junior Software Engineer", "junior")]
    [InlineData("Jr. Developer", "junior")]
    [InlineData("Млађи програмер", "junior")]
    [InlineData("Приправник", "junior")]
    [InlineData("Pripravnik – QA", "junior")]
    public void Detect_Junior(string title, string expected)
    {
        Assert.Equal(expected, SeniorityClassifier.Detect(title));
    }

    [Theory]
    [InlineData("Senior Software Engineer", "senior")]
    [InlineData("Lead Developer", "senior")]
    [InlineData("Вођа тима", "senior")]
    [InlineData("Главни инжењер", "senior")]
    [InlineData("Архитекта софтвера", "senior")]
    [InlineData("Руководилац пројекта", "senior")]
    [InlineData("Engineering Manager", "senior")]
    public void Detect_Senior(string title, string expected)
    {
        Assert.Equal(expected, SeniorityClassifier.Detect(title));
    }

    [Theory]
    [InlineData("Medior Software Engineer", "medior")]
    [InlineData("Mid-level Developer", "medior")]
    [InlineData("Средњи програмер", "medior")]
    [InlineData("Software Engineer", "medior")]
    [InlineData("Развојни програмер", "medior")]
    public void Detect_MediorAndDefault(string title, string expected)
    {
        Assert.Equal(expected, SeniorityClassifier.Detect(title));
    }

    [Theory]
    [InlineData("Software Engineer", "Senior", "senior")]
    [InlineData("Software Engineer", "Nepoznato", "medior")]
    [InlineData("Software Engineer", "Praksa", "intern")]
    [InlineData("Software Engineer", "Pripravnik", "junior")]
    [InlineData("Software Engineer", "Главни", "senior")]
    [InlineData("Software Engineer", "Srednji", "medior")]
    public void Detect_UsesHintWhenTitleIsGeneric(string title, string hint, string expected)
    {
        Assert.Equal(expected, SeniorityClassifier.Detect(title, hint));
    }

    [Fact]
    public void ParseFilter_EmptyOrAllMeansNoFilter()
    {
        Assert.Null(SeniorityClassifier.ParseFilter(null));
        Assert.Null(SeniorityClassifier.ParseFilter(""));
        Assert.Null(SeniorityClassifier.ParseFilter("intern,junior,medior,senior"));
        Assert.Null(SeniorityClassifier.ParseFilter("nepoznato"));
    }

    [Fact]
    public void ParseFilter_KeepsKnownSubset()
    {
        var filter = SeniorityClassifier.ParseFilter("junior, SENIOR, junior, nista");

        Assert.NotNull(filter);
        Assert.Equal(2, filter!.Count);
        Assert.Contains("junior", filter);
        Assert.Contains("senior", filter);
    }
}
