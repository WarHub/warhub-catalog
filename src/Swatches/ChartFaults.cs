using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>What is wrong with the charts that people have written down, beyond what their records refuse.</summary>
public static class ChartFaults
{
    /// <param name="wanted">The brands that a run was asked for.</param>
    public static IReadOnlyList<Problem> Of(IReadOnlyDictionary<string, BrandCharts> sources, IReadOnlyList<string> wanted) =>
    [
        .. wanted.Where(brand => !sources.ContainsKey(brand)).Select(brand => $"{brand} has no charts")
            .Concat(from brand in sources from chart in brand.Value.Charts from fault in Of(chart) select $"{brand.Key}/{chart.Id}: {fault}")
            .Select(message => new Problem("data/paints/swatch-sources.yaml", null, message)),
    ];

    private static IEnumerable<string> Of(Chart chart) => chart switch
    {
        PdfChart { AnchorNames: true, Set: null } or GridImage { Codes: null, Places.Count: 0, Set: null } => ["a chart that prints names needs a set, because two ranges may share a name"],
        GridImage { Codes: { List: null, MaxCount: null } } => ["codes need a list or a maxCount"],
        PdfChart { AnchorNames: false, CodePattern: null } => ["needs codePattern or anchorNames"],
        ItemImage { Brightness: not > 0 } or ItemImage { Gamma: not > 0 } => ["brightness and gamma are above 0, because 0 makes every paint black or white"],
        GwTiles tiles => Calibration.FindFaults(tiles),
        _ => [],
    };
}
