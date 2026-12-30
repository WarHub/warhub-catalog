using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>The makers whose shops print the name of a paint as its title, or nearly so. The ranges stand in the maker's file.</summary>
internal static partial class SmallShops
{
    /// <summary>A shop whose titles the maker's file describes. A paint without a number is found by its name in its range.</summary>
    public static void Described(BrandReading brand, MakerShop shop)
    {
        brand.Find = paint => paint.ProductCode is null ? brand.Archive.Named(paint.Name, paint.Set) : brand.Archive.Numbered(paint.ProductCode, paint.Name);
        var titles = shop.Titles is null ? null : DataPattern.Whole(shop.Titles, ignoreCase: true);
        var pictures = shop.Pictures is null ? null : DataPattern.Find(shop.Pictures);
        brand.Read(brand.Rows(shop.Source), (row, page) =>
        {
            string? range = null;
            page = page with { Finish = shop.Finishes.GetValueOrDefault(row.Hints["finish"].Text ?? "") };
            if (titles?.Match(page.Name) is { } title)
            {
                if (!title.Success) return "its title is not that of a paint";
                range = Said(title, "range");
                page = page with { Name = Said(title, "name") ?? page.Name, ProductCode = Said(title, "code") ?? page.ProductCode, Status = Said(title, "ended") is null ? null : Status.Discontinued };
            }
            if (pictures?.Match(PictureName(row)) is { Success: true } picture) page = page with { ProductCode = shop.CodeBegins + Said(picture, "code") };
            return brand.Placed(row, shop.Capitals ? page with { Name = Titles.Capitalised(page.Name, brand.Rules) } : page, range).WithSize(row);
        }, code: brand.AsWeWrite);

        // A paint in two sizes, each on a page of its own, is one paint: that of the size its range has, or else of the smallest bottle.
        foreach (var bottles in brand.Added.Select(entry => entry.Paint).Where(paint => paint is { ProductCode: not null, VolumeMl: not null }).GroupBy(paint => paint.ProductCode, StringComparer.Ordinal).ToList())
        {
            var kept = bottles.FirstOrDefault(paint => brand.Rules.Ranges.Any(range => range.Set == paint.Set && range.VolumeMl == paint.VolumeMl)) ?? bottles.MinBy(paint => paint.VolumeMl)!;
            foreach (var other in bottles.Where(paint => paint.VolumeMl != kept.VolumeMl))
            {
                brand.Added.RemoveAll(entry => ReferenceEquals(entry.Paint, other));
                brand.Refuse(kept.Name, other.ProductCode, other.SourceUrl, other.Source, $"a {(other.VolumeMl > kept.VolumeMl ? "larger" : "smaller")} bottle of a paint that is here already");
            }
        }
    }

    private static string PictureName(Observation row) => (row.ImageUrl ?? "").Split('?')[0].Split('/')[^1];

    private static string? Said(Match title, string part) => title.Groups[part] is { Success: true, Value: var text } ? text.Trim() : null;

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
        // Some pictures in the table come through a service that makes them small. The maker's own file is the large one.
        brand.Read(brand.Rows("mfr-trans-atlantis"), (row, page) => brand.Placed(row, page) with { Name = Titles.Capitalised(page.Name.Replace('’', '\''), brand.Rules), ImageUrl = page.ImageUrl is { } picture ? PictureService().Replace(picture, "https://$1") : null });

    [GeneratedRegex(@"^P3 Paints:\s*", RegexOptions.CultureInvariant)] private static partial Regex P3Title();
    [GeneratedRegex(@"(?: Spray Primer| Spray|\s*\*)\z", RegexOptions.CultureInvariant)] private static partial Regex AfterTtCombat();
    [GeneratedRegex(@"^https://i[0-9]\.wp\.com/([^?]+).*\z", RegexOptions.CultureInvariant)] private static partial Regex PictureService();
    [GeneratedRegex("^Turbo Dork ", RegexOptions.CultureInvariant)] private static partial Regex BeforeTurboDork();
    [GeneratedRegex(@"\s+-\s+([0-9]+)\s?ml\z", RegexOptions.CultureInvariant)] private static partial Regex LargeBottle();
}
