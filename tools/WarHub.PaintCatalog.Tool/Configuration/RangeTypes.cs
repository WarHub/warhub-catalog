using System.Text.RegularExpressions;

namespace WarHub.PaintCatalog.Tool.Configuration;

/// <summary>
/// What kind of paint each range of each brand is: the paint's <c>type</c>. The table names every
/// range the archive holds, the plain ones included, so a range that is not in it is a new one, and
/// a run says so (<see cref="PaintCatalogApp"/>) instead of filing it under a guess unseen.
///
/// The vocabulary: <c>Standard</c> (an opaque colour), GW's own shelves <c>Base</c>, <c>Layer</c>,
/// <c>Dry</c>, <c>Technical</c>; <c>Air</c> (thinned for an airbrush); <c>Spray</c> (an aerosol,
/// undercoats included: the role says primer); <c>Metallic</c>; <c>Colorshift</c>; <c>Primer</c>;
/// <c>Varnish</c>; and the paints that let what is under them show: <c>Shade</c> (GW's word) and
/// <c>Wash</c>, which settle into recesses; <c>Contrast</c>, the one-coat paints every maker names
/// differently (Contrast, Speedpaint, Xpress Color, Quick Gen, Instant Colors, 1-Step, One-coat,
/// Dipping Inks); <c>Glaze</c>; <c>Ink</c>; <c>Transparent</c>, a clear tint.
/// </summary>
public static partial class RangeTypes
{
    private static readonly Dictionary<(string Brand, string Range), string> Table = Build(
    [
        ("ak-interactive", "Standard", ["Abteilung 502 Oils", "AFV", "AFV (3rd Gen)", "AK Gouache", "Artistic Dense Acrylic",
            "Auxiliary (3rd Gen)", "Color Punch (3rd Gen)", "Dual Exo", "Dual Exo Scenery", "Figures", "Figures (3rd Gen)",
            "General", "Intense (3rd Gen)", "Naval", "Pastel (3rd Gen)", "Standard (3rd Gen)"]),
        ("ak-interactive", "Air", ["Air", "Air (3rd Gen)"]),
        ("ak-interactive", "Contrast", ["Quick Gen"]),
        ("ak-interactive", "Ink", ["Ink (3rd Gen)", "Inks"]),
        ("ak-interactive", "Metallic", ["Metallic (3rd Gen)", "Super Chrome", "True Metal", "Xtreme Metal"]),
        ("ak-interactive", "Primer", ["Primer (3rd Gen)"]),
        ("ak-interactive", "Spray", ["Spray"]),
        ("ak-interactive", "Technical", ["Abteilung 502 Pigments", "Auxiliary Products", "Pastes & Textures", "Pigments", "Wargame Terrains",
            "Weathering Effects"]),
        ("ak-interactive", "Wash", ["Acrylic Wash"]),

        ("ak-real-color", "Standard", ["Real Colors - AFV", "Real Colors - Civil (Dropper)", "Real Colors - Military (Dropper)",
            "Real Colors - Standard", "Real Colors - Standard (Dropper)"]),
        ("ak-real-color", "Varnish", ["Real Colors - Varnish"]),
        ("ak-real-color", "Air", ["Real Colors - Air"]),

        ("ammo-mig", "Standard", ["Acrylics"]),
        ("ammo-mig", "Primer", ["Primers"]),
        ("ammo-mig", "Wash", ["Washes"]),

        ("andrea-color", "Primer", ["Primer"]),
        ("andrea-color", "Standard", ["Andrea Color"]),

        ("army-painter", "Standard", ["D&D Nolzur's Marvelous Pigments", "D&D Undead Set", "D&D Underdark Set",
            "John Blanche Masterclass", "Skin Tones Paint Set", "Warpaints", "Warpaints Fanatic", "Warpaints Historical"]),
        ("army-painter", "Air", ["Warpaints Air"]),
        ("army-painter", "Contrast", ["Speedpaint Set", "Speedpaint Set 2.0"]),
        ("army-painter", "Metallic", ["Metallic Colours Paint Set"]),
        ("army-painter", "Primer", ["D&D Nolzur's Marvelous Pigments Primer"]),
        ("army-painter", "Spray", ["GameMaster", "Warpaints Primer"]), // Warpaints Primer: the Colour Primer cans
        ("army-painter", "Wash", ["D&D Nolzur's Marvelous Pigments Wash", "Quickshade Dip", "Quickshade Washes Set",
            "Skin Tones Paint Set - Washes", "Warpaints Fanatic Wash", "Warpaints Tone", "Warpaints Wash"]),

        ("citadel-colour", "Base", ["Base", "Foundation"]),
        ("citadel-colour", "Layer", ["Layer", "Edge"]),
        ("citadel-colour", "Air", ["Air"]),
        ("citadel-colour", "Contrast", ["Contrast"]),
        ("citadel-colour", "Dry", ["Dry"]),
        ("citadel-colour", "Glaze", ["Glaze"]),
        ("citadel-colour", "Primer", ["Foundation Primer"]),
        ("citadel-colour", "Shade", ["Shade"]),
        ("citadel-colour", "Spray", ["Spray"]),
        // Tone Pro (Warhammer Colour, 2026): 30 colour groups of five graded tones plus the two
        // Tech Pro mediums. Not a Base/Layer split -- every pot is the same kind of paint.
        ("citadel-colour", "Standard", ["Tone Pro"]),
        ("citadel-colour", "Technical", ["Technical"]),
        ("citadel-colour", "Wash", ["Foundation Wash"]),

        ("coat-darmes", "Standard", ["Fantasy Range", "Military Range", "World War II Range"]),
        ("coat-darmes", "Technical", ["Brushscape Range"]),
        ("coat-darmes", "Wash", ["Fantasy Range - Ink Wash"]),

        ("colour-forge", "Spray", ["Signature Series", "Spray"]),

        ("foundry", "Standard", ["Foundry Paint System"]),

        ("green-stuff-world", "Standard", ["Acrylic Colors", "Blackest Black", "Flexible", "Fluorescent", "Opaque Colors"]),
        ("green-stuff-world", "Air", ["Airbrush Fluor", "Airbrush Paints"]),
        ("green-stuff-world", "Colorshift", ["Chameleon Colorshift Metallic", "Chameleon Spray"]),
        ("green-stuff-world", "Contrast", ["Dipping Inks"]),
        ("green-stuff-world", "Dry", ["Dry Brush"]),
        ("green-stuff-world", "Ink", ["Acrylic Inks", "Intensity Ink"]),
        ("green-stuff-world", "Metallic", ["Candy Ink Metallic", "Chrome", "Chrome Spray", "Metallic Colors"]),
        ("green-stuff-world", "Primer", ["Gloss Surface", "Matt Surface", "Primer"]),
        ("green-stuff-world", "Spray", ["Spray Primer"]),
        ("green-stuff-world", "Technical", ["Auxiliary", "Black Steel Pigments", "Crackle Paint", "Effects", "Fluor Pigments", "Glow Pigments",
            "Ground Textures", "Liquid Pigments", "Martian Textures", "Mud Textures", "Natural Earth Pigments", "Pure Metal Pigments",
            "Rust Textures", "Slime Effects", "Snow Textures", "Splash Gel", "Splash Mud Textures", "Water Soluble Patina"]),
        ("green-stuff-world", "Varnish", ["Spray Varnish", "Varnish"]),
        ("green-stuff-world", "Wash", ["Panel Liner", "Wash Ink"]),

        ("humbrol", "Standard", ["Humbrol Acrylics - Gloss", "Humbrol Acrylics - Matt", "Humbrol Acrylics - Satin",
            "Humbrol Acrylics (Pot) - Gloss", "Humbrol Acrylics (Pot) - Matt", "Humbrol Acrylics (Pot) - Satin",
            "Humbrol Enamels - Gloss", "Humbrol Enamels - Matt", "Humbrol Enamels - Satin",
            "Humbrol Enamels (50 ml) - Gloss", "Humbrol Enamels (50 ml) - Matt"]),
        ("humbrol", "Metallic", ["Humbrol Acrylics - Metallics", "Humbrol Acrylics (Pot) - Metallics", "Humbrol Enamels - Metal Cote",
            "Humbrol Enamels - Metallics", "Humbrol Enamels (50 ml) - Metallics"]),
        ("humbrol", "Spray", ["Humbrol Aerosol Sprays", "Humbrol Aerosol Sprays - Matt", "Humbrol Aerosol Sprays - Satin",
            "Humbrol Enamel Sprays"]),
        ("humbrol", "Technical", ["Humbrol Auxiliaries", "Humbrol Weathering Powders"]),
        ("humbrol", "Wash", ["Humbrol Enamel Washes"]),

        ("italeri", "Standard", ["Acrylic Paint"]),
        ("italeri", "Wash", ["Model Wash"]),

        ("kimera-kolors", "Standard", ["Kimera Kolors Danilo Cartacci Signature Set", "Kimera Kolors Expansion Set 1",
            "Kimera Kolors Expansion Set 2", "Kimera Kolors Fabrizio Russo Signature Set", "Kimera Kolors Marc Masclans Signature Set",
            "Kimera Kolors Massimiliano Richiero Signature Set", "Kimera Kolors Michal Pisarski Signature Set",
            "Kimera Kolors Pure Pigments", "Kimera Kolors Robert Karlsson Signature Set", "Kimera Kolors Signature Blend"]),
        ("kimera-kolors", "Ink", ["Velvet Inks", "Velvet Light Blender"]),

        ("mission-models", "Standard", ["Mission Models", "Mission Models RC"]),
        ("mission-models", "Technical", ["Mission Models Additives"]),
        ("mission-models", "Primer", ["Mission Models Primer"]),

        ("monument-pro-acryl", "Standard", ["AMP Colors", "Monument Pro Acrylic Paints", "Monument Pro Signature Series", "Pro Acryl Expert Acrylics"]),
        ("monument-pro-acryl", "Contrast", ["Pro Acryl 1-Step"]),
        ("monument-pro-acryl", "Primer", ["Monument Pro Acrylic Primer"]),
        ("monument-pro-acryl", "Spray", ["Pro Acryl Spray"]),
        ("monument-pro-acryl", "Technical", ["Pro Acryl Mediums", "Pro Acryl Weathering Pigments"]),
        ("monument-pro-acryl", "Wash", ["Monument Pro Acrylic Wash"]),

        ("mr-hobby", "Standard", ["Acrysion", "Acrysion Classy'n Dressy", "Acrysion Sweets Color", "Aqueous 30 Minutes Sisters Color",
            "Aqueous Classy'n Dressy", "Aqueous Dragon Quest Color", "Aqueous Evangelion Color", "Aqueous Gundam Color",
            "Aqueous Gundam GQuuuuuuX Color", "Aqueous Gundam SEED Color", "Aqueous Gundam SEED Destiny Color",
            "Aqueous Gundam SEED Freedom Color", "Aqueous Gundam The Witch from Mercury Color", "Aqueous Hobby Color",
            "Aqueous Hobby Color HJ", "Aqueous Hobby Color Model Art", "Aqueous Primary Color Pigments", "Aqueous Votoms Color",
            "Armored Core Color", "Color for Soft PVC", "Girls und Panzer Color", "Gundam Assemble Color", "Gundam Color for Builders",
            "Kawasaki Color", "Legend of the Galactic Heroes Color", "Little Armory Color", "Mr Color", "Mr Color Ash & Machine",
            "Mr Color Bome Flesh Set", "Mr Color GGX", "Mr Color Gundam Color", "Mr Color GX", "Mr Color Lascivus", "Mr Color Lascivus Aura",
            "Mr Color Lascivus Stocking Color", "Mr Color Modulation Set", "Mr Color Revival", "Primary Color Pigments", "Ultraman Color"]),
        // The coat under the Acrysion colours, which the maker calls a base colour.
        ("mr-hobby", "Base", ["Acrysion Base Color"]),
        // The velvets and the LINKL PLANET colours carry flakes in every colour: the maker prints them as metallic and pearl.
        ("mr-hobby", "Metallic", ["Aqueous LINKL PLANET Color", "Aqueous Super Metallic", "Mr Color Mirror Silver", "Mr Color Super Metallic",
            "Mr Color Super Metallic 2", "Mr Color Ultra Metallic", "Mr Color Velvet", "Mr Crystal Color", "Mr Metal Color", "Mr Metallic Color GX"]),
        ("mr-hobby", "Primer", ["Aqueous Surfacer", "Mr Primer", "Mr Surfacer"]),
        ("mr-hobby", "Spray", ["Aqueous Surfacer Spray", "Aqueous Top Coat Spray", "Gundam Color Spray", "Mr Color Spray", "Mr Primer Spray",
            "Mr Super Clear Spray", "Mr Surfacer Spray"]),
        ("mr-hobby", "Technical", ["Mr Weathering Paint Gouache", "Mr Weathering Paste", "Thinners and Cleaners", "Yakumo"]),
        ("mr-hobby", "Transparent", ["Mr Clear Color GX"]),
        ("mr-hobby", "Varnish", ["Aqueous Premium Top Coat"]),
        ("mr-hobby", "Wash", ["Gundam Assemble Color Shade", "Mr Weathering Color", "Mr Weathering Color Filter Liquid"]),

        ("mr-paint", "Primer", ["Aqua Primer", "Fine Surface Primer"]),
        ("mr-paint", "Standard", ["Aqua Colors", "Cars", "Lacquer"]),
        ("mr-paint", "Technical", ["Auxiliaries"]),
        ("mr-paint", "Transparent", ["Clear"]),

        ("p3", "Standard", ["P3 Paints", "Privateer Press Formula P3"]),
        ("p3", "Wash", ["Privateer Press Formula P3 Wash"]),

        ("reaper", "Standard", ["Master Series Paints Bones", "Master Series Paints Core Colors", "Master Series Paints High Density",
            "Master Series Paints Pathfinder"]),
        ("reaper", "Primer", ["Master Series Paints Core Colors Primer"]),
        ("reaper", "Wash", ["Master Series Paints Core Colors Wash"]),

        ("revell", "Metallic", ["Aqua Color - Metallic", "Email Color - Metallic"]),
        ("revell", "Spray", ["Spray Color - Gloss", "Spray Color - Matt", "Spray Color - Metallic", "Spray Color - Silk"]),
        ("revell", "Standard", ["Aqua Color - Gloss", "Aqua Color - Matt", "Aqua Color - Silk", "Email Color - Gloss",
            "Email Color - Matt", "Email Color - Silk"]),
        ("revell", "Technical", ["Auxiliaries"]),

        ("scale75", "Standard", ["Artist Range", "Drop & Paint", "Fantasy & Games Range", "FX Range", "Scale Color Range",
            "Scalecolor Floww", "Scalecolor Games", "Warfront Range"]),
        ("scale75", "Contrast", ["Instant Colors Range"]),
        ("scale75", "Ink", ["Inktensity Range"]),
        ("scale75", "Metallic", ["Metal N Alchemy Range"]),
        ("scale75", "Primer", ["Primers"]),
        ("scale75", "Technical", ["Soil Works"]),

        ("secret-weapon-miniatures", "Standard", ["Mech Acrylics", "Weathering Acrylics"]),
        ("secret-weapon-miniatures", "Technical", ["Weathering Pigments"]),
        ("secret-weapon-miniatures", "Wash", ["Washes"]),

        ("tamiya", "Standard", ["Acrylics Flat", "Acrylics Gloss", "Acrylics Mini Flat", "Acrylics Mini Gloss", "Decoration Color",
            "Enamels Flat", "Enamels Gloss", "Lacquer Paint", "Polycarbonate Brush Paint"]),
        ("tamiya", "Metallic", ["Mirror Paint"]),
        ("tamiya", "Primer", ["Primer"]),
        ("tamiya", "Spray", ["Aircraft Spray", "Polycarbonate Spray", "Primer Spray", "Tamiya Spray"]),
        ("tamiya", "Technical", ["Diorama Texture Paint", "Painting & Finishing"]),
        // Thin enamels that run into panel lines and folds.
        ("tamiya", "Wash", ["Accent Color", "Figure Accent Color", "Panel Line Accent Color"]),

        // Every Turbo Dork colour is a metallic. The maker's own product type tells the ones that
        // shift colour (the harvest carries it).
        ("ttcombat", "Metallic", ["Metallics"]),
        ("ttcombat", "Spray", ["Spray Primers"]),
        ("ttcombat", "Standard", ["Paints"]),
        ("ttcombat", "Technical", ["Auxiliaries", "Effect Paints"]),
        ("ttcombat", "Transparent", ["Candy Coats"]),
        ("ttcombat", "Wash", ["Washes"]),

        ("turbo-dork", "Metallic", ["Turbo Dork"]),

        ("two-thin-coats", "Standard", ["Acrylic", "Dark Arts"]),

        ("vallejo", "Standard", ["Arte Deco", "Arte Deco Colores Fluoresecents", "Auxiliaries", "Game Color", "Mecha Color",
            "Model Color", "Nocturna Models", "Panzer Aces", "Squidmar Color", "WizKids Premium Paints"]),
        ("vallejo", "Air", ["Game Air", "Model Air", "Premium Airbrush Color"]),
        ("vallejo", "Colorshift", ["The Shifters"]),
        ("vallejo", "Contrast", ["Xpress Color", "Xpress Color Intense"]),
        ("vallejo", "Metallic", ["Liquid Gold", "Metal Color", "True Metallic Metal"]),
        ("vallejo", "Primer", ["Surface Primer"]),
        ("vallejo", "Spray", ["Hobby Paint"]),
        ("vallejo", "Technical", ["Diorama FX", "Game Color Special FX", "Pigment FX", "Weathering FX"]),
        ("vallejo", "Wash", ["Game Color Wash", "Wash FX"]),

        ("warcolours", "Standard", ["Layer paints"]),
        ("warcolours", "Contrast", ["One-coat paints"]),
        ("warcolours", "Glaze", ["Glazing paints"]),
        ("warcolours", "Ink", ["Inks for Shading and Glazing"]),
        ("warcolours", "Metallic", ["Metallic paints"]),
        ("warcolours", "Primer", ["Paints for undercoating"]),
        ("warcolours", "Transparent", ["Transparent paints"]),
    ]);

