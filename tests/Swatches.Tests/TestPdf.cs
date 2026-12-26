using System.Globalization;
using System.Text;

namespace WarHub.Catalog.Swatches.Tests;

/// <summary>Writes a small PDF. Places are in points from the top left corner of a sheet of 400 by 200.</summary>
internal sealed class TestPdf
{
    private const int SheetWidth = 400, SheetHeight = 200;
    private readonly List<StringBuilder> pages = [];
    private readonly List<string> cropBoxes = [];

    public TestPdf Page(int shownFrom = 0, int shownTo = SheetWidth)
    {
        pages.Add(new StringBuilder());
        cropBoxes.Add($"[{shownFrom} 0 {shownTo} {SheetHeight}]");
        return this;
    }

    public TestPdf Box(Rgb colour, double left, double top, double width, double height) =>
        Add($"{colour.Red / 255.0} {colour.Green / 255.0} {colour.Blue / 255.0} rg {left} {SheetHeight - top - height} {width} {height} re f");

    /// <summary>A box as a path that is no rectangle: one corner is a curve.</summary>
    public TestPdf RoundedBox(Rgb colour, double left, double top, double width, double height)
    {
        var (right, bottom, upper) = (left + width, SheetHeight - top - height, SheetHeight - top);
        return Add($"{colour.Red / 255.0} {colour.Green / 255.0} {colour.Blue / 255.0} rg {left} {bottom} m {right} {bottom} l {right} {upper} l {left} {upper} {left} {upper} {left} {bottom} c f");
    }

    /// <summary>One path of several outlines, each given by its corners.</summary>
    public TestPdf Path(Rgb colour, params (double Left, double Top)[][] outlines) =>
        Add($"{colour.Red / 255.0} {colour.Green / 255.0} {colour.Blue / 255.0} rg {string.Join(" ", outlines.Select(corners => string.Join(" ", corners.Select((corner, i) => string.Create(CultureInfo.InvariantCulture, $"{corner.Left} {SheetHeight - corner.Top} {(i == 0 ? "m" : "l")}"))) + " h"))} f");

    /// <summary>Text in Helvetica, its foot the size of the font below the given top. A program may write a small font and scale it up.</summary>
    public TestPdf Text(string text, double left, double top, double size = 6, int scale = 1) =>
        Add($"0 g BT /F1 {size} Tf {scale} 0 0 {scale} {left} {SheetHeight - top - size * scale} Tm ({text}) Tj ET");

    /// <summary>Text turned by a quarter: it reads from the bottom up.</summary>
    public TestPdf TurnedText(string text, double left, double top) => Add($"0 g BT /F1 6 Tf 0 1 -1 0 {left} {SheetHeight - top} Tm ({text}) Tj ET");

    /// <summary>A picture of one colour, or of two beside each other. So large a one PDFium smooths if it may.</summary>
    public TestPdf Picture(Rgb colour, double left, double top, double width, double height, Rgb? right = null)
    {
        const int half = 24;
        var row = string.Concat(Enumerable.Repeat(colour.Hex[1..], half)) + string.Concat(Enumerable.Repeat((right ?? colour).Hex[1..], half));
        return Add($"q {width} 0 0 {height} {left} {SheetHeight - top - height} cm BI /W {2 * half} /H {2 * half} /CS /RGB /BPC 8 /F /AHx ID {string.Concat(Enumerable.Repeat(row, 2 * half))}> EI Q");
    }

    private TestPdf Add(FormattableString command)
    {
        pages[^1].Append(FormattableString.Invariant(command)).Append('\n');
        return this;
    }

    public byte[] ToBytes()
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Join(' ', pages.Select((_, i) => $"{4 + 2 * i} 0 R"))}] /Count {pages.Count} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        for (var i = 0; i < pages.Count; i++)
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {SheetWidth} {SheetHeight}] /CropBox {cropBoxes[i]} /Contents {5 + 2 * i} 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
            objects.Add($"<< /Length {pages[i].Length} >>\nstream\n{pages[i]}\nendstream");
        }
        var file = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        foreach (var (number, content) in objects.Index())
        {
            offsets.Add(file.Length);
            file.Append(CultureInfo.InvariantCulture, $"{number + 1} 0 obj\n{content}\nendobj\n");
        }
        var table = file.Length;
        file.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) file.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        file.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(file.ToString());
    }
}
