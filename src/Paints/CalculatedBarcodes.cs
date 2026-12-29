using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// The published barcodes that nobody states: we made them of the maker's number, by <see cref="PaintMaker.BarcodeOf"/>. The
/// brand files hold our own output, so they are no witness.
/// </summary>
public static class CalculatedBarcodes
{
    /// <param name="products">Their barcodes all come from evidence.</param>
    public static IReadOnlySet<string> Run(IReadOnlyList<BrandFile> brands, IReadOnlyDictionary<string, PaintMaker> makers, IReadOnlyList<Product> products,
        IEnumerable<HarvestFile> harvests, IEnumerable<MakerList> lists, IEnumerable<StoreFile> stores, IEnumerable<BarcodePage> pages, PaintOverrides decided)
    {
        var stated = products.SelectMany(product => product.Barcodes)
            .Concat(harvests.SelectMany(OfHarvest))
            .Concat(lists.SelectMany(list => list.Ranges).SelectMany(range => range.Paints).Select(paint => Barcode.Canonical(paint.Barcode)).OfType<string>())
            .Concat(stores.SelectMany(store => store.Items).Select(item => Barcode.Canonical(item.Ean)).OfType<string>())
            .Concat(pages.SelectMany(page => page.Barcodes))
            .Concat(OfPeople(decided)).ToHashSet(StringComparer.Ordinal);
        // A barcode that was made of a number the paint no longer has is still ours, so what counts is the maker's block, not the number.
        return brands.SelectMany(brand => makers[brand.BrandSlug].BarcodeBlock is { } block
            ? brand.Paints.SelectMany(paint => paint.Barcodes).Where(barcode => barcode.StartsWith(block, StringComparison.Ordinal) && !stated.Contains(barcode)) : []).ToHashSet(StringComparer.Ordinal);
    }

    private static IEnumerable<string> OfHarvest(HarvestFile harvest) =>
        harvest.Enrich.Values.SelectMany(entry => entry.AdditionalEans.Append(entry.Ean))
            .Concat(harvest.Additions.SelectMany(addition => addition.AdditionalEans.Append(addition.Ean))).OfType<string>();

    /// <summary>Who writes an <c>ean</c> there has read it. The <c>additionalEans</c> are kept because they were published, which confirms nothing.</summary>
    private static IEnumerable<string> OfPeople(PaintOverrides decided) =>
        decided.Brands.Values.SelectMany(brand => brand.Values).Select(paint => paint.Ean)
            .Concat(decided.Additions.Values.SelectMany(paints => paints).Select(paint => paint.Ean)).OfType<string>();
}
