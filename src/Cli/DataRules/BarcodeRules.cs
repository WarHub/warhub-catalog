using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli.DataRules;

/// <summary>People scan a box and expect to find it.</summary>
public static class BarcodeRules
{
    /// <summary>The stages accept no other from a source, but one that a person wrote into a decision goes in unread.</summary>
    public static IEnumerable<Problem> CanBeScanned(DataFolder data)
    {
        var products = data.Products.SelectMany(product => product.Barcodes.Select(barcode => (File: $"{DataFolder.ProductsFolder}/{product.Manufacturer}.yaml", product.Id, Barcode: barcode)));
        var paints = data.Brands.SelectMany(brand => brand.Paints.SelectMany(paint => paint.Barcodes.Select(barcode => (File: $"{DataFolder.BrandsFolder}/{brand.BrandSlug}.yaml", paint.Id, Barcode: barcode))));
        return products.Concat(paints).Where(held => Barcode.Canonical(held.Barcode) != held.Barcode)
            .Select(held => new Problem($"data/{held.File}", null, $"{held.Id}: '{held.Barcode}' is no barcode: it needs 8 or 13 digits, the last of which follows from the others"));
    }

    /// <summary>
    /// A barcode under the wrong code makes one product of two, and the id of the other is gone. The maker's own rows tell: it
    /// gives both codes a barcode, each its own. Which side is wrong is said by the shop's name for it, or by the shop
    /// writing one barcode to several codes. Where neither tells, the maker may just have changed the code.
    /// </summary>
    public static IEnumerable<Problem> StandUnderTheirOwnCode(DataFolder data)
    {
        const double Clearly = 0.2;
        var rows = data.AllEvidence.AsParallel().AsOrdered().SelectMany(source => source.Value.Select(row => Coded(row, data)).OfType<CodedRow>()).ToList();
        var ofMakers = rows.Where(row => row.IsMakers).ToList();
        var barcodesOf = ofMakers.ToLookup(row => row.Id, row => row.Barcode, StringComparer.Ordinal);
        var codesOf = ofMakers.ToLookup(row => (row.Row.Manufacturer, row.Barcode), row => row.Id);
        var nameOf = ofMakers.ToLookup(row => row.Id, row => row.Row.Name, StringComparer.Ordinal);
        var writtenTo = rows.ToLookup(row => (row.Row.SourceId, row.Row.Manufacturer, row.Barcode), row => row.Id);
        var products = data.Products.Select(product => product.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var row in rows.Where(row => !row.IsMakers && !IsDecided(row, data.Matches)))
        {
            if (barcodesOf[row.Id].Distinct(StringComparer.Ordinal).ToList() is not [var own] || own == row.Barcode) continue;
            if (codesOf[(row.Row.Manufacturer, row.Barcode)].Distinct(StringComparer.Ordinal).ToList() is not [var other] || products.Contains(other)) continue;
            var isCopied = writtenTo[(row.Row.SourceId, row.Row.Manufacturer, row.Barcode)].Distinct(StringComparer.Ordinal).Skip(1).Any();
            var (toOwn, toOther) = (InCommon(row.Row.Name, nameOf[row.Id].First()), InCommon(row.Row.Name, nameOf[other].First()));
            if (!isCopied && Math.Abs(toOwn - toOther) < Clearly) continue;
            yield return new($"data/{DataFolder.MatchesFile}", null, $"{row.Row.Key} has the code of {row.Id} and the barcode {row.Barcode}, which the maker gives to {other}, and {other} has no record because of it. "
                + $"Write the key under {(isCopied || toOwn > toOther ? "rejectEans" : "reassignCodes")}");
        }
    }

    private sealed record CodedRow(Observation Row, string Id, string Barcode, bool IsMakers);

    /// <summary>Null for a row without a code or a barcode.</summary>
    private static CodedRow? Coded(Observation row, DataFolder data)
    {
        if (row.Manufacturer is not { } maker || !data.Sources.TryGetValue(row.SourceId, out var source) || source.SkuIsListingId) return null;
        return Barcode.Canonical(row.Ean) is { } barcode && data.Taxonomy.Codes.Normalize(maker, row.Sku) is { } code
            ? new(row, $"{maker}/{code}", barcode, source.SpeaksAs(maker) == SourceKind.Manufacturer) : null;
    }

    private static bool IsDecided(CodedRow row, Matches matches) =>
        matches.ReassignCodes.ContainsKey(row.Row.Key)
        || matches.RejectEans.GetValueOrDefault(row.Row.Key)?.Contains(row.Barcode, StringComparer.Ordinal) == true
        || matches.RejectEansByCode.GetValueOrDefault(row.Row.SourceId)?.GetValueOrDefault(row.Id)?.Contains(row.Barcode, StringComparer.Ordinal) == true;

    /// <summary>The share of the words of two names that both have.</summary>
    private static double InCommon(string one, string two)
    {
        var (words, others) = (Slug.Product(one).Split('-'), Slug.Product(two).Split('-'));
        var all = words.Union(others, StringComparer.Ordinal).Count();
        return all == 0 ? 0 : (double)words.Intersect(others, StringComparer.Ordinal).Count() / all;
    }
}
