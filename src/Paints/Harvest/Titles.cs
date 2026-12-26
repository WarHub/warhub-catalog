using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>How the title of a page becomes the name of a paint, as far as the makers agree on it.</summary>
internal static partial class Titles
{
    /// <summary>
    /// "LIGHT EARTH" is "Light Earth". A word keeps its letters when it is not all capitals, has a digit (FS36176), is
    /// initials (U.S.) or is one of the brand's own words.
    /// </summary>
    public static string Capitalised(string title, PaintMakerHarvest rules) => Word().Replace(title, match =>
    {
        var word = match.Value;
        if (rules.Misspelt.TryGetValue(word, out var right)) return right;
        if (rules.Words.Contains(word, StringComparer.Ordinal) || word.Any(char.IsAsciiDigit) || Initials().IsMatch(word)) return word;
        var rest = word[1..];
        return char.ToUpperInvariant(word[0]) + (rest == rest.ToUpperInvariant() ? rest.ToLowerInvariant() : rest);
    });

    /// <summary>The text without everything that fits, trimmed.</summary>
    public static string Without(this string text, Regex around) => around.Replace(text, "").Trim();

    [GeneratedRegex(@"(?<![\p{L}\p{N}_'])[\p{L}\p{N}][\p{L}\p{N}']*(?:\.[A-Z](?![a-z]))*(?![\p{L}\p{N}_])", RegexOptions.CultureInvariant)] private static partial Regex Word();
    [GeneratedRegex(@"^(?:[A-Z]\.)*[A-Z]\z", RegexOptions.CultureInvariant)] private static partial Regex Initials();
}
