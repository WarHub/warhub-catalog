using System.Text;
using System.Text.Json;
using System.Text.Unicode;

namespace WarHub.Catalog.Core;

/// <summary>Files with one JSON object a line: the evidence, and the register of Games Workshop's codes.</summary>
public static class JsonLines
{
    /// <summary><paramref name="file"/> is the name used in messages.</summary>
    /// <param name="firstLine">The number of the first of these lines in the file.</param>
    public static IReadOnlyList<T> Parse<T>(ReadOnlySpan<byte> text, string file, int firstLine = 1)
    {
        var rows = new List<T>();
        for (var line = firstLine; text.Length > 0; line++)
        {
            var end = text.IndexOf((byte)'\n');
            if (end < 0) end = text.Length;
            if (!Utf8.IsValid(text[..end])) throw new DataException(file, line, "holds a byte that is not UTF-8");
            try
            {
                rows.Add(JsonSerializer.Deserialize<T>(text[..end], Json.Strict) ?? throw new JsonException("the line is null"));
            }
            catch (JsonException error)
            {
                throw new DataException(file, line, error);
            }
            text = text[Math.Min(end + 1, text.Length)..];
        }
        return rows;
    }

    public static string Write<T>(IEnumerable<T> rows)
    {
        var text = new StringBuilder();
        foreach (var row in rows) text.Append(JsonSerializer.Serialize(row, Json.Strict)).Append('\n');
        return text.ToString();
    }
}
