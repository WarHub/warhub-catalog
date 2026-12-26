using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// A title is <c>Mission Models - MMP-001 White 1oz</c>, the shop's number MIOMMP-001. A pot without a size holds one ounce,
/// one of the RC range two.
/// </summary>
internal static partial class MissionModels
{
    public static void Read(BrandReading brand) =>
        brand.Read(brand.Rows("mfr-mission-models"), (row, page) =>
        {
            var title = Title().Match(page.Name);
            var (code, name) = (title.Groups["code"].Value, title.Groups["name"].Value);
            // The shop has cases and packs under the title of a pot.
            if (!title.Success || page.ProductCode != code) return "no paint";
            var isStated = title.Groups["ounces"].Success;
            var ounces = isStated ? int.Parse(title.Groups["ounces"].ValueSpan, CultureInfo.InvariantCulture) : code.StartsWith("MMRC", StringComparison.Ordinal) ? 2 : 1;
            var isColorChange = name.StartsWith("Color Change ", StringComparison.Ordinal);
            return brand.Placed(row, page) with
            {
                Name = isStated && name.StartsWith("Thinner", StringComparison.Ordinal) ? $"{name} {ounces} oz" : name,
                VolumeMl = 30 * ounces,
                Container = ounces > 1 ? Container.Bottle : null,
                Type = isColorChange ? "Colorshift" : null,
                Metallic = isColorChange ? true : null,
            };
        }, code: number => number.StartsWith("MIO", StringComparison.Ordinal) ? number[3..] : number);

    [GeneratedRegex(@"^Mission Models(?: RC)? - (?<code>MM[A-Z]+-[0-9]{3})\s+(?<name>.+?)(?:\s+(?<ounces>[0-9])oz)?\z", RegexOptions.CultureInvariant)] private static partial Regex Title();
}
