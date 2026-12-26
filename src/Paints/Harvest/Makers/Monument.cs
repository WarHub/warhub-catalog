using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// The archive has the number of a paint without the shop's letters, and P behind that of a primer: MPA-002 is 002, MPAP-002
/// is 002P. A paint that it has with the letters is one that only the shop names, so it stays an addition.
/// </summary>
internal static partial class Monument
{
    public static void Read(BrandReading brand)
    {
        brand.Find = paint => brand.Archive.Numbered(NumberOf(paint.ProductCode), paint.Name)
            ?? (paint.Set.Length == 0 && brand.Archive.Named(paint.Name) is { ProductCode: null } named ? named : null);
        brand.Read(brand.Rows("mfr-monument"), (row, page) =>
        {
            var paint = brand.Placed(row, page).WithSize(row) with
            {
                Name = Prime().Replace(page.Name, "PRIME ").Without(Before()),
                Metallic = row.HasTag("metallics") ? true : null,
            };
            return brand.HeldAs(paint) is null ? paint : paint with { ItemNumber = paint.ProductCode };
        }, unplaced: _ => "single outside promoted ranges (renamed?)");
    }

    private static string? NumberOf(string? code) => code is null ? null : code.StartsWith("MPAP-", StringComparison.Ordinal) ? code["MPAP-".Length..] + "P" : code.Replace("MPA-", "", StringComparison.Ordinal);

    [GeneratedRegex("^PRO Acryl PRIME [0-9]+ - ", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Prime();
    [GeneratedRegex("^(?:.*? -|PRO Acryl) ", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Before();
}
