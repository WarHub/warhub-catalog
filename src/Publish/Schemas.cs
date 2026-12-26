using System.Text;
using System.Text.Json;
using Json.Schema;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Publish;

/// <summary>The schemas of the published documents, which are also what readers have for a manual. They are written by hand and published as they are.</summary>
public static class Schemas
{
    private const string Folder = "schema/";

    /// <summary>By the path under which they are published, in that order.</summary>
    public static IReadOnlyDictionary<string, byte[]> Files { get; } = typeof(Schemas).Assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith(Folder, StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToDictionary(name => name, Read, StringComparer.Ordinal);

    private static readonly Dictionary<string, JsonSchema> ByPath = Files.ToDictionary(file => file.Key,
        file => JsonSchema.FromText(Encoding.UTF8.GetString(file.Value), new BuildOptions { SchemaRegistry = new() }), StringComparer.Ordinal);

    /// <summary>A part of a catalog looks like the whole, and both indexes look the same.</summary>
    public static string PathOf(string kind) => $"{Folder}{(kind is "product-index" or "paint-index" ? "index" : kind.Replace("-partition", "", StringComparison.Ordinal))}.json";

    /// <summary>What is wrong with a document, with the place of each fault. Only the first ten, because a wrong rule breaks every record.</summary>
    public static IReadOnlyList<Problem> Faults(string path, string kind, byte[] content)
    {
        using var document = JsonDocument.Parse(content);
        var schema = ByPath[PathOf(kind)];
        if (schema.Evaluate(document.RootElement).IsValid) return [];
        // Asked only now for the places, which takes several times as long.
        var faults =
            from place in schema.Evaluate(document.RootElement, new() { OutputFormat = OutputFormat.List }).Details!
            from error in place.Errors ?? new Dictionary<string, string>(StringComparer.Ordinal)
            // These only say that something further in is wrong.
            where error.Key is not ("properties" or "items" or "additionalProperties")
            select $"{place.InstanceLocation}: {error.Value}";
        return [.. faults.Take(10).DefaultIfEmpty("it does not fit its schema").Select(fault => new Problem($"dist/{path}", null, fault))];
    }

    private static byte[] Read(string name)
    {
        using var stream = typeof(Schemas).Assembly.GetManifestResourceStream(name)!;
        using var content = new MemoryStream();
        stream.CopyTo(content);
        return content.ToArray();
    }
}
