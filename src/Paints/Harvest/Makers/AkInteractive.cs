using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// The titles are in capitals and name the range behind the last dash, or around the name: "ALPINE WHITE – STANDARD",
/// "DUAL EXO 1A – XTREME WHITE 60ml".
/// </summary>
internal static partial class AkInteractive
{
    public static void Read(BrandReading brand) =>
        brand.Read(brand.Rows("mfr-ak-interactive"),
            (row, page) => brand.Placed(row, page, Label(page.Name)).WithSize(row) with { Name = Titles.Capitalised(page.Name.Replace('´', '\'').Without(Around()), brand.Rules) },
            unplaced: row => SinglePot().IsMatch(row.Sku ?? "")
                ? $"single outside promoted ranges (suffix: {Label(row.Name) ?? "(none)"})"
                : "not a single pot of paint");

    private static string? Label(string title) => LastDash().Match(title) is { Success: true } dash ? title[(dash.Index + dash.Length)..].Trim().ToUpperInvariant() : null;

    [GeneratedRegex(@"^AK[0-9]{3,5}\z", RegexOptions.CultureInvariant)] private static partial Regex SinglePot();
    [GeneratedRegex(@"\s[-–]\s|\s[-–]|[-–]\s", RegexOptions.CultureInvariant | RegexOptions.RightToLeft)] private static partial Regex LastDash();
    [GeneratedRegex(@"^DUAL EXO(?: SCENERY)?\s*[–-]?\s*[0-9]+[AB]\s*[–-]\s*|^METALLIC MARKER\s*[–-]\s*|\s*60\s?ml\.?\z|\s+PIGMENT\z|(?:\s+COLOR|\s+[–-]\s+QUICK GEN)?\s+SPRAY\z"
        + @"|\s*[–-]\s*(?:ARTISTIC DENSE ACRYLIC COLOR|AK GOUACHE|STANDARD|METALLIC|INTENSE|PASTEL|INK|QUICK GEN COLOR|COLOR PUNCH|ACRYLIC WASH|EFECTO ESCARCHA|EFECTO HIERRO|EFECTO BRONCE|AGENTE OXIDANTE"
        + @"|WARGAME SERIES|(?:PLAY|QUICK |RC )MARKER|ENAMEL LIQUID PIGMENT\s*[–-].*)\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Around();
}
