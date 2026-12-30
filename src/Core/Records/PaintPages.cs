namespace WarHub.Catalog.Core;

/// <summary>
/// One shop in <c>paints/pages/&lt;slug&gt;.yaml</c>, under the brand's slug: what its pages state of single paints. A person or
/// a search looked for these because no reader reads the shop.
/// </summary>
public sealed record PageShop
{
    public required string Shop { get; init; }
    public required DateOnly Read { get; init; }
    /// <summary>By the id of the paint without its brand. The id stays when the paint gets another name.</summary>
    public required IReadOnlyDictionary<string, PaintPage> Paints { get; init; }

    /// <summary>By whole id, what all of these pages say, in the order of the brands and then of the files.</summary>
    public static ILookup<string, PaintPage> ByPaint(IReadOnlyDictionary<string, IReadOnlyList<PageShop>> pages) =>
        pages.OrderBy(brand => brand.Key, StringComparer.Ordinal).SelectMany(brand => brand.Value.SelectMany(shop => shop.Paints), (brand, page) => (Id: $"{brand.Key}/{page.Key}", page.Value))
            .ToLookup(page => page.Id, page => page.Value, StringComparer.Ordinal);
}

public sealed record PaintPage
{
    /// <summary>Left out: the shop has the picture, but no page of the paint alone.</summary>
    public string? Url { get; init; }
    public string? Ean { get; init; }
    /// <summary>Those of earlier or later issues of the same paint.</summary>
    public IReadOnlyList<string> OtherEans { get; init; } = [];
    public string? ImageUrl { get; init; }

    public IEnumerable<string> Barcodes => OtherEans.Append(Ean).OfType<string>();
}
