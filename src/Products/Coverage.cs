using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>How much of the catalog is filled, in Markdown: the body of the bot's pull request.</summary>
public static class Coverage
{
    public static string Report(IReadOnlyList<Product> products, IReadOnlyList<BrandFile> brands, IReadOnlyDictionary<string, IReadOnlyList<Observation>> evidence)
    {
        var undecided = products.Count(product => product.CategoryBasis == Basis.Unknown);
        string[] lines =
        [
            "## Catalog coverage", "",
            "| manufacturer | products | current | with EAN | EAN % | confirmed % |", "|---|---|---|---|---|---|",
            .. products.GroupBy(product => product.Manufacturer, StringComparer.Ordinal).OrderBy(maker => maker.Key, StringComparer.Ordinal).Select(maker => OfMaker(maker.Key, [.. maker])),
            "", "## Paint coverage", "",
            "| brand | paints | barcodes under EAN guard |", "|---|---|---|",
            .. brands.OrderBy(brand => brand.BrandSlug, StringComparer.Ordinal).Select(brand => $"| {brand.BrandSlug} | {brand.Paints.Count} | {Barcodes([brand])} |"),
            $"| **total** | {brands.Sum(brand => brand.Paints.Count)} | **{Barcodes(brands)}** |",
            "", "## Product categories", "",
            $"**{undecided} of {products.Count} ({Percent(undecided, products.Count)}) rest on no evidence** -- `unknown` means the record has no category, because nothing said one.", "",
            "| category | basis | products |", "|---|---|---|",
            .. products.CountBy(product => (Category: product.Category ?? "(none)", Basis: product.CategoryBasis is { } basis ? Json.WordOf(basis) : "(none)"))
                .OrderByDescending(row => row.Value).ThenBy(row => row.Key.Category, StringComparer.Ordinal).ThenBy(row => row.Key.Basis, StringComparer.Ordinal)
                .Select(row => $"| {row.Key.Category} | {row.Key.Basis} | {row.Value} |"),
            "", "## Evidence sources", "",
            .. evidence.OrderBy(source => source.Key, StringComparer.Ordinal).Select(source => $"- {source.Key}: {source.Value.Count} observations"),
        ];
        return string.Join('\n', lines) + "\n";
    }

    private static string OfMaker(string maker, IReadOnlyList<Product> products)
    {
        var current = products.Count(product => product.SupersededBy is null);
        var withBarcode = products.Count(product => product.Ean is not null);
        var confirmed = products.Count(product => product.Ean is not null && product.EanConfidence == EanConfidence.Confirmed);
        return $"| {maker} | {products.Count} | {current} | {withBarcode} | {Percent(withBarcode, products.Count)} | {Percent(confirmed, products.Count)} |";
    }

    private static int Barcodes(IEnumerable<BrandFile> brands) => brands.SelectMany(brand => brand.Paints).SelectMany(paint => paint.Barcodes).Distinct(StringComparer.Ordinal).Count();

    private static string Percent(int part, int whole) => (100.0 * part / whole).ToString("0.0", CultureInfo.InvariantCulture) + "%";
}
