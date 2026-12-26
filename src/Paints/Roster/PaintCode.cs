using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// A code under which Games Workshop sold a paint. <paramref name="shortCode"/> is the number that all codes of the paint
/// share; <paramref name="row"/> is the code's own row in the trade files, which not every code has.
/// </summary>
internal sealed partial class PaintCode(string number, string shortCode, IReadOnlyList<Statement> statements, Observation? row, IReadOnlyList<Offer> offers)
{
    public string Number => number;
    public string ShortCode => shortCode;
    public Observation? Row => row;
    public IReadOnlyList<Offer> Offers => offers;

    /// <summary>The codes that this one took the place of.</summary>
    public IEnumerable<string> Replaced => statements.Select(statement => statement.Replaces).OfType<string>();

    /// <summary>Its row, then the register's lines, the newest first. The text of a change of code comes last: it can describe the other side.</summary>
    public IEnumerable<string> TextsForName => statements.Where(statement => statement.Text is not null)
        .OrderBy(statement => statement.Replaces is not null).ThenByDescending(statement => statement.Started ?? statement.Stopped ?? DateOnly.MaxValue)
        .ThenBy(statement => statement.Text, StringComparer.Ordinal).Select(statement => statement.Text!);

    private IEnumerable<string> Texts => statements.Select(statement => statement.Text).OfType<string>();

    /// <summary>
    /// On the list of the codes that Games Workshop gave out for Warhammer Colour, or on that of Tone Pro. That does not say
    /// that the code was ever sold.
    /// </summary>
    public bool IsOnCodeMap { get; } = row?.Hints["sheets"].Texts.Contains("Paint", StringComparer.Ordinal) ?? false;

    /// <summary>A sheet with a day for its title is the order form of a week, which lists what is on sale.</summary>
    public bool IsOnOrderForm { get; } = row?.Hints["sheets"].Texts.Any(sheet => Day().IsMatch(sheet)) ?? false;

    public bool WasOnSale => FirstStart is not null || offers.Count > 0 || IsOnOrderForm;

    /// <summary>
    /// The shop knows best, then the label. The short code comes last, because Games Workshop moved paints to another set and left
    /// them their number. A paint of Tone Pro can stand in the shop with the set it was in before.
    /// </summary>
    public string Set => field ??= FindSet();

    private string FindSet()
    {
        var inShop = offers.SelectMany(offer => offer.Row.Hints["lines"].Texts).ToList();
        var onLabels = Texts.Select(PaintSets.Labelled).OfType<string>().ToList();
        var ofShortCode = PaintSets.OfShortCode(shortCode)!;
        if (IsOnListOfTonePro || inShop.Concat(onLabels).Append(ofShortCode).Contains(PaintSets.TonePro, StringComparer.Ordinal)) return PaintSets.TonePro;
        return inShop.Min(StringComparer.Ordinal) ?? onLabels.Min(StringComparer.Ordinal) ?? ofShortCode;
    }

    /// <summary>The list of the codes of Tone Pro has neither the region nor the old code that the list of Warhammer Colour states.</summary>
    private bool IsOnListOfTonePro => IsOnCodeMap && row!.Hints["tradeType"].IsNone && row.Hints["supersedes"].IsNone;

    /// <summary>The label of Warhammer Colour says the region behind the size: "B: RATSKIN FLESH 12ML JUC X6".</summary>
    public string Brand => Set == PaintSets.TonePro || IsOnCodeMap || Texts.Any(text => RegionBehindSize().IsMatch(text)) ? GwRoster.Warhammer : GwRoster.Citadel;

    /// <summary>More than one when the sources contradict each other. Then the code counts as without a size.</summary>
    public IReadOnlyList<int> StatedSizes => field ??=
    [
        .. Texts.SelectMany(Sizes.PotsMl)
            .Concat(offers.Select(offer => offer.Row).Prepend(row).Select(source => (int?)source?.Hints["volumeMl"].Number).OfType<int>())
            .Distinct().Order(),
    ];

    public int? SizeMl => StatedSizes is [var size] ? size : null;

    /// <summary>ROW, JUC (Japan) or ROE (Europe).</summary>
    public string? Region => number[..2] switch
    {
        "56" => "JUC",
        "80" => "ROE",
        _ => IsOnCodeMap && row!.Hints["tradeType"].Text is { } type ? type : StatedRegion,
    };

    private string? StatedRegion =>
        statements.Where(statement => statement is { Replaces: null, Text: not null }).SelectMany(statement => RegionsIn(statement.Text!))
            .Distinct(StringComparer.Ordinal).ToList() is [var only] ? only : null;

    private static IEnumerable<string> RegionsIn(string text)
    {
        if (RegionBehindSize().Match(text) is { Success: true } label) yield return label.Groups[1].Value.ToUpperInvariant();
        if (RestOfWorld().IsMatch(text)) yield return "ROW";
        if (RestOfEurope().IsMatch(text)) yield return "ROE";
    }

    /// <summary>Taken away when two releases have it.</summary>
    public string? Ean { get; set; } = row?.Ean ?? statements.Select(statement => statement.Ean).OfType<string>().Min(StringComparer.Ordinal);

    // A price list, too, can say since when a code is sold.
    private DateOnly? PriceListStart { get; } =
        row?.Hints["releaseDate"].Text is { } day ? DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
    private IEnumerable<DateOnly?> Starts => statements.Select(statement => statement.Started);
    private IEnumerable<DateOnly?> Stops => statements.Select(statement => statement.Stopped);

    private DateOnly? FirstStart => Starts.Min() ?? PriceListStart;
    public DateOnly? LastStart => Starts.Max() ?? PriceListStart;
    public DateOnly? FirstEvent => Starts.Concat(Stops).Append(PriceListStart).Min();
    public DateOnly? LastEvent => Starts.Concat(Stops).Append(PriceListStart).Max();

    /// <summary>It ended before it began. So it was sold before the register had it, and nobody says since when.</summary>
    public bool IsOlderThanRegister => Stops.Min() is { } stop && (FirstStart is not { } start || stop <= start);

    public DateOnly? Introduced => IsOlderThanRegister ? null : FirstStart;

    public DateOnly? Withdrawn => Stops.Max() is { } stop && (LastStart is not { } start || stop > start) ? stop : null;

    [GeneratedRegex(@"[0-9]\s*ML\s+(ROW|JUC)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex RegionBehindSize();
    [GeneratedRegex(@"\(\s*(?:UK\s*/\s*)?ROW\s*\)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex RestOfWorld();
    [GeneratedRegex(@"\(\s*(?:(?:R\s*/\s*O|N\s*/)\s*EUROPE|ROE)\s*\)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex RestOfEurope();
    [GeneratedRegex(@"\A[0-9]{2}\.[0-9]{2}\.[0-9]{4}\z", RegexOptions.CultureInvariant)] private static partial Regex Day();
}
