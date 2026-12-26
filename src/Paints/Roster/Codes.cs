using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// One line of Games Workshop's files, as far as it speaks of one code. Where the code <paramref name="Replaces"/> another,
/// the text can describe either of the two.
/// </summary>
internal sealed record Statement(string Code)
{
    public string? Text { get; init; }
    public string? ShortCode { get; init; }
    public string? Ean { get; init; }
    public DateOnly? Started { get; init; }
    public DateOnly? Stopped { get; init; }
    public string? Replaces { get; init; }
}

/// <summary>A paint in Games Workshop's shop, and the codes under which it is sold there.</summary>
internal sealed record Offer(Observation Row, IReadOnlyList<string> Codes)
{
    /// <summary>How many readings of the shop in a row did not find it.</summary>
    public int Missed => Row.MissStreak;
}

internal static partial class Codes
{
    /// <summary>Every code of a paint, in order.</summary>
    public static IReadOnlyList<PaintCode> Read(RosterInputs inputs, ISet<string> refused)
    {
        var statements = inputs.RowsOf(GwRoster.Trade).Where(row => IsCode(row.Sku)).SelectMany(OfRow).Concat(inputs.Register.SelectMany(OfLine))
            .Where(statement => IsCode(statement.Code)).ToLookup(statement => statement.Code, StringComparer.Ordinal);
        var offers = Offers(inputs.RowsOf(GwRoster.Storefront), statements, refused)
            .SelectMany(offer => offer.Codes, (offer, code) => (offer, code)).ToLookup(sold => sold.code, sold => sold.offer, StringComparer.Ordinal);

        var codes = new List<PaintCode>();
        foreach (var number in statements.Select(code => code.Key).Union(offers.Select(code => code.Key), StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var shortCodes = statements[number].Select(statement => statement.ShortCode).OfType<string>()
                .Where(shortCode => PaintSets.OfShortCode(shortCode) is not null).Select(shortCode => Suffix().Replace(shortCode, "$1"))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            if (shortCodes is [var only]) codes.Add(new(number, only, [.. statements[number]], inputs.TradeRows.GetValueOrDefault(number), [.. offers[number]]));
            else if (shortCodes.Count > 1) refused.Add($"{number} has two short codes: {string.Join(", ", shortCodes)}");
            else if (offers[number].FirstOrDefault() is { } offer)
                refused.Add($"{number} {offer.Row.Name} is in the shop, and no trade file gives it the short code of a paint");
        }
        foreach (var code in codes.Where(code => code.StatedSizes.Count > 1))
            refused.Add($"{code.Number} has the sizes {string.Join(" and ", code.StatedSizes)} ml, so it counts as without one");
        return codes;
    }

    private static IEnumerable<Statement> OfRow(Observation row)
    {
        yield return new(row.Sku!) { Text = Html.Spaced(row.Name), ShortCode = row.Hints["sscCode"].Text, Ean = row.Ean };
        foreach (var old in row.Hints["supersedes"].As<List<OldCode>>() ?? [])
        {
            yield return new(row.Sku!) { Replaces = old.ProductCode };
            yield return new(old.ProductCode) { ShortCode = old.Ssc, Ean = old.Ean };
        }
    }

    private static IEnumerable<Statement> OfLine(RegisterEvent line)
    {
        var hasStopped = line.Event is RegisterEventKind.Delete or RegisterEventKind.RecodeFrom;
        yield return new(line.UnitCode)
        {
            Text = Html.Spaced(line.Description ?? ""),
            ShortCode = line.Ssc,
            Ean = line.Ean,
            Started = hasStopped ? null : line.Date,
            Stopped = hasStopped ? line.Date : null,
            Replaces = line.OldUnitCode,
        };
        if (line.OldUnitCode is { } old) yield return new(old) { ShortCode = line.OldSsc, Ean = line.OldEan, Stopped = line.Date };
    }

    /// <summary>
    /// The shop sells the new pot under the page of the old one: then the picture shows the new codes, of which one is for
    /// Japan. It counts only when the files, too, lead from one code to the other.
    /// </summary>
    private static IEnumerable<Offer> Offers(IEnumerable<Observation> rows, ILookup<string, Statement> statements, ISet<string> refused)
    {
        var neighbours = statements.SelectMany(code => code).Where(statement => statement.Replaces is not null)
            .SelectMany(statement => new[] { (statement.Code, Other: statement.Replaces!), (Code: statement.Replaces!, Other: statement.Code) })
            .ToLookup(pair => pair.Code, pair => pair.Other, StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!IsCode(row.Sku))
            {
                refused.Add($"{row.Key} {row.Name} is in the shop without a code");
                continue;
            }
            var shown = row.Hints["imageCodes.row"].Text;
            if (shown is null || shown == row.Sku) yield return new(row, [row.Sku!]);
            else if (AreLinked(row.Sku!, shown, neighbours)) yield return new(row, [.. new[] { shown, row.Hints["imageCodes.juc"].Text }.OfType<string>()]);
            else
            {
                refused.Add($"{row.Sku} {row.Name}: its picture shows {shown}, and no trade file links the two codes");
                yield return new(row, [row.Sku!]);
            }
        }
    }

    private static bool AreLinked(string from, string to, ILookup<string, string> neighbours)
    {
        var reached = new HashSet<string>(StringComparer.Ordinal) { from };
        var waiting = new Queue<string>(reached);
        while (waiting.TryDequeue(out var code))
            foreach (var next in neighbours[code].Where(reached.Add)) waiting.Enqueue(next);
        return reached.Contains(to);
    }

    private static bool IsCode(string? text) => text is not null && Code().IsMatch(text);

    [GeneratedRegex(@"\A[0-9]{11}\z", RegexOptions.CultureInvariant)] private static partial Regex Code();
    // A code can carry a number of its own behind that of the paint: 62-25-99 is a spray of 62-25.
    [GeneratedRegex(@"\A([0-9]{2}-[0-9]{2,3})-[0-9]+\z", RegexOptions.CultureInvariant)] private static partial Regex Suffix();
}
