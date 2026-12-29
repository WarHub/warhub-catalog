using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>
/// <c>paints/overrides.yaml</c>: what people decided about paints. Every key at the top that is not a section is the slug
/// of a brand. A <see cref="PaintKey"/> is written name first in a brand and set first in <c>aliases</c> and <c>retract</c>.
/// </summary>
[JsonConverter(typeof(Converter))]
public sealed record PaintOverrides
{
    /// <summary>By brand, paints that no source lists.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<PaintAddition>> Additions { get; init; } = ReadOnlyDictionary<string, IReadOnlyList<PaintAddition>>.Empty;
    /// <summary>By brand, the paints that were archived under another name.</summary>
    public IReadOnlyDictionary<string, Renames> Aliases { get; init; } = ReadOnlyDictionary<string, Renames>.Empty;
    /// <summary>By brand, the keys of records that were never a paint.</summary>
    public IReadOnlyDictionary<string, IReadOnlySet<RecordKey>> Retract { get; init; } = ReadOnlyDictionary<string, IReadOnlySet<RecordKey>>.Empty;
    /// <summary>
    /// By brand, an id once published and the id its paint has now. Null: it named no paint. That is why the inner map is a
    /// plain Dictionary; the kind that our files have elsewhere refuses a null.
    /// </summary>
    public IReadOnlyDictionary<string, Dictionary<string, string?>> FormerIds { get; init; } = ReadOnlyDictionary<string, Dictionary<string, string?>>.Empty;
    /// <summary>By brand, the release that an archived paint is.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<PaintName, string>> Adopt { get; init; } = ReadOnlyDictionary<string, IReadOnlyDictionary<PaintName, string>>.Empty;
    /// <summary>By brand and the name in the source's own spelling, the corrected fields.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyDictionary<PaintKey, PaintOverride>> Brands { get; init; }

    private sealed class Converter : JsonConverter<PaintOverrides>
    {
        public override PaintOverrides Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var brands = new Dictionary<string, IReadOnlyDictionary<PaintKey, PaintOverride>>(StringComparer.Ordinal);
            var result = new PaintOverrides { Brands = brands };
            var keys = new Json.Keys(ref reader);
            while (keys.Next(ref reader) is { } name)
                switch (name)
                {
                    case "additions": result = result with { Additions = Json.Part<IReadOnlyDictionary<string, IReadOnlyList<PaintAddition>>>(ref reader, name) }; break;
                    case "aliases": result = result with { Aliases = Json.Part<IReadOnlyDictionary<string, Renames>>(ref reader, name) }; break;
                    case "retract": result = result with { Retract = Json.Part<IReadOnlyDictionary<string, IReadOnlySet<RecordKey>>>(ref reader, name) }; break;
                    case "formerIds": result = result with { FormerIds = Json.Part<IReadOnlyDictionary<string, Dictionary<string, string?>>>(ref reader, name) }; break;
                    case "adopt": result = result with { Adopt = Json.Part<IReadOnlyDictionary<string, IReadOnlyDictionary<PaintName, string>>>(ref reader, name) }; break;
                    default: brands.Add(name, Json.Part<IReadOnlyDictionary<PaintKey, PaintOverride>>(ref reader, name)); break;
                }
            return result;
        }

        public override void Write(Utf8JsonWriter writer, PaintOverrides value, JsonSerializerOptions options) =>
            throw new NotSupportedException("people write this file");
    }
}

/// <summary>Written as a map from what a paint is now to what it was. Neither side names a paint twice: what would become of the other?</summary>
[JsonConverter(typeof(Reader))]
public sealed record Renames(IReadOnlyList<(RecordKey Now, RecordKey Was)> All)
{
    private sealed class Reader : JsonConverter<Renames>
    {
        public override Renames Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var (all, known, keys) = (new List<(RecordKey, RecordKey)>(), new HashSet<(string, PaintKey)>(), new Json.Keys(ref reader));
            while (keys.Next<RecordKey>(ref reader, out var now) is { } text)
            {
                var was = Json.Part<RecordKey>(ref reader, text);
                if (!known.Add(("now", now.Key)) || !known.Add(("was", was.Key))) throw new JsonException($"'{now}: {was}' names a paint that another line renames");
                all.Add((now, was));
            }
            return new(all);
        }

        public override void Write(Utf8JsonWriter writer, Renames value, JsonSerializerOptions options) => throw new NotSupportedException("people write this file");
    }
}

public sealed record PaintAddition
{
    public required string Name { get; init; }
    public required string Set { get; init; }
    public string? ProductCode { get; init; }
    public bool? SoldSeparately { get; init; }
    public string? Ean { get; init; }
    /// <summary>For people: where it is stated.</summary>
    public string? Source { get; init; }
    public Status? Status { get; init; }
    public int? VolumeMl { get; init; }
    public Container? Packaging { get; init; }
}

public sealed record PaintOverride : IJsonOnDeserialized
{
    public string? Name { get; init; }
    public string? Set { get; init; }
    public string? ProductCode { get; init; }
    public string? Hex { get; init; }
    /// <summary>A colour that was published or stated by mistake. The paint has none until a source gives it another.</summary>
    public string? WrongHex { get; init; }
    public bool? Colourless { get; init; }
    public Role? Role { get; init; }
    public int? VolumeMl { get; init; }
    public int? WeightG { get; init; }
    public Container? Packaging { get; init; }
    public string? Ean { get; init; }
    /// <summary>Barcodes that nobody states any more and that the paint must keep, because they were published.</summary>
    public IReadOnlyList<string> AdditionalEans { get; init; } = [];
    public PaintName? SupersededBy { get; init; }
    public bool? IsDiscontinued { get; init; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        // Without its # it would be read as another colour.
        foreach (var (key, hex) in new[] { ("hex", Hex), ("wrongHex", WrongHex) })
            if (hex is not null && !hex.Equals(Colour.Hex(hex), StringComparison.OrdinalIgnoreCase)) throw new JsonException($"{key}: '{hex}' is not written like #1A2B3C");
    }
}
