using System.Text.Json;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>The data of schema.org that a page states for search engines, in blocks of JSON between its HTML.</summary>
public static partial class JsonLd
{
    private static readonly string[] BarcodeFields = ["gtin13", "gtin", "gtin12", "gtin8"];

    /// <summary>The products a page describes, in its order. Which one is meant, and by which of its codes, is the reader's to say.</summary>
    public static IReadOnlyList<JsonElement> Products(string page) => Nodes(page, "Product");

    /// <summary>The nodes of one type. A block that is not JSON is passed over: another one may still state what we look for.</summary>
    public static IReadOnlyList<JsonElement> Nodes(string page, string type) =>
        [.. Block().Matches(page).SelectMany(block => NodesOf(block.Groups[1].Value)).Where(node => IsA(node, type))];

    /// <summary>The barcode as printed, of the product or else of the first offer that has one.</summary>
    public static string? Barcode(JsonElement product) =>
        BarcodeFields.Select(field => Text(product, field)).FirstOrDefault(code => code is not null)
        ?? Items(product, "offers").Where(IsObject).SelectMany(offer => BarcodeFields.Select(field => Text(offer, field))).FirstOrDefault(code => code is not null);

    /// <summary>A text or a number, decoded and trimmed; of an object, its name: brands are written both ways. Null when it says nothing.</summary>
    public static string? Text(JsonElement node, string field) => node.TryGetProperty(field, out var value) ? value.ValueKind switch
    {
        JsonValueKind.String => Html.Trimmed(value.GetString()),
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.Object when field != "name" => Text(value, "name"),
        _ => null,
    } : null;

    /// <summary>The entries of a list, or the one value that stands in its place.</summary>
    public static IEnumerable<JsonElement> Items(JsonElement node, string field) =>
        !node.TryGetProperty(field, out var value) ? [] : value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [value];

    /// <summary>The way to the product through the shop, whole, from its first list that names anything. Steps without a number keep their place.</summary>
    public static IReadOnlyList<string> Breadcrumbs(string page) => Nodes(page, "BreadcrumbList")
        .Select(list => Items(list, "itemListElement").Where(IsObject)
            .Select((step, place) => (Name: Text(step, "name") ?? Items(step, "item").Where(IsObject).Select(item => Text(item, "name")).FirstOrDefault(), Place: PositionOf(step) ?? place))
            .Where(step => step.Name is not null).OrderBy(step => step.Place).Select(step => step.Name!).ToArray())
        .FirstOrDefault(names => names.Length > 0) ?? [];

    private static double? PositionOf(JsonElement step) => step.TryGetProperty("position", out var place) && place.ValueKind == JsonValueKind.Number ? place.GetDouble() : null;

    private static IReadOnlyList<JsonElement> NodesOf(string block)
    {
        JsonElement data;
        try
        {
            data = JsonElement.Parse(Control().Replace(block, " ").TrimEnd().TrimEnd(';')); // shops print line breaks into the middle of a text, and end a block as a statement
        }
        catch (JsonException)
        {
            return [];
        }
        IEnumerable<JsonElement> nodes = data.ValueKind == JsonValueKind.Array ? data.EnumerateArray() : [data];
        return [.. nodes.Where(IsObject)
            .SelectMany(node => node.TryGetProperty("@graph", out var graph) && graph.ValueKind == JsonValueKind.Array ? graph.EnumerateArray().Where(IsObject) : [node])];
    }

    private static bool IsObject(JsonElement value) => value.ValueKind == JsonValueKind.Object;

    private static bool IsA(JsonElement node, string type) => Items(node, "@type").Any(name => name.ValueKind == JsonValueKind.String && name.ValueEquals(type));

    [GeneratedRegex(@"<script[^>]*application/ld\+json[^>]*>(.*?)</script>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Block();
    [GeneratedRegex(@"[\x00-\x1F]", RegexOptions.CultureInvariant)] private static partial Regex Control();
}
