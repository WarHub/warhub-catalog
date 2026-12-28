using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// The shop writes 72001 for the 72.001 on the bottle, and "Paint Dead White 18 ml - Game Color" for its name. The former
/// site has the plain name and little else, and paints that the shop does not sell any more.
/// </summary>
internal static partial class Vallejo
{
    public static void Read(BrandReading brand)
    {
        var former = FormerSite(brand);
        var plain = former.Where(page => page.Paint.Set.Length > 0).ToDictionary(page => page.Paint.ProductCode!, page => page.Paint, StringComparer.Ordinal);
        var places = former.Select((page, place) => (page.Paint.ProductCode, place)).ToDictionary(page => page.ProductCode!, page => page.place, StringComparer.Ordinal);
        var sold = brand.Rows("mfr-vallejo-shop").OrderBy(row => places.GetValueOrDefault(Dotted(row.Sku ?? ""), int.MaxValue)).ToList();
        brand.Read(sold, (row, page) => brand.HeldAs(page) is not null ? page
                : plain.TryGetValue(page.ProductCode ?? "", out var paint) ? page with { Name = paint.Name, Set = paint.Set }
                : NewPaint(brand, row, page),
            code: Dotted, facts: (row, paint) => WithFacts(brand, row, paint));
        var codes = sold.Select(row => Dotted(row.Sku ?? "")).ToHashSet(StringComparer.Ordinal);
        foreach (var (row, paint) in former)
            if (!codes.Contains(paint.ProductCode!)) brand.File(row, paint, _ => $"no set mapping for categories: {string.Join(',', row.Hints["categorySlugs"].Texts)}");
    }

    private static List<(Observation Row, Addition Paint)> FormerSite(BrandReading brand)
    {
        var rows = brand.Rows("mfr-vallejo").ToLookup(row => row.Sku is null ? row.Url!.TrimEnd('/').Split('/')[^1] : "", StringComparer.Ordinal);
        // Some pages have no number, and the list says which paint they are.
        var listed = (brand.List?.Ranges ?? []).SelectMany(range => range.Paints).Where(paint => paint.Page is not null).ToList();
        foreach (var row in rows.Where(same => same.Key.Length > 0 && !listed.Exists(paint => paint.Page == same.Key)).SelectMany(same => same)) brand.Refuse(row, "no catalog code on product slug");
        return [.. rows[""].Select(row => (row, Page(row, Dotted(row.Sku!)))).Concat(listed.SelectMany(paint => rows[paint.Page!].Select(row => (row, Page(row, paint.Code!)))))
            .DistinctBy(page => page.Item2.ProductCode, StringComparer.Ordinal)];

        Addition Page(Observation row, string code)
        {
            var page = row.Page() with { ProductCode = code, ImageUrl = null };
            return brand.ByCode(page) ?? page with { Set = brand.Placed(row, page).Set };
        }
    }

    private static Reading NewPaint(BrandReading brand, Observation row, Addition page)
    {
        if (page.ProductCode is not { } code) return "bundle of products sold on their own, without a code";
        var paint = brand.Placed(row, page);
        if (paint.Set.Length == 0) return "a larger size of an artists' paint, or no paint of a range";
        // The large bottles have numbers of their own, with the last digits of the usual one.
        string? small = code.StartsWith("74.6", StringComparison.Ordinal) ? "70.6" : code.StartsWith("63.0", StringComparison.Ordinal) ? "62.0" : null;
        if (small is null) return paint with { Name = AroundName().Replace(page.Name, "").Replace('’', '\'').Replace(" ink", " Ink", StringComparison.Ordinal) };
        var usual = brand.Archive.WithCode(small + code[4..]).Concat(brand.Archive.WithCode("77." + code[3..])).FirstOrDefault();
        return usual is not null && MakerFacts.Size(row).Millilitres is { } size ? paint with { Name = $"{usual.Name} {size} ml" } : "larger bottle of a paint the catalog lacks";
    }

    private static Addition WithFacts(BrandReading brand, Observation row, Addition paint)
    {
        var picture = (row.ImageUrl ?? "").Split('/')[^1];
        paint = paint with
        {
            Type = row.Name.StartsWith("Wash ", StringComparison.Ordinal) ? "Wash"
                : row.Name.EndsWith("True Metallic Metal Airbrush", StringComparison.Ordinal) ? "Air"
                : picture.Contains("-game-color-ink-", StringComparison.Ordinal) ? "Ink" : paint.Type,
            Metallic = row.Name.StartsWith("Metallic paint ", StringComparison.Ordinal) || picture.Contains("-game-color-metallic-", StringComparison.Ordinal) ? true
                : row.Name.StartsWith("Wash ", StringComparison.Ordinal) ? false : paint.Metallic,
        };
        // 17 ml stands on every page that nobody has filled in.
        if (MakerFacts.Size(row) is (17, _)) return paint;
        var printed = PrintedSize().Match(picture);
        // A paint that the archive has in another set comes in the bottle of that one.
        paint = brand.Placed(paint, brand.HeldAs(paint)?.Details.Set ?? paint.Set) with { Set = paint.Set };
        if (paint.Container is not null && printed.Success) paint = paint with { VolumeMl = int.Parse(printed.Groups[1].ValueSpan, CultureInfo.InvariantCulture) };
        return paint.WithSize(row);
    }

    private static string Dotted(string number) => FiveDigits().IsMatch(number) ? $"{number[..2]}.{number[2..]}" : number;

    [GeneratedRegex(@"^[0-9]{5}\z", RegexOptions.CultureInvariant)] private static partial Regex FiveDigits();
    [GeneratedRegex(@"^(?:Metallic paint|Paint|Texture|Effect|Pigment|Wash) |\s+[0-9]+ (?:ml|g) - .*\z", RegexOptions.CultureInvariant)] private static partial Regex AroundName();
    [GeneratedRegex(@"-([0-9]+)ml-[0-9]{5}", RegexOptions.CultureInvariant)] private static partial Regex PrintedSize();
}
