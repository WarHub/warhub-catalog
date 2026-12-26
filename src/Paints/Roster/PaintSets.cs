using System.Text.RegularExpressions;

namespace WarHub.Catalog.Paints;

/// <summary>The sets of Games Workshop's paints, as its short codes and its labels name them.</summary>
internal static partial class PaintSets
{
    public const string TonePro = "Tone Pro";

    /// <summary>The first two digits of a short code: 21-01 is a Base paint. No other product has these.</summary>
    private static readonly IReadOnlyDictionary<string, string> ByShortCode = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["20"] = TonePro, ["21"] = "Base", ["22"] = "Layer", ["23"] = "Dry", ["24"] = "Shade",
        ["27"] = "Technical", ["28"] = "Air", ["29"] = "Contrast", ["62"] = "Spray",
    };

    private static readonly IReadOnlyDictionary<string, string> ByLabel = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["TN"] = TonePro, ["B"] = "Base", ["BASE"] = "Base", ["L"] = "Layer", ["LAYER"] = "Layer", ["S"] = "Shade", ["SHADE"] = "Shade",
        ["C"] = "Contrast", ["CONTRAST"] = "Contrast", ["T"] = "Technical", ["TE"] = "Technical", ["TECHNICAL"] = "Technical",
        ["A"] = "Air", ["AIR"] = "Air", ["DRY"] = "Dry",
    };

    public static string? OfShortCode(string shortCode) => ByShortCode.GetValueOrDefault(shortCode.Split('-')[0]);

    /// <summary>The set that a text begins with: "L: TUSKGOR FUR 12ML ROW X6".</summary>
    public static string? Labelled(string text) => Label().Match(text) is { Success: true } label ? ByLabel.GetValueOrDefault(label.Groups[1].Value) : null;

    public static string WithoutLabel(string text) => Labelled(text) is null ? text : Label().Replace(text, "");

    [GeneratedRegex(@"\A\s*([A-Za-z]+)\s*:\s*", RegexOptions.CultureInvariant)] private static partial Regex Label();
}
