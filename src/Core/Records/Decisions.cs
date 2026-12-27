using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>
/// <c>catalog/matches.yaml</c>: what people decided about which rows are one product. An id is
/// <c>&lt;maker&gt;/&lt;code or slug&gt;</c>, a key is the <see cref="Observation.Key"/> of a row.
/// </summary>
public sealed record Matches
{
    /// <summary>By key, the product the row belongs to.</summary>
    public required IReadOnlyDictionary<string, string> Joins { get; init; }
    /// <summary>By key, the maker, where the row has the wrong one.</summary>
    public required IReadOnlyDictionary<string, string> ReassignManufacturer { get; init; }
    /// <summary>By key, barcodes that are not this product's.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> RejectEans { get; init; }
    /// <summary>By source and id, the same for every row that the source files under the id.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> RejectEansByCode { get; init; }
    /// <summary>By the id a product was published under, its id now.</summary>
    public required IReadOnlyDictionary<string, string> Aliases { get; init; }
    /// <summary>By the id of a product, the one that took its place.</summary>
    public required IReadOnlyDictionary<string, string> Supersessions { get; init; }
    /// <summary>By key, the code, where the row has the wrong one.</summary>
    public required IReadOnlyDictionary<string, string> ReassignCodes { get; init; }
    /// <summary>By id, which of its barcodes is the primary one.</summary>
    public required IReadOnlyDictionary<string, string> PreferEans { get; init; }
    /// <summary>By the id of a bundle, the component whose barcode the bundle's page quotes.</summary>
    public required IReadOnlyDictionary<string, string> Bundles { get; init; }
    /// <summary>Keys of rows whose number is no code.</summary>
    public required IReadOnlyList<string> RejectCodes { get; init; }
    /// <summary>By another id of a product with two codes, its id.</summary>
    public required IReadOnlyDictionary<string, string> CodeAliases { get; init; }

    /// <summary>The id under which the product is published now.</summary>
    public string Current(string id) => Aliases.GetValueOrDefault(id, id);

    /// <summary>One of the parts above that lead from an id to an id, with the ids of now on both sides.</summary>
    public IReadOnlyDictionary<string, string> Current(IReadOnlyDictionary<string, string> pairs) =>
        pairs.ToDictionary(pair => Current(pair.Key), pair => Current(pair.Value), StringComparer.Ordinal);
}

/// <summary><c>catalog/overrides.yaml</c>: what people decided about products.</summary>
public sealed record ProductOverrides
{
    /// <summary>Ids of records that were never a product.</summary>
    public required IReadOnlyList<string> Retract { get; init; }
    /// <summary>By id.</summary>
    public required IReadOnlyDictionary<string, ProductOverride> Products { get; init; }
}

/// <summary>The decided fields of one product. A null or an empty list is a decision too: the product has no such value.</summary>
[JsonConverter(typeof(Converter))]
public sealed class ProductOverride
{
    // The fields that say what they rest on; a decided value rests on the decision.
    private static readonly string[] WithBasis = ["category", "role", "gameSystems", "settings"];
    private readonly JsonObject fields = [];

    /// <summary>Whether the field is settled here, also to have no value.</summary>
    public bool Decides(string field) => fields.ContainsKey(field);

    public Product Apply(Product product)
    {
        var result = JsonSerializer.SerializeToNode(product, Json.Strict)!.AsObject();
        foreach (var (name, value) in fields)
        {
            if (value is null) result.Remove(name);
            else result[name] = value.DeepClone();
            if (value is not null && WithBasis.Contains(name, StringComparer.Ordinal)) result[$"{name}Basis"] = "override";
        }
        return result.Deserialize<Product>(Json.Strict)!;
    }

