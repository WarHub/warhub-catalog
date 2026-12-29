using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

public sealed record RosterInputs
{
    /// <summary>By source, its rows.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<Observation>> Evidence { get; init; }
    public required IReadOnlyList<RegisterEvent> Register { get; init; }
    /// <summary>By the key of a row, barcodes that are not its product's.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> RejectEans { get; init; }
    public required IReadOnlyDictionary<string, PaintMaker> Makers { get; init; }
    /// <summary>What shops still have of the old pots.</summary>
    public StoreFile? Shelf { get; init; }
    /// <summary>What a person read of the old pots in the former shops: the names of their pictures, an order form.</summary>
    public MakerList? OldPots { get; init; }

    public static RosterInputs From(DataFolder data) => new()
    {
        Evidence = data.AllEvidence,
        Register = data.GwRegister,
        RejectEans = data.Matches.RejectEans,
        Makers = data.PaintMakers,
        Shelf = data.Stores.GetValueOrDefault(GwRoster.Citadel),
        OldPots = data.MakerLists.GetValueOrDefault(GwRoster.Citadel),
    };

    internal IReadOnlyList<Observation> RowsOf(string source) => Evidence.GetValueOrDefault(source) ?? [];

    /// <summary>By code, what the trade files say of a product.</summary>
    internal IReadOnlyDictionary<string, Observation> TradeRows => field ??= RowsOf(GwRoster.Trade).Where(row => row.Sku is not null)
        .GroupBy(row => row.Sku!, StringComparer.Ordinal).ToDictionary(rows => rows.Key, rows => rows.Last(), StringComparer.Ordinal);
}

/// <param name="Rosters">By brand.</param>
/// <param name="Refused">What the sources state and the roster leaves out, because they contradict each other or do not say enough.</param>
public sealed record RosterResult(IReadOnlyDictionary<string, RosterFile> Rosters, IReadOnlyList<string> Refused);

/// <summary>
/// Every paint that Games Workshop sells or sold, release by release, as its trade files, its register and its shop attest
/// them. Its former shop adds codes and pots from before 2020, and other shops add barcodes.
/// </summary>
public static class GwRoster
{
    internal const string Trade = "mfr-gw-trade", Storefront = "mfr-gw-webstore-paints", FormerShop = "arc-gw-webstore", FormerShopGuides = "arc-gw-webstore-guides";
    internal const string Citadel = "citadel-colour", Warhammer = "warhammer-colour";

    public static RosterResult Run(RosterInputs inputs)
    {
        if (inputs.RowsOf(Trade).Count == 0)
            throw new DataException(DataFolder.EvidencePath(Trade, DataFolder.Observations), null, "there is no row, and without the trade files there is no roster");

        var refused = new SortedSet<string>(StringComparer.Ordinal);
        var codes = Codes.Read(inputs, refused);
        var pots = Releases.Of(codes, refused);
        Successors.Find(pots, refused);
        Releases.DateByLaunch(pots);
        Releases.WithdrawWhatFormsLeaveOut(pots);
        Names.Give(pots);
        FormerShopPots.AddTo(pots, inputs.RowsOf(FormerShop).Concat(inputs.RowsOf(FormerShopGuides)), inputs.OldPots, refused);
        ShopBarcodes.AddTo(pots, codes, inputs, refused);

        var firstReading = inputs.RowsOf(Storefront).Min(row => (DateOnly?)row.FirstSeen);
        var paints = pots.ToLookup(pot => pot.ShortCode, StringComparer.Ordinal);
        var older = pots.ToLookup(pot => pot.Successor);
        var formerPages = inputs.RowsOf(FormerShop).ToLookup(row => row.Sku, StringComparer.Ordinal);
        var rosters = pots.GroupBy(pot => pot.Brand, StringComparer.Ordinal).ToDictionary(brand => brand.Key, brand => new RosterFile
        {
            Brand = inputs.Makers[brand.Key].Name,
            BrandSlug = brand.Key,
            Releases =
            [
                .. brand.OrderBy(pot => pot.Key, StringComparer.Ordinal)
                    .Select(pot => ToRelease(pot, Releases.StatusOf(pot, firstReading), Colours.Of(pot, paints[pot.ShortCode]), older[pot], formerPages)),
            ],
        }, StringComparer.Ordinal);
        return new(rosters, [.. refused]);
    }

    private static Release ToRelease(Pot pot, PotStatus status, PotColour colour, IEnumerable<Pot> older, ILookup<string?, Observation> formerPages)
    {
        var priced = pot.Offers.Select(offer => offer.Row)
            .Concat(pot.Codes.Select(code => code.Number).Concat(pot.FormerShopCodes).SelectMany(code => formerPages[code]).OrderByDescending(page => page.PriceDate))
            .FirstOrDefault(page => page.PriceGbp > 0);
        var barcodes = pot.Codes.Select(code => code.Ean).OfType<string>().Concat(pot.ShopBarcodes.Keys);
        var ean = pot.MainCode?.Ean ?? pot.ShopBarcodes.Keys.Max(StringComparer.Ordinal); // GW counts its barcodes up: the newest pot's
        return new()
        {
            ReleaseKey = pot.Key,
            Lineage = pot.Lineage,
            Name = pot.Name,
            NameSource = pot.NameSource,
            FormerNames = pot.FormerNames,
            Set = pot.Set,
            VolumeMl = pot.SizeMl,
            Status = status.Status,
            StatusBasis = status.Basis,
            StatusDate = status.Date,
            Introduced = pot.Introduced,
            ProductCode = pot.MainCode?.Number ?? pot.FormerShopCodes.Max(StringComparer.Ordinal),
            Ean = ean,
            AdditionalEans = [.. barcodes.Where(barcode => barcode != ean).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            ShopBarcodes = [.. pot.ShopBarcodes.Select(barcode => new ShopBarcode(barcode.Key, barcode.Value))],
            Skus =
            [
                .. pot.Codes.Select(code => ToSku(code)).Concat(pot.FormerShopCodes.Select(code => new Sku { Code = code }))
                    .OrderBy(sku => sku.Code, StringComparer.Ordinal),
            ],
            ColourFamily = colour.Family,
            Colourless = colour.IsColourless ? true : null,
            ColourGroup = colour.Tone?.Group,
            Tone = colour.Tone?.Tone,
            Url = pot.Offers.Select(offer => offer.Row.Url).FirstOrDefault(page => page is not null),
            ImageUrl = pot.Offers.Select(offer => offer.Row.ImageUrl).FirstOrDefault(image => image is not null),
            PriceGbp = priced?.PriceGbp,
            PriceDate = priced?.PriceDate,
            Supersedes =
            [
                .. older.OrderBy(other => other.Brand, StringComparer.Ordinal).ThenBy(other => other.Key, StringComparer.Ordinal)
                    .Select(other => LinkTo(other, Successors.Reason(other, pot))),
            ],
            SupersededBy = pot.Successor is { } newer ? LinkTo(newer, Successors.Reason(pot, newer)) : null,
        };
    }

    private static Sku ToSku(PaintCode code) => new()
    {
        Code = code.Number,
        Ean = code.Ean,
        Region = code.Region,
        Introduced = code.Introduced,
        Withdrawn = code.Withdrawn,
        Listed = code.Offers.Any(offer => offer.Missed == 0) ? true : null,
    };

    private static ReleaseLink LinkTo(Pot pot, Succession reason) => new(pot.Brand, pot.Key, reason);
}
