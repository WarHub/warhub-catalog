using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>A maker without a shop, whose pages name its boxed sets: a line with the number and the name, and under it what is in the box.</summary>
public static class SetPages
{
    /// <param name="Pages">The paths of the pages. What the first of them says of a number counts.</param>
    /// <param name="Heading">A pattern for the whole line that names a set, with the groups <c>code</c> and <c>name</c>.</param>
    public sealed record Options(string Manufacturer, IReadOnlyList<string> Pages, string Heading) : IJsonOnDeserialized
    {
        void IJsonOnDeserialized.OnDeserialized() => DataPattern.Check(Heading);
    }

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var rows = new Dictionary<string, Row>(StringComparer.Ordinal);
        foreach (var page in options.Pages)
            foreach (var row in RowsOf(await run.Site.GetText(page, stop), page, options, maker, run.Source))
                rows.TryAdd(row.Id, row);
        return new([.. rows.Values], Full: true);
    }

    private static IEnumerable<Row> RowsOf(string html, string page, Options options, string maker, Source source)
    {
        var lines = Html.Lines(html).Where(line => line.Length > 0).ToArray();
        var heading = DataPattern.Whole(options.Heading);
        var starts = Enumerable.Range(0, lines.Length).Where(at => heading.IsMatch(lines[at])).ToArray();
        return starts.Select((start, index) =>
            ToRow(heading.Match(lines[start]), lines[(start + 1)..(index + 1 < starts.Length ? starts[index + 1] : lines.Length)], page, maker, source));
    }

    /// <param name="below">The lines down to the next set.</param>
    private static Row ToRow(Match heading, string[] below, string page, string maker, Source source)
    {
        var code = heading.Groups["code"].Value;
        var name = heading.Groups["name"].Value.Trim() is { Length: > 0 } printed ? printed : code;
        var hints = new Hints { ["category"] = "paint-set" };
        // Another list may follow a set that has none.
        if (below.Length > 0 && (source.Contents?.ContentsAfter is not { } start || DataPattern.Find(start, ignoreCase: true).IsMatch(below[0])))
            BoxContents.AddTo(hints, source, name, code, string.Join('\n', below));
        return new(code, name) { Url = source.BaseUrl + page, Manufacturer = maker, Sku = code, Hints = hints };
    }
}
