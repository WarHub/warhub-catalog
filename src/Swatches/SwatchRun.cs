using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <param name="Connect">The way to the sites of a brand. Null for a run that asks nobody.</param>
public sealed record SwatchSettings(Func<string, HttpMessageHandler>? Connect)
{
    /// <summary>By slug; none means every brand that has charts.</summary>
    public IReadOnlyList<string> Brands { get; init; } = [];
    /// <summary>Measures the tiles of Games Workshop's shop again, also those that have not changed.</summary>
    public bool Refetch { get; init; }
    public TimeSpan? TimeLimit { get; init; }
    public bool Waits { get; init; } = true;
}

/// <summary>Reads the charts of each brand and writes the colours that they give to paints without one.</summary>
public static class SwatchRun
{
    private const int Done = 0, Failed = 1, CutShort = 3;

    /// <summary>Returns the exit code. Each brand is written when it is read, and a brand that fails is not written at all.</summary>
    public static async Task<int> Run(DataFolder data, SwatchSettings settings, TimeProvider time, TextWriter log, CancellationToken stop)
    {
        DataException.ThrowIfAny(ChartFaults.Of(data.SwatchSources, settings.Brands));
        var began = time.GetTimestamp();
        var results = new List<int>();
        foreach (var (slug, charts) in data.SwatchSources)
        {
            if (settings.Brands.Count > 0 && !settings.Brands.Contains(slug, StringComparer.Ordinal)) continue;
            using var site = settings.Connect is { } connect
                ? SiteClient.For(connect(slug), time, "", charts.Politeness, settings.TimeLimit - time.GetElapsedTime(began), settings.Waits)
                : null;
            results.Add(await ReadBrand(new BrandReading(slug, data, new Downloads(site), log), charts.Charts, settings.Refetch, stop));
        }
        return results.Contains(Failed) ? Failed : results.Contains(CutShort) ? CutShort : Done;
    }

    private static async Task<int> ReadBrand(BrandReading brand, IReadOnlyList<Chart> charts, bool refetch, CancellationToken stop)
    {
        foreach (var chart in charts)
            try
            {
                await ReadChart(brand, chart, refetch, stop);
            }
            catch (Exception error) when (error is FetchException or InvalidDataException)
            {
                brand.Log($"/{chart.Id}: {error.Message}; nothing is written for this brand");
                return brand.Downloads.WereCutShort ? CutShort : Failed;
            }
        brand.Save();
        return brand.Downloads.WereCutShort ? CutShort : Done;
    }

    private static Task ReadChart(BrandReading brand, Chart chart, bool refetch, CancellationToken stop)
    {
        switch (chart)
        {
            case StatedColours stated:
                ChartColours.TakeStated(brand, stated);
                return Task.CompletedTask;
            case SameColours same:
                ChartColours.TakeSame(brand, same);
                return Task.CompletedTask;
            case GwTiles tiles:
                return TileColours.Read(brand, tiles, refetch, stop);
            case var _ when ChartColours.CopyOf(chart) is null && brand.Downloads.AreOff:
                brand.Log($"/{chart.Id}: left out, because it needs the network");
                return Task.CompletedTask;
            case ItemImage pictures:
                return PictureColours.Read(brand, pictures, stop);
            default:
                return ChartColours.Read(brand, chart, stop);
        }
    }
}
