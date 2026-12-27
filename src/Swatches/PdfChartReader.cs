using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>Reads a PDF chart whose chips stand at a fixed distance from their labels.</summary>
public static class PdfChartReader
{
    private const double PaperDistance = 12; // a label without a chip reads the paper beside it
    private const double ColumnGap = 12; // points; the spaces inside a name are about 3, the gaps between columns 19

    /// <summary>One reading a code or name, in the order of the chart.</summary>
    /// <param name="nameOf">For a chart that prints names: the catalog's name for a printed text, or null when it is no paint.</param>
    public static IReadOnlyList<Reading> Read(byte[] pdf, PdfChart chart, Func<string, string?> nameOf)
    {
        var readings = chart.Pages.SelectMany(number =>
        {
            var page = Pdfium.ReadPage(pdf, number);
            var labels = chart.AnchorNames ? FindNames(page, nameOf) : FindCodes(page, chart.CodePattern!);
            return labels.Select(label => ReadChip(page.Image, number, label, chart.Sample)).OfType<Reading>();
        });
        var byLabel = readings.GroupBy(reading => reading.Label, StringComparer.Ordinal);

        // A code is repeated in tables of mixtures, so its first chip is the chart's own. A name is repeated in every recipe,
        // sometimes with a misprint, so each chip is a witness.
        return [.. byLabel.Select(repeats => chart.AnchorNames ? Middle([.. repeats]) : repeats.First())];
    }

    private static IEnumerable<(string Text, PointBox Box)> FindCodes(PdfPage page, string pattern)
    {
        var code = DataPattern.Whole(pattern);
        return page.Words.Select(word => (Match: code.Match(word.Text), word.Box)).Where(word => word.Match.Success)
            .Select(word => (word.Match.Groups["code"] is { Success: true } part ? part.Value : word.Match.Value, word.Box));
    }

    /// <summary>A name is several words of a line, up to the gap before the next column. It stands where its first word does.</summary>
    private static IEnumerable<(string Text, PointBox Box)> FindNames(PdfPage page, Func<string, string?> nameOf)
    {
        foreach (var line in page.Words.GroupBy(word => word.Line))
        {
            var labels = new List<List<PdfWord>>();
            foreach (var word in line)
            {
                if (labels.Count == 0 || word.Box.Left - labels[^1][^1].Box.Right > ColumnGap) labels.Add([]);
                labels[^1].Add(word);
            }
            foreach (var label in labels)
                if (nameOf(string.Join(' ', label.Select(word => word.Text))) is { } name)
                    yield return (name, label[0].Box);
        }
    }

    private static Reading? ReadChip(RgbImage page, int number, (string Text, PointBox Box) label, LabelOffset place)
    {
        var (left, top) = (label.Box.Left + place.Dx, label.Box.Top + place.Dy);
        var box = new PointBox(left, top, left + place.Width, top + place.Height).ToPixels(place.Inset);
        if (!page.Contains(box)) return null;

        var chip = page.Crop(box);
        var paper = page.CornerColour(Math.Min(page.Width, page.Height) / 50);
        return chip.Median.DistanceTo(paper) < PaperDistance ? null : new Reading(label.Text, number, chip.Median, Reading.ConfidenceOf(chip), chip);
    }

    /// <summary>The middle colour of all chips; page, confidence and crop are those of the chip nearest to it.</summary>
    private static Reading Middle(IReadOnlyList<Reading> repeats)
    {
        var colour = Rgb.Median([.. repeats.Select(reading => reading.Colour)]);
        return repeats.MinBy(reading => reading.Colour.DistanceTo(colour))! with { Colour = colour };
    }
}
