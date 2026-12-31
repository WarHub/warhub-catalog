using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Publish;

/// <summary>What a release is made from. The equivalences and the boxed sets must be made of these products and brands.</summary>
/// <param name="Sets">By the id of the product.</param>
/// <param name="BrandOrder">The slugs of the brands, the one that most people paint with first.</param>
/// <param name="Makers">By the slug of the brand.</param>
/// <param name="CalculatedEans">The barcodes of paints that no source states.</param>
/// <param name="ShopPages">By barcode, the pages of shops that sell what carries it, the one to show first.</param>
public sealed record PublishInputs(IReadOnlyList<Product> Products, IReadOnlyList<BrandFile> Brands, IReadOnlyList<string> BrandOrder, IReadOnlyDictionary<string, PaintMaker> Makers,
    IReadOnlyDictionary<string, BoxedSet> Sets, IReadOnlyList<Equivalence> Equivalences, IReadOnlySet<string> CalculatedEans, ILookup<string, string> ShopPages, ILookup<string, PaintPage> PaintPages, Taxonomy Taxonomy);

public sealed record GameWithProducts(Game Game, IReadOnlyList<PublishedProduct> Products);

public sealed record BrandWithPaints(PublishedBrand Brand, IReadOnlyList<PublishedPaint> Paints);

/// <summary>All that a release says: the records of both catalogs, each knowing those of the other that it belongs to.</summary>
public sealed partial record PublishedCatalog
{
    public required IReadOnlyList<PublishedProduct> Products { get; init; }
    /// <summary>By slug; only the games that a product is for.</summary>
    public required IReadOnlyList<GameWithProducts> Games { get; init; }
    /// <summary>The settings of these games, by slug.</summary>
    public required IReadOnlyList<LabelledKey> Settings { get; init; }
    /// <summary>By slug, each with its paints.</summary>
    public required IReadOnlyList<BrandWithPaints> Brands { get; init; }
    public required IReadOnlyList<PublishedPaint> Paints { get; init; }
    public required Barcodes Barcodes { get; init; }
    /// <summary>By the id of the product, in that order.</summary>
    public required IReadOnlyDictionary<string, PublishedSet> Sets { get; init; }

    public static PublishedCatalog Of(PublishInputs inputs)
    {
        DataException.ThrowIfAny([.. Refusals.Of(inputs)]);

        var words = inputs.Taxonomy;
        var barcodes = new Barcodes(inputs.Products, inputs.Brands.SelectMany(brand => brand.Paints));
        var products = inputs.Products.OrderBy(product => product.Manufacturer, StringComparer.Ordinal).ThenBy(product => product.Id, StringComparer.Ordinal)
            .Select(product => (product.GameSystems, Published: Publish(product, words, barcodes))).ToList();
        var games = products.SelectMany(product => product.GameSystems.Select(game => (Game: game, product.Published)))
            .GroupBy(entry => entry.Game, entry => entry.Published, StringComparer.Ordinal).OrderBy(game => game.Key, StringComparer.Ordinal);
        var lookalikes = Lookalikes(inputs);
        var pictures = inputs.Products.Where(product => product.ImageUrl is not null).OrderBy(product => product.Id, StringComparer.Ordinal)
            .SelectMany(product => product.Barcodes, (product, barcode) => (barcode, product.ImageUrl)).ToLookup(entry => entry.barcode, entry => entry.ImageUrl!, StringComparer.Ordinal);
        var brands = inputs.Brands.OrderBy(brand => brand.BrandSlug, StringComparer.Ordinal).Select(brand => new BrandWithPaints(Publish(brand, inputs),
            [.. brand.Paints.OrderBy(paint => paint.Id, StringComparer.Ordinal).Select(paint => Publish(paint, brand, lookalikes[paint.Id], barcodes, inputs) with { ImageUrl = PictureOf(paint) })])).ToList();
        return new()
        {
            Products = ByName(products.Select(product => product.Published)),
            Games = [.. games.Select(game => new GameWithProducts(words.Games[game.Key], ByName(game)))],
            Settings = [.. games.Select(game => words.Games[game.Key].Setting).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
                .Select(setting => new LabelledKey(setting, words.Settings[setting]))],
            Brands = brands,
            Paints = [.. brands.SelectMany(brand => brand.Paints).OrderBy(paint => paint.Id, StringComparer.Ordinal)],
            Barcodes = barcodes,
            Sets = inputs.Sets.OrderBy(set => set.Key, StringComparer.Ordinal).ToDictionary(set => set.Key, set => Publish(set.Value), StringComparer.Ordinal),
        };

        // A person looks a picture up where the sources have none, or one that no longer loads, so theirs goes first.
        string? PictureOf(Paint paint) => inputs.PaintPages[paint.Id].FirstOrDefault(page => page.ImageUrl is not null)?.ImageUrl ?? paint.ImageUrl ?? paint.Barcodes.SelectMany(barcode => pictures[barcode]).FirstOrDefault();
    }

