using WarHub.Catalog.Core;

namespace WarHub.Catalog.Publish;

/// <summary>
/// Which records each barcode stands on, in both catalogs. A record found twice this way is one thing sold once and listed
/// as a product and as a colour. All holders are named and none is chosen, and a barcode is taken as it is written.
/// </summary>
public sealed class Barcodes
{
    private const string Product = "product", Paint = "paint";

    public Barcodes(IEnumerable<Product> products, IEnumerable<Paint> paints)
    {
        var held = products.SelectMany(product => product.Barcodes.Select(barcode => (Barcode: barcode, Holder: new Holder(Product, product.Id))))
            .Concat(paints.SelectMany(paint => paint.Barcodes.Select(barcode => (Barcode: barcode, Holder: new Holder(Paint, paint.Id)))));
        Holders = held.GroupBy(entry => entry.Barcode, entry => entry.Holder, StringComparer.Ordinal).OrderBy(barcode => barcode.Key, StringComparer.Ordinal)
            .ToDictionary(barcode => barcode.Key, IReadOnlyList<Holder> (barcode) =>
                [.. barcode.Distinct().OrderBy(holder => holder.Catalog, StringComparer.Ordinal).ThenBy(holder => holder.Id, StringComparer.Ordinal)], StringComparer.Ordinal);
    }

    /// <summary>In the order of the barcodes.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Holder>> Holders { get; }

    public IReadOnlyList<string> PaintsWith(IEnumerable<string> barcodes) => With(barcodes, Paint);

    public IReadOnlyList<string> ProductsWith(IEnumerable<string> barcodes) => With(barcodes, Product);

    public IReadOnlyDictionary<string, int> Counts => new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["barcodes"] = Holders.Count,
        ["productBarcodes"] = Holders.Values.Count(holders => holders.Any(IsProduct)),
        ["paintBarcodes"] = Holders.Values.Count(holders => !holders.All(IsProduct)),
        ["crossCatalog"] = InBoth,
        ["references"] = Holders.Values.Sum(holders => holders.Count),
    };

    public int InBoth => Holders.Values.Count(holders => holders.Any(IsProduct) && !holders.All(IsProduct));

    private static bool IsProduct(Holder holder) => holder.Catalog == Product;

    private string[] With(IEnumerable<string> barcodes, string catalog) =>
        [.. barcodes.SelectMany(barcode => Holders[barcode]).Where(holder => holder.Catalog == catalog)
            .Select(holder => holder.Id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}
