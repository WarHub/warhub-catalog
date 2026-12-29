using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>Reads a chart whose codes are part of the picture, so a cell's place says which paint it is.</summary>
public static class GridImageReader
{
    private const double BlankSpread = 4; // a real cell has printed text, so an even one is paper

    public static IReadOnlyList<Reading> Read(byte[] file, GridImage chart)
    {
        var image = chart.Page is { } page ? Pdfium.ReadPage(file, page).Image : RgbImage.Decode(file);
        if (chart.Places.Count > 0) return [.. chart.Places.Select(place => ReadCell(image, chart, place.Value, place.Key)).OfType<Reading>()];

        var places = Enumerable.Range(0, chart.Grid.Rows * chart.Grid.Cols).Where(place => !chart.SkipCells.Contains(place));

        // A cell without a colour still uses up its label, or every later paint would get its neighbour's colour.
        return [.. places.Zip(LabelsOf(chart), (place, label) => ReadCell(image, chart, CornerOf(place), label)).OfType<Reading>()];

        Corner CornerOf(int place)
        {
            var (row, column) = Math.DivRem(place, chart.Grid.Cols);
            return new(chart.Grid.OriginX + column * chart.Grid.CellWidth, chart.Grid.OriginY + row * chart.Grid.CellHeight);
        }
    }

    private static IEnumerable<string> LabelsOf(GridImage chart)
    {
        if (chart.Codes is not { } codes) return chart.Names;
        var numbers = codes.List ?? Enumerable.Range(codes.Start, codes.MaxCount!.Value)
            .Select(number => number.ToString(CultureInfo.InvariantCulture).PadLeft(codes.Pad, '0'));
        return numbers.Select(number => codes.Prefix + number);
    }

    private static Reading? ReadCell(RgbImage image, GridImage chart, Corner corner, string label)
    {
        var scale = chart.Page is null ? 1 : PdfPage.PixelsPerPoint;
        var (width, height) = (chart.Grid.CellWidth * scale, chart.Grid.CellHeight * scale);
        var (left, top) = (corner.X * scale, corner.Y * scale);

        // Edges are rounded only here, because cells are seldom whole pixels wide.
        PixelBox Part(double x0, double y0, double x1, double y1) =>
            PixelBox.Round(left + x0 * width, top + y0 * height, left + x1 * width, top + y1 * height);
        var cellBox = Part(0, 0, 1, 1);
        if (!image.Contains(cellBox)) return null;

        var cell = image.Crop(cellBox);
        if (cell.Spread < BlankSpread) return null;

        var sample = image.Crop(Part(chart.Sample.X0, chart.Sample.Y0, chart.Sample.X1, chart.Sample.Y1));
        var stops = ReadStops(sample, chart.GradientStops ?? 0);
        var confidence = stops.Count > 0 ? Confidence.High : Reading.ConfidenceOf(sample); // a run of tones is uneven on purpose
        return new Reading(label, chart.Page ?? 0, sample.Median, confidence, cell) { Stops = stops, Measured = sample };
    }

    private static List<GradientStop> ReadStops(RgbImage sample, int count)
    {
        var stops = new List<GradientStop>();
        for (var i = 0; i < count; i++)
        {
            var slice = sample.Crop(PixelBox.Round((double)sample.Width * i / count, 0, (double)sample.Width * (i + 1) / count, sample.Height));
            stops.Add(new GradientStop(Math.Round((i + 0.5m) / count, 3), slice.Median.Hex));
        }
        return stops;
    }
}
