using WarHub.Catalog.Core;
using WarHub.Catalog.Swatches;

namespace WarHub.Catalog.Cli.DataRules;

public static class PaintRules
{
    /// <summary>Only `warhub swatches` reads the charts, so a mistake in them would first stop a run that comes days later.</summary>
    public static IEnumerable<Problem> HaveReadableCharts(DataFolder data) => ChartFaults.Of(data.SwatchSources, []);

    /// <summary>One code with two paints is one pot whose colour the maker changed.</summary>
    public static IEnumerable<Problem> ShareNoBarcode(DataFolder data) =>
        from brand in data.Brands
        from held in brand.Paints.SelectMany(paint => paint.Barcodes.Distinct(StringComparer.Ordinal).Select(barcode => (Barcode: barcode, Paint: paint))).GroupBy(held => held.Barcode, held => held.Paint, StringComparer.Ordinal)
        where held.Count() > 1 && (held.Any(paint => paint.ProductCode is null) || held.DistinctBy(paint => paint.ProductCode, StringComparer.Ordinal).Count() > 1)
        select Fault(brand, $"the barcode {held.Key} is that of {string.Join(" and of ", held.Select(paint => paint.Id))}");

    /// <summary>A barcode that was typed wrong would confirm nothing, and nobody would see it.</summary>
    public static IEnumerable<Problem> HaveTheBarcodesThatPagesConfirm(DataFolder data)
    {
        var held = data.Brands.SelectMany(brand => brand.Paints).SelectMany(paint => paint.Barcodes).ToHashSet(StringComparer.Ordinal);
        return data.ConfirmedBarcodes.SelectMany(page => page.Barcodes).Where(barcode => !held.Contains(barcode))
            .Select(barcode => new Problem($"data/{DataFolder.ConfirmedBarcodesFile}", null, $"no paint has the barcode {barcode}"));
    }

    /// <summary>A reader keeps a paint by its id, so an id that goes has to lead to the paint of now, or say that there is none.</summary>
    public static IEnumerable<Problem> LeadOnFromRetiredIds(DataFolder data) =>
        from brand in data.Brands
        let known = data.PaintOverrides.FormerIds.GetValueOrDefault(brand.BrandSlug)
        from id in brand.RetiredIds
        where known?.ContainsKey(id) != true
        select new Problem("data/paints/overrides.yaml", null, $"formerIds: {brand.BrandSlug}: '{id}' is retired. Write the id its paint has now under it, or ~ if it named no paint");

    /// <summary>
    /// A paint that people gave another name, set, code or colour is published once, under the new one. Where a brand has both,
    /// no run takes the old one away.
    /// </summary>
    public static IEnumerable<Problem> AreNotLeftBehindByARename(DataFolder data) =>
        from brand in data.Brands
        let paints = brand.Paints.SelectMany(KeysOf, (paint, key) => (key, paint.Id)).ToLookup(named => named.key, named => named.Id, StringComparer.Ordinal)
        from renamed in Renamed(data.PaintOverrides, brand.BrandSlug)
        where renamed.Old != renamed.New
        from old in paints[renamed.Old]
        from now in paints[renamed.New]
        select Fault(brand, $"{old} and {now} are one paint, which data/paints/overrides.yaml renames. Name the first there under retract:, and under formerIds: say that it is the second");

    /// <summary>Our files name a paint by its set and name, by these and its code, or by all four.</summary>
    private static IEnumerable<string> KeysOf(Paint paint) =>
        [Key(paint.Details.Set, paint.Name), Key(paint.Details.Set, paint.Name, paint.ProductCode ?? ""), Key(paint.Details.Set, paint.Name, paint.ProductCode ?? "", paint.Details.Hex)];

    private static IEnumerable<(string Old, string New)> Renamed(PaintOverrides decided, string brand)
    {
        foreach (var (now, was) in decided.Aliases.Where(section => section.Key == brand).SelectMany(section => section.Value.All)) yield return (KeyOf(was), KeyOf(now));
        foreach (var (key, change) in decided.Brands.Where(section => section.Key == brand).SelectMany(section => section.Value))
        {
            var (name, set, code, _) = key;
            yield return (Key(set, name, code), Key(change.Set ?? set, change.Name ?? name, code is null ? null : change.ProductCode ?? code));
        }
    }

    private static string KeyOf(RecordKey record) => Key(record.Key.Set, record.Key.Name, record.Key.Code ?? "", record.Hex);

    private static string Key(params IEnumerable<string?> parts) => string.Join('|', parts.OfType<string>().Select(NameKey.Identity));

    private static Problem Fault(BrandFile brand, string message) => new($"data/{DataFolder.BrandsFolder}/{brand.BrandSlug}.yaml", null, message);
}
