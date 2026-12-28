using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>What the names of paints say, whoever makes them. What only one maker means by a word stands in the maker's file.</summary>
internal static partial class Kinds
{
    private const RegexOptions AnyCase = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace;

    /// <summary>The first that fits: a "varnish remover" is a cleaner, and a "gloss medium" no varnish.</summary>
    private static Role? RoleOfName(string name) =>
        Cleaner().IsMatch(name) ? Role.Cleaner
        : Varnish().IsMatch(name) ? Role.Varnish
        : Medium().IsMatch(name) ? Role.Medium
        : Tool().IsMatch(name) ? Role.Tool
        : Build().IsMatch(name) ? Role.Build
        : Primer().IsMatch(name) ? Role.Primer
        : Texture().IsMatch(name) ? Role.Texture
        : null;

    [GeneratedRegex(@"\b(cleaner|restorer|stripper|remover)\b", AnyCase)] private static partial Regex Cleaner();

    [GeneratedRegex("""
        \bvarnish(,?\s*[0-9]+\s*ml)?\z | ^varnish\ (ultra\ )?(gloss|matt|matte|satin)\z | \bsealer\b | \bclear\ coat\b | ^'?ardcoat\z | ^stormshield\z
        | ^((flat|matt|matte|gloss|semi[-\ ]?gloss|satin|pearl)\s+)?(super\s+(smooth\s+)?)?clear(\s+(iii|ii|gray\ tone|uv\ cut))?\z
        | ^(flat|gloss|satin|semi[-\ ]?gloss)\ (top\ ?coat|lacquer)\z | ^top\ ?coat\b
        """, AnyCase)]
    private static partial Regex Varnish();

    [GeneratedRegex("""
        \b(mixing|glaze|gloss|matt|matte|satin|crackle|metal|metallic|wash|contrast|lahmian|speedpaint|transparent|textile|pearl|gel|cell|retarder|thinner
          |fluid|chipping|airbrush|acrylic|pouring|flow|blending|xpress|clear|pigment|drying|water|effects?|ink|oil|iridescent|glazing|shade|shading
          |thinning|thickening|extender)\ medium\b
        | ^medium(\ (wet|xpress))?\z | ^medium\ for\b
        | \b(thinner|reducer|retarder|stabili[sz]er|additive|binder|fixer|leveling)\b | \bflow\ (improver|aid)\b
        | ^(flat|matt|matte|clear|gloss)\ base(\ rough|\ smooth)?\z | \bliquid\ mask\b | \bmasking\ (fluid|sol|liquid)\b
        | \bdecal\ (fix|softener|setter|solution)\b | ^oxidi[sz]ing\ agent\z | ^wet\ effects(\ fluid)?\z
        """, AnyCase)]
    private static partial Regex Medium();

    [GeneratedRegex(@"\b(mixing\ ball|(dropper|empty)\ bottle|pipette|palette|stirrer|agitator)s?\b", AnyCase)] private static partial Regex Tool();

    [GeneratedRegex(@"\b(glue|putty)\b", AnyCase)] private static partial Regex Build();

    // Only colours and materials may stand before the word: "Track Primer" is a colour.
    [GeneratedRegex("""
        ^((matt|matte|gloss|satin|brush-?on|spray|surface|clear|black|white|grey|gray|red|pink|tan|green|blue|brown|bone|beige|sand|desert|yellow|olive|rust
          |ivory|cream|colou?r|foam|filler|fine|smelly|metal|plastic|resin|acrylic|airbrush|polyurethane|one\ shot|universal|oxide|chaos|dark|light|flesh
          |silver|gold|army|magnesium|aluminium)\s+)*(primer|gesso|undercoat|surfacer|microfiller)(\s*\(.*\))?(,?\s*[0-9]+\s*(ml|gr|g))?\z
        | ^(one\ shot\ |spray\ |brush-?on\ |surface\ |acrylic\ |polyurethane\ )?primer\b
        """, AnyCase)]
    private static partial Regex Primer();

