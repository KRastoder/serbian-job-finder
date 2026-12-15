using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SerbianJobFinder.Roles;

/// <summary>
/// Folds Serbian text into one Latin, diacritic-free form so matching, city
/// detection and dedupe behave the same for "Софтверски инжењер",
/// "Softverski inženjer" and "softverski inzenjer".
/// </summary>
public static class SerbianText
{
    private static readonly Dictionary<char, string> Cyrillic = new()
    {
        ['А'] = "A", ['Б'] = "B", ['В'] = "V", ['Г'] = "G", ['Д'] = "D",
        ['Ђ'] = "Dj", ['Е'] = "E", ['Ж'] = "Z", ['З'] = "Z", ['И'] = "I",
        ['Ј'] = "J", ['К'] = "K", ['Л'] = "L", ['Љ'] = "Lj", ['М'] = "M",
        ['Н'] = "N", ['Њ'] = "Nj", ['О'] = "O", ['П'] = "P", ['Р'] = "R",
        ['С'] = "S", ['Т'] = "T", ['Ћ'] = "C", ['У'] = "U", ['Ф'] = "F",
        ['Х'] = "H", ['Ц'] = "C", ['Ч'] = "C", ['Џ'] = "Dz", ['Ш'] = "S",
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d",
        ['ђ'] = "dj", ['е'] = "e", ['ж'] = "z", ['з'] = "z", ['и'] = "i",
        ['ј'] = "j", ['к'] = "k", ['л'] = "l", ['љ'] = "lj", ['м'] = "m",
        ['н'] = "n", ['њ'] = "nj", ['о'] = "o", ['п'] = "p", ['р'] = "r",
        ['с'] = "s", ['т'] = "t", ['ћ'] = "c", ['у'] = "u", ['ф'] = "f",
        ['х'] = "h", ['ц'] = "c", ['ч'] = "c", ['џ'] = "dz", ['ш'] = "s"
    };

    private static readonly Regex Separators = new(@"[\s\-_/]+", RegexOptions.Compiled);
    private static readonly Regex Junk = new(@"[^a-z0-9#+.\s]", RegexOptions.Compiled);
    private static readonly Regex ExtraWhitespace = new(@"\s+", RegexOptions.Compiled);

    /// <summary>Transliterates Serbian Cyrillic and removes diacritics.</summary>
    public static string Fold(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);

        foreach (var character in value)
        {
            if (Cyrillic.TryGetValue(character, out var replacement))
            {
                builder.Append(replacement);
            }
            else
            {
                builder.Append(character);
            }
        }

        var decomposed = builder.ToString().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        builder.Clear();

        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(character switch
            {
                'đ' => 'd',
                'ø' => 'o',
                'æ' => 'a',
                'ß' => 's',
                _ => character
            });
        }

        return builder.ToString();
    }

    /// <summary>
    /// Normalized matching form: folded Latin, lowercase, punctuation turned
    /// into single spaces. Keeps technical tokens such as c#, .net and node.js.
    /// </summary>
    public static string Normalize(string? value)
    {
        var separated = Separators.Replace(Fold(value), " ");
        var cleaned = Junk.Replace(separated, " ");
        return ExtraWhitespace.Replace(cleaned, " ").Trim();
    }
}
