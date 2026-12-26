using System.Collections.ObjectModel;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>
/// <c>data/review/swatches/&lt;brand&gt;-gw-tiles-calibration.yaml</c>: whether the tiles of each set can be trusted, for a person
/// to judge. It says what the measurements say and never what this run did, or it would change every week.
/// </summary>
public sealed record CalibrationReport
{
    public const string Header = """
        Written by `warhub swatches`.
        How far the colours measured on Games Workshop's tiles lie from the colours known otherwise (CIEDE2000), by
        set: the number of tiles compared, median, p90 (nine of ten are no further away) and max of the sets that it is
        `calibratedOn`; `own` is its own part of them. For gradients, `position` is where along the tile the
        colour is taken, chosen from `curve`. Below stands each release, the worst first.
        """;

    public required string Brand { get; init; }
    public required string Chart { get; init; }
    public required Gate Gate { get; init; }
    public required int Releases { get; init; }
    public required int Measured { get; init; }
    public required int Colourless { get; init; }
    public required int WithoutImage { get; init; }
    public required IReadOnlyDictionary<string, SetReport> Sets { get; init; }
    /// <summary>Sets without a layout, with the number of their releases.</summary>
    public IReadOnlyDictionary<string, int> UnconfiguredSets { get; init; } = ReadOnlyDictionary<string, int>.Empty;
    public IReadOnlyList<string> Unusable { get; init; } = [];

    public static CalibrationReport Of(
        string brand, GwTiles chart, IReadOnlyList<Release> releases, int withoutImage, IReadOnlyList<TileSet> sets, IReadOnlyList<string> unusable) => new()
    {
        Brand = brand,
        Chart = chart.Id,
        Gate = chart.Gate,
        Releases = releases.Count,
        Measured = sets.Sum(set => set.Tiles.Count),
        Colourless = releases.Count(release => release.Colourless == true && chart.Layouts.ContainsKey(release.Set)),
        WithoutImage = withoutImage,
        Sets = sets.ToDictionary(set => set.Name, SetReport.Of, StringComparer.Ordinal),
        UnconfiguredSets = releases.Where(release => !chart.Layouts.ContainsKey(release.Set)).CountBy(release => release.Set, StringComparer.Ordinal)
            .OrderBy(set => set.Key, StringComparer.Ordinal).ToDictionary(set => set.Key, set => set.Value, StringComparer.Ordinal),
        Unusable = unusable,
    };
}

public sealed record SetReport
{
    public required TileLayout Layout { get; init; }
    public required IReadOnlyList<string> CalibratedOn { get; init; }
    public required int Tiles { get; init; }
    public required int N { get; init; }
    public decimal? Median { get; init; }
    public decimal? P90 { get; init; }
    public decimal? Max { get; init; }
    public decimal? Position { get; init; }
    public OwnReport? Own { get; init; }
    public required bool Passed { get; init; }
    public string? Reason { get; init; }
    public required int HexFilled { get; init; }
    public IReadOnlyList<CurvePoint> Curve { get; init; } = [];
    public required IReadOnlyList<TileReport> Rows { get; init; }

    public static SetReport Of(TileSet set)
    {
        var all = OwnReport.Of(set.Fit.Differences);
        return new()
        {
            Layout = set.Layout,
            CalibratedOn = set.Group,
            Tiles = set.Tiles.Count,
            N = all.N,
            Median = all.Median,
            P90 = all.P90,
            Max = all.Max,
            Position = set.Fit.Position,
            Own = set.Group.Count > 1 || set.Group[0] != set.Name ? OwnReport.Of(set.Own) : null,
            Passed = set.Refusal is null,
            Reason = set.Refusal,
            HexFilled = set.Filled,
            Curve = [.. set.Fit.Curve.Select(point => new CurvePoint(point.Position, Rounded(point.Differences.Median), Rounded(point.Differences.P90)))],
            Rows = [.. set.Tiles.Select(TileReport.Of)],
        };
    }

    internal static decimal Rounded(double value) => Math.Round((decimal)value, 2);
}

public sealed record OwnReport(int N, decimal? Median, decimal? P90, decimal? Max)
{
    public static OwnReport Of(Differences differences) => differences.N == 0
        ? new(0, null, null, null)
        : new(differences.N, SetReport.Rounded(differences.Median), SetReport.Rounded(differences.P90), SetReport.Rounded(differences.Max));
}

public sealed record CurvePoint(decimal Pos, decimal Median, decimal P90);

public sealed record TileReport
{
    public required string ReleaseKey { get; init; }
    public required string Name { get; init; }
    public required string Code { get; init; }
    public required string Method { get; init; }
    public string? Sample { get; init; }
    public string? Reference { get; init; }
    public string? ReferenceFrom { get; init; }
    public decimal? DE00 { get; init; }
    /// <summary>What became of the measurement, in words.</summary>
    public required string Hex { get; init; }

    public static TileReport Of(JudgedTile judged) => new()
    {
        ReleaseKey = judged.Tile.Release.ReleaseKey,
        Name = judged.Tile.Release.Name,
        Code = TileColours.CodeOf(judged.Tile.Release),
        Method = judged.Method,
        Sample = judged.Sample?.Hex,
        Reference = judged.Known?.Colour.Hex,
        ReferenceFrom = judged.Known is { } known ? $"{known.From}{BasisOf(known)}{(known.IsOurs ? " (own fill: not a reference)" : "")}" : null,
        DE00 = judged.DeltaE is { } difference ? SetReport.Rounded(difference) : null,
        Hex = judged.Fate,
    };

    private static string BasisOf(KnownColour known) => known.Basis is { } basis ? $", hexBasis {Json.WordOf(basis)}" : "";
}