    /// <summary>By name and then barcode. The products must come by maker and id.</summary>
    private static List<PublishedProduct> ByName(IEnumerable<PublishedProduct> products)
    {
        var ordered = products.ToList();
        // Not stable, on purpose: several hundred products share a name and have no barcode, and the order in which this sort
        // leaves them is the one that readers know.
#pragma warning disable RS0030
        ordered.Sort((one, other) => string.CompareOrdinal(one.Name, other.Name) is var byName and not 0 ? byName : string.CompareOrdinal(one.Ean ?? "", other.Ean ?? ""));
#pragma warning restore RS0030
        return ordered;
    }

    private static PublishedProduct Publish(Product product, Taxonomy words, Barcodes barcodes) => new()
    {
        Id = product.Id,
        Manufacturer = product.Manufacturer,
        Ean = product.Ean,
        AdditionalEans = product.AdditionalEans,
        AdditionalCodes = product.AdditionalCodes,
        Name = product.Name,
        GameSystems = [.. product.GameSystems.Select(game => words.Games[game].Label)],
        Settings = [.. words.SettingsOf(product).Select(setting => words.Settings[setting])],
        Faction = product.Faction is null ? null : words.Factions[product.Faction],
        Category = product.Category,
        Role = product.Role,
        Status = product.Status,
        Availability = product.Availability ?? "unknown",
        Quantity = product.Quantity ?? 1,
        ProductCode = product.ProductCode,
        Url = product.Url,
        ImageUrl = product.ImageUrl,
        EanConfidence = product.EanConfidence,
        PriceGbp = product.PriceGbp,
        PriceUsd = product.PriceUsd,
        PriceEur = product.PriceEur,
        PriceCad = product.PriceCad,
        VolumeMl = product.VolumeMl,
        WeightG = product.WeightG,
        Supersedes = product.Supersedes,
        SupersededBy = product.SupersededBy,
        BundleOf = product.BundleOf,
        PaintIds = barcodes.PaintsWith(product.Barcodes),
        StatusBasis = product.StatusBasis,
        ReleaseDate = product.ReleaseDate,
        FirstListed = product.FirstListed,
        LastListed = product.LastListed,
        WithdrawnDate = product.WithdrawnDate,
        PriceDate = product.PriceDate,
        ShortCode = product.ShortCode,
        Sku = product.Sku,
        Range = product.Range,
        Language = product.Language,
        VariantOf = product.VariantOf,
        Models = product.Models,
        Materials = product.Materials,
        Scale = product.Scale,
    };

    private static PublishedPaint Publish(Paint paint, BrandFile brand, IEnumerable<Equivalent> lookalikes, Barcodes barcodes, PublishInputs inputs)
    {
        // A page on the maker's own site is the maker's, whoever read it, and no second place to buy the paint.
        var maker = HostOf(inputs.Makers[brand.BrandSlug].Website);
        var pages = paint.Barcodes.SelectMany(barcode => inputs.ShopPages[barcode]).Concat(inputs.PaintPages[paint.Id].Select(found => found.Url).OfType<string>()).ToLookup(page => HostOf(page) == maker);
        return Publish(paint, brand.Brand, paint.Url ?? pages[true].FirstOrDefault(), pages[false].FirstOrDefault(page => HostOf(page) != HostOf(paint.Url)), lookalikes, barcodes, inputs);
    }

