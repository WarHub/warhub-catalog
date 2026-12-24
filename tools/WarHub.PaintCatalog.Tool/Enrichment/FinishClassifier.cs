using System.Text.RegularExpressions;
using WarHub.PaintCatalog.Tool.Configuration;

namespace WarHub.PaintCatalog.Tool.Enrichment;

/// <summary>
/// How a paint dries: Metallic, Gloss, Satin or Matte. Whether it is a metallic comes from the maker
/// where the maker says so (<see cref="IsMetallic"/>); only for the rest does its name decide. The
/// sheen is stated by the range or the name. Without either it is Matte for a miniature paint, and
/// unknown (null) for the scale-model makers, who sell one colour in several sheens.
/// </summary>
public static partial class FinishClassifier
{
    /// <summary>GW's storefront files its metallics under the metal, every other paint under a colour.</summary>
    private static readonly HashSet<string> MetalFamilies = new(StringComparer.OrdinalIgnoreCase) { "Gold", "Silver", "Brass", "Bronze", "Copper" };

    /// <summary>
    /// The see-through ranges that include metallics. In the others a metal in the name is a colour:
    /// Vallejo's Xpress Color `Starship Steel` is a blue-grey.
    /// </summary>
    private static readonly HashSet<string> SeeThroughRangesWithMetallics = new(StringComparer.OrdinalIgnoreCase)
        { "Speedpaint Set", "Speedpaint Set 2.0", "Quick Gen" };

    /// <summary>
    /// The ranges whose maker states the sheen where the paints' names do not: AK gives the colours of
    /// Dual Exo "a satin finish" (its Scenery colours are matte), and Army Painter's Quickshade Dip is
    /// a tinted varnish that "will leave your miniatures very shiny". What is not a metallic in
    /// Vallejo's True Metallic Metal is its Shade, a "satin-finish Shade wash without metallic effect".
    /// </summary>
    private static readonly Dictionary<(string Brand, string Range), string> RangeSheen = new()
    {
        [("ak-interactive", "Dual Exo")] = "Satin",
        [("army-painter", "Quickshade Dip")] = "Gloss",
        [("vallejo", "True Metallic Metal")] = "Satin",
    };

    /// <summary>
    /// The scale-model makers. AK does not print the sheen of a Real Color, and reviewers call it flat,
    /// semi-matt, eggshell and satin, each of another colour (read on 2026-12-23).
    /// </summary>
    private static readonly HashSet<string> SheenVaries = new(StringComparer.Ordinal) { "ak-real-color", "humbrol", "italeri", "mission-models", "mr-hobby", "mr-paint", "revell", "tamiya" };

    /// <param name="stated">What the maker says (the harvest): a metallic, not a metallic, or null when it says neither.</param>
    /// <param name="colourFamily">GW's own colour family for the paint, or null.</param>
    public static bool IsMetallic(string brandSlug, string range, string name, string role, bool? stated = null, string? colourFamily = null)
    {
        if (stated is { } said)
            return said;
        if (!string.IsNullOrWhiteSpace(colourFamily))
            return MetalFamilies.Contains(colourFamily.Trim());
        string type = RangeTypes.Lookup(brandSlug, range) ?? RangeTypes.Guess(range);
        // A metallic range's varnish and base coat are not metallic themselves.
        if (type is "Metallic" or "Colorshift")
            return role == RoleClassifier.Colour && !BaseCoat().IsMatch(name);
        if (PaintTypeClassifier.SeeThrough.Contains(type) && !SeeThroughRangesWithMetallics.Contains(RangeTypes.Clean(range)))
            return false;
        return SaysMetallic(name);
    }

    public static string? Classify(string brandSlug, string range, string name, bool metallic)
    {
        if (metallic)
            return "Metallic";
        if (RangeSheen.TryGetValue((brandSlug, RangeTypes.Clean(range)), out string? sheen))
            return sheen;
        string words = $"{range} {name}";
        if (Satin().IsMatch(words))
            return "Satin";
        if (Gloss().IsMatch(words) || BaseCoat().IsMatch(name) || StandInWater().IsMatch(name) || IsGemPaint(brandSlug, name))
            return "Gloss";
        if (Matt().IsMatch(words))
            return "Matte";
        return SheenVaries.Contains(brandSlug) ? null : "Matte";
    }

    /// <summary>GW's three gem paints: clear tints that dry glossy, for a gemstone painted over a bright metal.</summary>
    internal static bool IsGemPaint(string brandSlug, string name) =>
        BrandRegistry.IsGw(brandSlug) && (name is "Soulstone Blue" or "Spiritstone Red" or "Waystone Green");

