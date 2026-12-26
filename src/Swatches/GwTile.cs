using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>What a tile shows: one colour, or for a gradient its stops.</summary>
/// <param name="Layout">What it was read as. An SVG drawing is read as one whatever layout its set has.</param>
/// <param name="Thumbnail">For the contact sheet; a drawing has none.</param>
public sealed record TileMeasurement(TileLayout Layout, Rgb? Colour, IReadOnlyList<GradientStop> Stops, RgbImage? Thumbnail)
{
    /// <summary>The one colour, or the gradient's at the position; null when a gradient has no position.</summary>
    public Rgb? ColourAt(decimal? position) => Stops.Count == 0 ? Colour : position is { } place ? Gradients.ColourAt(Stops, place) : null;
}

/// <summary>
/// Reads a tile of Games Workshop's shop: a rounded square of the paint's colour with a dark outline on white, a pot drawn in its
/// bottom right corner, and on some a "16+" in the bottom left one. Anything else is refused with an <see cref="InvalidDataException"/>.
/// </summary>
public static class GwTile
{
    private const double Aspect = 1840 / 1900.0; // the size of every tile seen
    private const int MaxPixels = 16 * 1840 * 1900; // four times that each way; decoding more would take hundreds of megabytes
    private const int ThumbnailWidth = 52;

    // Fractions of the tile. All stay clear of the pot (right of 0.78 and below 0.72) and of the 16+ (left of 0.15, below 0.90).
    private static readonly Region Core = new(0.08, 0.08, 0.72, 0.68);
    private static readonly (double From, double To) AcrossHorizontal = (0.08, 0.60);
    private static readonly (double From, double To) AcrossVertical = (0.17, 0.70);
    private const double HalfStrip = 0.01;

    // Read under its own layout, a tile spreads at most 1.7 and a gradient moves at least 29. Read under another, a gradient
    // spreads at least 10.8 as a flat tile or moves at most 1.9.
    private const double MaxSpread = 6;
    private const double MinMove = 3; // CIEDE2000; low, so that a pale gradient passes

    /// <summary>The places along a gradient that are measured and calibrated: 0.02, 0.04 and so on to 0.98.</summary>
    public static IReadOnlyList<decimal> Positions { get; } = [.. Enumerable.Range(1, 49).Select(i => i / 50m)];

    public static TileMeasurement Measure(byte[] file, TileLayout layout)
    {
        if (SvgTile.IsSvg(file)) return new TileMeasurement(TileLayout.Svg, SvgTile.ReadFill(file), [], null);
        if (layout == TileLayout.Svg) throw Refused($"set layout is svg but the tile is a raster");

        var image = RgbImage.Decode(file, MaxPixels);
        var tile = image.Crop(FindTile(image));
        tile = tile.ShrinkBy(Math.Max(1, tile.Width / 430)); // a strip is then still 8 pixels wide, and JPEG noise is averaged out
        var thumbnail = image.ShrinkBy(Math.Max(1, image.Width / ThumbnailWidth));
        return layout == TileLayout.Flat
            ? new TileMeasurement(layout, ReadFlat(tile), [], thumbnail)
            : new TileMeasurement(layout, null, ReadGradient(tile, layout), thumbnail);
    }

