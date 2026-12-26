using System.Text;

namespace WarHub.Catalog.Swatches;

/// <summary>A place on a page in points, counted from the top left corner of what the page shows.</summary>
public readonly record struct PointBox(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;

    /// <summary>The pixels without a share of the width at each side, and of the height at top and bottom.</summary>
    public PixelBox ToPixels(double inset) => PixelBox.Round(
        (Left + Width * inset) * PdfPage.PixelsPerPoint, (Top + Height * inset) * PdfPage.PixelsPerPoint,
        (Right - Width * inset) * PdfPage.PixelsPerPoint, (Bottom - Height * inset) * PdfPage.PixelsPerPoint);
}

public sealed record PdfWord(string Text, PointBox Box, int Line);

/// <summary>In the order in which a chip is looked for: see <see cref="PdfCellsReader"/>.</summary>
public enum ShapeKind { Rectangle, OtherPath, Picture }

public sealed record PdfShape(ShapeKind Kind, PointBox Box);

/// <summary>What a colour chart in a PDF offers: the page as a picture, its words and its shapes.</summary>
public sealed record PdfPage(RgbImage Image, IReadOnlyList<PdfWord> Words, IReadOnlyList<PdfShape> Shapes)
{
    /// <summary>Pages are rendered at 150 dots per inch; a chip of 5 points is then 10 pixels.</summary>
    public const double PixelsPerPoint = 150 / 72.0;

    /// <summary>Characters further apart than this, in points, are not of one line or not of one word.</summary>
    private const double Tolerance = 3;

    /// <summary>Puts characters together to words, line by line from the top and from the left in each.</summary>
    public static IReadOnlyList<PdfWord> ToWords(IEnumerable<(Rune Character, PointBox Box)> characters)
    {
        var words = new List<PdfWord>();
        var line = 0;
        foreach (var characterLine in ToLines(characters))
        {
            var word = new List<(Rune Character, PointBox Box)>();
            foreach (var next in characterLine.OrderBy(c => c.Box.Left))
            {
                var isBlank = Rune.IsWhiteSpace(next.Character) || Rune.IsControl(next.Character);
                if (isBlank || word.Count > 0 && !Continues(word[^1].Box, next.Box)) EndWord();
                if (!isBlank) word.Add(next);
            }
            EndWord();
            line++;

            void EndWord()
            {
                if (word.Count > 0)
                    words.Add(new PdfWord(string.Concat(word.Select(c => c.Character)), new PointBox(
                        word.Min(c => c.Box.Left), word.Min(c => c.Box.Top), word.Max(c => c.Box.Right), word.Max(c => c.Box.Bottom)), line));
                word.Clear();
            }
        }
        return words;

        static bool Continues(PointBox last, PointBox next) =>
            next.Left <= last.Right + Tolerance && Math.Abs(next.Top - last.Top) <= Tolerance;
    }

    /// <summary>A new line starts where the next top is more than the tolerance below the last one.</summary>
    private static List<List<(Rune Character, PointBox Box)>> ToLines(IEnumerable<(Rune Character, PointBox Box)> characters)
    {
        var lines = new List<List<(Rune Character, PointBox Box)>>();
        var lastTop = double.NegativeInfinity;
        foreach (var character in characters.OrderBy(c => c.Box.Top))
        {
            if (character.Box.Top > lastTop + Tolerance) lines.Add([]);
            lines[^1].Add(character);
            lastTop = character.Box.Top;
        }
        return lines;
    }
}
