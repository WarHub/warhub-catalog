namespace WarHub.PaintCatalog.Tool.Configuration;

/// <summary>
/// Registry of miniature paint brands, keyed by brand SLUG -- the key every archive file, every
/// paint id and every override section already uses. A brand's Arcturus file is one of its
/// possible sources, not its identity: Warhammer Colour has none and is built from its GW roster
/// alone (PaintCatalogApp's <c>--rosters</c>), and a brand with neither is built from its maker's own
/// list (<c>--harvest</c>).
/// </summary>
public static class BrandRegistry
{
    /// <summary>The GW brand GW renamed Citadel Colour to on 2026-03-06.</summary>
    public const string WarhammerColour = "warhammer-colour";

    /// <summary>GW's former label, kept as its own brand so every published Citadel id stays.</summary>
    public const string CitadelColour = "citadel-colour";

    private static readonly Dictionary<string, BrandInfo> Brands = new BrandInfo[]
    {
        new("AK Interactive", "ak-interactive", "AK.md"),
        new("AK Real Color", "ak-real-color", "AKRC.md"),
        // No Arcturus file: the maker's shop lists the whole range (data/paints/harvest).
        new("Andrea Color", "andrea-color", ArcturusFile: null),
        new("Army Painter", "army-painter", "Army_Painter.md"),
        // A FORMER brand: GW relabelled its paints Warhammer Colour on 2026-03-06. The records keep
        // this slug and their ids -- they are the archive of what was sold under the old label --
        // and the relabelled pots are records of the successor, linked to these by lineage.
        new("Citadel Colour", CitadelColour, "Citadel_Colour.md",
            Status: "former", RenamedOn: "2026-03-06", SucceededBy: WarhammerColour),
        // No Arcturus file: the maker's shop lists the whole range (data/paints/harvest).
        new("The Colour Forge", "colour-forge", ArcturusFile: null),
        new("Coat D'Armes", "coat-darmes", "CoatDArmes.md"),
        new("Foundry", "foundry", "Foundry.md"),
        new("Green Stuff World", "green-stuff-world", "GreenStuffWorld.md"),
        new("Humbrol", "humbrol", "Humbrol.md"),
        // Not the Arcturus file, a copy of the colour list on the maker's own site (data/paints/harvest).
        new("Italeri", "italeri", ArcturusFile: null),
        new("Kimera Kolors", "kimera-kolors", "KimeraKolors.md"),
        new("AMMO by Mig Jimenez", "ammo-mig", "Mig.md"),
        new("Mission Models", "mission-models", "MissionModels.md"),
        new("Monument (Pro Acryl)", "monument-pro-acryl", "Monument.md"),
        new("Mr Hobby", "mr-hobby", "MrHobby.md"),
        // Not the Arcturus file: the maker's shop has all of it (data/paints/harvest).
        new("MR. Paint", "mr-paint", ArcturusFile: null),
        new("P3 (Privateer Press)", "p3", "P3.md"),
        new("Reaper", "reaper", "Reaper.md"),
        // Not the Arcturus file, which has one of its three ranges: the maker's shop (data/paints/harvest).
        new("Revell", "revell", ArcturusFile: null),
        new("Scale75", "scale75", "Scale75.md"),
        // No Arcturus file: its closed shop, as the Internet Archive has it (data/paints/harvest).
        new("Secret Weapon Miniatures", "secret-weapon-miniatures", ArcturusFile: null),
        new("Tamiya", "tamiya", "Tamiya.md"),
        // No Arcturus file: the maker's shop lists the whole range (data/paints/harvest).
        new("TTCombat", "ttcombat", ArcturusFile: null),
        new("Turbo Dork", "turbo-dork", "TurboDork.md"),
        // No Arcturus file: the maker's product guide lists the whole range (data/paints/harvest).
        new("Two Thin Coats", "two-thin-coats", ArcturusFile: null),
        new("Vallejo", "vallejo", "Vallejo.md"),
        new("Warcolours", "warcolours", "Warcolours.md"),
        // No Arcturus file: every record comes from its GW roster (data/paints/rosters).
        new("Warhammer Colour", WarhammerColour, ArcturusFile: null),
    }.ToDictionary(b => b.Slug, StringComparer.Ordinal);

    // Arcturus file stem -> brand, for the files that have one.
    private static readonly Dictionary<string, BrandInfo> ByArcturusStem = Brands.Values
        .Where(b => b.ArcturusFile is not null)
        .ToDictionary(b => Path.GetFileNameWithoutExtension(b.ArcturusFile!), StringComparer.OrdinalIgnoreCase);

    // Craft/art brands to exclude
    private static readonly HashSet<string> ExcludedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Acrilex.md", "AppleBarrel.md", "Arteza.md", "Creature.md",
        "Duncan.md", "FolkArt.md", "Golden.md", "Italeri.md",
        "Liquitex.md", "MrPaint.md", "Pantone.md",
        "RAL.md", "Revell.md", "TomColor.md"
    };

    /// <summary>Every registered brand, ordered by slug.</summary>
    public static IReadOnlyList<BrandInfo> AllBrands =>
        [.. Brands.Values.OrderBy(b => b.Slug, StringComparer.Ordinal)];

    /// <summary>Every registered brand keyed by slug.</summary>
    public static IReadOnlyDictionary<string, BrandInfo> GetAll() => Brands;

    /// <summary>The brand with this slug, or null.</summary>
    public static BrandInfo? GetBySlug(string slug) => Brands.GetValueOrDefault(slug);

    /// <summary>The brand whose Arcturus file this is (a file name without path), or null.</summary>
    public static BrandInfo? GetByFileName(string fileName) =>
        ByArcturusStem.GetValueOrDefault(Path.GetFileNameWithoutExtension(fileName));

    /// <summary>
    /// The brand a <c>--brand</c> filter names: its display name, as the workflow input and
    /// AGENTS.md document it. Case-insensitive.
    /// </summary>
    public static BrandInfo? GetByDisplayName(string displayName) =>
        Brands.Values.FirstOrDefault(b => b.DisplayName.Equals(displayName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Returns true if the file should be excluded (craft/art brand).
    /// </summary>
    public static bool IsExcluded(string fileName) =>
        ExcludedFileNames.Contains(Path.GetFileName(fileName));

    /// <summary>
    /// Returns true if the file is the Arcturus file of a registered brand.
    /// </summary>
    public static bool IsMiniatureBrand(string fileName) => GetByFileName(fileName) is not null;

    /// <summary>
    /// True for the two GW brands. GW sells one range under both labels, so every brand-keyed rule
    /// written for Citadel Colour (VolumeTable, the type, finish and role classifiers) applies to
    /// Warhammer Colour as well.
    /// </summary>
    public static bool IsGw(string slug) => slug is CitadelColour or WarhammerColour;
}

/// <summary>
/// One paint brand. <paramref name="ArcturusFile"/> is its file in Arcturus5404/miniature-paints,
/// null for a brand built from other sources only. The last three state the brand's own lifecycle
/// and are set together or not at all: <paramref name="Status"/> <c>former</c> for a label the
/// manufacturer retired, the date it did so, and the slug of the brand that replaced it.
/// </summary>
public record BrandInfo(
    string DisplayName,
    string Slug,
    string? ArcturusFile,
    string? Status = null,
    string? RenamedOn = null,
    string? SucceededBy = null);
