using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// The barcodes of a maker whose own shop states none, found by the maker's code: in the product catalog, in other shops, or
/// in the code itself. One wrong digit names another product, so nobody is believed without a check.
/// </summary>
internal static partial class CodeBarcodes
{
    public static void Add(BrandReading brand)
    {
        if (brand.Rules.Barcodes is not { } rule) return;
        if (rule.OfProducts) OfProducts(brand);
        if (rule.Article is not null) OfShops(brand, rule);
    }

    /// <summary>
    /// Adds barcodes to a paint. The one it is published under stays its first, because the others may only be of a newer label.
    /// </summary>
    public static Entry State(BrandReading brand, Paint paint, IReadOnlyList<string> barcodes)
    {
        var entry = brand.EntryOf(paint);
        var first = entry.Paint.Ean ?? paint.Ean ?? barcodes[0];
        entry.Paint = entry.Paint with
        {
            Ean = barcodes.Contains(first, StringComparer.Ordinal) ? first : entry.Paint.Ean,
            AdditionalEans = [.. entry.Paint.AdditionalEans.Union(barcodes.Where(barcode => barcode != first), StringComparer.Ordinal)],
        };
        return entry;
    }

    /// <summary>The shops' barcodes that the join of products has judged. A code that two products carry gives none.</summary>
    private static void OfProducts(BrandReading brand)
    {
        var byCode = brand.MakerProducts.Where(product => product.ProductCode is not null && product.Ean is not null)
            .GroupBy(product => product.ProductCode!, StringComparer.Ordinal).Where(same => !same.Skip(1).Any()).ToDictionary(same => same.Key, same => same.First(), StringComparer.Ordinal);
        foreach (var addition in brand.Added.Where(addition => addition.Paint.Ean is null))
            Give(addition, addition.Paint.Name, addition.Paint.ProductCode);
        foreach (var paint in brand.Archive.Paints.Where(paint => brand.AddedWith(paint.ProductCode) is null && !brand.Archive.WithCode(paint.ProductCode).Skip(1).Any()))
            Give(null, paint.Name, paint.ProductCode, paint);

        void Give(Entry? entry, string name, string? code, Paint? paint = null)
        {
            if (!byCode.TryGetValue(code ?? "", out var product)) return;
            if (!ShareWord(name, product.Name))
            {
                brand.Refuse(name, code, product.Url, product.Id, $"the product with this code is called {product.Name}");
                return;
            }
            if (product.AdditionalEans.Prepend(product.Ean!).Where(ean => Barcode.Canonical(ean) is not null).ToList() is not [var first, .. var others]) return;
            var known = entry ?? brand.EntryOf(paint!);
            // The maker's own rules may have found one before. That one stays the first.
            if (known.Paint.Ean is { } found) known.Paint = known.Paint with { AdditionalEans = [.. known.Paint.AdditionalEans.Union(others.Prepend(first), StringComparer.Ordinal).Where(ean => ean != found)] };
            else
                known.Paint = known.Paint.Or(new() { Name = "", Set = "", SourceUrl = product.Url ?? "", Source = product.Id }) with { ProductCode = code, Ean = first, AdditionalEans = others, EanFrom = product.Id };
        }
    }

    /// <summary>What shops state. No other barcode is believed where the maker makes them of its codes.</summary>
    private static void OfShops(BrandReading brand, BarcodeRule rule)
    {
        var rows = Rows(brand, rule);
        var shops = rows.Select(row => (row.Code, row.Item.Ean, row.Item.Store)).Distinct().ToLookup(row => (row.Code, row.Ean));
        // A paint that was renamed kept its number. The barcode goes to the one that has its place.
        var paints = brand.Archive.Paints.Where(paint => paint.ProductCode is not null).OrderBy(paint => paint.SupersededBy is null)
            .GroupBy(paint => paint.ProductCode!, StringComparer.Ordinal).Select(same => same.Last()).ToList();
        var byCode = paints.GroupBy(paint => Comparable(brand.Maker, paint.ProductCode!), StringComparer.Ordinal).ToDictionary(same => same.Key, same => same.Last(), StringComparer.Ordinal);
        var stated = paints.ToDictionary(paint => paint.ProductCode!, _ => new List<StoreItem>(), StringComparer.Ordinal);
        var holders = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (item, code) in rows)
        {
            var barcode = item.Ean;
            // Outside the maker's own numbers two shops that say the same have read it from the bottle.
            var isConfirmed = brand.Maker.BarcodeBlock is not null ? barcode == code
                : (rule.Begin is { } begin && DataPattern.Find($"^(?:{begin})").IsMatch(barcode)) || shops[(code, barcode)].Skip(1).Any();
            var paint = byCode.GetValueOrDefault(code)?.ProductCode;
            var refusal = !isConfirmed || Barcode.Canonical(barcode) is null ? $"rejected barcode {barcode}"
                : paint is null ? "no paint of the catalog has this code"
                : !holders.TryAdd(barcode, paint) && holders[barcode] != paint ? $"rejected barcode {barcode}: {holders[barcode]} has it" : null;
            if (refusal is not null) brand.Refuse(item.Name, item.Sku, item.Url, item.Store, refusal);
            else stated[paint!].Add(item);
        }
        foreach (var paint in paints)
        {
            if (stated[paint.ProductCode!] is [var first, ..] said)
            {
                var entry = State(brand, paint, [.. said.Select(item => item.Ean)]);
                entry.Paint = entry.Paint.Or(new() { Name = "", Set = "", SourceUrl = first.Url, Source = first.Store });
            }
        }
    }

    /// <summary>The rows whose article number holds a code of the maker.</summary>
    private static List<(StoreItem Item, string Code)> Rows(BrandReading brand, BarcodeRule rule) =>
        [.. from item in brand.StoreItems
            let article = DataPattern.Whole(rule.Article!).Match(item.Sku)
            where article.Success
            select (item, Comparable(brand.Maker, article.Groups[1].Value))];

    /// <summary>
    /// The barcode that is made of the code, or the code as shops write it: they leave out its dash, and the letters AK before those
    /// of Abteilung 502.
    /// </summary>
    private static string Comparable(PaintMaker maker, string code) => maker.BarcodeOf(code) ?? AbteilungOnly().Replace(code.Replace("-", "", StringComparison.Ordinal), "AKABT");

    /// <summary>The code has found the paint, so one word is enough, give or take its spelling: Ochre and Ocher, Viscera and Visceral.</summary>
    private static bool ShareWord(string name, string other) => Words(name).Any(word => Words(other).Any(otherWord => NameKey.Likeness(word, otherWord) >= 0.75));

    private static List<string> Words(string name) => [.. Word().Matches(name.ToLowerInvariant()).Select(word => word.Value)];

    [GeneratedRegex("^ABT", RegexOptions.CultureInvariant)] private static partial Regex AbteilungOnly();
    [GeneratedRegex(@"\p{L}{3,}|[0-9]+", RegexOptions.CultureInvariant)] private static partial Regex Word();
}