    [GeneratedRegex("""
        \b(paste|pumice|gel|texture|thick\ mud|still\ water|crushed\ grass|mud\ and\ grass|moss\ and\ lichen)\b
        | \bwater\ (texture|effects?|gel)\b | ^snow\z | ^black\ lava\b
        """, AnyCase)]
    private static partial Regex Texture();

    [GeneratedRegex(@"\b(wash(es)?|filter)\b", AnyCase)] private static partial Regex Wash();
    [GeneratedRegex(@"\bglaze\z", AnyCase)] private static partial Regex Glaze();
    [GeneratedRegex(@"\bink\z", AnyCase)] private static partial Regex Ink();

    // A paint named for what it colours, such as "Clear Doped Linen", is none.
    [GeneratedRegex("""
        ^transparent\s
        | ^(deep\s+)?clear\s+(pale\s+)?(black|blue|brown|gold|green|magenta|orange|pink|purple|red|silver|smoke|violet|yellow)\z
        | \b(blue|green|orange|purple|red|yellow)\s+clear\z | ^deathshroud\ clear\z | ^tinted\s+[\p{L}\p{N}]+\s+gloss\z
        """, AnyCase)]
    private static partial Regex ClearTint();

    [GeneratedRegex("""
        (?<!non[-\ ])\bmetallics?\b | \biridescent\b | \bmica\b | \bpearl\s+(?!gr[ea]y\b|skin\b|pigment\b) | \bpearl\z | \bmetal\ black\b | \bgun\ ?metal\ blue\b
        """, AnyCase)]
    private static partial Regex SaysMetallic();

    // The name of a metal before a plain colour word is a shade: "Bronze Green", "Steel Legion Drab".
    [GeneratedRegex("""
        \b(gold|silver|bronze|copper|brass|steel|iron|chrome|tin|tinplate|platinum|pewter|(dur)?alumini?um|duralumin|titanium|gun\ ?metal|metal
          |mithr[ai]l|electrum|bullion|adamantine|chain\ ?mail|plate\ ?mail
          |leadbelcher|ironbreaker|retributor\ armour|golden\ griffon|necron\ compound|screaming\ bell|canoptek\ alloy|sigmarite|golden\ armou?r|auryn
          |glittering\ loot|plate\ armour)\b
        (?!(\s+[\p{L}\p{N}]+)?\s+(gr[ea]y|green|yellow|brown|red|blue|black|white|orange|drab|oxide|chromate|flesh|skin|hue|sand|ochre|earth|verdigris|wash(es)?|ink
          |primer|legion|tone)\b)
        """, AnyCase)]
    private static partial Regex Metal();

    [GeneratedRegex("""
        \bNMM\b | \bnon[-\ ]metallic\b | \bfor\ chrome\b | \btitanium\ (white|gr[ea]y|buff)\b | \b(buff|unbleached)\ titanium\b | \bzinc\b | \bred\ iron\b
        """, AnyCase)]
    private static partial Regex NotTheMetal();

    [GeneratedRegex(@"(?<!non[-\ ])\bmetallics?\b", AnyCase)] private static partial Regex MetallicWord();
    [GeneratedRegex(@"\bsatin\b | \bstormshield\b | \bpurity\ seal\b | \bsemi[-\ ]?gloss\b", AnyCase)] private static partial Regex Satin();
    [GeneratedRegex(@"\bgloss(y)?\b | '?ardcoat\b", AnyCase)] private static partial Regex Gloss();
    [GeneratedRegex(@"\bmatte?\b | \bflat\b", AnyCase)] private static partial Regex Matte();
    [GeneratedRegex(@"\bblack\ base\b", AnyCase)] private static partial Regex BlackBase();
    [GeneratedRegex(@"^(still|transparent|river|swamp|muddy|brown)\ water\b | \bwater\ (effects?|gel)\b | ^wet\ effects\b | ^medium\ wet\z", AnyCase)] private static partial Regex Water();
}
