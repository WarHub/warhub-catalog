using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>What becomes of a tile's measurement.</summary>
/// <param name="Sample">The tile's one colour; for a gradient, the one at the calibrated position.</param>
/// <param name="Hex">The colour that the paint may take. Null when it may take none.</param>
/// <param name="Fate">The same decision in words.</param>
public sealed record JudgedTile(Tile Tile, KnownColour? Known, Rgb? Sample, decimal? Position, Rgb? Hex, string Fate)
{
    public string Method => Tile.Shown.Layout == TileLayout.Svg ? "svg-fill" : "gw-tile";

    public double? DeltaE => Sample is { } sample && Known is { } known ? sample.DeltaE(known.Colour) : null;
}

/// <summary>The tiles of one set, the worst first.</summary>
/// <param name="Group">The sets whose known colours it was checked against.</param>
/// <param name="Own">How far the set's own tiles lie from their known colours, measured as the group.</param>
/// <param name="Refusal">Why its measurements may not become colours; null when they may.</param>
public sealed record TileSet(string Name, TileLayout Layout, IReadOnlyList<string> Group, CalibrationFit Fit, Differences Own, string? Refusal, IReadOnlyList<JudgedTile> Tiles)
{
    public int Filled => Tiles.Count(tile => tile.Hex is not null);

    public string Summary => string.Create(CultureInfo.InvariantCulture,
        $"{Tiles.Count} tiles, checked by {Fit.Differences.N}: {(Refusal is null ? "may be used" : $"not used, {Refusal}")}; {Filled} colours");
}

/// <summary>Decides which measured tiles give a paint its colour.</summary>
public static class TileJudgement
{
    public static IReadOnlyList<TileSet> Of(GwTiles chart, IReadOnlyList<Tile> tiles, KnownColours colours, IReadOnlyDictionary<string, SwatchEntry> committed)
    {
        var known = tiles.ToDictionary(tile => tile, tile => colours.Of(tile.Release));
        // A measurement from before the set's layout was corrected says nothing about how tiles are measured now.
        var pairs = tiles.Where(tile => known[tile] is { IsOurs: false } && FitsLayout(chart, tile))
            .ToLookup(tile => tile.Release.Set, tile => (tile.Shown, known[tile]!.Colour), StringComparer.Ordinal);

        return [.. tiles.GroupBy(tile => tile.Release.Set, StringComparer.Ordinal).OrderBy(set => set.Key, StringComparer.Ordinal).Select(set =>
        {
            var (layout, group) = (chart.Layouts[set.Key], Calibration.GroupOf(chart, set.Key));
            var fit = Calibration.Fit(layout, [.. group.SelectMany(name => pairs[name])]);
            var refusal = Calibration.Refusal(fit.Differences, chart.Gate);
            SwatchEntry? Earlier(Tile tile) => committed.GetValueOrDefault(TileColours.KeyOf(tile.Release).ToString());
            var judged = set.Select(tile => Judge(tile, FitsLayout(chart, tile), layout, fit.Position, refusal, known[tile], Earlier(tile)))
                .OrderByDescending(tile => tile.DeltaE ?? -1);
            return new TileSet(set.Key, layout, group, fit, Calibration.DifferencesAt(fit.Position, pairs[set.Key]), refusal, [.. judged]);
        })];
    }

    private static bool FitsLayout(GwTiles chart, Tile tile) => tile.Shown.Layout == chart.Layouts[tile.Release.Set];

    /// <summary>
    /// A colour once given does not move when the tile is measured again, but gives way to one that somebody else states.
    /// Without either, the measurement is taken if its set may be trusted.
    /// </summary>
    private static JudgedTile Judge(Tile tile, bool fits, TileLayout layout, decimal? position, string? refusal, KnownColour? known, SwatchEntry? earlier)
    {
        var isGradient = tile.Shown.Stops.Count > 0;
        var sample = isGradient && !fits ? null : tile.Shown.ColourAt(position);
        JudgedTile Fate(Rgb? hex, string words) => new(tile, known, sample, isGradient && sample is not null ? position : null, hex, words);

        if (known is { IsOurs: false }) return Fate(null, $"not filled: reference hex present ({known.From})");
        if (earlier?.Hex is { } given) return Fate(Rgb.Parse(given), "filled");
        if (known is not null) return Fate(null, $"not filled: the archive already holds our earlier fill ({known.From})");
        if (!fits) return Fate(null, $"not filled: measured as {Json.WordOf(tile.Shown.Layout)}, set layout is {Json.WordOf(layout)}");
        if (refusal is not null) return Fate(null, $"not filled: calibration fails ({refusal})");
        return Fate(sample, "filled");
    }
}
