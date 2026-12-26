using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WarHub.Catalog.Core;

/// <summary>
/// The part of an id that is made from a name. There are two rules because both have made published ids: "Nº1" is
/// <c>no1</c> for a product and <c>n-1</c> for a paint.
/// </summary>
public static partial class Slug
{
    /// <summary>Characters are taken apart first (é is e and an accent, ™ is TM); what is not ASCII then goes without a trace. May be empty.</summary>
    public static string Product(string text) =>
        Hyphenated(NotAscii().Replace(Apostrophe().Replace(text, "'").Normalize(NormalizationForm.FormKD), ""));

    /// <summary>Only marks that stand alone go; any other character becomes a hyphen. A name of which nothing is left is <c>unknown</c>.</summary>
    public static string Paint(string text)
    {
        var kept = string.Concat(text.Where(letter => char.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark));
        return Hyphenated(kept) is { Length: > 0 } slug ? slug : "unknown";
    }

    private static string Hyphenated(string text) => NotInSlug().Replace(text.ToLowerInvariant(), "-").Trim('-');

    [GeneratedRegex("[‘’]", RegexOptions.CultureInvariant)] private static partial Regex Apostrophe();
    [GeneratedRegex(@"[^\x00-\x7F]+", RegexOptions.CultureInvariant)] private static partial Regex NotAscii();
    [GeneratedRegex("[^a-z0-9]+", RegexOptions.CultureInvariant)] private static partial Regex NotInSlug();
}
