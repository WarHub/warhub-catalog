using System.Globalization;
using System.Text.RegularExpressions;

namespace WarHub.Catalog.Core;

/// <summary>The sizes of pots in the texts of Games Workshop's trade files: "BASE: AVERLAND SUNSET (12ML) (6-PACK)".</summary>
public static partial class Sizes
{
    /// <summary>Every size in the text, in its order.</summary>
    public static IReadOnlyList<int> PotsMl(string text) =>
        [.. Millilitres().Matches(text).Select(size => int.Parse(size.Groups[1].ValueSpan, CultureInfo.InvariantCulture))];

    /// <summary>The text with a space in the place of each size.</summary>
    public static string WithoutPots(string text) => Millilitres().Replace(text, " ");

    [GeneratedRegex(@"([0-9]{1,4})\s*ml\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Millilitres();
}
