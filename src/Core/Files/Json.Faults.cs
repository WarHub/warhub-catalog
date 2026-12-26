using System.Text.Json;
using System.Text.RegularExpressions;

namespace WarHub.Catalog.Core;

/// <summary>What the serializer cannot read, in words for a person who knows the file and not the program.</summary>
public static partial class Json
{
    private const string NoValue = "has no value";

    /// <summary>The key and the fault.</summary>
    internal static string Describe(JsonException error)
    {
        var key = KeyOf(error).TrimStart('.');
        return key.Length == 0 ? Fault(error) : $"{key}: {Fault(error)}";
    }

    /// <summary>The place in the JSON, whose line breaks do not count.</summary>
    internal static long? PositionOf(JsonException error) => (error as InnerFault)?.Position ?? error.BytePositionInLine;

    private static string KeyOf(JsonException error) => error.Path?.TrimStart('$') + (error as InnerFault)?.Within;

    private static string Fault(JsonException error)
    {
        var end = error.Message.IndexOf(" Path: $", StringComparison.Ordinal);
        var message = end < 0 ? error.Message : error.Message[..end];
        if (WrongKind().Match(message) is { Success: true } wrong) return KindOf(wrong.Groups[1].Value);
        if (Missing().Match(message) is { Success: true } missing) return $"lacks {missing.Groups[1].Value.Replace("; ", ", ", StringComparison.Ordinal)}"; // the machine's culture parts them
        if (message.Contains("could not be mapped to any .NET member", StringComparison.Ordinal)) return "there is no such key";
        if (message.StartsWith("Duplicate property", StringComparison.Ordinal)) return "stands twice";
        return message.Contains("null values", StringComparison.Ordinal) ? NoValue : message;
    }

    private static string KindOf(string type) => type switch
    {
        "System.Int32" or "System.Int64" => "is no whole number",
        "System.Decimal" or "System.Double" => "is no number",
        "System.DateOnly" => "is no date (2026-12-25)",
        "System.Boolean" => "is neither true nor false",
        "System.String" => "is no text",
        _ => type.StartsWith("System.Collections.Generic.IReadOnlyList", StringComparison.Ordinal) || type.StartsWith("System.Collections.Generic.List", StringComparison.Ordinal) ? "is no list" : "is no map",
    };

    /// <summary>
    /// A fault in a <see cref="Part"/>. The serializer adds the path to the part, and a position, which is right only where
    /// this has none.
    /// </summary>
    private sealed class InnerFault(string fault, string? key, string within = "", long? position = null) : JsonException(fault)
    {
        public string Within => key is null ? within : $".{key}{within}";
        public long? Position => position;
    }

    [GeneratedRegex(@"could not be converted to (?:System\.Nullable`1\[)?([^\[\]]+?)(?:\.\z|[\[\]])", RegexOptions.CultureInvariant)] private static partial Regex WrongKind();
    [GeneratedRegex(@"missing required properties including: (.+)\.\z", RegexOptions.CultureInvariant)] private static partial Regex Missing();
}