    /// <summary>
    /// Whether a name calls the paint a metal. The metal has to be what the name names: `Old Gold` is
    /// a metal, while `Bronze Green`, `Silver Grey`, `Steel Legion Drab`, `Red Iron Oxide` and `Copper
    /// Brown` are colours called after one. Checked on 2026-12-23 against every paint whose maker
    /// says which it is: it calls none of GW's or Reaper's colours metallic but four of Reaper's
    /// (`Amber Gold`, `Chestnut Gold`, `Meadowlark Gold`, `Palomino Gold`), and what it misses is what
    /// no name gives away (`Ruby Red`, `Sharkbite`), which is why the maker is asked first.
    /// </summary>
    internal static bool SaysMetallic(string name)
    {
        if (StatesMetallic().IsMatch(name))
            return true;
        string bare = Suffix().Replace(name, "");
        return !NotTheMetal().IsMatch(bare) && Metal().IsMatch(bare);
    }

    /// <summary>`Metallic Blue`, `Aluminum (Metallic)`; `Pearl Red`, `Iridescent Blue` and `Mica Blue`, whose flakes behave as a metallic's do.</summary>
    [GeneratedRegex(@"(?<!non[- ])\bmetallics?\b|\biridescent\b|\bmica\b|\bpearl\s+(?!gr[ea]y\b|skin\b|pigment\b)|\bpearl$|\bmetal black\b|\bgun ?metal blue\b", RegexOptions.IgnoreCase)]
    private static partial Regex StatesMetallic();

    /// <summary>A pot size, a parenthesis or AK's figure number after the name itself.</summary>
    [GeneratedRegex(@"([\s,]+\d+\s*(ml|gr?)\b\.?|\s*\([^)]*\)|\s*-\s*\d+\s*-)+$", RegexOptions.IgnoreCase)]
    private static partial Regex Suffix();

    /// <summary>Painted metal (`NMM Gold Base`), the coat under a chrome, titanium white and the other pigments called after a metal.</summary>
    [GeneratedRegex(@"\bNMM\b|\bnon[- ]metallic\b|\bfor chrome\b|\btitanium (white|gr[ea]y)\b|\bunbleached titanium\b|\bzinc\b|\bred iron\b", RegexOptions.IgnoreCase)]
    private static partial Regex NotTheMetal();

    /// <summary>A metal that is not followed by a colour or by what it is made into, with at most one word between them.</summary>
    [GeneratedRegex(
        @"\b(gold|silver|bronze|copper|brass|steel|iron|chrome|tin|tinplate|platinum|pewter|(dur)?alumini?um|duralumin|titanium|gun ?metal|metal" +
        @"|mithr[ai]l|electrum|bullion|adamantine|chain ?mail|plate ?mail" +
        @"|leadbelcher|ironbreaker|retributor armour|golden griffon|necron compound|screaming bell|canoptek alloy|sigmarite|golden armou?r|auryn|glittering loot|plate armour)\b" +
        @"(?!(\s+\w+)?\s+(gr[ea]y|green|yellow|brown|red|blue|black|white|orange|drab|oxide|chromate|flesh|skin|hue|sand|ochre|earth|verdigris|wash(es)?|ink|primer|legion|tone)\b)",
        RegexOptions.IgnoreCase)]
    private static partial Regex Metal();

    /// <summary>The gloss black AK sells under its Xtreme Metal paints.</summary>
    [GeneratedRegex(@"\bblack base\b", RegexOptions.IgnoreCase)]
    private static partial Regex BaseCoat();

    /// <summary>What stands in for water on a base, and what makes a surface look wet. Its foam is not water.</summary>
    [GeneratedRegex(@"^(still|transparent|river|swamp|muddy|brown) water\b|\bwater (effects?|gel)\b|^wet effects\b|^medium wet$", RegexOptions.IgnoreCase)]
    private static partial Regex StandInWater();

    /// <summary>With two varnishes of GW's: Stormshield, and Purity Seal's "semi-matt or satin finish".</summary>
    [GeneratedRegex(@"\bsatin\b|\bstormshield\b|\bpurity seal\b|\bsemi[- ]?gloss\b", RegexOptions.IgnoreCase)]
    private static partial Regex Satin();

    [GeneratedRegex(@"\bgloss(y)?\b|'?ardcoat\b", RegexOptions.IgnoreCase)]
    private static partial Regex Gloss();

    [GeneratedRegex(@"\bmatte?\b|\bflat\b", RegexOptions.IgnoreCase)]
    private static partial Regex Matt();
}
