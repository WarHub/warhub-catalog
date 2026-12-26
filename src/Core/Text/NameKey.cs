using System.Text;
using System.Text.RegularExpressions;

namespace WarHub.Catalog.Core;

/// <summary>
/// When are two names the same? <see cref="Identity"/> answers for our own files, where it tells two paints apart.
/// <see cref="Letters"/> answers for others, who leave out a dash or an apostrophe: it only has to find what they mean.
/// </summary>
public static partial class NameKey
{
    /// <summary>Only a-z and 0-9: "Mc'Coy Grey" is <c>mccoygrey</c>. The Turkish İ is an i, which .NET would leave out.</summary>
    public static string Letters(string text) => NotLetter().Replace(text.Replace('İ', 'i').ToLowerInvariant(), "");

    /// <summary>Lower case, single spaces and no quotes around it, but with its punctuation: "Red-Brown" is not "Red Brown".</summary>
    public static string Identity(string text) =>
        Html.Spaced(text.Normalize(NormalizationForm.FormKC)).Trim('\'', '"', ' ').ToLowerInvariant();

    /// <summary>How much of both texts are letters that they have in the same order, from 0 to 1. Ochre and Ocher have four of five.</summary>
    public static double Likeness(string one, string other)
    {
        var common = new int[other.Length + 1]; // of the letters so far, by how many of the other text
        foreach (var letter in one)
        {
            var before = 0;
            for (var i = 1; i <= other.Length; i++) (before, common[i]) = (common[i], letter == other[i - 1] ? before + 1 : Math.Max(common[i], common[i - 1]));
        }
        return 2.0 * common[^1] / (one.Length + other.Length);
    }

    [GeneratedRegex("[^a-z0-9]+", RegexOptions.CultureInvariant)] private static partial Regex NotLetter();
}
