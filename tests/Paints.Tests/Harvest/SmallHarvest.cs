using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints.Tests;

/// <summary>
/// One brand of a few paints: the rows of its shops, what the archive has, and its lists. What a test does not say is
/// empty. In every shop a title that ends with "(box)" is a boxed set, and one with "(pen)" a colour sold beside the pots.
/// </summary>
public sealed record SmallHarvest
{
    private static readonly DateOnly Day = new(2026, 12, 24);
    private static readonly Source Shop = new()
    {
        Id = "shop", Kind = SourceKind.Manufacturer, Strategy = "none",
        CrossoverToProducts = new() { Reason = "", Category = "paint-set", AnyOf = [new() { NameMatches = @"\(box\)$" }, new() { NameMatches = @"\(pen\)$", Category = "paint", Role = Role.Colour }] },
    };

    public PaintMakerHarvest Harvest { get; init; } = new();
    public string? BarcodeBlock { get; init; }
    public bool SkuIsListingId { get; init; }
    public bool HidesSoldOut { get; init; }
    /// <summary>How the maker's codes are written.</summary>
    public Maker? Codes { get; init; }
    /// <summary>By source.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Row>> Rows { get; init; } = new Dictionary<string, IReadOnlyList<Row>>(StringComparer.Ordinal);
    public IReadOnlyList<Held> Archive { get; init; } = [];
    /// <summary>The sets of the archive that miniature-paints has too: all of them, unless a test says it.</summary>
    public IReadOnlyList<string>? Upstream { get; init; }
    /// <summary>By <c>Name|Set</c>, what people decided about a paint.</summary>
    public IReadOnlyDictionary<string, PaintOverride> Decided { get; init; } = new Dictionary<string, PaintOverride>(StringComparer.Ordinal);
    public MakerList? List { get; init; }
    /// <summary>What shops say of barcodes. They are trusted in the order of their names.</summary>
    public IReadOnlyList<StoreItem> Stores { get; init; } = [];
    public IReadOnlyList<Sold> Products { get; init; } = [];
    /// <summary>What the last harvest wrote.</summary>
    public HarvestFile Last { get; init; } = new();
    public HarvestFile? Expected { get; init; }

    public sealed record Row
    {
        public required string Name { get; init; }
        public string? Sku { get; init; }
        public string? Url { get; init; }
        public string? Ean { get; init; }
        public string? ImageUrl { get; init; }
        public decimal? PriceEur { get; init; }
        public decimal? PriceGbp { get; init; }
        public decimal? PriceUsd { get; init; }
        public DateOnly? PriceSince { get; init; }
        public int MissStreak { get; init; }
        /// <summary>The hint of this name, a number.</summary>
        public int? Ml { get; init; }
        /// <summary>The texts among the hints.</summary>
        public Hints Hints { get; init; } = new();
    }

    /// <summary>A paint of the archive.</summary>
    public sealed record Held(string Name, string Set, string? Code = null, string? Ean = null, string? SupersededBy = null, IReadOnlyList<string>? Items = null, int? VolumeMl = null, Status Status = Status.Current);

    /// <summary>A product, of the brand's maker unless it says another.</summary>
    public sealed record Sold(string Name, string? Code, string? Ean, IReadOnlyList<string>? AdditionalEans = null, string? Maker = null);

    public static HarvestFile Read(string brand, string yaml) => Yaml.Parse<SmallHarvest>(yaml, brand).Read(brand);

    public HarvestFile Read(string brand) => PaintHarvest.Run(Inputs(brand)).GetValueOrDefault(brand) ?? new();

    /// <summary>What a later run learns from the file of <paramref name="made"/>, which lacks what the list says.</summary>
    public HarvestFile ReadAgain(string brand, HarvestFile made) =>
        PaintHarvest.Last((this with { Last = made with { Additions = [.. made.Additions.Where(paint => !paint.IsAsListed)] } }).Inputs(brand))[brand];

    private HarvestInputs Inputs(string brand)
    {
        return new()
        {
            Makers = Of(new PaintMaker { Name = brand, Maker = brand, Harvest = Harvest, BarcodeBlock = BarcodeBlock, Arcturus = brand }),
            Sources = Rows.Keys.ToDictionary(source => source, _ => Shop with { SkuIsListingId = SkuIsListingId, HidesSoldOut = HidesSoldOut }, StringComparer.Ordinal),
            Codes = new(Codes is null ? new Dictionary<string, Maker>(StringComparer.Ordinal) : Of(Codes)),
            Evidence = source => [.. Rows[source].Select(row => Seen(source, row))],
            Brands = [new() { Brand = brand, BrandSlug = brand, Source = "", License = "", Paints = [.. Archive.Select(paint => Paint(brand, paint))] }],
            Overrides = new() { Brands = Of<IReadOnlyDictionary<PaintKey, PaintOverride>>(Decided.ToDictionary(decided => PaintKey.Parse(decided.Key), decided => decided.Value)) },
            Products = [.. Products.Select(product => Product(brand, product))],
            Stores = Of(new StoreFile { Stores = new Dictionary<string, StoreSnapshot>(StringComparer.Ordinal), Items = Stores }),
            StoreSources = Of(new BrandStores([.. Stores.Select(item => item.Store).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(shop => new Store { Id = shop, Platform = StorePlatform.Pages, BaseUrl = "", Rps = 1 })])),
            MakerLists = List is null ? new Dictionary<string, MakerList>(StringComparer.Ordinal) : Of(List),
            Arcturus = Of("|Name|Code|Set|\n|---|\n" + string.Concat(Archive.Where(paint => Upstream?.Contains(paint.Set, StringComparer.Ordinal) != false)
                .Select(paint => $"|{paint.Name}|{paint.Code}|{paint.Set}|0|0|0|![#000000](picture) `#000000`|\n"))),
            Harvests = Of(Last),
        };

        Dictionary<string, T> Of<T>(T value) => new(StringComparer.Ordinal) { [brand] = value };
    }

    private static Observation Seen(string source, Row row)
    {
        var hints = row.Hints.Copy();
        hints["ml"] = row.Ml;
        return new()
        {
            Archived = false, Extractor = "", FirstSeen = Day, LastSeen = Day, Key = $"{source}:{row.Sku ?? row.Name}", MissStreak = row.MissStreak,
            Name = row.Name, Sku = row.Sku, Url = row.Url ?? $"https://shop/{row.Sku}", Ean = row.Ean, ImageUrl = row.ImageUrl,
            PriceEur = row.PriceEur, PriceGbp = row.PriceGbp, PriceUsd = row.PriceUsd, PriceSince = row.PriceSince, Hints = hints,
        };
    }

    private static Paint Paint(string brand, Held paint) => new()
    {
        Name = paint.Name, Id = $"{brand}/{paint.Name}", ProductCode = paint.Code, Ean = paint.Ean, SupersededBy = paint.SupersededBy, Skus = [.. (paint.Items ?? []).Select(item => new Sku { Code = item })],
        Status = paint.Status, Role = Role.Colour, FirstSeen = Day,
        Details = new() { Set = paint.Set, Hex = "", Type = "Standard", VolumeMl = paint.VolumeMl },
    };

    private static Product Product(string brand, Sold product) => new()
    {
        Id = $"{product.Maker ?? brand}/{product.Name}", Name = product.Name, ProductCode = product.Code, Ean = product.Ean, AdditionalEans = product.AdditionalEans ?? [],
        Status = Status.Current, Evidence = [], Url = "https://product",
    };
}
