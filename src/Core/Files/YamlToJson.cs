using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace WarHub.Catalog.Core;

/// <summary>
/// The JSON of a YAML text, and the YAML line each part of it came from. A plain <c>null</c>, <c>~</c> or nothing is null,
/// a plain <c>true</c> or <c>false</c> a boolean, and everything else is text: 07040 keeps its zero and 12.0 its digit.
/// </summary>
internal sealed class YamlToJson
{
    private readonly ArrayBufferWriter<byte> bytes = new(1 << 16);
    private readonly Utf8JsonWriter json;
    private readonly List<(long Offset, int Line)> lines = [];
    private readonly Dictionary<string, List<ParsingEvent>> anchors = new(StringComparer.Ordinal);

    public YamlToJson(string text)
    {
        json = new(bytes, new() { SkipValidation = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        using var events = Events(text).GetEnumerator();
        while (events.MoveNext())
            if (events.Current is DocumentStart start)
            {
                if (Written > 0) throw new YamlException(start.Start, start.End, "a second document begins here, and a file holds one");
                Node(Next(events), events);
            }
        if (Written == 0) json.WriteNullValue(); // an empty file
        json.Flush();
    }

    private long Written => json.BytesCommitted + json.BytesPending;

    public ReadOnlySpan<byte> Bytes => bytes.WrittenSpan;

    public int? LineAt(long? offset)
    {
        int? line = null;
        foreach (var start in lines)
        {
            if (start.Offset >= offset) break;
            line = start.Line;
        }
        return line;
    }

    private static IEnumerable<ParsingEvent> Events(string text)
    {
        var parser = new Parser(new StringReader(text));
        while (MoveNext(parser)) yield return parser.Current!;
    }

    private static bool MoveNext(Parser parser)
    {
        try
        {
            return parser.MoveNext();
        }
        catch (InvalidOperationException error) // what the parser throws when a key stands where a "]" or "}" is missing
        {
            var last = parser.Current!;
            throw new YamlException(last.Start, last.End, "near here a '[' or '{' is not closed", error);
        }
    }

    private static ParsingEvent Next(IEnumerator<ParsingEvent> events) =>
        events.MoveNext() ? events.Current : throw new InvalidOperationException("the parser ended inside a node");

    /// <summary>Writes the node that begins with <paramref name="start"/> and takes its events, up to its last one.</summary>
    private void Node(ParsingEvent start, IEnumerator<ParsingEvent> events)
    {
        if (start is AnchorAlias alias) Replay(Anchored(alias));
        else if (start is NodeEvent { Anchor.IsEmpty: false } named) Replay(anchors[named.Anchor.Value] = Whole(start, events));
        else Body(start, events);
    }

    private void Body(ParsingEvent start, IEnumerator<ParsingEvent> events)
    {
        Mark(start);
        switch (start)
        {
            case Scalar scalar: Value(scalar); break;
            case SequenceStart: List(events); break;
            case MappingStart: Map(events); break;
            default: throw new InvalidOperationException($"no node: {start}");
        }
    }

    private void Value(Scalar scalar)
    {
        if (scalar.Style != ScalarStyle.Plain) json.WriteStringValue(scalar.Value);
        else if (scalar.Value is "" or "~" or "null") json.WriteNullValue();
        else if (scalar.Value is "true" or "false") json.WriteBooleanValue(scalar.Value == "true");
        else json.WriteStringValue(scalar.Value);
    }

    private void List(IEnumerator<ParsingEvent> events)
    {
        json.WriteStartArray();
        while (Next(events) is var item and not SequenceEnd)
        {
            if (item is Scalar { Style: ScalarStyle.Plain, Value: "" or "~" or "null" })
                throw new YamlException(item.Start, item.End, "an entry of a list is empty");
            Node(item, events);
        }
        json.WriteEndArray();
    }

    private void Map(IEnumerator<ParsingEvent> events)
    {
        json.WriteStartObject();
        AnchorAlias? shared = null;
        HashSet<string>? own = null;
        while (Next(events) is var start and not MappingEnd)
        {
            var key = (start as Scalar)?.Value ?? throw new YamlException(start.Start, start.End, "a key must be text");
            if (key == "<<" && start is Scalar { Style: ScalarStyle.Plain })
            {
                shared = Next(events) as AnchorAlias ?? throw new YamlException(start.Start, start.End, "'<<' takes the name of an anchor");
                own = new(StringComparer.Ordinal);
                continue;
            }
            own?.Add(key);
            Mark(start);
            json.WritePropertyName(key);
            Node(Next(events), events);
        }
        if (shared is not null) Entries(Anchored(shared), except: own!);
        json.WriteEndObject();
    }

    /// <summary>What <c>&lt;&lt;: *name</c> brings, less the keys the map states itself. It must stand first in its map.</summary>
    private void Entries(List<ParsingEvent> map, HashSet<string> except)
    {
        using var events = ((IEnumerable<ParsingEvent>)map).GetEnumerator();
        Next(events);
        while (Next(events) is Scalar key)
        {
            var value = Next(events);
            if (except.Contains(key.Value))
            {
                Whole(value, events);
                continue;
            }
            json.WritePropertyName(key.Value);
            Node(value, events);
        }
    }

    private void Replay(List<ParsingEvent> node)
    {
        using var events = ((IEnumerable<ParsingEvent>)node).GetEnumerator();
        Body(Next(events), events);
    }

    private List<ParsingEvent> Anchored(AnchorAlias alias) => anchors.TryGetValue(alias.Value.Value, out var node)
        ? node
        : throw new YamlException(alias.Start, alias.End, $"no anchor '{alias.Value.Value}' stands above");

    private static List<ParsingEvent> Whole(ParsingEvent start, IEnumerator<ParsingEvent> events)
    {
        var node = new List<ParsingEvent> { start };
        for (var depth = start.NestingIncrease; depth > 0; depth += events.Current.NestingIncrease) node.Add(Next(events));
        return node;
    }

    private void Mark(ParsingEvent start)
    {
        var line = (int)start.Start.Line;
        if (lines.Count == 0 || lines[^1].Line != line) lines.Add((Written, line));
    }
}
