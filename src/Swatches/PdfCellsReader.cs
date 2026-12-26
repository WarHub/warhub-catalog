using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>Reads a PDF list drawn as a table of cells. The chip is found first, by its size: what is printed to its left is its label.</summary>
public static partial class PdfCellsReader
{
    private const double Inset = 0.2;
    private const double FlatShare = 0.4; // a NEW badge covers up to a third of a flat chip
    private const double UnlitShare = 0.1; // of a gradient; on 63 paints whose flat colour is known the darkest tenth came nearest

    /// <summary>One reading a code: its first chip, because a range lists its own colours before a set repeats them.</summary>
    /// <param name="catalogCodes">The brand's codes. A chart may spell one differently; the reading then has the catalog's spelling.</param>
    public static IReadOnlyList<Reading> Read(byte[] pdf, PdfCells chart, IEnumerable<string> catalogCodes)
    {
        var spelling = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var code in catalogCodes) spelling[Canonical(code)] = code;
        var badge = Rgb.Parse(chart.Badge);

        var readings =
            from number in chart.Pages
            let page = Pdfium.ReadPage(pdf, number)
            from chip in FindChips(page, chart.Chip)
            let printed = ReadCode(LabelOf(chip, page.Words), chart.BarePrefix.GetValueOrDefault(number, ""))
            let box = chip.ToPixels(Inset)
            where printed is not null && page.Image.Contains(box)
            let sample = page.Image.Crop(box)
            let colour = ReadColour(sample, badge)
            select new Reading(spelling.GetValueOrDefault(Canonical(printed), printed), number, colour.Colour, colour.Confidence, sample);
        return [.. readings.DistinctBy(reading => reading.Label, StringComparer.Ordinal)];
    }

    /// <summary>One spelling of a code: UG02 is UG2 and C1 is 1, but CL01 is another range than 1.</summary>
    public static string Canonical(string code)
    {
        var match = SimpleCode().Match(code);
        if (!match.Success) return code;
        var prefix = match.Groups["prefix"].Value;
        return (prefix == "C" ? "" : prefix) + match.Groups["number"].Value;
    }

    /// <summary>The code that a label starts with, or null. What follows the number is the sheen, which may be 3/4M.</summary>
    public static string? ReadCode(string label, string barePrefix)
    {
        var match = CodeAtStart().Match(label);
        if (!match.Success) return null;
        var prefix = match.Groups["prefix"].Value;
        return (prefix == "" ? barePrefix : prefix) + match.Groups["number"].Value.Replace(" ", "", StringComparison.Ordinal);
    }

    /// <summary>A chip is often several shapes on top of each other. The rectangle is the most exact, so it is looked at first.</summary>
    private static IEnumerable<PointBox> FindChips(PdfPage page, ChipSize size) => page.Shapes
        .Where(shape => shape.Box.Width > size.MinWidth && shape.Box.Width < size.MaxWidth
            && shape.Box.Height > size.MinHeight && shape.Box.Height < size.MaxHeight)
        .OrderBy(shape => shape.Kind)
        .Select(shape => shape.Box);

    /// <summary>The words left of a chip, line by line.</summary>
    private static string LabelOf(PointBox chip, IReadOnlyList<PdfWord> words)
    {
        const double reach = 24, overlap = 5; // points; the name in the next cell ends further away
        var label = words
            .Where(word => word.Box.Left >= chip.Left - reach && word.Box.Right <= chip.Left + overlap
                && word.Box.Top >= chip.Top - 4 && word.Box.Top < chip.Bottom - 1)
            .OrderBy(word => Math.Round(word.Box.Top / 2.5)); // those of a line come from the left already
        return string.Join(' ', label.Select(word => word.Text));
    }

    /// <summary>
    /// A flat chip is mostly one exact colour. A metallic or a pearl is drawn as a gradient with a streak of light across it,
    /// which is not the paint, so its colour is taken where the chip is darkest.
    /// </summary>
    private static (Rgb Colour, Confidence Confidence) ReadColour(RgbImage chip, Rgb badge)
    {
        var commonest = chip.Pixels.GroupBy(pixel => pixel).MaxBy(group => group.Count())!;
        if (commonest.Count() >= FlatShare * chip.Pixels.Length) return (commonest.Key, Confidence.High);

        var fromDark = chip.Pixels.Where(pixel => pixel != badge).OrderBy(pixel => 299 * pixel.Red + 587 * pixel.Green + 114 * pixel.Blue).ToList();
        return (Rgb.Median(fromDark[..(int)Math.Round(fromDark.Count * UnlitShare)]), Confidence.Medium);
    }

    [GeneratedRegex(@"\A(?<prefix>[A-Z]*)0*(?<number>[0-9]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex SimpleCode();

    // Some codes are set so wide that every digit is a word: LAC 1 0 2.
    [GeneratedRegex(@"\A(?<prefix>[A-Z]*) ?(?<number>[0-9](?: ?[0-9])*)(?=\s*(?:[0-9]/[0-9]|[^0-9\s/]|\z))", RegexOptions.CultureInvariant)]
    private static partial Regex CodeAtStart();
}