    private sealed class Converter : JsonConverter<ProductOverride>
    {
        public override ProductOverride Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var product = options.GetTypeInfo(typeof(Product));
            var result = new ProductOverride();
            var keys = new Json.Keys(ref reader);
            while (keys.Next(ref reader) is { } name)
            {
                var field = product.Properties.SingleOrDefault(property => property.Name == name) ?? throw new JsonException($"a product has no '{name}'");
                result.fields.Add(name, reader.TokenType == JsonTokenType.Null ? null : JsonSerializer.SerializeToNode(Json.Part(ref reader, field.PropertyType, name), field.PropertyType, options));
            }
            return result;
        }

        public override void Write(Utf8JsonWriter writer, ProductOverride value, JsonSerializerOptions options) => value.fields.WriteTo(writer, options);
    }
}

/// <summary><c>catalog/set-refs.yaml</c>: which paint a boxed set means.</summary>
public sealed record SetRefs
{
    /// <summary>By maker, the ranges in which the names in its boxes are looked for. The first entry that fits the box counts.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<RangeOrder>> Ranges { get; init; }
    /// <summary>By maker, how its boxes print a paint together with its range. The first entry that fits the box and the whole name counts.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<PrintedInBox>> Printed { get; init; } = ReadOnlyDictionary<string, IReadOnlyList<PrintedInBox>>.Empty;
    /// <summary>By the id of a box, the code or name it prints and the one it means.</summary>
    [JsonPropertyName("setRefs")]
    public required IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Corrections { get; init; }
}

public sealed record RangeOrder : IJsonOnDeserialized
{
    /// <summary>Left out: every box.</summary>
    public string? NameMatches { get; init; }
    /// <summary>A pattern for the whole code of a box, where boxes of one name differ. Left out: every box.</summary>
    public string? CodeMatches { get; init; }
    /// <summary>
    /// The ranges of which the box has pots, each with what a pot holds in millilitres. Of several paints of one name only those
    /// count. Left out: all.
    /// </summary>
    public IReadOnlyDictionary<string, int> PotsMl { get; init; } = ReadOnlyDictionary<string, int>.Empty;
    public IReadOnlyList<string> Order { get; init; } = [];

    void IJsonOnDeserialized.OnDeserialized()
    {
        DataPattern.Check(NameMatches);
        DataPattern.Check(CodeMatches);
        if (Order.Count + PotsMl.Count == 0) throw new JsonException("a rule about ranges needs order or potsMl");
    }

    public bool IsAbout(Product box) => (NameMatches is null || DataPattern.Find(NameMatches, ignoreCase: true).IsMatch(box.Name))
        && (CodeMatches is null || (box.ProductCode is { } code && DataPattern.Whole(CodeMatches).IsMatch(code)));
}

public sealed record PrintedInBox : IJsonOnDeserialized
{
    /// <summary>Left out: every box.</summary>
    public string? NameMatches { get; init; }
    /// <summary>A pattern for all that the box prints. Its group <c>name</c> is the name of the paint.</summary>
    public required string Item { get; init; }
    public required string Set { get; init; }
    /// <summary>How we write that name in the range.</summary>
    public string NamedAs { get; init; } = "{name}";

    void IJsonOnDeserialized.OnDeserialized()
    {
        DataPattern.Check(NameMatches);
        DataPattern.Check(Item);
    }
}

/// <summary><c>catalog/retained-eans.yaml</c>: by product id, published barcodes that no source states any more.</summary>
public sealed record RetainedEans
{
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> Retained { get; init; }
}

/// <summary><c>catalog/withdrawn-eans.yaml</c>: by product id, barcodes published by mistake, which may go.</summary>
public sealed record WithdrawnEans
{
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> Withdrawn { get; init; }
}

/// <summary>A game and army that a language model proposed. <c>catalog/classifications/products.yaml</c> holds them by product id.</summary>
public sealed record Classification
{
    public required string GameSystem { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public required string? Faction { get; init; }
    public required string DecidedBy { get; init; }
    public required string Model { get; init; }
    /// <summary>Of what the model was shown. When it changes, the answer no longer holds.</summary>
    public required string InputHash { get; init; }
    public required DateOnly Date { get; init; }
}
