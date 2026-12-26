using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>The makers whose shops print the name of a paint as its title, or nearly so. The ranges stand in the maker's file.</summary>
internal static partial class SmallShops
{
    public static void Andrea(BrandReading brand) =>
        brand.Read(brand.Rows("mfr-andrea"), (row, page) => brand.Placed(row, page).WithSize(row), unplaced: _ => "no paint");

    public static void P3(BrandReading brand)
    {
        var rows = brand.Rows("mfr-warmachine");
        // Only the page of the case says which paints are metallic.
        var metallics = rows.Where(row => row.HasTag("p3-metallic")).Select(row => row.Sku + "-S").ToHashSet(StringComparer.Ordinal);
        brand.Read(rows.Where(row => row.Sku?.StartsWith("SFP3-", StringComparison.Ordinal) == true),
            (row, page) => brand.Placed(row, page) with { Name = page.Name.Without(P3Title()), Metallic = metallics.Contains(page.ProductCode!) ? true : null },
            unplaced: _ => "multi-bottle pack -- crosses to the product catalog");
    }

    public static void Reaper(BrandReading brand) =>
        brand.Read(brand.Rows("mfr-reaper"), (row, page) => row.Hints["category"].Text is "paint"
                ? brand.Placed(row, page) with { Metallic = row.Hints["colorTags"].Texts is { Count: > 0 } colours ? colours.Contains("metallic", StringComparer.OrdinalIgnoreCase) : null }
                : $"not a paint ({row.Hints["category"].Text})",
            code: number => number.TrimStart('0'),
            unplaced: row => $"unmapped line ({row.Hints["line"].Text ?? "none"})");

    public static void Scale75(BrandReading brand)
    {
        brand.Find = paint => brand.Archive.Named(paint.Name, paint.Set);
        brand.Read(brand.Rows("mfr-scale75"), (row, page) => brand.Placed(row, page) with { Name = Titles.Capitalised(page.Name, brand.Rules) },
            unplaced: row => "sets/unmapped collections: " + string.Join(',', row.Hints["collections"].Texts));
    }

    public static void TtCombat(BrandReading brand) =>
        brand.Read(brand.Rows("mfr-ttcombat", row => row.Hints["productType"].Text == "Paint"), (row, page) => brand.Placed(row, page) with { Name = page.Name.Without(AfterTtCombat()) },
            unplaced: _ => "a set of paints -- in the product catalog");

    public static void TurboDork(BrandReading brand)
    {
        brand.Find = paint => brand.Archive.Named(paint.Name);
        brand.Read(brand.Rows("mfr-turbodork"), (row, page) => row.Hints["productType"].Text switch
        {
            "Retail" => "a case, rack or display sold to shops",
            "Bundle" or "Accessories" => "a bundle or a tool, no paint",
            _ => brand.Placed(row, page).WithSize(row) with { Name = LargeBottle().Replace(page.Name.Without(BeforeTurboDork()), " $1 ml") },
        });
    }

    public static void TwoThinCoats(BrandReading brand) =>
        // The table is a seller's, and so are its pictures.
        brand.Read(brand.Rows("mfr-trans-atlantis"), (row, page) => brand.Placed(row, page) with { Name = Titles.Capitalised(page.Name.Replace('’', '\''), brand.Rules), ImageUrl = null });

    [GeneratedRegex(@"^P3 Paints:\s*", RegexOptions.CultureInvariant)] private static partial Regex P3Title();
    [GeneratedRegex(@"(?: Spray Primer| Spray|\s*\*)\z", RegexOptions.CultureInvariant)] private static partial Regex AfterTtCombat();
    [GeneratedRegex("^Turbo Dork ", RegexOptions.CultureInvariant)] private static partial Regex BeforeTurboDork();
    [GeneratedRegex(@"\s+-\s+([0-9]+)\s?ml\z", RegexOptions.CultureInvariant)] private static partial Regex LargeBottle();
}
