using System.Globalization;
using System.Runtime.InteropServices;
using SkiaSharp;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>Draws what was read beside the colour that came out, one row a reading, for a person to compare. JPEG.</summary>
public static class ContactSheet
{
    private const int Gap = 6;
    private const int LineHeight = 14;
    private static readonly SKColor Grey = new(110, 110, 110);

    /// <param name="fullSize">Shows the crops as they are, so that a code printed on a cell can be read beside the one it was given.</param>
    public static byte[] Of(IReadOnlyList<Reading> readings, bool fullSize = false)
    {
        const int textWidth = 110, colourWidth = 90;
        var (maxWidth, maxHeight) = fullSize ? (int.MaxValue, int.MaxValue) : (120, 32);
        var scales = readings.Select(r => Math.Min(1, Math.Min((float)maxWidth / r.Crop.Width, (float)maxHeight / r.Crop.Height))).ToList();
        var cropWidth = (int)readings.Zip(scales, (reading, scale) => reading.Crop.Width * scale).Max();
        var rowHeight = (int)Math.Max(2 * LineHeight, readings.Zip(scales, (reading, scale) => reading.Crop.Height * scale).Max());

        var rows = readings.Zip(scales).OrderBy(row => row.First.Label, StringComparer.Ordinal).ToList();
        return Draw(textWidth + cropWidth + colourWidth + 4 * Gap, rowHeight, rows, (canvas, text, row, y) =>
        {
            var (reading, scale) = row;
            Write(canvas, text, [$"{reading.Label} p{reading.Page}", $"{reading.Colour.Hex} {Json.WordOf(reading.Confidence)}"], Gap, y);
            DrawPicture(canvas, reading.Crop, SKRect.Create(textWidth + 2 * Gap, y, reading.Crop.Width * scale, reading.Crop.Height * scale));
            FillRun(canvas, reading.Colour, reading.Stops, textWidth + cropWidth + 3 * Gap, y, colourWidth, rowHeight);
        });
    }

    /// <summary>The tile, its colour or gradient, the sample and the known colour. A red frame marks a row beyond the limit.</summary>
    public static byte[] OfTiles(IReadOnlyList<JudgedTile> tiles, double limit)
    {
        const int picture = 52, gradient = 150, colour = 52, textWidth = 420;
        const int width = picture + gradient + 2 * colour + textWidth + 6 * Gap;
        const int rowHeight = 58;
        return Draw(width, rowHeight, tiles, (canvas, text, judged, y) =>
        {
            var (release, shown) = (judged.Tile.Release, judged.Tile.Shown);
            var x = Gap;
            if (shown.Thumbnail is { } thumbnail) DrawPicture(canvas, thumbnail, SKRect.Create(x, y, picture, picture * thumbnail.Height / (float)thumbnail.Width));
            x += picture + Gap;
            FillRun(canvas, shown.Colour, shown.Stops, x, y, gradient, rowHeight);
            x += gradient + Gap;
            if (judged.Sample is { } sample) Fill(canvas, sample, x, y, colour, rowHeight);
            x += colour + Gap;
            if (judged.Known is { } known) Fill(canvas, known.Colour, x, y, colour, rowHeight);
            x += colour + Gap;
            var difference = judged.DeltaE?.ToString("F2", CultureInfo.InvariantCulture) ?? "-";
            Write(canvas, text, [$"{release.Name}  {TileColours.CodeOf(release)}  {release.ReleaseKey}", $"sample {judged.Sample?.Hex ?? "-"}  known {judged.Known?.Colour.Hex ?? "-"}  dE00 {difference}", judged.Fate], x, y);
            if (judged.DeltaE > limit)
            {
                using var frame = new SKPaint { Color = new SKColor(220, 0, 0), IsStroke = true, StrokeWidth = 3 };
                canvas.DrawRect(2, y - 2, width - 4, rowHeight + 4, frame);
            }
        });
    }

    /// <summary>The run where there is one, else the colour.</summary>
    private static void FillRun(SKCanvas canvas, Rgb? colour, IReadOnlyList<GradientStop> stops, int x, int y, int width, int height)
    {
        if (stops.Count == 0 && colour is { } flat) Fill(canvas, flat, x, y, width, height);
        for (var i = 0; stops.Count > 0 && i < width; i++) Fill(canvas, Gradients.ColourAt(stops, (decimal)i / width), x + i, y, 1, height);
    }

    private static byte[] Draw<T>(int width, int rowHeight, IReadOnlyList<T> rows, Action<SKCanvas, SKFont, T, int> drawRow)
    {
        using var font = typeof(ContactSheet).Assembly.GetManifestResourceStream("Aileron.ttf")!; // a server may have no font at all
        using var typeface = SKTypeface.FromStream(font);
        using var text = new SKFont(typeface, 11);
        using var surface = SKSurface.Create(new SKImageInfo(width, Gap + rows.Count * (rowHeight + 2 * Gap), SKColorType.Rgba8888, SKAlphaType.Opaque));
        surface.Canvas.Clear(SKColors.White);
        for (var i = 0; i < rows.Count; i++) drawRow(surface.Canvas, text, rows[i], Gap + i * (rowHeight + 2 * Gap));
        using var sheet = surface.Snapshot();
        using var file = sheet.Encode(SKEncodedImageFormat.Jpeg, 82);
        return file.ToArray();
    }

    /// <summary>The first line black, the others grey.</summary>
    private static void Write(SKCanvas canvas, SKFont text, string[] lines, int x, int y)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            using var ink = new SKPaint { Color = i == 0 ? SKColors.Black : Grey, IsAntialias = true };
            canvas.DrawText(lines[i], x, y + LineHeight * (i + 1) - 3, SKTextAlign.Left, text, ink);
        }
    }

    private static void Fill(SKCanvas canvas, Rgb colour, int x, int y, int width, int height)
    {
        using var ink = new SKPaint { Color = new SKColor(colour.Red, colour.Green, colour.Blue) };
        canvas.DrawRect(x, y, width, height, ink);
    }

    private static void DrawPicture(SKCanvas canvas, RgbImage picture, SKRect place)
    {
        var pixels = MemoryMarshal.AsBytes(Array.ConvertAll(picture.Pixels, p => new SKColor(p.Red, p.Green, p.Blue)).AsSpan());
        using var image = SKImage.FromPixelCopy(new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), pixels);
        canvas.DrawImage(image, place, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
    }
}
