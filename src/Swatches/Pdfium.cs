using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

[assembly: System.Runtime.CompilerServices.DisableRuntimeMarshalling] // so that a Matrix3x2 can be passed as it lies in memory

namespace WarHub.Catalog.Swatches;

/// <summary>Reads a page of a PDF with Google's PDFium.</summary>
public static unsafe partial class Pdfium
{
    private const string Library = "pdfium"; // pdfium.dll, libpdfium.so
    private static readonly Lock OneAtATime = new(); // PDFium must not be used by two threads at once.

    static Pdfium() => FPDF_InitLibrary();

    /// <summary>Reads one page, counted from 0. A file that PDFium cannot open is an <see cref="InvalidDataException"/>.</summary>
    public static PdfPage ReadPage(byte[] pdf, int index)
    {
        lock (OneAtATime)
        {
            fixed (byte* data = pdf)
            {
                var document = FPDF_LoadMemDocument64(data, (nuint)pdf.Length, 0);
                if (document == 0) throw new InvalidDataException($"not a readable PDF (PDFium error {FPDF_GetLastError()})");
                try
                {
                    var page = FPDF_LoadPage(document, index);
                    if (page == 0) throw new InvalidDataException($"the PDF has no page {index}");
                    try
                    {
                        // Text and shapes are placed on the sheet, y upwards, but a page may show only a part of its sheet.
                        FPDF_GetPageBoundingBox(page, out var shown);
                        return new PdfPage(Render(page), PdfPage.ToWords(ReadCharacters(page, shown)), ReadShapes(page, shown));
                    }
                    finally { FPDF_ClosePage(page); }
                }
                finally { FPDF_CloseDocument(document); }
            }
        }
    }

