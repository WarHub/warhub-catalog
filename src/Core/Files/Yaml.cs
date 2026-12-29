using System.Text.Json;
using YamlDotNet.Core;

namespace WarHub.Catalog.Core;

/// <summary>
/// YAML files as records. YAML is only another way to write JSON here: it is turned into JSON to be read, and JSON is
/// laid out as YAML to be written, so the record alone decides which keys a file has and what type a value is.
/// </summary>
public static class Yaml
{
    /// <summary><paramref name="file"/> is the name used in messages.</summary>
    public static T Parse<T>(string text, string file)
    {
        YamlToJson? json = null;
        try
        {
            json = new YamlToJson(text);
            return JsonSerializer.Deserialize<T>(json.Bytes, Json.Strict) ?? throw new JsonException("the file is empty");
        }
        catch (YamlException error)
        {
            throw new DataException(file, (int)error.Start.Line, error.Message);
        }
        catch (JsonException error)
        {
            throw new DataException(file, json?.LineAt(Json.PositionOf(error)), error);
        }
    }

    /// <summary><paramref name="header"/> is written above the data, each of its lines as a comment.</summary>
    /// <param name="dense">Short lists and maps stand on one line.</param>
    public static string Write<T>(T value, string? header = null, bool dense = false)
    {
        var data = YamlWriter.Write(JsonSerializer.SerializeToUtf8Bytes(value, Json.Strict), dense);
        return header is null ? data : string.Concat(header.Split('\n').Select(line => $"# {line}".TrimEnd() + "\n")) + data;
    }
}