    /// <summary>The range's type, or null for a range the table does not name. Warhammer Colour reads Citadel Colour's rows: one range, two labels.</summary>
    public static string? Lookup(string brandSlug, string range) =>
        Table.GetValueOrDefault((BrandRegistry.IsGw(brandSlug) ? "citadel-colour" : brandSlug, Clean(range).ToUpperInvariant()));

    /// <summary>
    /// The best guess from a range's own words, for a range the table does not name yet:
    /// <c>Standard</c> when they say nothing.
    /// </summary>
    public static string Guess(string range)
    {
        string words = Clean(range);
        foreach ((Regex pattern, string type) in Guesses)
        {
            if (pattern.IsMatch(words))
                return type;
        }
        return "Standard";
    }

    /// <summary>A range name with single spaces and without the archive's "(discontinued)" mark.</summary>
    public static string Clean(string range) =>
        Spaces().Replace(range.Replace("(discontinued)", "", StringComparison.OrdinalIgnoreCase), " ").Trim();

    private static readonly (Regex Pattern, string Type)[] Guesses =
    [
        (new(@"\b(sprays?|aerosols?)\b", RegexOptions.IgnoreCase), "Spray"),
        (new(@"\b(primers?|undercoat(s|ing)?)\b", RegexOptions.IgnoreCase), "Primer"),
        (new(@"\bvarnish(es)?\b", RegexOptions.IgnoreCase), "Varnish"),
        (new(@"\b(contrast|speedpaints?|xpress|one-?coat|1-step|dipping)\b", RegexOptions.IgnoreCase), "Contrast"),
        (new(@"\b(chameleon|colou?rshift|turboshift)\b", RegexOptions.IgnoreCase), "Colorshift"),
        (new(@"\b(wash(es)?|quickshade|shades?)\b", RegexOptions.IgnoreCase), "Wash"),
        (new(@"\b(metals?|metallics?|chrome)\b", RegexOptions.IgnoreCase), "Metallic"),
        (new(@"\binks?\b", RegexOptions.IgnoreCase), "Ink"),
        (new(@"\bglaz(e|es|ing)\b", RegexOptions.IgnoreCase), "Glaze"),
        (new(@"\b(transparent|clear)\b", RegexOptions.IgnoreCase), "Transparent"),
        (new(@"\bair(brush)?\b", RegexOptions.IgnoreCase), "Air"),
        (new(@"\bdry\b", RegexOptions.IgnoreCase), "Dry"),
        (new(@"\b(technical|textures?|effects?|fx|weathering|pigments)\b", RegexOptions.IgnoreCase), "Technical"),
    ];

    private static Dictionary<(string, string), string> Build((string Brand, string Type, string[] Ranges)[] rows)
    {
        var table = new Dictionary<(string, string), string>();
        foreach ((string brand, string type, string[] ranges) in rows)
        {
            foreach (string range in ranges)
                table.Add((brand, range.ToUpperInvariant()), type); // throws on a range listed twice
        }
        return table;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
