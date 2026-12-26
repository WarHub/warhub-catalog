using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>What the serializer cannot read or write as our files have it, and what a converter of ours reads with.</summary>
public static partial class Json
{
    /// <summary>
    /// Reads a value inside a converter of ours, where the serializer lets null pass and forgets where in the value a fault
    /// is. <paramref name="key"/> is the one it stands under, when the converter walks through a map.
    /// </summary>
    internal static T Part<T>(ref Utf8JsonReader reader, string? key = null) => (T)Part(ref reader, typeof(T), key);

    internal static object Part(ref Utf8JsonReader reader, Type type, string? key = null)
    {
        object? value;
        try
        {
            value = JsonSerializer.Deserialize(ref reader, type, Strict);
        }
        catch (JsonException error)
        {
            throw new InnerFault(Fault(error), key, KeyOf(error), PositionOf(error));
        }
        return value ?? throw new InnerFault(NoValue, key);
    }

    /// <summary>
    /// Walks through a map inside a converter of ours, which the serializer does not check: <see cref="Next"/> gives a key
    /// and stands at its value, or gives null after the last. What is no map is a fault, and so is a repeated key.
    /// </summary>
    internal sealed class Keys
    {
        private readonly HashSet<object> seen = [];

        public Keys(ref Utf8JsonReader reader)
        {
            if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("is no map");
        }

        public string? Next(ref Utf8JsonReader reader) => Next<string>(ref reader, out _);

        /// <summary>Gives also what the key stands for. Two keys that stand for the same are one that is repeated.</summary>
        public string? Next<T>(ref Utf8JsonReader reader, out T meaning) where T : notnull
        {
            reader.Read();
            meaning = default!;
            if (reader.TokenType == JsonTokenType.EndObject) return null;
            var key = reader.GetString()!;
            meaning = ((JsonConverter<T>)Strict.GetConverter(typeof(T))).ReadAsPropertyName(ref reader, typeof(T), Strict);
            if (!seen.Add(meaning)) throw new JsonException($"'{key}' stands twice");
            reader.Read();
            return key;
        }
    }

    /// <summary>Reads a text that stands for something, as a value and as a key. <paramref name="parse"/> throws a FormatException when it stands for nothing.</summary>
    internal abstract class Text<T>(Func<string, T> parse) : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => ReadAsPropertyName(ref reader, type, options);

        public override T ReadAsPropertyName(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType is not (JsonTokenType.String or JsonTokenType.PropertyName)) throw new JsonException(reader.TokenType == JsonTokenType.Null ? NoValue : "is no text");
            try { return parse(reader.GetString()!); }
            catch (FormatException error) { throw new JsonException(error.Message, error); }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => throw new NotSupportedException("people write it");
    }

    /// <summary>Every decimal is written with the shortest digits and at least one after the point: 12.0, 3.7375.</summary>
    private sealed class Money : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number) return reader.GetDecimal();
            return decimal.TryParse(reader.GetString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
                ? value
                : throw new JsonException($"'{reader.GetString()}' is no number");
        }

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
            writer.WriteRawValue(value.ToString("0.0###########################", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// The values of an enum are words in kebab case, and nothing else is read. The serializer's own way would take
    /// "CURRENT" and "current, discontinued" too.
    /// </summary>
    private sealed class Words : JsonConverterFactory
    {
        public override bool CanConvert(Type type) => type.IsEnum;

        public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) => (JsonConverter)Activator.CreateInstance(typeof(Word<>).MakeGenericType(type))!;
    }

    private sealed class Word<T> : JsonConverter<T> where T : struct, Enum
    {
        private static readonly Dictionary<T, string> Written = Enum.GetValues<T>().ToDictionary(value => value, WordOf);
        private static readonly Dictionary<string, T> ByWord = Written.ToDictionary(word => word.Value, word => word.Key, StringComparer.Ordinal);

        public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var word = reader.TokenType == JsonTokenType.String ? reader.GetString()! : Encoding.UTF8.GetString(reader.ValueSpan);
            return reader.TokenType == JsonTokenType.String && ByWord.TryGetValue(word, out var value) ? value : throw new JsonException($"'{word}' is none of {string.Join(", ", ByWord.Keys)}");
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(Written[value]);

        private static string WordOf(T value) =>
            typeof(T).GetField(value.ToString())!.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name ?? JsonNamingPolicy.KebabCaseLower.ConvertName(value.ToString());
    }

    /// <summary>
    /// Reads maps, because the serializer does not see that their values may not be null, and sets, because it lets a repeated
    /// value pass. They keep the order of the file, as both do while nothing is removed; a test writes every file back unchanged.
    /// </summary>
    private sealed class Maps : JsonConverterFactory
    {
        public override bool CanConvert(Type type) =>
            type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>) || type.GetGenericTypeDefinition() == typeof(IReadOnlySet<>));

        public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance((type.GenericTypeArguments.Length == 2 ? typeof(Map<,>) : typeof(Set<>)).MakeGenericType(type.GenericTypeArguments))!;
    }

    private sealed class Set<T> : JsonConverter<IReadOnlySet<T>>
    {
        public override IReadOnlySet<T> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("is no list");
            var set = new HashSet<T>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                if (Part<T>(ref reader) is var item && !set.Add(item)) throw new JsonException($"'{item}' stands twice");
            return set;
        }

        public override void Write(Utf8JsonWriter writer, IReadOnlySet<T> set, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, set.AsEnumerable(), options);
    }

    private sealed class Map<TKey, T> : JsonConverter<IReadOnlyDictionary<TKey, T>> where TKey : notnull
    {
        public override IReadOnlyDictionary<TKey, T> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var map = new Dictionary<TKey, T>();
            var keys = new Keys(ref reader);
            while (keys.Next<TKey>(ref reader, out var key) is { } text) map.Add(key, Part<T>(ref reader, text));
            return map;
        }

        public override void Write(Utf8JsonWriter writer, IReadOnlyDictionary<TKey, T> map, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach (var (key, value) in map)
            {
                writer.WritePropertyName(key.ToString()!);
                JsonSerializer.Serialize(writer, value, options);
            }
            writer.WriteEndObject();
        }
    }

    /// <summary>A text that a site may also write as a number, or as false when it has none.</summary>
    private sealed class TextOrNumber : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.TokenType switch
            {
                JsonTokenType.Number => Encoding.UTF8.GetString(reader.ValueSpan),
                JsonTokenType.False => null,
                _ => reader.GetString(),
            };

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
    }
}
