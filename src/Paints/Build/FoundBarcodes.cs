using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// The barcodes that single pages state. They come last: a reader's barcode stays the first of its paint, and theirs follow.
/// A paint of which nobody states any gets the one that its maker makes of its item number.
/// </summary>
internal static class FoundBarcodes
{
    public static IReadOnlyList<Paint> Add(Brand brand, IReadOnlyList<Paint> paints)
    {
        var known = paints.Select(paint => paint.Id).ToHashSet(StringComparer.Ordinal);
        var pages = PageShop.ByPaint(new Dictionary<string, IReadOnlyList<PageShop>>(StringComparer.Ordinal) { [brand.Slug] = brand.Pages });
        foreach (var page in pages.Where(page => !known.Contains(page.Key))) Fault($"no paint has the id {page.Key}");
        foreach (var barcode in pages.SelectMany(page => page).SelectMany(page => page.Barcodes).Where(barcode => Barcode.Canonical(barcode) != barcode)) Fault($"{barcode} is no barcode");
        return WithItemNumbers(brand.Maker, [.. paints.Select(paint => With(paint, pages[paint.Id].SelectMany(page => page.Barcodes)))]);

        void Fault(string message) => brand.Problems.Add(new($"data/{DataFolder.PagesFolder}/{brand.Slug}.yaml", null, message));
    }

    /// <summary>Where the code of a paint is another than its item number (TS-1 is 85001). Two paints with one item number get none, because it is that of one of them.</summary>
    private static IReadOnlyList<Paint> WithItemNumbers(PaintMaker maker, IReadOnlyList<Paint> paints)
    {
        var stated = paints.SelectMany(paint => paint.Barcodes).ToHashSet(StringComparer.Ordinal);
        var made = paints.Where(paint => paint is { Ean: null, SupersededBy: null } && paint.SoldSeparately != false)
            .Select(paint => (paint.Id, Ean: paint.Skus.Select(sku => maker.UnstatedBarcodeOf(sku.Code)).FirstOrDefault(barcode => barcode is not null)))
            .Where(paint => paint.Ean is not null && !stated.Contains(paint.Ean)).GroupBy(paint => paint.Ean, StringComparer.Ordinal)
            .Where(same => !same.Skip(1).Any()).ToDictionary(same => same.First().Id, same => same.Key, StringComparer.Ordinal);
        return [.. paints.Select(paint => made.TryGetValue(paint.Id, out var ean) ? paint with { Ean = ean } : paint)];
    }

    private static Paint With(Paint paint, IEnumerable<string> found)
    {
        List<string> more = [.. found.Except(paint.Barcodes, StringComparer.Ordinal)];
        if (more.Count == 0) return paint;
        return paint.Ean is null
            ? paint with { Ean = more[0], AdditionalEans = [.. paint.AdditionalEans.Concat(more.Skip(1)).Order(StringComparer.Ordinal)] }
            : paint with { AdditionalEans = [.. paint.AdditionalEans.Concat(more).Order(StringComparer.Ordinal)] };
    }
}
