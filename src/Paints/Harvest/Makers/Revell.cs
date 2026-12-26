using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>A title is <c>Silk "Greyish Green" (RAL 7010) Email Color Enamel - 14ml</c>. The sheen parts each range.</summary>
internal static partial class Revell
{
    public static void Read(BrandReading brand) =>
        brand.Read(brand.Rows("mfr-revell"), (row, page) =>
        {
            var title = Title().Match(page.Name);
            var (sheen, name) = (title.Groups["sheen"].Value, title.Groups["name"].Value.Replace("Lum. ", "Luminous ", StringComparison.Ordinal));
            var isClear = sheen == "Clear" || name.StartsWith("Clear ", StringComparison.Ordinal);
            if (isClear)
            {
                name = "Clear " + name.Replace("Clear ", "", StringComparison.Ordinal);
                sheen = name == "Clear Matt" ? "Matt" : "Gloss";
            }
            var finish = sheen switch { "Matt" => "Matte", "Gloss" => "Gloss", "Silk" => "Satin", "Metallic" or "Met." => "Metallic", _ => null };
            var paint = brand.Placed(row, page);
            if (paint.Set.Length == 0 || finish is null) return "no paint";
            return paint with
            {
                Name = name,
                Set = $"{paint.Set} - {(sheen == "Met." ? "Metallic" : sheen)}",
                Finish = finish,
                Type = isClear && name is not ("Clear Matt" or "Clear Gloss") ? "Transparent" : null,
            };
        }, code: number => number.Length > 5 ? number[..5] : number); // the rest is the number of the pack

    [GeneratedRegex("(?:(?<sheen>Matt|Gloss|Silk|Metallic|Met\\.|Clear) )?\"(?<name>[^\"]+)\"", RegexOptions.CultureInvariant)] private static partial Regex Title();
}
