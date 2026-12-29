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
        IEnumerable<HarvestFile> harvests, IEnumerable<StoreFile> stores, IEnumerable<BarcodePage> pages, PaintOverrides decided)
    {
        var stated = products.SelectMany(product => product.Barcodes)
            .Concat(harvests.SelectMany(OfHarvest))
            .Concat(stores.SelectMany(store => store.Items).Select(item => Barcode.Canonical(item.Ean)).OfType<string>())
            .Concat(pages.SelectMany(page => page.Barcodes))
            .Concat(OfPeople(decided)).ToHashSet(StringComparer.Ordinal);
        // A barcode that was made of a number the paint no longer has is still ours, so what counts is the maker, not the number.
        return brands.Where(brand => makers[brand.BrandSlug].BarcodeBlock is not null).SelectMany(brand => brand.Paints).SelectMany(paint => paint.Barcodes)
            .Where(barcode => !stated.Contains(barcode)).ToHashSet(StringComparer.Ordinal);
    }

    private static IEnumerable<string> OfHarvest(HarvestFile harvest) =>
        harvest.Enrich.Values.SelectMany(entry => entry.AdditionalEans.Append(entry.Ean))
            .Concat(harvest.Additions.SelectMany(addition => addition.AdditionalEans.Append(addition.Ean))).OfType<string>();

    /// <summary>Who writes a barcode there has read it.</summary>
    private static IEnumerable<string> OfPeople(PaintOverrides decided) =>
        decided.Brands.Values.SelectMany(brand => brand.Values).SelectMany(paint => paint.AdditionalEans.Append(paint.Ean))
            .Concat(decided.Additions.Values.SelectMany(paints => paints).Select(paint => paint.Ean)).OfType<string>();
}
