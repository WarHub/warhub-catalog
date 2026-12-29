using System.Security.Cryptography;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>A release's tile, measured now or by an earlier run.</summary>
/// <param name="IsNew">Measured now.</param>
public sealed record Tile(Release Release, TileMeasurement Shown, string ImageUrl, string? Sha256, bool IsNew);

/// <summary>Colours from the tiles of Games Workshop's shop: measured, checked against the colours we know, and kept with the measurement.</summary>
internal static class TileColours
{
    public static PaintKey KeyOf(Release release) => new("", "", null, release.ReleaseKey);

    public static async Task Read(BrandReading brand, GwTiles chart, bool refetch, CancellationToken stop)
    {
        var roster = brand.Data.Rosters.GetValueOrDefault(brand.Slug) ?? throw new InvalidDataException($"there is no data/{DataFolder.RostersFolder}/{brand.Slug}.yaml");
        var releases = roster.Releases;
        var measurable = releases.Where(release => release.Colourless != true && chart.Layouts.ContainsKey(release.Set)).ToList();

        var tiles = new List<Tile>();
        var unusable = new List<string>();
        var withoutImage = 0;
        foreach (var release in measurable)
        {
            var (tile, fault) = await Measure(brand, chart, release, refetch, stop);
            if (tile is not null) tiles.Add(tile);
            if (fault is not null) unusable.Add($"{release.ReleaseKey}: {fault}");
            else if (tile is null) withoutImage++;
        }

        var sets = TileJudgement.Of(chart, tiles, new KnownColours(brand.Data.Brands, brand.Slug), brand.Committed);
        foreach (var judged in sets.SelectMany(set => set.Tiles)) brand.Add(KeyOf(judged.Tile.Release), EntryOf(chart, judged));
        foreach (var set in sets)
        {
            brand.Log($"/{chart.Id}/{set.Name}: {set.Summary}");
            if (set.Tiles.Any(judged => judged.Tile.IsNew)) brand.AddSheet(chart, ContactSheet.OfTiles(set.Tiles, (double)chart.Gate.P90), $"-{Slug.Paint(set.Name)}");
        }
        foreach (var line in unusable) brand.Refuse(chart, line);
        brand.AddReport(chart, CalibrationReport.Of(brand.Slug, chart, releases, withoutImage, sets, unusable));
        brand.Log($"/{chart.Id}: {releases.Count} releases, {tiles.Count} measured, {tiles.Count(tile => tile.IsNew)} of them now, {unusable.Count} not usable");
    }

    /// <summary>
    /// Asks for a tile only when it was never measured, or under another layout or at another address than now. One that
    /// cannot be had or read keeps the earlier measurement: one bad night must not erase a colour.
    /// </summary>
    private static async Task<(Tile?, string? Fault)> Measure(BrandReading brand, GwTiles chart, Release release, bool refetch, CancellationToken stop)
    {
        var layout = chart.Layouts[release.Set];
        var earlier = Earlier(release, brand.Committed.GetValueOrDefault(KeyOf(release).ToString()));
        if (release.ImageUrl is not { } url) return (earlier, null);
        if (!refetch && earlier is not null && earlier.ImageUrl == url && (earlier.Shown.Layout == layout || earlier.Shown.Layout == TileLayout.Svg)) return (earlier, null);
        if (brand.Downloads.AreOff) return (earlier, $"not fetched (--offline) {url}");
        try
        {
            var file = await brand.Downloads.Get(url, stop);
            return (new Tile(release, GwTile.Measure(file, layout), url, Convert.ToHexStringLower(SHA256.HashData(file)), IsNew: true), null);
        }
        catch (FetchException error)
        {
            return (earlier, $"tile unavailable ({error.Message})");
        }
        catch (InvalidDataException error)
        {
            return (earlier, $"tile refused -- {error.Message} ({url})");
        }
    }

    private static Tile? Earlier(Release release, SwatchEntry? entry)
    {
        if (entry is null) return null;
        var layout = entry.Layout!.Value;
        var stops = entry.Gradient?.Stops ?? [];
        // The sample of a gradient depends on the calibration, so it is computed again.
        return new Tile(release, new TileMeasurement(layout, stops.Count > 0 ? null : Rgb.Parse(entry.Sample!), stops, null), entry.ImageUrl!, entry.SourceSha256, IsNew: false);
    }

    private static SwatchEntry EntryOf(GwTiles chart, JudgedTile judged)
    {
        var tile = judged.Tile;
        return new SwatchEntry
        {
            Hex = judged.Hex?.Hex,
            Code = CodeOf(tile.Release),
            Method = judged.Method,
            Chart = chart.Id,
            Layout = tile.Shown.Layout,
            ImageUrl = tile.ImageUrl,
            SourceSha256 = tile.Sha256,
            Sample = judged.Sample?.Hex,
            Position = judged.Position,
            Gradient = tile.Shown.Stops.Count == 0 ? null : new Gradient(tile.Shown.Layout == TileLayout.Vertical ? Axis.Vertical : Axis.Horizontal, Shows.Thickness, tile.Shown.Stops),
        };
    }

    /// <summary>The article number under which it is sold now, else the last one.</summary>
    public static string CodeOf(Release release) =>
        release.Skus.Where(sku => sku.Listed == true).Select(sku => sku.Code).Order(StringComparer.Ordinal).FirstOrDefault() ?? release.ProductCode!; // what has a picture has a code
}
