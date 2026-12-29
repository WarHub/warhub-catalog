using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// What a paint does besides having a colour, how much it lets through, and the hues it shifts between. Its name and its range
/// say so, because makers sell a pearl or a neon as one. The maker's file has what only one maker means by a word.
/// </summary>
internal static partial class Looks
{
    private const string Colorshift = "Colorshift", Ink = "Ink";
    private const RegexOptions AnyCase = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace;

    /// <param name="isMetallic">As the finish has it. That word is for mica and flakes too, and here they have their own.</param>
    public static IReadOnlyList<Effect> EffectsOf(Paint paint, PaintRange range, IReadOnlyList<PaintHint> hints, Role role, string type, bool isMetallic)
    {
        if (hints.FirstOrDefault(hint => hint.Effects is not null)?.Effects is { } known) return [.. known.Order()];
        if (role is Role.Cleaner or Role.Applicator or Role.Tool or Role.Build) return [];
        var (name, set) = (paint.Name, Kinds.RangeName(paint.Details.Set));
        var found = range.Effects.ToHashSet();
        if (type == Colorshift || Say(Shift())) found.Add(Effect.ColourShift);
        if (Say(Glitter())) found.Add(Effect.Glitter);
        if (Say(Fluorescent())) found.Add(Effect.Fluorescent);
        if (Say(Glow())) found.Add(Effect.Glow);
        // A range of "Pearl & Metallic" says it of some of its paints only.
        if (Pearl().IsMatch(name) || (Pearl().IsMatch(set) && !Kinds.NamesMetal(set))) found.Add(Effect.Pearl);
        if (found.Contains(Effect.ColourShift)) found.Remove(Effect.Pearl); // of mica as well, but one looks at the hues
        else if (role == Role.Varnish) found.Remove(Effect.Metallic); // it is for metals, and none
        else if ((isMetallic || found.Contains(Effect.Metallic)) && Say(Chrome())) found.UnionWith([Effect.Metallic, Effect.Chrome]);
        else if (isMetallic && (!found.Overlaps([Effect.Pearl, Effect.Glitter]) || Kinds.NamesMetal(name))) found.Add(Effect.Metallic);
        return [.. found.Order()];

        bool Say(Regex word) => word.IsMatch(name) || word.IsMatch(set);
    }

    /// <summary>
    /// The maker's word, or what a wash, a clear colour and their like are by themselves. Inks for artists are sold in all four
    /// steps, and mica lies on what is under it, so of these only the maker can say it: in the name, too.
    /// </summary>
    public static Opacity? OpacityOf(Paint paint, PaintRange range, IReadOnlyList<PaintHint> hints, Opacity? stated, bool isSeeThrough) =>
        stated ?? hints.FirstOrDefault(hint => hint.Opacity is not null)?.Opacity ?? range.Opacity
        ?? (paint.Role == Role.Colour && (Transparent().IsMatch(paint.Name) || isSeeThrough && paint.Details.Effects.All(effect => effect == Effect.Fluorescent) && (paint.MadeFor is null || paint.Details.Type != Ink)) ? Opacity.Transparent : null);

    /// <summary>"Chameleon Blue to Violet", "Bright Gold/Brown", "Purple-Green". A name with one hue does not say what follows it.</summary>
    public static IReadOnlyList<string> HuesIn(string name)
    {
        var bare = NoHue().Replace(name, " ").Trim();
        var hues = Between().Split(bare);
        // Side by side, two hues may be one: "Blue Green", "Green Pearl". A "Flip" and a "Prism" have two.
        if (hues.Length == 1 && (!OneHue().IsMatch(bare) || TwoHues().IsMatch(name))) hues = bare.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return hues.Length is >= 2 and <= 4 && hues.All(hue => Hue().IsMatch(hue)) ? [.. hues.Select(hue => hue.ToLowerInvariant())] : [];
    }

    [GeneratedRegex("""
        \bchameleons?\b | \bcolou?r[-\ ]?(shift|change) | \binterference\b | \b(duo-?|multi)chrome\b | \bflip[-\ ]flop\b | \bholo(gram|graphic|matic|shift)\b
        | \biridescent\b.*/ | \bflip\z
        """, AnyCase)]
    private static partial Regex Shift();

    // "Glittering Loot" is a gold.
    [GeneratedRegex(@"\bglitter(?!ing\b) | \b(metal|mica|lame|pearl)[-\ ]flakes?\b", AnyCase)] private static partial Regex Glitter();

    // The luminous orange, red and yellow of RAL are fluorescent.
    [GeneratedRegex("""
        \bfluo(r(escents?)?)?\b | \bneons?\b | \bday[-\ ]?glow?\b | \bblacklight\b | \bUV[-\ ](glow|effect|reactive)\b | \bluminous\b.*\bRAL\b
        """, AnyCase)]
    private static partial Regex Fluorescent();

    // Without the dark it is a name: "Bugman's Glow".
    [GeneratedRegex(@"\bglow[-\ ]in[-\ ]the[-\ ]dark\b | \bphosphorescent\b | \bnight\ ?glow\b", AnyCase)] private static partial Regex Glow();

    // "Pearl Grey" is a flat colour, and with a pearl pen one makes drops.
    [GeneratedRegex("""
        \bpearl(s|y|escents?|i[sz]ed)?\b(?!\ (gr[ea]y(\ \(?(FS|RAL).*)?\z|skin\b|flesh\b|pigment\b)|[-\ ]pens?\b) | \bperle\b | ^perla\b | \biridescent\b | \bmica\b | \bnacre\b | \bopalescent\b
        """, AnyCase)]
    private static partial Regex Pearl();

    // "Chrome Silver" is the usual name of a bright silver.
    [GeneratedRegex(@"[ck]h?rome\b(?!\ silver\b) | \bsuper\ chrome\b | \bmirror(ed)?\b", AnyCase)] private static partial Regex Chrome();

    [GeneratedRegex(@"\btransparent\b", AnyCase)] private static partial Regex Transparent();
    [GeneratedRegex(@"\bflip\z | \bprism\b", AnyCase)] private static partial Regex TwoHues();

    [GeneratedRegex("""
        \bchameleons?\b | \bcolou?r[-\ ]?(shift(ing)?|change)\b | \binterference\b | \b(duo-?|multi)chrome\b | \biridescent\b | \bflair\b | \bprism\b | \bflip([-\ ]flop)?\b | \bflash\b
        | \bC\.T\. | \(.*\)
        """, AnyCase)]
    private static partial Regex NoHue();

    [GeneratedRegex(@"\s*(?:/|-|\bto\b)\s*", AnyCase)] private static partial Regex Between();

    [GeneratedRegex("""
        \A(blue\ (green|violet|purple|black|gr[ea]y)|green\ (blue|yellow|gold)|(red|violet|purple)\ (violet|blue|orange|brown)|\p{L}+\ pearl|yellow\ (green|orange|gold)|orange\ (red|yellow)|gold\ yellow|(gr[ea]y|cobalt)\ \p{L}+)\z
        """, AnyCase)]
    private static partial Regex OneHue();

    [GeneratedRegex("""
        \A(\p{L}+\ )?(blue|green|red|violet|purple|pink|magenta|fuchsia|orange|yellow|gold|silver|bronze|copper|tin|brown|maroon|black|white|gr[ea]y|anthracite|cyan|turquoise
          |teal|aqua|cobalt|mauve|lilac|indigo|lime|lemon|mint|olive|pearl)\z
        """, AnyCase)]
    private static partial Regex Hue();
}
