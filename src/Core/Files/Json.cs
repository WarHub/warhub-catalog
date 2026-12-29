using System.Collections;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace WarHub.Catalog.Core;

/// <summary>The three ways in which JSON becomes a record: from our files, from our own notes, and from a site.</summary>
public static partial class Json
{
    /// <summary>Files under data/. An unknown or repeated key, a missing required one, and null where a value belongs are errors.</summary>
    public static JsonSerializerOptions Strict { get; } = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new Money(), new Maps(), new Words() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { ForgetIgnored, LeaveOutEmpty } },
    };

    /// <summary>The program's own notes: a key of an older or newer version of it is passed over, and the next writing leaves it out.</summary>
    public static JsonSerializerOptions Notes { get; } = new(Strict) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip };

    /// <summary>What a site sends. Sites add keys, repeat them, write a number as text or a text as number, and write false for a text they lack.</summary>
    public static JsonSerializerOptions Site { get; } = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        Converters = { new TextOrNumber() },
    };

    /// <summary>A part of a file that only its user has a record for: the scope of a source, the cursor of a reader.</summary>
    public static T As<T>(JsonObject part, string file, JsonSerializerOptions options) => (T)As(part, typeof(T), file, options);

    internal static object As(JsonObject part, Type type, string file, JsonSerializerOptions options)
    {
        try
        {
            return part.Deserialize(type, options)!;
        }
        catch (JsonException error)
        {
            throw new DataException(file, null, error);
        }
    }

    /// <summary>A value of an enum as the files spell it.</summary>
    public static string WordOf<T>(T value) where T : struct, Enum => JsonSerializer.SerializeToElement(value, Strict).GetString()!;

    /// <summary>The value of an enum that the files spell so.</summary>
    public static T ReadWord<T>(string word) where T : struct, Enum => JsonSerializer.SerializeToElement(word).Deserialize<T>(Strict);

    /// <summary>
    /// The same JSON with the keys of every map in order, at every depth. So hints and cursors stand in their files.
    /// </summary>
    public static JsonNode? Sorted(JsonNode? value) => value switch
    {
        JsonObject map => new JsonObject(map.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => KeyValuePair.Create(entry.Key, Sorted(entry.Value)))),
        JsonArray list => new JsonArray([.. list.Select(Sorted)]),
        _ => value?.DeepClone(),
    };

    /// <summary>A list or map that a record need not have is left out when it is empty, as null is.</summary>
    /// <summary>What is worked out from other properties is no key. Without this, one of its name would be passed over in silence.</summary>
    private static void ForgetIgnored(JsonTypeInfo type)
    {
        foreach (var property in type.Properties.Where(property => property.AttributeProvider?.GetCustomAttributes(typeof(JsonIgnoreAttribute), inherit: true) is [JsonIgnoreAttribute { Condition: JsonIgnoreCondition.Always }]).ToList())
            type.Properties.Remove(property);
    }

    private static void LeaveOutEmpty(JsonTypeInfo type)
    {
        foreach (var property in type.Properties.Where(property => !property.IsRequired && property.AssociatedParameter is null or { HasDefaultValue: true }))
            if (property.PropertyType != typeof(string) && property.PropertyType.IsAssignableTo(typeof(IEnumerable)))
                property.ShouldSerialize = (_, value) => value is IEnumerable list && list.GetEnumerator().MoveNext();
            else if (property.PropertyType == typeof(Hints)) property.ShouldSerialize = (_, value) => value is Hints hints && hints.Names.Any();
    }
}