    private static PublishedPaint Publish(Paint paint, string brand, string? page, string? shop, IEnumerable<Equivalent> lookalikes, Barcodes barcodes, PublishInputs inputs) => new()
    {
        Id = paint.Id,
        Brand = brand,
        Category = "paint",
        Role = paint.Role,
        MadeFor = paint.MadeFor,
        Range = paint.Details.Set,
        Name = paint.Name,
        FormerNames = paint.FormerNames,
        FormerIds = paint.FormerIds,
        Hex = paint.Details.Hex.Length == 0 ? null : Publish(paint.Details.Hex),
        HexBasis = paint.Details.Hex.Length == 0 ? null : paint.Details.HexBasis,
        Gradient = paint.Details.Gradient is { } gradient ? new(gradient.Axis, gradient.Shows, [.. gradient.Stops.Select(stop => new PublishedStop((double)stop.Pos, Publish(stop.Hex)))]) : null,
        ColourFamily = paint.Details.ColourFamily,
        ColourGroup = paint.Details.ColourGroup,
        Tone = paint.Details.Tone,
        Type = paint.Details.Type,
        Finish = paint.Details.Finish,
        Effects = paint.Details.Effects,
        Opacity = paint.Details.Opacity,
        ShiftColours = paint.Details.ShiftColours,
        VolumeMl = paint.Details.VolumeMl,
        WeightG = paint.Details.WeightG,
        Container = paint.Details.Container,
        ProductCode = paint.ProductCode,
        Ean = paint.Ean,
        AdditionalEans = paint.AdditionalEans,
        CalculatedEans = [.. paint.Barcodes.Where(inputs.CalculatedEans.Contains)],
        Skus = paint.Skus,
        Url = page,
        ShopUrl = shop,
        PriceGbp = paint.PriceGbp,
        PriceUsd = paint.PriceUsd,
        PriceEur = paint.PriceEur,
        PriceCad = paint.PriceCad,
        PriceDate = paint.PriceDate,
        Status = paint.Status,
        StatusBasis = paint.StatusBasis,
        StatusDate = paint.StatusDate,
        StatedBy = paint.StatedBy,
        Introduced = paint.Introduced,
        Availability = paint.Status == Status.Discontinued ? "out_of_stock" : "unknown", // no source of paints says more
        SoldSeparately = paint.SoldSeparately,
        Colourless = paint.Colourless,
        Supersedes = paint.Supersedes,
        SupersededBy = paint.SupersededBy,
        Lineage = paint.Lineage,
        Equivalents = [.. lookalikes.OrderBy(other => other.DeltaE).ThenBy(other => other.Id, StringComparer.Ordinal)],
        ProductIds = barcodes.ProductsWith(paint.Barcodes),
    };

    private static PublishedSet Publish(BoxedSet set) => new()
    {
        Name = set.Name,
        ContentSkusFrom = set.From,
        Members = [.. set.Members.Select(member => new PublishedMember(member.PaintId, member.Ref, member.Quantity, member.ResolvedBy, member.StatedName))],
        Unresolved = set.Unresolved,
    };

    private static string? HostOf(string? page) => page is null ? null : Www().Replace(new Uri(page).Host, "");

    [GeneratedRegex(@"^www\.", RegexOptions.CultureInvariant)] private static partial Regex Www();

    private static string Publish(string hex) => hex.ToLowerInvariant();

    private static PublishedBrand Publish(BrandFile brand, PublishInputs inputs) => new()
    {
        Key = brand.BrandSlug,
        Label = brand.Brand,
        Rank = 1 + inputs.BrandOrder.TakeWhile(slug => slug != brand.BrandSlug).Count(),
        Website = inputs.Makers[brand.BrandSlug].Website,
        MadeFor = inputs.Makers[brand.BrandSlug].MadeFor,
        Hobbies = inputs.Makers[brand.BrandSlug].Hobbies,
        Status = brand.Status ?? "current",
        RenamedOn = brand.RenamedOn,
        SucceededBy = brand.SucceededBy,
        Predecessors = [.. inputs.Brands.Where(other => other.SucceededBy == brand.BrandSlug).Select(other => other.BrandSlug).Order(StringComparer.Ordinal)],
    };

    /// <summary>By paint, those that look like it. Each names only its nearest few, so a link counts for both of its ends.</summary>
    private static ILookup<string, Equivalent> Lookalikes(PublishInputs inputs) =>
        inputs.Equivalences.SelectMany(pair => new[] { pair, pair with { Paint = pair.Other, Other = pair.Paint } }).Distinct()
            .ToLookup(pair => pair.Paint, pair => new Equivalent(pair.Other, pair.DeltaE, pair.Tier), StringComparer.Ordinal);
}
