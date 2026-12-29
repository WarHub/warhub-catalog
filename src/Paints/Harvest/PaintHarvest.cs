using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

public sealed record HarvestInputs
{
    /// <summary>By brand. Each of these brands is read.</summary>
    public required IReadOnlyDictionary<string, PaintMaker> Makers { get; init; }
    public required IReadOnlyDictionary<string, Source> Sources { get; init; }
    public required MakerCodes Codes { get; init; }
    /// <summary>The rows of a source.</summary>
    public required Func<string, IReadOnlyList<Observation>> Evidence { get; init; }
    public required IReadOnlyList<BrandFile> Brands { get; init; }
    public required PaintOverrides Overrides { get; init; }
    public required IReadOnlyList<Product> Products { get; init; }
    public required IReadOnlyDictionary<string, StoreFile> Stores { get; init; }
    /// <summary>The shops of a brand, in the order in which people trust them.</summary>
    public required IReadOnlyDictionary<string, BrandStores> StoreSources { get; init; }
    public required IReadOnlyDictionary<string, MakerList> MakerLists { get; init; }
    /// <summary>The lists of miniature-paints, by their name there.</summary>
    public required IReadOnlyDictionary<string, string> Arcturus { get; init; }
    /// <summary>The files of the last harvest.</summary>
    public required IReadOnlyDictionary<string, HarvestFile> Harvests { get; init; }

    public static HarvestInputs Of(DataFolder data) => new()
    {
        Makers = data.PaintMakers,
        Sources = data.Sources,
        Codes = data.Taxonomy.Codes,
        Evidence = data.Evidence,
        Brands = data.Brands,
        Overrides = data.PaintOverrides,
        Products = data.Products,
        Stores = data.Stores,
        StoreSources = data.StoreSources,
        // What is read by hand of a brand with a roster goes into the roster.
        MakerLists = data.MakerLists.Where(list => !data.Rosters.ContainsKey(list.Key)).ToDictionary(StringComparer.Ordinal),
        Arcturus = data.Arcturus,
        Harvests = data.Harvests,
    };
}

/// <summary>
/// What makers say of their paints: the shops of a brand, its printed list, and the barcodes that others state for it. The
/// archive then takes from it new paints and what it lacks of the known ones.
/// </summary>
public static class PaintHarvest
{
    /// <summary>
    /// By brand, how the rows of its own shop are read, where the maker's file cannot say it. A brand without a shop has only
    /// its list and the barcodes of others.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, Action<BrandReading>> Shops = new Dictionary<string, Action<BrandReading>>(StringComparer.Ordinal)
    {
        ["ak-interactive"] = AkInteractive.Read,
        ["andrea-color"] = SmallShops.Andrea,
        ["army-painter"] = ArmyPainter.Read,
        ["colour-forge"] = ColourForge.Read,
        ["green-stuff-world"] = GreenStuffWorld.Read,
        ["humbrol"] = Humbrol.Read,
        ["italeri"] = Italeri.Read,
        ["kimera-kolors"] = Kimera.Read,
        ["mission-models"] = MissionModels.Read,
        ["monument-pro-acryl"] = Monument.Read,
        ["mr-paint"] = MrPaint.Read,
        ["p3"] = SmallShops.P3,
        ["reaper"] = SmallShops.Reaper,
        ["revell"] = Revell.Read,
        ["scale75"] = SmallShops.Scale75,
        ["secret-weapon-miniatures"] = SecretWeapon.Read,
        ["tamiya"] = Tamiya.Read,
        ["ttcombat"] = SmallShops.TtCombat,
        ["turbo-dork"] = SmallShops.TurboDork,
        ["two-thin-coats"] = SmallShops.TwoThinCoats,
        ["vallejo"] = Vallejo.Read,
    };

    /// <summary>By brand, how other shops' barcodes find their paint, where the maker's file cannot say it.</summary>
    private static readonly IReadOnlyDictionary<string, Action<BrandReading>> Barcodes = new Dictionary<string, Action<BrandReading>>(StringComparer.Ordinal)
    {
        ["army-painter"] = ArmyPainter.AddBarcodes,
        ["mr-hobby"] = MrHobby.AddBarcodes,
        ["tamiya"] = Tamiya.AddBarcodes,
    };

    /// <summary>By brand. A brand of which nothing is known has no file.</summary>
    public static IReadOnlyDictionary<string, HarvestFile> Run(HarvestInputs inputs) =>
        inputs.Makers.Keys.AsParallel().AsOrdered().Select(brand => (Brand: brand, File: Read(brand, inputs)))
            .Where(read => read.File.Enrich.Count + read.File.Additions.Count + read.File.Candidates.Count > 0)
            .ToDictionary(read => read.Brand, read => read.File, StringComparer.Ordinal);

    /// <summary>By brand, what the last run made. Its files leave out the paints of which the maker's list says all.</summary>
    public static IReadOnlyDictionary<string, HarvestFile> Last(HarvestInputs inputs) =>
        inputs.Makers.Keys.AsParallel().AsOrdered().Select(brand => (Brand: brand, File: new BrandReading(brand, inputs).Last())).ToDictionary(read => read.Brand, read => read.File, StringComparer.Ordinal);

    private static HarvestFile Read(string slug, HarvestInputs inputs)
    {
        var brand = new BrandReading(slug, inputs);
        if (Shops.TryGetValue(slug, out var read)) read(brand);
        else if (brand.Rules.Shop is { } shop) SmallShops.Described(brand, shop);
        brand.Settle();
        brand.AddUnlisted();
        PrintedPaints.Add(brand);
        PrintedPaints.MarkGone(brand);
        PrintedPaints.GiveFinishes(brand);
        Barcodes.GetValueOrDefault(slug, CodeBarcodes.Add)(brand);
        brand.SuspectDropped();
        return brand.ToFile();
    }
}
