using System.Text.RegularExpressions;
using WarHub.PaintCatalog.Tool.Configuration;

namespace WarHub.PaintCatalog.Tool.Enrichment;

/// <summary>
/// The kind of paint a colour is: its range's kind (<see cref="RangeTypes"/>), unless the paint's own
/// name says it is a wash, an ink, a glaze or a clear tint on a shelf of plain colours.
/// </summary>
public static partial class PaintTypeClassifier
{
    /// <summary>The types that let what is under them show. They are matched only with each other (<see cref="Equivalence.EquivalenceFinder"/>).</summary>
    public static readonly IReadOnlySet<string> SeeThrough =
        new HashSet<string>(StringComparer.Ordinal) { "Shade", "Wash", "Contrast", "Glaze", "Ink", "Transparent" };

    /// <param name="stated">The type the maker itself states for this paint (the harvest), or null.</param>
    /// <param name="metallic">Whether the paint is a metallic: its name then describes the metal, so `Kraken Ink`, a metallic of Reaper's, is no ink.</param>
    public static string Classify(string brandSlug, string range, string name, string role, string? stated = null, bool metallic = false)
    {
        if (!string.IsNullOrWhiteSpace(stated))
            return stated;
        if (TypesByRange.TryGetValue(range, out Dictionary<string, string>? listed) && listed.TryGetValue(name, out string? kind))
            return kind;
        string type = RangeTypes.Lookup(brandSlug, range) ?? RangeTypes.Guess(range);
        // GW's shelves are its own words for its paints. Foundation was four things, so there the
        // name does decide.
        if (BrandRegistry.IsGw(brandSlug) && RangeTypes.Clean(range) != "Foundation")
            return type;
        // A can is a can whatever it holds. In a bottle, a primer or varnish sold among the colours,
        // the washes or the airbrush paints is still a primer or a varnish.
        if (type == "Spray")
            return type;
        if (role == RoleClassifier.Primer)
            return "Primer";
        if (role == RoleClassifier.Varnish)
            return "Varnish";
        if (role != RoleClassifier.Colour || metallic)
            return type;
        // An oil is titled with its pigment and what modellers use it for: `Burnt Umber/Brown Wash`.
        if (range == "Abteilung 502 Oils")
            return type;
        // The gloss black under a chrome is sold with the metallics.
        if (type == "Metallic")
            return "Standard";
        return type is "Standard" or "Technical" or "Base" ? TypeByName(brandSlug, name) ?? type : type;
    }

    /// <summary>
    /// Whether the paint is a clear tint, in any range and by any maker's word for one: `Clear Red`,
    /// `Transparent Blue`, GW's `Calth Blue Clear` and its three gem paints, AMMO's Crystal colours
    /// (tinted glass), Reaper's tinted glosses, and the smoke of the scale-model makers. `Clear
    /// Doped Linen` is the colour of an aircraft's linen.
    /// </summary>
    public static bool IsClearTint(string brandSlug, string name) =>
        ClearTint().IsMatch(name) || brandSlug switch
        {
            "ammo-mig" => name.StartsWith("Crystal ", StringComparison.OrdinalIgnoreCase),
            "mr-hobby" or "tamiya" => Smoke().IsMatch(name),
            _ => FinishClassifier.IsGemPaint(brandSlug, name),
        };

    private static string? TypeByName(string brandSlug, string name) =>
        Wash().IsMatch(name) ? "Wash"
        : Glaze().IsMatch(name) ? "Glaze"
        : Ink().IsMatch(name) ? "Ink"
        : IsClearTint(brandSlug, name) ? "Transparent"
        : null;

    /// <summary>
    /// The paints of Army Painter's mixed ranges that are not plain colours. Their names do not tell:
    /// `Grimdark Shadow` is a wash, `Bloodmoon Red` a Speedpaint, `Black Tone` the old Dark Tone wash.
    /// The rest of each range is plain colour, or a metallic by name.
    ///
    /// Masterclass: the contents Miniature Market lists for John Blanche volumes 1 to 4 (TAPWP8079,
    /// TAPWP8080, TAPWP8109, TAPWP8110). Historical: Tale of Painters' review of the sets, 14 colours,
    /// four washes, a steel and a rust effect in each, and `Soft Tone`, the wash of that name in every
    /// other range. Read on 2026-12-23.
    /// </summary>
    private static readonly Dictionary<string, Dictionary<string, string>> TypesByRange = new(StringComparer.Ordinal)
    {
        ["John Blanche Masterclass"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Warm Skin Shade"] = "Wash", ["Grimdark Shadow"] = "Wash", ["Bloodmoon Red"] = "Contrast",
            ["Voodoo Shade"] = "Wash", ["Turnbull Turquoise"] = "Contrast", ["Grim Rust"] = "Technical",
            ["Pine Hollow Shade"] = "Wash", ["Nightroot Shade"] = "Wash",
            ["Grove Hollow Shade"] = "Wash", ["Vineroot Shade"] = "Wash",
        },
        ["Warpaints Historical"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Black Tone"] = "Wash", ["Brown Tone"] = "Wash", ["Military Shade"] = "Wash",
            ["Warm Skin Tone"] = "Wash", ["Soft Tone"] = "Wash", ["Rust"] = "Technical",
        },
    };

    /// <summary>`Black Wash`, `Wash For Wood`, `Leather &amp; Metal Washes Shade`, and AK's enamel filters (`Neutral Grey Filter`), washes thinned further.</summary>
    [GeneratedRegex(@"\b(wash(es)?|filter)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Wash();

    [GeneratedRegex(@"\bglaze$", RegexOptions.IgnoreCase)]
    private static partial Regex Glaze();

    [GeneratedRegex(@"\bink$", RegexOptions.IgnoreCase)]
    private static partial Regex Ink();

    [GeneratedRegex(
        @"^transparent\s|^(deep\s+)?clear\s+(pale\s+)?(black|blue|brown|gold|green|magenta|orange|pink|purple|red|silver|smoke|violet|yellow)$" +
        @"|\b(blue|green|orange|purple|red|yellow)\s+clear$|^deathshroud clear$|^tinted\s+\w+\s+gloss$",
        RegexOptions.IgnoreCase)]
    private static partial Regex ClearTint();

    [GeneratedRegex(@"^smoke(\s+(gr[ae]y|blue))?$", RegexOptions.IgnoreCase)]
    private static partial Regex Smoke();
}
