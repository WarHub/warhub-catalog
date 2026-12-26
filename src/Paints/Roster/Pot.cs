using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>That Games Workshop no longer sells a release, and how it said so.</summary>
internal sealed record Withdrawal(StatusBasis Basis, DateOnly? Date);

/// <summary>
/// One release of a paint, a spray can included: what one brand sold in one set and size, under one code after another. It is
/// put together step by step; each step fills in what belongs to it.
/// </summary>
internal sealed class Pot(string brand, string shortCode, string set, int? sizeMl, IReadOnlyList<PaintCode> codes)
{
    public string Brand => brand;
    public string ShortCode => shortCode;
    public string Set => set;
    public int? SizeMl => sizeMl;

    /// <summary>In order.</summary>
    public IReadOnlyList<PaintCode> Codes => codes;

    public string Lineage { get; } = $"gw:{shortCode}";
    public string Key { get; } = $"gw:{shortCode}/{Slug.Paint(set)}" + (sizeMl is null ? "" : $"/{sizeMl}ml");

    public DateOnly? Introduced { get; set; }
    public Withdrawal? Withdrawal { get; set; }
    public Pot? Successor { get; set; }
    public string Name { get; set; } = "";
    public NameSource NameSource { get; set; }
    public IReadOnlyList<string> FormerNames { get; set; } = [];

    /// <summary>Codes that only pages of the former shop have.</summary>
    public SortedSet<string> FormerShopCodes { get; } = new(StringComparer.Ordinal);

    /// <summary>By barcode, the shops that state it for this pot.</summary>
    public SortedDictionary<string, IReadOnlyList<string>> ShopBarcodes { get; } = new(StringComparer.Ordinal);

    /// <summary>What the shop of Games Workshop has or had of it, the surest first.</summary>
    public IReadOnlyList<Offer> Offers => field ??=
    [
        .. codes.SelectMany(code => code.Offers).Distinct()
            .OrderBy(offer => offer.Missed).ThenBy(offer => offer.Row.Sku, StringComparer.Ordinal),
    ];

    public DateOnly? FirstEvent { get; } = codes.Min(code => code.FirstEvent);

    /// <summary>When it began, as far as anybody says.</summary>
    public DateOnly? Began => Introduced ?? FirstEvent;

    /// <summary>
    /// The code that stands for the release: what the shop sells outside Japan, else the code of that kind of which the files
    /// spoke last. Null for a pot that only the former shop had.
    /// </summary>
    public PaintCode? MainCode => field ??=
        Offers.SelectMany(offer => codes.Where(code => offer.Codes.Contains(code.Number, StringComparer.Ordinal))).FirstOrDefault(code => code.Region == "ROW")
        ?? codes.Where(code => code.Region is "ROW" or null)
            .OrderByDescending(code => code.LastEvent).ThenByDescending(code => code.Number, StringComparer.Ordinal).FirstOrDefault()
        ?? codes.FirstOrDefault();

    public override string ToString() => $"{brand} {Key}";
}
