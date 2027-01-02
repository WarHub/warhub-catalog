using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary><c>paints/swatch-sources.yaml</c>, under the brand's slug: the charts and pictures its colours are read from.</summary>
public sealed record BrandCharts
{
    public required IReadOnlyList<Chart> Charts { get; init; }
    public UserAgent UaProfile { get; init; }
    /// <summary>Requests a second.</summary>
    public decimal Rps { get; init; } = 0.2m;

    /// <summary>The PDFs are large, so a site gets more time than elsewhere.</summary>
    [JsonIgnore]
    public Politeness Politeness => new() { UaProfile = UaProfile, Rps = Rps, TimeoutSeconds = 120 };
}

/// <summary>One chart. Its <c>type</c> says which record it is; without one it is a <see cref="PdfChart"/>.</summary>
[JsonConverter(typeof(Converter))]
public abstract record Chart
{
    /// <summary>Stands in the swatches read from it and in the names of the contact sheets.</summary>
    public required string Id { get; init; }
    public string? Type { get; init; }
    /// <summary>What it shows of a metal or a pearl is the paint and no drawing, as a look at its contact sheet showed, so that its run from shadow to light is read too.</summary>
    public bool ShowsSheen { get; init; }

    private sealed class Converter : JsonConverter<Chart>
    {
        public override Chart Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var ahead = reader;
            var kind = JsonElement.ParseValue(ref ahead).TryGetProperty("type", out var named) ? named.GetString() : null;
            return kind switch
            {
                null => Json.Part<PdfChart>(ref reader),
                "pdf-cells" => Json.Part<PdfCells>(ref reader),
                "grid-image" => Json.Part<GridImage>(ref reader),
                "item-image" => Json.Part<ItemImage>(ref reader),
                "stated" => Json.Part<StatedColours>(ref reader),
                "same-colour" => Json.Part<SameColours>(ref reader),
                "gw-tiles" => Json.Part<GwTiles>(ref reader),
                _ => throw new JsonException($"'{kind}' is no type of chart"),
            };
        }

        public override void Write(Utf8JsonWriter writer, Chart chart, JsonSerializerOptions options) => throw new NotSupportedException("people write this file");
    }
}

/// <summary>A page that prints a code or name beside each chip. Lengths are in points.</summary>
public sealed record PdfChart : Chart, IJsonOnDeserialized
{
    public required string Url { get; init; }
    /// <summary>A file in <c>data/paints/charts</c>, read in place of the address, because the maker has taken the chart from its site.</summary>
    public string? Copy { get; init; }
    /// <summary>Counted from 0.</summary>
    public IReadOnlyList<int> Pages { get; init; } = [0];
    /// <summary>A pattern for the whole word that labels a chip. Its group <c>code</c> is the code, where the chart prints more.</summary>
    public string? CodePattern { get; init; }
    /// <summary>The chips are labelled with the names of the paints of <see cref="Set"/>.</summary>
    public bool AnchorNames { get; init; }
    public string? Set { get; init; }
    public required LabelOffset Sample { get; init; }

    void IJsonOnDeserialized.OnDeserialized() => DataPattern.Check(CodePattern);
}

/// <summary>The chip, seen from the top left corner of its label. <paramref name="Inset"/> is the share cut off at each edge.</summary>
public sealed record LabelOffset(double Dx, double Dy, double Width, double Height, double Inset = 0.2);

/// <summary>A page drawn as a table, with the code printed to the left of each chip.</summary>
public sealed record PdfCells : Chart
{
    public required string Url { get; init; }
    public required IReadOnlyList<int> Pages { get; init; }
    public required ChipSize Chip { get; init; }
    /// <summary>By page, what stands before the bare numbers it prints.</summary>
    public required IReadOnlyDictionary<int, string> BarePrefix { get; init; }
    /// <summary>The colour of the label that covers a corner of new paints.</summary>
    public required string Badge { get; init; }
}

public sealed record ChipSize(double MinWidth, double MaxWidth, double MinHeight, double MaxHeight);

/// <summary>A picture of chips in rows and columns, in the order of the codes or names.</summary>
public sealed record GridImage : Chart
{
    public required string Url { get; init; }
    /// <summary>As in <see cref="PdfChart.Copy"/>.</summary>
    public string? Copy { get; init; }
    /// <summary>The chart is this page of a PDF, and the grid is in points.</summary>
    public int? Page { get; init; }
    public required Grid Grid { get; init; }
    public CellCodes? Codes { get; init; }
    public IReadOnlyList<string> Names { get; init; } = [];
    /// <summary>
    /// For a chart whose chips stand in no regular order: by code, the top left corner of the cell. The grid then says only how
    /// large a cell is.
    /// </summary>
    public IReadOnlyDictionary<string, Corner> Places { get; init; } = ReadOnlyDictionary<string, Corner>.Empty;
    /// <summary>Places in reading order, counted from 0, that show no paint.</summary>
    public IReadOnlyList<int> SkipCells { get; init; } = [];
    public string? Set { get; init; }
    public required Region Sample { get; init; }
    /// <summary>Each cell runs through so many tones, from left to right; of a paint whose hue shifts, the way that it changes most.</summary>
    public int? GradientStops { get; init; }
}

