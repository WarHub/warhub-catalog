using System.Collections.ObjectModel;

namespace WarHub.Catalog.Core;

/// <summary><c>paints/swatches/&lt;slug&gt;.yaml</c>, under the brand's slug: the colours read off its maker's charts and pictures.</summary>
public sealed record SwatchFile
{
    /// <summary>By the id of a chart that shows many paints, the file that was read.</summary>
    public IReadOnlyDictionary<string, ChartFile> Charts { get; init; } = ReadOnlyDictionary<string, ChartFile>.Empty;
    /// <summary>By the text of a <see cref="PaintKey"/>.</summary>
    public required IReadOnlyDictionary<string, SwatchEntry> Colours { get; init; }
}

public sealed record ChartFile(string Source, string SourceSha256);

/// <summary>A colour read off a maker's chart or picture, or stated by somebody.</summary>
public sealed record SwatchEntry
{
    /// <summary>Left out where the reading may not fill the paint's colour.</summary>
    public string? Hex { get; init; }
    /// <summary>Left out where the key has it.</summary>
    public string? Code { get; init; }
    /// <summary>The kind of chart it was read from; for tiles of Games Workshop, <c>gw-tile</c> or <c>svg-fill</c>; <c>stated-by-shop</c> or <c>stated-by-community</c> for the word of others than the maker.</summary>
    public required string Method { get; init; }
    /// <summary>The id of the chart in <c>swatch-sources.yaml</c>.</summary>
    public required string Chart { get; init; }
    /// <summary>With <see cref="ImageUrl"/>, only for tiles.</summary>
    public TileLayout? Layout { get; init; }
    public string? ImageUrl { get; init; }
    /// <summary>
    /// The address it was read at. Left out where <see cref="SwatchFile.Charts"/> says it, as is the sum, and for the paint's own
    /// picture; where the colour is stated, the chart's <c>source</c> has the row.
    /// </summary>
    public string? Source { get; init; }
    public string? SourceSha256 { get; init; }
    public int? Page { get; init; }
    /// <summary>Left out where it is high, and for a tile, which is judged with its set.</summary>
    public Confidence? Confidence { get; init; }
    /// <summary>The colour measured on a tile.</summary>
    public string? Sample { get; init; }
    /// <summary>Where on a gradient it was measured.</summary>
    public decimal? Position { get; init; }
    public Gradient? Gradient { get; init; }
    /// <summary>False: the picture of this metal or pearl was read, and shows no sheen, or none that has the paint's colour in it. It is not asked for again.</summary>
    public bool? HasSheen { get; init; }
}
