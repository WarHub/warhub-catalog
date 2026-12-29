using System.Collections.ObjectModel;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary><c>data/paints/swatches/&lt;brand&gt;.yaml</c>: the colours read, by paint.</summary>
public static class SwatchFiles
{
    private const string Header = """
        Written by `warhub swatches`. To retire a colour, delete its entry.
        Colours read from the makers' charts and pictures, by Name|Set|Code or release:<key>. The paint
        build takes one only where a paint has none, and paints/overrides.yaml wins over it. The sheets in
        data/review/swatches show each reading beside the colour that came out.
        A tile of Games Workshop's shop has a `hex` only where data/review/swatches/<brand>-gw-tiles-calibration.yaml
        says that such tiles can be trusted, and where no other colour is known.
        """;

    /// <summary>
    /// Adds the entries of earlier runs that this one did not make again. A colour once taken stands in the catalog, so a
    /// chart is only compared with it; without the entry the next build from the sources would lose it. An entry goes when
    /// its paint does.
    /// </summary>
    public static IReadOnlyDictionary<string, SwatchEntry> WithOlder(
        IReadOnlyDictionary<string, SwatchEntry> found, IReadOnlyDictionary<string, SwatchEntry> committed, IReadOnlyList<Paint> paints, IReadOnlyList<Release> releases)
    {
        var codes = paints.Select(paint => paint.ProductCode).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var known = paints.Select(paint => PaintKey.Of(paint).ToString())
            .Concat(releases.Where(release => release.Colourless != true).Select(release => TileColours.KeyOf(release).ToString()))
            .ToHashSet(StringComparer.Ordinal);
        var older = committed.Where(entry => !found.ContainsKey(entry.Key)
            && (known.Contains(entry.Key) || (PaintKey.Parse(entry.Key).Release is null && entry.Value.Code is { } code && codes.Contains(code))));
        return found.Concat(older).OrderBy(entry => entry.Key, StringComparer.Ordinal).ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
    }

    /// <summary>The colours of a file, each with its code and the file it was read from.</summary>
    public static IReadOnlyDictionary<string, SwatchEntry> ColoursOf(SwatchFile? file) => (file?.Colours ?? ReadOnlyDictionary<string, SwatchEntry>.Empty).ToDictionary(entry => entry.Key, entry =>
    {
        // A colour that names an address or a sum of its own was read from another file than its chart is now.
        var chart = entry.Value is { Source: null, SourceSha256: null } ? file!.Charts.GetValueOrDefault(entry.Value.Chart) : null;
        return entry.Value with
        {
            Code = entry.Value.Code ?? PaintKey.Parse(entry.Key).Code,
            Source = entry.Value.Source ?? chart?.Source,
            SourceSha256 = entry.Value.SourceSha256 ?? chart?.SourceSha256,
        };
    }, StringComparer.Ordinal);

    /// <summary>
    /// Of a chart that was read again in a newer file, the file of most of its colours stands with the chart, and the other with
    /// the colour. None stands with a chart of which a colour does not say where it is from: it would say so of that one too.
    /// </summary>
    public static void AddSwatches(this OutputFiles files, string brand, IReadOnlyDictionary<string, SwatchEntry> colours)
    {
        var unknown = colours.Values.Where(colour => colour is { Source: null, SourceSha256: null }).Select(colour => colour.Chart).ToHashSet(StringComparer.Ordinal);
        var charts = colours.Values.Where(colour => colour is { Source: not null, SourceSha256: not null } && !unknown.Contains(colour.Chart))
            .GroupBy(colour => colour.Chart, colour => new ChartFile(colour.Source!, colour.SourceSha256!), StringComparer.Ordinal).OrderBy(chart => chart.Key, StringComparer.Ordinal)
            .ToDictionary(chart => chart.Key, chart => chart.CountBy(file => file).OrderByDescending(file => file.Value).ThenBy(file => file.Key.SourceSha256, StringComparer.Ordinal).First().Key, StringComparer.Ordinal);
        var lines = colours.ToDictionary(entry => entry.Key, entry =>
        {
            var line = entry.Value with
            {
                Code = entry.Value.Code == PaintKey.Parse(entry.Key).Code ? null : entry.Value.Code,
                Confidence = entry.Value.Confidence is Confidence.High ? null : entry.Value.Confidence,
            };
            return charts.GetValueOrDefault(line.Chart) == new ChartFile(line.Source ?? "", line.SourceSha256 ?? "") ? line with { Source = null, SourceSha256 = null } : line;
        }, StringComparer.Ordinal);
        files.Yaml($"{DataFolder.SwatchesFolder}/{brand}.yaml", new Dictionary<string, SwatchFile>(StringComparer.Ordinal) { [brand] = new() { Charts = charts, Colours = lines } }, Header, dense: true);
    }
}