    /// <summary>The tile with its outline. The outline is what makes a white paint's tile measurable; where it lies shows that the template is the known one.</summary>
    private static PixelBox FindTile(RgbImage image)
    {
        const int minWidth = 200;
        const double aspectTolerance = 0.02, edgeTolerance = 0.012;
        const int white = 243; // the margin's JPEG noise stays above it
        const int outlineContrast = 48; // the outline differs by more than 200 from white, JPEG noise by 6

        var (width, height) = (image.Width, image.Height);
        if (width < minWidth) throw Refused($"image too small ({width}x{height})");
        if (Math.Abs((double)width / height / Aspect - 1) > aspectTolerance) throw Refused($"not a GW tile (aspect {width}x{height})");
        var margin = image.CornerColour(Math.Max(2, Math.Min(width, height) / 100));
        if (Math.Min(margin.Red, Math.Min(margin.Green, margin.Blue)) < white) throw Refused($"not a GW tile (margin {margin.Hex} is not white)");

        // Three lines a side, away from the pot, the 16+ and the round corners.
        int[] rows = [Share(height, 0.35), Share(height, 0.50), Share(height, 0.65)];
        int[] columns = [Share(width, 0.25), Share(width, 0.40), Share(width, 0.55)];
        var fromLeft = Enumerable.Range(0, width / 2);
        var fromTop = Enumerable.Range(0, height / 2);
        var box = new PixelBox(
            Edge("left", rows, y => fromLeft.Where(x => IsDrawn(x, y))),
            Edge("top", columns, x => fromTop.Where(y => IsDrawn(x, y))),
            Edge("right", rows, y => fromLeft.Select(x => width - 1 - x).Where(x => IsDrawn(x, y))) + 1,
            Edge("bottom", columns, x => fromTop.Select(y => height - 1 - y).Where(y => IsDrawn(x, y))) + 1);

        double[] edges = [(double)box.Left / width, (double)box.Top / height, (double)box.Right / width, (double)box.Bottom / height];
        double[] template = [0.032, 0.031, 0.968, 0.968];
        if (edges.Zip(template).Any(pair => Math.Abs(pair.First - pair.Second) > edgeTolerance))
            throw Refused($"tile box ({string.Join(", ", edges.Select(edge => edge.ToString("F3", CultureInfo.InvariantCulture)))}) is not the GW template's");
        return box;

        static int Share(int length, double share) => (int)Math.Round(length * share);

        bool IsDrawn(int x, int y)
        {
            var pixel = image[x, y];
            return Math.Max(Math.Abs(pixel.Red - margin.Red), Math.Max(Math.Abs(pixel.Green - margin.Green), Math.Abs(pixel.Blue - margin.Blue))) > outlineContrast;
        }
    }

    /// <summary>Goes inwards along three lines to the first drawn pixel, and takes the middle one of the three.</summary>
    private static int Edge(string side, int[] lines, Func<int, IEnumerable<int>> drawnPixels)
    {
        var hits = lines.SelectMany(line => drawnPixels(line).Take(1)).Order().ToList();
        return hits.Count == lines.Length ? hits[1] : throw Refused($"no tile outline on the {side} side");
    }

    private static Rgb ReadFlat(RgbImage tile)
    {
        var core = tile.Crop(PixelBox.Of(Core, tile));
        return core.Spread <= MaxSpread ? core.Median : throw Refused($"core is not a flat colour (spread {core.Spread:F1} > {MaxSpread})");
    }

    private static IReadOnlyList<GradientStop> ReadGradient(RgbImage tile, TileLayout layout)
    {
        var name = Json.WordOf(layout);
        var strips = Positions.Select(position => tile.Crop(PixelBox.Of(StripAt(position, layout), tile))).ToList();

        var spread = strips.Select(strip => strip.Spread).Order().ElementAt(strips.Count / 2);
        if (spread > MaxSpread) throw Refused($"not a {name} gradient (cross-axis spread {spread:F1} > {MaxSpread})");

        var run = Positions.Zip(strips, (position, strip) => (position, strip.Median)).ToList();
        var move = run.Max(point => run[0].Median.DeltaE(point.Median));
        if (move < MinMove) throw Refused($"not a {name} gradient (moves dE00 {move:F2} < {MinMove} along its axis)");
        return Gradients.ChooseStops(run);
    }

    private static Region StripAt(decimal position, TileLayout layout)
    {
        var (from, to) = ((double)position - HalfStrip, (double)position + HalfStrip);
        return layout == TileLayout.Horizontal
            ? new Region(from, AcrossHorizontal.From, to, AcrossHorizontal.To)
            : new Region(AcrossVertical.From, from, AcrossVertical.To, to);
    }

    private static InvalidDataException Refused(FormattableString reason) => new(FormattableString.Invariant(reason));
}
