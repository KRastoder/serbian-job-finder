using SerbianJobFinder.Roles;
using Xunit;

namespace WebApplication1.Tests;

public sealed class SerbianTextTests
{
    [Theory]
    [InlineData("Софтверски инжењер", "softverski inzenjer")]
    [InlineData("Развој софтвера", "razvoj softvera")]
    [InlineData("Мрежни администратор", "mrezni administrator")]
    [InlineData("Љубав", "ljubav")]
    [InlineData("Његош", "njegos")]
    [InlineData("Ђорђе", "djordje")]
    public void Fold_TransliteratesCyrillic(string input, string expected)
    {
        Assert.Equal(expected, SerbianText.Fold(input));
    }

    [Theory]
    [InlineData("Softverski inženjer", "softverski inzenjer")]
    [InlineData("Niš", "nis")]
    [InlineData("Kragujevac", "kragujevac")]
    [InlineData("Đorđe", "dorde")]
    [InlineData("č ć š ž đ", "c c s z d")]
    public void Fold_RemovesDiacritics(string input, string expected)
    {
        Assert.Equal(expected, SerbianText.Fold(input));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    public void Fold_HandlesMissingText(string? input, string expected)
    {
        Assert.Equal(expected, SerbianText.Fold(input));
    }

    [Theory]
    [InlineData("C# Developer", "c# developer")]
    [InlineData("Senior .NET Engineer", "senior .net engineer")]
    [InlineData("Node.js / TypeScript", "node.js typescript")]
    [InlineData("Full-Stack  Developer", "full stack developer")]
    [InlineData("  React   (Remote)  ", "react remote")]
    [InlineData("Frontend/Backend", "frontend backend")]
    public void Normalize_KeepsTechnicalTokensAndCollapsesSeparators(string input, string expected)
    {
        Assert.Equal(expected, SerbianText.Normalize(input));
    }

    [Fact]
    public void Normalize_FoldsCyrillicToLatin()
    {
        Assert.Equal(
            SerbianText.Normalize("Softverski inženjer"),
            SerbianText.Normalize("Софтверски инжењер"));
    }
}