    private static RgbImage Render(nint page)
    {
        const int bgrx = 3;
        const int noSmoothing = 0x1000 | 0x2000 | 0x4000; // of text, pictures, paths: it would mix a chip's colour with its border

        var width = (int)Math.Ceiling(FPDF_GetPageWidthF(page) * PdfPage.PixelsPerPoint);
        var height = (int)Math.Ceiling(FPDF_GetPageHeightF(page) * PdfPage.PixelsPerPoint);
        var pixels = new PixelBgrx[width * height];
        fixed (PixelBgrx* target = pixels)
        {
            var bitmap = FPDFBitmap_CreateEx(width, height, bgrx, target, width * sizeof(PixelBgrx));
            FPDFBitmap_FillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);
            FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, noSmoothing);
            FPDFBitmap_Destroy(bitmap);
        }
        return new RgbImage(width, height, Array.ConvertAll(pixels, p => new Rgb(p.Red, p.Green, p.Blue)));
    }

    /// <summary>The upright characters of a page.</summary>
    /// <remarks>
    /// A character reaches from its origin to the origin of the next, and from the font's descent up by the font size. So its
    /// top lies above the visible one: the offsets in the configuration were measured from there.
    /// </remarks>
    private static List<(Rune Character, PointBox Box)> ReadCharacters(nint page, Rectangle shown)
    {
        var characters = new List<(Rune, PointBox)>();
        var text = FPDFText_LoadPage(page);
        for (var i = 0; i < FPDFText_CountChars(text); i++)
        {
            var unicode = FPDFText_GetUnicode(text, i);
            FPDFText_GetMatrix(text, i, out var matrix);
            var isUpright = matrix.M11 * matrix.M22 > 0 && matrix.M12 * matrix.M21 <= 0;
            if (!isUpright || FPDFText_IsGenerated(text, i) == 1) continue;

            FPDFText_GetCharOrigin(text, i, out var left, out _);
            FPDFText_GetLooseCharBox(text, i, out var loose);
            var size = FPDFText_GetFontSize(text, i) * Math.Abs(matrix.M22);
            characters.Add((Rune.TryCreate(unicode, out var rune) ? rune : Rune.ReplacementChar, new PointBox(
                left - shown.Left, shown.Top - (loose.Bottom + size), loose.Right - shown.Left, shown.Top - loose.Bottom)));
        }
        FPDFText_ClosePage(text);
        return characters;
    }

    private static List<PdfShape> ReadShapes(nint page, Rectangle shown)
    {
        const int path = 2, picture = 3;
        var shapes = new List<PdfShape>();
        for (var i = 0; i < FPDFPage_CountObjects(page); i++)
        {
            var item = FPDFPage_GetObject(page, i);
            FPDFPageObj_GetMatrix(item, out var matrix);
            switch (FPDFPageObj_GetType(item))
            {
                case picture:
                    Add(ShapeKind.Picture, [new(0, 0), new(1, 0), new(1, 1), new(0, 1)], matrix); // PDF draws a picture on the unit square
                    break;
                case path:
                    foreach (var points in ReadOutlines(item))
                        Add(IsRectangle(points, matrix) ? ShapeKind.Rectangle : ShapeKind.OtherPath, points, matrix);
                    break;
            }
        }
        return shapes;

        void Add(ShapeKind kind, List<Vector2> points, Matrix3x2 matrix)
        {
            var placed = points.ConvertAll(p => Vector2.Transform(p, matrix));
            shapes.Add(new PdfShape(kind, new PointBox(
                placed.Min(p => p.X) - shown.Left, shown.Top - placed.Max(p => p.Y), placed.Max(p => p.X) - shown.Left, shown.Top - placed.Min(p => p.Y))));
        }
    }

    /// <summary>A path is one or more outlines, each begun by a move.</summary>
    private static List<List<Vector2>> ReadOutlines(nint path)
    {
        const int move = 2;
        var outlines = new List<List<Vector2>>();
        for (var i = 0; i < FPDFPath_CountSegments(path); i++)
        {
            var segment = FPDFPath_GetPathSegment(path, i);
            FPDFPathSegment_GetPoint(segment, out var x, out var y);
            if (FPDFPathSegment_GetType(segment) == move || outlines.Count == 0) outlines.Add([]);
            outlines[^1].Add(new Vector2(x, y));
        }
        return outlines;
    }

    private static bool IsRectangle(List<Vector2> points, Matrix3x2 matrix)
    {
        var corners = points.Count == 5 && points[4] == points[0] ? points[..4] : points;
        var placed = corners.ConvertAll(p => Vector2.Transform(p, matrix));
        return placed.Count == 4
            && placed.Select(p => Math.Round(p.X, 3)).Distinct().Count() == 2
            && placed.Select(p => Math.Round(p.Y, 3)).Distinct().Count() == 2;
    }

    private readonly record struct PixelBgrx(byte Blue, byte Green, byte Red, byte Unused);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rectangle { public float Left, Top, Right, Bottom; }

    [LibraryImport(Library)] private static partial void FPDF_InitLibrary();
    [LibraryImport(Library)] private static partial uint FPDF_GetLastError();
    [LibraryImport(Library)] private static partial nint FPDF_LoadMemDocument64(byte* data, nuint size, nint password);
    [LibraryImport(Library)] private static partial void FPDF_CloseDocument(nint document);
    [LibraryImport(Library)] private static partial nint FPDF_LoadPage(nint document, int index);
    [LibraryImport(Library)] private static partial void FPDF_ClosePage(nint page);
    [LibraryImport(Library)] private static partial float FPDF_GetPageWidthF(nint page);
    [LibraryImport(Library)] private static partial float FPDF_GetPageHeightF(nint page);
    [LibraryImport(Library)] private static partial int FPDF_GetPageBoundingBox(nint page, out Rectangle box);

    [LibraryImport(Library)] private static partial nint FPDFBitmap_CreateEx(int width, int height, int format, PixelBgrx* scan, int stride);
    [LibraryImport(Library)] private static partial int FPDFBitmap_FillRect(nint bitmap, int left, int top, int width, int height, uint color);
    [LibraryImport(Library)] private static partial void FPDFBitmap_Destroy(nint bitmap);
    [LibraryImport(Library)] private static partial void FPDF_RenderPageBitmap(nint bitmap, nint page, int x, int y, int width, int height, int rotate, int flags);

    [LibraryImport(Library)] private static partial nint FPDFText_LoadPage(nint page);
    [LibraryImport(Library)] private static partial void FPDFText_ClosePage(nint text);
    [LibraryImport(Library)] private static partial int FPDFText_CountChars(nint text);
    [LibraryImport(Library)] private static partial uint FPDFText_GetUnicode(nint text, int index);
    [LibraryImport(Library)] private static partial int FPDFText_IsGenerated(nint text, int index);
    [LibraryImport(Library)] private static partial double FPDFText_GetFontSize(nint text, int index);
    [LibraryImport(Library)] private static partial int FPDFText_GetMatrix(nint text, int index, out Matrix3x2 matrix);
    [LibraryImport(Library)] private static partial int FPDFText_GetCharOrigin(nint text, int index, out double x, out double y);
    [LibraryImport(Library)] private static partial int FPDFText_GetLooseCharBox(nint text, int index, out Rectangle box);

    [LibraryImport(Library)] private static partial int FPDFPage_CountObjects(nint page);
    [LibraryImport(Library)] private static partial nint FPDFPage_GetObject(nint page, int index);
    [LibraryImport(Library)] private static partial int FPDFPageObj_GetType(nint item);
    [LibraryImport(Library)] private static partial int FPDFPageObj_GetMatrix(nint item, out Matrix3x2 matrix);
    [LibraryImport(Library)] private static partial int FPDFPath_CountSegments(nint path);
    [LibraryImport(Library)] private static partial nint FPDFPath_GetPathSegment(nint path, int index);
    [LibraryImport(Library)] private static partial int FPDFPathSegment_GetType(nint segment);
    [LibraryImport(Library)] private static partial int FPDFPathSegment_GetPoint(nint segment, out float x, out float y);
}