public sealed record Grid(double CellWidth, double CellHeight, int Cols = 1, int Rows = 1, double OriginX = 0, double OriginY = 0);

public sealed record Corner(double X, double Y);

/// <summary>Codes in the order of the cells: a list, or numbers from <paramref name="Start"/> on.</summary>
public sealed record CellCodes(string Prefix, IReadOnlyList<string>? List = null, int Start = 0, int Pad = 0, int? MaxCount = null);

/// <summary>A part of a picture, as shares of its width and height.</summary>
public sealed record Region(double X0 = 0.1, double Y0 = 0.1, double X1 = 0.9, double Y1 = 0.9);

/// <summary>One picture for each paint.</summary>
public sealed record ItemImage : Chart
{
    /// <summary>Where the pictures are, with the paint's name for <c>{name}</c>, the name with its capitals for <c>{Name}</c>, or its number for <c>{code}</c>.
    /// Left out: at the address that the catalog has for each.</summary>
    public string? UrlTemplate { get; init; }
    /// <summary>What the address of a picture has to begin with, so that a site that does not want us is never asked.</summary>
    public string? UrlPrefix { get; init; }
    /// <summary>By name, how the address spells it, or the whole address. With the template <c>{name}</c>, the address of each paint that is read.</summary>
    public IReadOnlyDictionary<string, string> Spellings { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    /// <summary>Where on the picture the colour is.</summary>
    public Region? Region { get; init; }
    /// <summary>Instead of <see cref="Region"/>, places where it may be. The first that shows an even surface is read.</summary>
    public IReadOnlyList<Region> Regions { get; init; } = [];
    public string? Set { get; init; }
    /// <summary>What the names of the sets begin with, for a chart of several.</summary>
    public string? SetPrefix { get; init; }
    /// <summary>The paints, by name where they have no code, whose pictures have the region: for a range photographed in more ways than one. Left out: all.</summary>
    public IReadOnlyList<string> OnlyCodes { get; init; } = [];
    /// <summary>Paints, by name where they have no code, whose picture shows another colour than theirs. It is on the sheet, but they do not get it.</summary>
    public IReadOnlyList<string> SkipCodes { get; init; } = [];
    /// <summary>Refuses a region that is as white as a studio's backdrop, because it missed the paint. Off where a paint may be that white.</summary>
    public bool RejectBackdrop { get; init; } = true;
    /// <summary>How uneven the surface may be, as the standard deviation of a channel: 60 when left out.</summary>
    public int? MaxSpread { get; init; }
    /// <summary>For pictures that are all too dark: what every channel is multiplied by. As much as brings them nearest to the known colours.</summary>
    public double Brightness { get; init; } = 1;
    /// <summary>For pictures that are all too bright: above 1, the middle tones get darker, and black and white stay. Found in the same way.</summary>
    public double Gamma { get; init; } = 1;
    /// <summary>The region shows the cap or the bottle and not the paint, so what is read there is an estimate.</summary>
    public bool IsEstimate { get; init; }
    /// <summary>For the paints whose hue shifts, and no other: so many hues are read, which lie side by side in an order.</summary>
    public int? GradientStops { get; init; }
}

/// <summary>No picture: the rows of a source state the colour as a number.</summary>
public sealed record StatedColours : Chart
{
    public required string Source { get; init; }
    /// <summary>Only the paints of these ranges, where the maker shows a stand-in for the others. Left out: all.</summary>
    public IReadOnlyList<string> Sets { get; init; } = [];
}

/// <summary>
/// No picture: nobody shows these paints, but the same maker shows the same colour elsewhere, as a primer that is called white and the
/// white of a range. What they get is an estimate, so it stands after the charts that show paint.
/// </summary>
public sealed record SameColours : Chart
{
    /// <summary>By the paint without a colour, the one whose colour it takes: each by its code, or as <c>Name|Range</c>.</summary>
    public required IReadOnlyDictionary<string, string> Colours { get; init; }
}

/// <summary>The tiles of Games Workshop's shop for the releases of the brand's roster, checked against colours we know before they fill one.</summary>
public sealed record GwTiles : Chart
{
    /// <summary>By set. One without is not read.</summary>
    public required IReadOnlyDictionary<string, TileLayout> Layouts { get; init; }
    /// <summary>By set, the sets whose known colours it is checked against.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> CalibrateWith { get; init; }
    public required Gate Gate { get; init; }
}

/// <summary>How near the known colours a set has to come. The first two are distances by CIEDE2000.</summary>
public sealed record Gate(decimal Median, decimal P90, int MinN);

/// <summary>How a tile shows its paint: one colour, a run of tones from left to right or from top to bottom, or an SVG drawing.</summary>
public enum TileLayout { Flat, Horizontal, Vertical, Svg }
