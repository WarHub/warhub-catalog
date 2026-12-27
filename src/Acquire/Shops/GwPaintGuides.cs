using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// The paint guides of Games Workshop's webstore of 2014 to 2016: what a model's page asked for to show, step by step, the paints
/// for it. They name pots that had no page of their own.
/// </summary>
public static partial class GwPaintGuides
{
    private const string Brand = "Citadel ";

    /// <summary>The paints of a guide, none for a model that has no guide, and null when it is something else.</summary>
    /// <param name="potsMl">By range, what a pot holds, for the pots whose name does not say it.</param>
    public static IReadOnlyList<ArchivedProduct>? Read(string json, IReadOnlyDictionary<string, int> potsMl)
    {
        JsonArray? guides;
        try
        {
            guides = JsonNode.Parse(json) as JsonArray;
        }
        catch (JsonException)
        {
            return null;
        }
        return guides is null ? null
            : [.. guides.SelectMany(guide => Items(guide, "bundles")).SelectMany(bundle => Items(bundle, "paints")).Select(paint => PaintOf(paint!, potsMl)).OfType<ArchivedProduct>()];
    }

    private static IEnumerable<JsonNode?> Items(JsonNode? node, string list) => node?[list] as JsonArray ?? [];

    private static ArchivedProduct? PaintOf(JsonNode paint, IReadOnlyDictionary<string, int> potsMl)
    {
        if (Text(paint, "productTitle") is not { } title || !title.StartsWith(Brand, StringComparison.Ordinal) || Text(paint, "id") is not { } code || Text(paint, "title") is not { } name) return null;
        var range = title[Brand.Length..];
        var size = Size().Match(Text(paint, "displayName") ?? "");
        int? pot = size.Success ? int.Parse(size.Groups[1].ValueSpan, CultureInfo.InvariantCulture)
            : potsMl.TryGetValue(range, out var stated) ? stated : null;
        return new(name)
        {
            Id = code,
            Sku = code,
            Prices = new(Gbp: Text(paint, "price") is ['£', .. var amount] ? Prices.Printed(amount) : null),
            Hints = new() { ["category"] = "paint", ["shelves"] = new[] { range }, ["volumeMl"] = pot },
        };
    }

    private static string? Text(JsonNode paint, string name) => (string?)paint[name] is { Length: > 0 } text ? Html.Spaced(Html.Decode(text)) : null;

    [GeneratedRegex(@"\(([0-9]+)\s?ml\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Size();
}
