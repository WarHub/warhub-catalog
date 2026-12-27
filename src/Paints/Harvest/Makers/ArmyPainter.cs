using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>The title names the range before the name: "Warpaints Fanatic: Matt Black". The barcodes of the first Warpaints hold the code.</summary>
internal static partial class ArmyPainter
{
    public static void Read(BrandReading brand)
    {
        // The shop writes a P for a pot, or an S, behind the number that the bottle has.
        brand.Find = paint => brand.Archive.Numbered(paint.ProductCode?.TrimEnd('P', 'S'), paint.Name) ?? brand.Archive.Named(paint.Name, paint.Set);
        brand.Read(brand.Rows("mfr-armypainter"), (row, page) =>
        {
            if (!SinglePot().IsMatch(page.ProductCode ?? "")) return page.ProductCode?.StartsWith("BNDL", StringComparison.Ordinal) == true
                ? "shop bundle: several products at one price, with no barcode of its own" : "not a single pot of paint";
            var title = Title().Match(page.Name);
            var paint = brand.Placed(row, page, title.Groups["range"].Value.Trim().ToLowerInvariant()).WithSize(row);
            var isMetallic = row.Hints["tags"].Texts.Append(row.Name).Any(word => word.Contains("metallic", StringComparison.OrdinalIgnoreCase));
            return paint with { Name = title.Groups["name"].Value.Trim(), Metallic = isMetallic ? true : null };
        }, code: number => number.StartsWith("SM", StringComparison.Ordinal) ? number.TrimEnd('P') : number, unplaced: _ => "no range the catalog knows");
    }

    /// <summary>What shops state of the first Warpaints. Their paints are looked up by the number in the barcode, because the shops' own numbers are not the maker's.</summary>
    public static void AddBarcodes(BrandReading brand)
    {
        var byCode = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var item in brand.StoreItems)
        {
            var printed = WarpaintBarcode().Match(item.Ean);
            var code = "WP" + printed.Groups[1].Value;
            var article = Warpaint().Match(item.Sku);
            if (!printed.Success || Barcode.Canonical(item.Ean) is null || article.Success && article.Value != code)
                brand.Refuse(item.Name, item.Sku, item.Url, item.Store, $"rejected barcode {item.Ean}");
            else if (byCode.TryGetValue(code, out var known)) known.Add(item.Ean);
            else byCode.Add(code, [item.Ean]);
        }
        // The first label of a pot has a barcode that begins with 256. The one on the later label comes first.
        foreach (var (code, barcodes) in byCode)
            foreach (var paint in brand.Archive.WithCode(code))
                CodeBarcodes.State(brand, paint, [.. barcodes.OrderBy(barcode => barcode.StartsWith("256", StringComparison.Ordinal))]);
        CodeBarcodes.Add(brand);
    }

    [GeneratedRegex(@"^(?:(?:WP|AW|CP|GM|QS)[0-9]{4}|SM1[0-9]{3})[PS]?\z", RegexOptions.CultureInvariant)] private static partial Regex SinglePot();
    [GeneratedRegex(@"^(?:(?<range>[^:]+):|(?<range>[^,:]+),(?! [0-9]))?(?<name>.+)\z", RegexOptions.CultureInvariant)] private static partial Regex Title();
    [GeneratedRegex(@"^(?:256(?<1>[0-9]{4})11111|5713799(?<1>[0-9]{4})[0-9])[0-9]\z", RegexOptions.CultureInvariant)] private static partial Regex WarpaintBarcode();
    [GeneratedRegex(@"WP[0-9]{4}\z", RegexOptions.CultureInvariant)] private static partial Regex Warpaint();
}
