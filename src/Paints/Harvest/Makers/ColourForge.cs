using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// Spray cans. Mantic sold them before the maker had a shop of its own, and still lists the ones that it dropped. Barcodes
/// and trade numbers come from other shops, by the maker's number or by the name.
/// </summary>
internal static partial class ColourForge
{
    public static void Read(BrandReading brand)
    {
        var ownRows = brand.Rows("mfr-colour-forge");
        var own = ownRows.Select(row => row.Sku).ToHashSet(StringComparer.Ordinal);
        var dropped = brand.Rows("mfr-manticgames", row => CanAtMantic().IsMatch(row.Name) && !own.Contains(row.Sku));
        var shops = brand.StoreItems.Where(item => Barcode.Canonical(item.Ean) is not null)
            .ToLookup(item => item.Sku.All(char.IsAsciiDigit) ? item.Sku : NameInShops().Match(item.Name).Groups[1].Value, StringComparer.Ordinal);
        brand.Read(ownRows.Concat(dropped), (row, page) =>
        {
            var can = Can().Match(page.Name) is { Success: true } title ? title : CanAtMantic().Match(page.Name);
            if (!can.Success) return "not a can of paint";
            var name = can.Groups["name"].Value;
            var stated = shops[page.ProductCode ?? ""].Concat(shops[name]).ToList();
            return page with
            {
                Name = name,
                Set = can.Groups["series"].Success ? "Signature Series" : "Spray",
                Ean = stated.FirstOrDefault()?.Ean,
                ItemNumber = stated.FirstOrDefault(item => item.Sku.StartsWith("TCF-SPR-", StringComparison.Ordinal))?.Sku,
                Metallic = false,
                PriceGbp = row.SourceId == "mfr-colour-forge" ? page.PriceGbp : null,
            };
        });
    }

    [GeneratedRegex(@"^Colour Forge Spray: (?<series>Signature Series – )?(?<name>.+?) \(500ml\)\z", RegexOptions.CultureInvariant)] private static partial Regex Can();
    [GeneratedRegex(@"^Colour Forge (?<name>.+?) Spray 500ml\b", RegexOptions.CultureInvariant)] private static partial Regex CanAtMantic();
    [GeneratedRegex(@": (.+?) \(500ml\)\z", RegexOptions.CultureInvariant)] private static partial Regex NameInShops();
}
