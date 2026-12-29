namespace WarHub.Catalog.Core;

/// <summary>The first line of a source's rows: what is true of each row that does not say otherwise.</summary>
/// <param name="LastRead">The day of the last reading. A row without <c>lastSeen</c> was in it.</param>
/// <param name="Extractor">What read them.</param>
/// <param name="LastFullCount">How many rows the last full reading brought; the next one is held against it.</param>
public sealed record EvidenceHead(string Source, DateOnly LastRead, string Extractor, int? LastFullCount = null);

/// <summary>
/// The file <c>observations.jsonl</c> of a source. A row leaves out what the head says of it, so a night in which a site
/// changed nothing changes one line, and every other line of a diff is about an item.
/// </summary>
public static class EvidenceFile
{
    public static (EvidenceHead? Head, IReadOnlyList<Observation> Rows) Parse(ReadOnlySpan<byte> text, string source, string file)
    {
        if (text.IsEmpty) return (null, []);
        var end = text.IndexOf((byte)'\n') is var found && found < 0 ? text.Length : found + 1;
        var head = JsonLines.Parse<EvidenceHead>(text[..end], file)[0];
        if (head.Source != source) throw new DataException(file, 1, $"these are rows of '{head.Source}', not of '{source}'");
        return (head, [.. JsonLines.Parse<Observation>(text[end..], file, firstLine: 2).Select(row => row with
        {
            Key = $"{head.Source}:{row.Key}",
            LastSeen = row.LastSeen == default ? head.LastRead : row.LastSeen,
            Extractor = row.Extractor ?? head.Extractor,
        })]);
    }

    public static string Write(EvidenceHead head, IEnumerable<Observation> rows) =>
        JsonLines.Write([head]) + JsonLines.Write(rows.Select(row => row with
        {
            Key = row.Key[(head.Source.Length + 1)..],
            LastSeen = row.LastSeen == head.LastRead ? default : row.LastSeen,
            Extractor = row.Extractor == head.Extractor ? null : row.Extractor,
        }));
}
