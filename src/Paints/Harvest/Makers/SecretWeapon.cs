using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// The maker's own shop is gone and only its archived pages name the ranges. The shop that owns the brand now sells some of
/// the paints: those have its page and price, and the others are discontinued.
/// </summary>
internal static partial class SecretWeapon
{
    public static void Read(BrandReading brand)
    {
        var now = brand.Rows("mfr-elriks", IsPaint).GroupBy(CodeOf, StringComparer.Ordinal).ToDictionary(same => same.Key, same => same.Last(), StringComparer.Ordinal);
        brand.Read(brand.Rows("arc-secret-weapon", IsPaint), (row, page) =>
        {
            var title = Title().Match(page.Name);
            var paint = brand.Placed(row, page with { PriceUsd = null });
            if (!title.Success || paint.Set.Length == 0) return "a name or a shelf of no range of its paints";
            var said = title.Groups["finish"].Value;
            paint = paint with
            {
                Name = title.Groups["name"].Value,
                Metallic = said == "metallic" ? true : null,
                Finish = said switch { "gloss" => "Gloss", "satin" => "Satin", _ => null },
            };
            if (!now.Remove(page.ProductCode!, out var sold)) return paint with { Status = Status.Discontinued, SourceUrl = $"https://web.archive.org/web/{row.Hints["archiveTimestamp"].Text}/{row.Url}" };
            var shop = sold.Page();
            return paint with { SourceUrl = shop.SourceUrl, Source = shop.Source, PriceUsd = shop.PriceUsd, ImageUrl = paint.ImageUrl ?? shop.ImageUrl };
        }, code: CodeOf);
        foreach (var row in now.Values) brand.Refuse(row, "a number that the maker's own shop did not have");
    }

    private static bool IsPaint(Observation row) => Code().IsMatch(CodeOf(row));

    private static string CodeOf(Observation row) => CodeOf(row.Sku ?? "");

    /// <summary>The pigments were P1001 before they were WP1001.</summary>
    private static string CodeOf(string number) => OldPigment().Replace(number.ToUpperInvariant(), "W$0");

    [GeneratedRegex(@"^(?:A[0-9]{3}|W[0-9]{3}|WP1[0-9]{3})\z", RegexOptions.CultureInvariant)] private static partial Regex Code();
    [GeneratedRegex(@"^P1[0-9]{3}\z", RegexOptions.CultureInvariant)] private static partial Regex OldPigment();
    [GeneratedRegex(@"^(?:Acrylics?: |Acrylic Wash - |Weathering Pigment - )(?<name>.+?)(?: \((?<finish>metallic|gloss|satin)\))?\z", RegexOptions.CultureInvariant)] private static partial Regex Title();
}
