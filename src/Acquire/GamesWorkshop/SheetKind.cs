namespace WarHub.Catalog.Acquire;

public enum SheetGroup
{
    /// <summary>What was added, withdrawn or given another code, each on its day.</summary>
    Register,
    /// <summary>What Games Workshop sells. Only such a sheet shows that a withdrawn code is back.</summary>
    Listing,
    /// <summary>Prices, and nothing else that another sheet states: it only fills gaps.</summary>
    PriceList,
    /// <summary>Codes with their barcodes, whether they are on sale or not.</summary>
    Reference,
}

/// <summary>A column of retail prices. A price change states the old price beside the new one.</summary>
public sealed record RetailColumn(string Currency, string Column, string? New = null);

/// <summary>
/// What a sheet is, told by the columns in its header, because titles and file names change. Column names are written as
/// <see cref="TradeSheets.ColumnName"/> gives them. A sheet of no kind here gives no row.
/// </summary>
public sealed record SheetKind(string Name, SheetGroup Group, params string[] Columns)
{
    /// <summary>
    /// Additions and withdrawals have one header, and only the title tells them apart. Under any other title that header has
    /// no kind: read as goods on sale, it would bring back all that it withdrew.
    /// </summary>
    public string? Title { get; init; }
    public RetailColumn[] Retail { get; init; } = [];
    /// <summary>Also beside a pack it states the price of a single one.</summary>
    public bool PricesSingles { get; init; }

    public static readonly SheetKind RegisterInsert =
        new("register-insert", SheetGroup.Register, "product code", "ss code", "barcode", "date") { Title = "Insertions" };
    public static readonly SheetKind RegisterDelete =
        new("register-delete", SheetGroup.Register, "product code", "ss code", "barcode", "date") { Title = "Deletions" };
    public static readonly SheetKind CodeChanges =
        new("code-changes", SheetGroup.Register, "new product code", "old product code", "new barcode", "date");

    public static readonly SheetKind UnitBarcodes = new("unit-barcodes", SheetGroup.Reference, "unit code", "barcode (single)");
    public static readonly SheetKind RebrandMap =
        new("rebrand-map", SheetGroup.Listing, "new sku", "original sku", "new individual barcode");
    public static readonly SheetKind RebrandHobby = new("rebrand-hobby", SheetGroup.Reference, "individual code", "barcode");
    public static readonly SheetKind TradeRange =
        new("trade-range", SheetGroup.Listing, "product code", "barcode", "release date") { Retail = [new("GBP", "ukr")] };
    public static readonly SheetKind ChinaOrderForm =
        new("china-order-form", SheetGroup.Listing, "product code", "short code", "category (eng)", "barcode")
        {
            Retail = [new("CNY", "rrp")],
            PricesSingles = true,
        };
    public static readonly SheetKind TonePro =
        new("tone-pro", SheetGroup.Reference, "sku", "individual barcode", "product description", "ssc");

    public static readonly SheetKind PriceChangesAnz =
        new("price-changes-anz", SheetGroup.PriceList, "product code", "order", "barcode", "race")
        {
            Retail = [new("AUD", "old oz mrp", New: "new oz mrp"), new("NZD", "old nz mrp", New: "new nz mrp")],
        };
    public static readonly SheetKind PriceChangesChina =
        new("price-changes-china", SheetGroup.PriceList, "product code", "barcode", "current cnr", "new cnr")
        {
            Retail = [new("CNY", "current cnr", New: "new cnr")],
            PricesSingles = true,
        };
    public static readonly SheetKind PriceListTonePro =
        new("price-list-tone-pro", SheetGroup.PriceList, "product code", "description", "pots per pack", "global release date")
        {
            Retail = [new("GBP", "new uk rrp 1 pot"), new("EUR", "new eu rrp 1 pot"), new("CHF", "new chr rrp 1 pot")],
            PricesSingles = true,
        };
    public static readonly SheetKind PriceListToneProAnz =
        new("price-list-tone-pro-anz", SheetGroup.PriceList, "product code (single)", "barcode (single)", "pots per pack", "global release date")
        {
            Retail = [new("AUD", "mrp aud (single pot)"), new("NZD", "nzd mrp (single pot)")],
        };

    private static readonly SheetKind[] All =
    [
        RegisterInsert, RegisterDelete, CodeChanges, UnitBarcodes, RebrandMap, RebrandHobby, TradeRange, ChinaOrderForm, TonePro,
        PriceChangesAnz, PriceChangesChina, PriceListTonePro, PriceListToneProAnz,
    ];

    /// <summary>The kind of a sheet with these columns, or null.</summary>
    public static SheetKind? Of(IReadOnlySet<string> columns, string title) =>
        All.FirstOrDefault(kind => columns.IsSupersetOf(kind.Columns)
            && (kind.Title is null || kind.Title.Equals(title.Trim(), StringComparison.OrdinalIgnoreCase)));

    public override string ToString() => Name;
}
