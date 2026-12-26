using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary><c>data/paints/swatches/&lt;brand&gt;.yaml</c>: the colours read, by paint.</summary>
public static class SwatchFiles
{
    public const string Header = """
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
}
