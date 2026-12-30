using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>The barcodes that single pages state. They come last: a reader's barcode stays the first of its paint, and theirs follow.</summary>
internal static class FoundBarcodes
{
    public static IReadOnlyList<Paint> Add(Brand brand, IReadOnlyList<Paint> paints)
    {
        var known = paints.Select(paint => paint.Id).ToHashSet(StringComparer.Ordinal);
        var pages = PageShop.ByPaint(new Dictionary<string, IReadOnlyList<PageShop>>(StringComparer.Ordinal) { [brand.Slug] = brand.Pages });
        foreach (var page in pages.Where(page => !known.Contains(page.Key))) Fault($"no paint has the id {page.Key}");
        foreach (var barcode in pages.SelectMany(page => page).SelectMany(page => page.Barcodes).Where(barcode => Barcode.Canonical(barcode) != barcode)) Fault($"{barcode} is no barcode");
        return [.. paints.Select(paint => With(paint, pages[paint.Id].SelectMany(page => page.Barcodes)))];

        void Fault(string message) => brand.Problems.Add(new($"data/{DataFolder.PagesFolder}/{brand.Slug}.yaml", null, message));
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
