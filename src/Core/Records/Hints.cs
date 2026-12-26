using System.Text.Json;
using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>
/// What a site says of an item beyond the fields every item has, by name: <c>hints["tags"] = tags</c>. Null and an empty
/// list leave no entry; empty text is a value. <c>hints["hierarchy.lvl1"]</c> reads one entry of a map. Hints that came
/// from a file do not change, because every stage sees the same row; <see cref="Copy"/> gives some that do.
/// </summary>
[JsonConverter(typeof(Converter))]
public sealed class Hints
{
    private readonly SortedList<string, Hint> values = new(StringComparer.Ordinal);
    private bool isStored;

    public Hint this[string name]
    {
        get
        {
            if (values.TryGetValue(name, out var hint)) return hint;
            var dot = name.IndexOf('.', StringComparison.Ordinal);
            return dot > 0 && values.TryGetValue(name[..dot], out var map) ? map.Entry(name[(dot + 1)..]) : default;
        }
        set
        {
            if (isStored) throw new InvalidOperationException($"'{name}' belongs to a stored row: change a copy");
            if (value.IsNone) values.Remove(name);
            else values[name] = value;
        }
    }

    public IEnumerable<string> Names => values.Keys;

    /// <summary>Every value on its own, as text: each entry of a list of texts, and those of a map under <c>name.entry</c>.</summary>
    public IEnumerable<(string Name, string Text)> Flat => values.SelectMany(hint => hint.Value.Flat(hint.Key));

    /// <summary>The same hints in an object of their own, for a row that is about to be corrected.</summary>
    public Hints Copy()
    {
        var copy = new Hints();
        foreach (var (name, hint) in values) copy.values.Add(name, hint);
        return copy;
    }

    private sealed class Converter : JsonConverter<Hints>
    {
        public override Hints Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var hints = new Hints { isStored = true };
            var keys = new Json.Keys(ref reader);
            while (keys.Next(ref reader) is { } name) hints.values.Add(name, Hint.Read(ref reader, name));
            return hints;
        }

        public override void Write(Utf8JsonWriter writer, Hints hints, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach (var (name, hint) in hints.values)
            {
                writer.WritePropertyName(name);
                hint.Write(writer);
            }
            writer.WriteEndObject();
        }
    }
}

/// <summary>One thing a site says: a text, a list of texts, a number, yes or no, or an object. Each reading gives nothing when it is another kind.</summary>
public readonly struct Hint
{
    private readonly object? value; // string, string[], bool or JsonElement

    private Hint(object? value) => this.value = value;

    public static implicit operator Hint(string? text) => new(text);

    public static implicit operator Hint(string[]? texts) => new(texts is { Length: > 0 } ? texts : null);

    public static implicit operator Hint(List<string>? texts) => texts?.ToArray();

    public static implicit operator Hint(bool value) => new(value);

    /// <summary>
    /// A size or a count, written without needless digits: 17.0m is 17. A price is not given so, because it keeps its point:
    /// a map of prices, <c>Hint.Of(new Dictionary&lt;string, decimal&gt; { ["GBP"] = 17m })</c>, is <c>{"GBP":17.0}</c>.
    /// </summary>
    public static implicit operator Hint(decimal? number) => new(number is { } value
        ? value == decimal.Truncate(value) ? JsonSerializer.SerializeToElement(decimal.ToInt64(value)) : JsonSerializer.SerializeToElement(value, Json.Strict)
        : null);

    public static implicit operator Hint(int? number) => (decimal?)number;

    /// <summary>A map, or a list of maps, in the shape of a record or a dictionary. Its keys are sorted.</summary>
    public static Hint Of<T>(T value) where T : class => new(JsonSerializer.SerializeToElement(Json.Sorted(JsonSerializer.SerializeToNode(value, Json.Strict))));

    public bool IsNone => value is null;

    public string? Text => value as string;

    /// <summary>Every text in it: a text alone, the entries of a list, the entries of a map's lists.</summary>
    public IReadOnlyList<string> Texts => value switch
    {
        string text => [text],
        string[] texts => texts,
        JsonElement { ValueKind: JsonValueKind.Object } map => [.. map.EnumerateObject().SelectMany(entry => From(entry.Value).Texts)],
        _ => [],
    };

    public decimal? Number => value is JsonElement { ValueKind: JsonValueKind.Number } number ? number.GetDecimal() : null;

    public bool IsTrue => value is true;

    /// <summary>A map, or a list of maps, as the record it was made from.</summary>
    public T? As<T>() where T : class => value is JsonElement element ? element.Deserialize<T>(Json.Strict) : null;

    internal IEnumerable<(string Name, string Text)> Flat(string name) => value switch
    {
        bool flag => [(name, flag ? "True" : "False")],
        JsonElement { ValueKind: JsonValueKind.Object } map => map.EnumerateObject().SelectMany(entry => From(entry.Value).Flat($"{name}.{entry.Name}")),
        JsonElement { ValueKind: JsonValueKind.Array } => [],
        JsonElement number => [(name, number.GetRawText())],
        _ => Texts.Select(text => (name, text)),
    };

    internal Hint Entry(string name) =>
        value is JsonElement { ValueKind: JsonValueKind.Object } map && map.TryGetProperty(name, out var entry) ? From(entry) : default;

    private static Hint From(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null => default,
        JsonValueKind.Array when element.EnumerateArray().All(entry => entry.ValueKind == JsonValueKind.String) => element.EnumerateArray().Select(entry => entry.GetString()!).ToArray(),
        _ => new(element),
    };

    internal static Hint Read(ref Utf8JsonReader reader, string name)
    {
        if (reader.TokenType == JsonTokenType.String) return reader.GetString(); // most hints, and faster than an element
        var hint = From(JsonElement.ParseValue(ref reader));
        return hint.IsNone ? throw new JsonException($"'{name}' says nothing, so it is left out") : hint;
    }

    internal void Write(Utf8JsonWriter writer)
    {
        switch (value)
        {
            case string text: writer.WriteStringValue(text); break;
            case bool flag: writer.WriteBooleanValue(flag); break;
            case string[] texts:
                writer.WriteStartArray();
                foreach (var text in texts) writer.WriteStringValue(text);
                writer.WriteEndArray();
                break;
            case JsonElement element: element.WriteTo(writer); break;
        }
    }
}
