using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WarHub.Catalog.Core;

/// <summary>
/// Lays JSON out as YAML: one entry a line, lists indented under their key, and quotes only where a reader would take a
/// plain text for something else. The layout is the one Python's PyYAML gives, in which the files were first written.
/// </summary>
internal static partial class YamlWriter
{
    /// <summary>A longer key stands on a line of its own, behind a question mark.</summary>
    private const int LongestKey = 122;

    public static string Write(ReadOnlySpan<byte> json)
    {
        var text = new StringBuilder();
        var reader = new Utf8JsonReader(json);
        reader.Read();
        Value(ref reader, text, indent: 0, compact: false);
        if (text.Length > 2 && text[^2] == '\n') text.Append("...\n"); // the empty lines before it belong to the last text
        return text.ToString(1, text.Length - 1); // without the space or line break that would divide it from a key
    }

    /// <summary>
    /// Writes what follows a key or a dash. The entries of a map or list are indented by <paramref name="indent"/>; when
    /// <paramref name="compact"/>, behind a dash, the first of them stands on the same line.
    /// </summary>
    private static void Value(ref Utf8JsonReader json, StringBuilder text, int indent, bool compact)
    {
        switch (json.TokenType)
        {
            case JsonTokenType.StartObject: Map(ref json, text, indent, compact); break;
            case JsonTokenType.StartArray: List(ref json, text, indent, compact); break;
            case JsonTokenType.String: Text(json.GetString()!, text, indent); break;
            default: text.Append(' ').Append(Encoding.UTF8.GetString(json.ValueSpan)).Append('\n'); break;
        }
    }

    private static void Map(ref Utf8JsonReader json, StringBuilder text, int indent, bool compact)
    {
        var first = true;
        while (json.Read() && json.TokenType != JsonTokenType.EndObject)
        {
            StartEntry(text, indent, first, compact);
            first = false;
            var key = json.GetString()!;
            json.Read();
            if (key.Length is > 0 and <= LongestKey && !key.Contains('\n', StringComparison.Ordinal))
            {
                text.Append(Scalar(key, isKey: true)).Append(':');
                Value(ref json, text, indent + 2, compact: false);
                continue;
            }
            text.Append('?');
            Text(key, text, indent + 2);
            text.Append(' ', indent).Append(':');
            Value(ref json, text, indent + 2, compact: true);
        }
        if (first) text.Append(" {}\n");
    }

    private static void List(ref Utf8JsonReader json, StringBuilder text, int indent, bool compact)
    {
        var first = true;
        while (json.Read() && json.TokenType != JsonTokenType.EndArray)
        {
            StartEntry(text, indent, first, compact);
            first = false;
            text.Append('-');
            Value(ref json, text, indent + 2, compact: true);
        }
        if (first) text.Append(" []\n");
    }

    private static void StartEntry(StringBuilder text, int indent, bool first, bool compact)
    {
        if (first && compact)
        {
            text.Append(' ');
            return;
        }
        if (first) text.Append('\n');
        text.Append(' ', indent);
    }

    private static void Text(string value, StringBuilder text, int indent)
    {
        if (!value.Contains('\n', StringComparison.Ordinal) || value[^1] == ' ' || value.Contains(" \n", StringComparison.Ordinal) || Unprintable().IsMatch(value))
        {
            text.Append(' ').Append(Scalar(value)).Append('\n');
            return;
        }
        text.Append(" |");
        if (value[0] is ' ' or '\n') text.Append('2'); // the depth, which the first line does not show
        if (value[^1] != '\n') text.Append('-');
        else if (value.Length == 1 || value[^2] == '\n') text.Append('+');
        text.Append('\n');
        foreach (var line in (value[^1] == '\n' ? value[..^1] : value).Split('\n'))
        {
            if (line.Length > 0) text.Append(' ', indent).Append(line);
            text.Append('\n');
        }
    }

    private static string Scalar(string value, bool isKey = false)
    {
        if (value.Contains('\n', StringComparison.Ordinal) || Unprintable().IsMatch(value)) return DoubleQuoted(value);
        // YamlDotNet does not find the end of a plain key with " *" in it.
        var isMisread = isKey && value.Contains(" *", StringComparison.Ordinal);
        if (value.Length > 0 && !isMisread && !NotPlain().IsMatch(value) && !NotText().IsMatch(value)) return value;
        return $"'{value.Replace("'", "''", StringComparison.Ordinal)}'";
    }

    private static string DoubleQuoted(string value)
    {
        var text = new StringBuilder("\"");
        foreach (var rune in value.EnumerateRunes())
            text.Append(rune.Value switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                0 => "\\0",
                7 => "\\a",
                8 => "\\b",
                '\t' => "\\t",
                '\n' => "\\n",
                11 => "\\v",
                12 => "\\f",
                '\r' => "\\r",
                27 => "\\e",
                0x85 => "\\N",
                0x2028 => "\\L",
                0x2029 => "\\P",
                < 0x20 or (>= 0x7f and < 0xa0) => $"\\x{rune.Value:X2}",
                0xfeff or 0xfffe or 0xffff => $"\\u{rune.Value:X4}",
                > 0xffff => $"\\U{rune.Value:X8}",
                _ => rune.ToString(),
            });
        return text.Append('"').ToString();
    }

    /// <summary>Control characters, and the line breaks of Unicode, which not every reader takes for text.</summary>
    [GeneratedRegex(@"[\x00-\x09\x0b-\x1f\x7f-\x9f\u2028\u2029\ufeff\ufffe\uffff]", RegexOptions.CultureInvariant)]
    private static partial Regex Unprintable();

    /// <summary>Text that plain YAML would end early, or read as the beginning of something else.</summary>
    [GeneratedRegex(
        """
        \A[\#,\[\]{}&*!|>'"%@`\ ]     # an indicator, or a space that would be lost
        | \A[-?:](?:\ |\z)
        | \A(?:---|\.\.\.)
        | :(?:\ |\z)                  # a key
        | \ \#                        # a comment
        | \ \z
        """, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex NotPlain();

    /// <summary>Text that a reader of YAML 1.1 or 1.2 would take for null, a boolean, a number, a date or a merge.</summary>
    [GeneratedRegex(
        """
        \A(?: ~ | null | Null | NULL | = | <<
        | true | True | TRUE | false | False | FALSE | yes | Yes | YES | no | No | NO | on | On | ON | off | Off | OFF
        | [-+]?(?:[0-9]+(?:\.[0-9]*)? | \.[0-9]+)(?:[eE][-+]?[0-9]+)?      # numbers in 1.2, then those of 1.1
        | [-+]?(?:0[0-7_]+ | [1-9][0-9_]* | 0b[01_]+ | 0x[0-9a-fA-F_]+) | 0X[0-9a-fA-F]+ | 0[oO][0-7]+
        | (?:[-+]?[0-9][0-9_]*\.[0-9_]* | \.[0-9][0-9_]*)(?:[eE][-+][0-9]+)?
        | [-+]?(?:[1-9][0-9_]*(?::[0-5]?[0-9])+ | [0-9][0-9_]*(?::[0-5]?[0-9])+\.[0-9_]*)   # 12:30, counted in sixties
        | [-+]?\.(?:inf|Inf|INF) | \.(?:nan|NaN|NAN)
        | [0-9]{4}-[0-9]{2}-[0-9]{2}
        | [0-9]{4}-[0-9]{1,2}-[0-9]{1,2}(?:[Tt]|[\ \t]+)[0-9]{1,2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]*)?
          (?:[\ \t]*(?:Z|[-+][0-9]{1,2}(?::[0-9]{2})?))?
        )\z
        """, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex NotText();
}
