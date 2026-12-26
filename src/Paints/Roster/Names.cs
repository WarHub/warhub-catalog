using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>Names of paints, out of the texts in which Games Workshop writes them.</summary>
internal static partial class Names
{
    private static readonly string[] SmallWords = ["of", "the", "for", "and"];

    /// <summary>As the shop spells it now; else as it spells the paint's newest other release; else as a trade file does.</summary>
    public static void Give(IReadOnlyList<Pot> pots)
    {
        foreach (var paint in pots.GroupBy(pot => pot.Lineage, StringComparer.Ordinal))
        {
            foreach (var pot in paint.Where(pot => pot.Offers.Count > 0))
            {
                var names = pot.Offers.Select(offer => ShopLabel().Replace(offer.Row.Name, "")).Distinct(StringComparer.Ordinal).ToList();
                (pot.Name, pot.NameSource, pot.FormerNames) = (names[0], NameSource.Storefront, [.. names.Skip(1).Order(StringComparer.Ordinal)]);
            }
            var shown = paint.Where(pot => pot.Offers.Count > 0).OrderBy(pot => pot.Offers[0].Missed).ThenByDescending(pot => pot.Began).FirstOrDefault();
            foreach (var pot in paint.Where(pot => pot.Offers.Count == 0))
                (pot.Name, pot.NameSource) = shown is null ? (OfTradeFiles(pot), NameSource.Trade) : (shown.Name, NameSource.Storefront);
        }
    }

    /// <summary>The first text that leaves a name, the main code's before all others and the newest of a code first.</summary>
    private static string OfTradeFiles(Pot pot) =>
        pot.Codes.OrderBy(code => code != pot.MainCode).ThenByDescending(code => code.LastStart).SelectMany(code => code.TextsForName)
            .Select(text => WithCapitals(WithoutNotes(text))).FirstOrDefault(name => name != "") ?? pot.Key;

    /// <summary>
    /// What is left of a text without its label, sizes, packs and regions, and without the words that name no paint:
    /// "BASE: AVERLAND SUNSET (12ML) (6-PACK)" is AVERLAND SUNSET.
    /// </summary>
    public static string WithoutNotes(string text) => Html.Spaced(Note().Replace(PaintSets.WithoutLabel(text), " "));

    /// <summary>"MECH.STANDARD GREY", "XV-88" and "BLOOD FOR THE BLOOD GOD" are Mech.Standard Grey, XV-88 and Blood for the Blood God.</summary>
    private static string WithCapitals(string name) => string.Join(' ', name.ToLowerInvariant().Split(' ').Select((word, index) =>
        word.Any(char.IsAsciiDigit) ? word.ToUpperInvariant()
        : index > 0 && SmallWords.Contains(word, StringComparer.Ordinal) ? word
        : FirstLetter().Replace(word, letter => letter.Value.ToUpperInvariant())));

    [GeneratedRegex(@"\A[^:]*:\s*", RegexOptions.CultureInvariant)] private static partial Regex ShopLabel(); // "Technical Crackle: Mordant Earth"

    // The letter after an apostrophe or a hyphen stays small: Garaghak's Sewer, Gore-grunta Fur.
    [GeneratedRegex(@"(?<=(?:\A|\.)\P{L}*)\p{L}", RegexOptions.CultureInvariant)] private static partial Regex FirstLetter();

    [GeneratedRegex("""
        \( (?: [^)]* (?: ML | PACK | PC?K | EUROPE? | ROE | ROW | GLO | GLOBAL ) | X\s*[0-9]+ ) \s* \)
        | \b [0-9]+ \s* ML \b
        | \b [0-9]+ \s* -? \s* (?: PACK | PC?K ) \b
        | \b X \s* [0-9]+ \b
        | \b (?: ROW | JUC ) \b
        | \b SPRAY (?: \s+ PAINT )? \b
        | \b CITADEL \b
        | :? \s* \b GLOBAL \b
        """, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace)] private static partial Regex Note();
}
