using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// The lines of a page that list what a box holds. They are kept as they stand, unread, because the rest of the text is the
/// maker's prose, and because reading them better must not need the shop again.
/// </summary>
public static class BoxContents
{
    private const int LongestLine = 80;
    private static readonly char[] SentenceEnds = ['.', ':', '!', '?'];

    /// <summary>Sets <c>contentCodes</c>, <c>contentNames</c> or <c>contentLines</c>, as the source's rule says, when the row is a box.</summary>
    /// <param name="hints">What is known of the row so far; it helps to tell whether it is a box.</param>
    public static void AddTo(Hints hints, Source source, string name, string? sku, string? html)
    {
        if (source.Contents is not { } rule || string.IsNullOrEmpty(html) || !IsBox(source, rule, name, sku, hints)) return;
        var lines = Html.Lines(html);
        var (hint, found) = rule.Style switch
        {
            ContentsStyle.Codes => ("contentCodes", Codes(lines, rule.ContentsCode!)),
            ContentsStyle.Names when rule.ContentsCode is { } pattern => ("contentNames", Codes(lines, pattern)),
            ContentsStyle.Names => ("contentNames", ShortLines(lines, rule).Where(line => !IsSentence(line.TrimEnd('"', '”'))).ToArray()),
            _ => ("contentLines", ShortLines(lines, rule).ToArray()),
        };
        // One line is a sentence and no list.
        if (found.Length > 1) hints[hint] = found;
    }

    private static bool IsBox(Source source, ContentsRule rule, string name, string? sku, Hints hints) => rule.ContentsOf is { } boxes
        ? DataPattern.Find(boxes, ignoreCase: true).IsMatch(name)
        : Crossover.Of(source, name, sku, hints)?.Category == "paint-set";

    /// <summary>A code is what the groups of the pattern hold, put together: "UA 201" is UA201.</summary>
    private static string[] Codes(IReadOnlyList<string> lines, string pattern) =>
    [
        .. DataPattern.Find($"(?m){pattern}").Matches(string.Join('\n', lines))
            .Select(match => string.Concat(match.Groups.Values.Skip(1).Select(group => group.Value)) is { Length: > 0 } code ? code : match.Value)
            .Distinct(StringComparer.Ordinal),
    ];

    private static IEnumerable<string> ShortLines(IReadOnlyList<string> lines, ContentsRule rule)
    {
        var list = lines.Where(line => line.Length > 0);
        if (rule.ContentsAfter is { } heading)
            list = list.SkipWhile(line => !DataPattern.Find(heading, ignoreCase: true).IsMatch(line)).Skip(1)
                .TakeWhile(line => line.Length <= LongestLine && !IsSentence(line));
        list = list.Where(line => line.Length <= LongestLine);
        return rule.ContentsNot is { } other ? list.Where(line => !DataPattern.Find(other, ignoreCase: true).IsMatch(line)) : list;
    }

    private static bool IsSentence(string line) => line.Length == 0 || SentenceEnds.Contains(line[^1]);
}
