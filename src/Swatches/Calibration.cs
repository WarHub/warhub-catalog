using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>How far measurements lie from the known colours of the same paints (CIEDE2000).</summary>
/// <param name="P90">Nine of ten lie no further away.</param>
public sealed record Differences(int N, double Median, double P90, double Max)
{
    public static Differences Of(IEnumerable<double> differences)
    {
        var sorted = differences.Order().ToList();
        var n = sorted.Count;
        return n == 0 ? new(0, 0, 0, 0) : new(n, (sorted[(n - 1) / 2] + sorted[n / 2]) / 2, sorted[(int)Math.Ceiling(0.9 * n) - 1], sorted[^1]);
    }
}

/// <summary>How well a group of sets agrees with its known colours.</summary>
/// <param name="Position">For gradients, where along the tile their one colour is read; null when no pair says it.</param>
/// <param name="Curve">For gradients, the differences at every position.</param>
public sealed record CalibrationFit(Differences Differences, decimal? Position, IReadOnlyList<(decimal Position, Differences Differences)> Curve);

/// <summary>
/// Decides whether the tiles of a set can be trusted. A measured colour is only as good as the shop's drawing of the paint, so it
/// counts only when the same way of measuring gives the known colours of other paints.
/// </summary>
public static class Calibration
{
    /// <summary>The sets whose pairs calibrate this one. All SVG sets do it together: one way of reading serves them all.</summary>
    public static IReadOnlyList<string> GroupOf(GwTiles chart, string set) => chart.Layouts[set] == TileLayout.Svg
        ? [.. chart.Layouts.Keys.Where(name => chart.Layouts[name] == TileLayout.Svg).Order(StringComparer.Ordinal)]
        : chart.CalibrateWith.GetValueOrDefault(set) ?? [set];

    /// <summary>What is wrong with the chart's groups. A position on a horizontal tile means nothing on a vertical one.</summary>
    public static IEnumerable<string> FindFaults(GwTiles chart)
    {
        foreach (var (set, group) in chart.CalibrateWith)
        {
            var unknown = group.Prepend(set).Where(name => !chart.Layouts.ContainsKey(name)).ToList();
            if (group.Count == 0) yield return $"calibrateWith: {set} names no set";
            else if (unknown.Count > 0) yield return $"calibrateWith: {set} names sets without a layout: {string.Join(", ", unknown)}";
            else if (group.Prepend(set).Select(name => chart.Layouts[name]).Distinct().Count() > 1) yield return $"calibrateWith: {set} mixes layouts";
            else if (chart.Layouts[set] == TileLayout.Svg) yield return $"calibrateWith: {set} is an svg set, and those calibrate together";
        }
    }

    /// <summary>
    /// How near the measurements come to the known colours. A gradient is read at the one position where most tiles come
    /// nearest. That is computed from the stored stops, not from the picture, so a run without a network finds the same one.
    /// </summary>
    public static CalibrationFit Fit(TileLayout layout, IReadOnlyCollection<(TileMeasurement Shown, Rgb Known)> pairs)
    {
        if (pairs.Count == 0 || layout is TileLayout.Flat or TileLayout.Svg) return new(DifferencesAt(null, pairs), null, []);
        var curve = GwTile.Positions.Select(position => (Position: position, Differences: DifferencesAt(position, pairs))).ToList();
        var best = curve.MinBy(point => (point.Differences.Median, point.Differences.P90));
        return new(best.Differences, best.Position, curve);
    }

    public static Differences DifferencesAt(decimal? position, IEnumerable<(TileMeasurement Shown, Rgb Known)> pairs) =>
        Differences.Of(pairs.Select(pair => pair.Shown.ColourAt(position)!.Value.DeltaE(pair.Known)));

    /// <summary>Null when the gate lets the measurements through, else the first limit they miss.</summary>
    public static string? Refusal(Differences differences, Gate gate) =>
        differences.N < gate.MinN ? string.Create(CultureInfo.InvariantCulture, $"n={differences.N} < {gate.MinN}")
        : differences.Median > (double)gate.Median ? string.Create(CultureInfo.InvariantCulture, $"median {differences.Median:F2} > {gate.Median}")
        : differences.P90 > (double)gate.P90 ? string.Create(CultureInfo.InvariantCulture, $"p90 {differences.P90:F2} > {gate.P90}")
        : null;
}
