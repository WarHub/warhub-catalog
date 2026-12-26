using System.Globalization;
using System.Text.RegularExpressions;

namespace WarHub.Catalog.Products;

/// <summary>
/// The size of a pot in the titles under which shops sell it: "Gloss Varnish 17ml". Two titles with different sizes give
/// none, and <paramref name="Disagree"/>.
/// </summary>
internal readonly partial record struct TitleSize(int? VolumeMl = null, int? WeightG = null, bool Disagree = false)
{
    public static TitleSize Of(IReadOnlyList<string> titles)
    {
        // "Paint Rack (Large Pots 30ml)" says what fits in it, and so what the number means in every other title of the product.
        if (titles.Any(title => HoldsPaint().IsMatch(title))) return default;
        var sizes = titles.Select(title => (Title: title, Volume: Volume(title), Weight: Weight(title))).Where(size => size.Volume is not null || size.Weight is not null).ToList();
        // "16 x 18 ml" is not one pot.
        if (sizes.Any(size => CountsPieces().IsMatch(size.Title))) return default;
        var volumes = sizes.Select(size => size.Volume).OfType<int>().Distinct().ToList();
        var weights = sizes.Select(size => size.Weight).OfType<int>().Distinct().ToList();
        return volumes.Count > 1 || weights.Count > 1 ? new(Disagree: true)
            : new(volumes is [var volume] ? volume : null, weights is [var weight] ? weight : null);
    }

    // Two figures in one title are a range.
    private static int? Volume(string title) =>
        Millilitres().Matches(title).Select(Figure).Where(volume => volume > 0).Distinct().ToList() is [var only] ? only : null;

    // The grams of paper say how heavy the stock is.
    private static int? Weight(string title) =>
        Paper().IsMatch(title) ? null : Grams().Match(title) is { Success: true } match && Figure(match) is > 0 and var weight ? weight : null;

    private static int Figure(Match match) => int.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture);

    // Not the "500" of "1.500 ml".
    [GeneratedRegex(@"(?<![\p{L}\p{N}_.,])([0-9]{1,6})\s*ml\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Millilitres();

    // Only at the end or before a closing bracket, and one letter only as a small g: "Bf 109G" is an aeroplane.
    [GeneratedRegex(@"(?<![A-Za-z0-9])([0-9]{1,6})\s*(?:g|(?i:gr|gram|grams))(?=\s*(?:\z|[)\]}]))", RegexOptions.CultureInvariant)] private static partial Regex Grams();

    [GeneratedRegex(@"\b(?:papers?|sheets?)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Paper();

    [GeneratedRegex(@"[0-9]\s*[x×](?![a-z])|(?<![a-z])[x×]\s*[0-9]|\b[0-9]+\s*(?:colou?rs?|paints?|tubes?|bottles?|units?|pieces?|pcs)\b|\b(?:sets?|packs?)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CountsPieces();

    [GeneratedRegex(@"\b(?:racks?|organi[sz]ers?|pipettes?|dispensers?|empty|bottles|jars|pots|cups?|syringes?|holders?|stands?|cases?|displays?|capacity)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex HoldsPaint();
}
