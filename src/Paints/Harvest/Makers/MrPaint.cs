using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>A title is <c>MRP-22 / OLIVE DRAB ANA 613</c>: half in capitals, with many abbreviations and misprints.</summary>
internal static partial class MrPaint
{
    public static void Read(BrandReading brand) =>
        brand.Read(brand.Rows("mfr-mr-paint"), (row, page) =>
        {
            var title = Title().Match(page.Name);
            var (number, name) = (title.Groups["number"].Value, title.Groups["name"].Value);
            if (!title.Success) return "no paint";
            var isChameleon = name.Contains("Chameleon", StringComparison.Ordinal);
            return brand.Placed(row, page with { ProductCode = $"MRP-{title.Groups["line"].Value}{(number.Length > 0 ? number.PadLeft(3, '0') : "")}" }) with
            {
                Name = NameIn(name, brand.Rules),
                Type = isChameleon ? "Colorshift" : null,
                Metallic = isChameleon ? true
                    : name.Contains("BLACK BLUE", StringComparison.Ordinal) ? false // on the shelf of the metallics by mistake
                    : row.Shelves().Contains("Metallic", StringComparer.Ordinal) ? true
                    : name.Contains("BRONZE", StringComparison.Ordinal) ? false : null, // the colour of a camouflage
            };
        }, unplaced: _ => "no paint");

    private static string NameIn(string title, PaintMakerHarvest rules)
    {
        title = title.Replace("PRIMER-", "PRIMER ", StringComparison.Ordinal).TrimEnd('.');
        title = SoutheastAsia().Replace(UnitedStates().Replace(title, "U.S. "), "Sea");
        title = SplitColour().Replace(Titles.Capitalised(title, rules), "-");
        return StopBeforeStandard().Replace(title, " ").Replace('{', '(').Replace('}', ')');
    }

    [GeneratedRegex("^MRP-(?<line>[A-Z]*)(?<number>[0-9]*) (?:/ )?(?<name>.+)\\z", RegexOptions.CultureInvariant)] private static partial Regex Title();
    [GeneratedRegex(@"\bU\.S\.(?=\w)", RegexOptions.CultureInvariant)] private static partial Regex UnitedStates();
    [GeneratedRegex(@"\bSEA(?! Camouflage)\b", RegexOptions.CultureInvariant)] private static partial Regex SoutheastAsia();
    [GeneratedRegex(@"(?<=[a-z]) - (?=(?:Blue|Gray|Green|Pink|Tan)\b)", RegexOptions.CultureInvariant)] private static partial Regex SplitColour();
    [GeneratedRegex(@"\. (?=FS|RLM)", RegexOptions.CultureInvariant)] private static partial Regex StopBeforeStandard();
}
