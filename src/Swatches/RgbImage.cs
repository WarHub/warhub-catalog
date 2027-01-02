using SkiaSharp;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>Whole pixels of a picture. The right column and the bottom row are outside.</summary>
public readonly record struct PixelBox(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;

    /// <summary>Halves go to the even pixel. The offsets in the configuration were tuned with this rounding.</summary>
    public static PixelBox Round(double left, double top, double right, double bottom) =>
        new((int)Math.Round(left), (int)Math.Round(top), (int)Math.Round(right), (int)Math.Round(bottom));

    /// <summary>The part of a picture that a region of shares means.</summary>
    public static PixelBox Of(Region part, RgbImage picture) =>
        Round(picture.Width * part.X0, picture.Height * part.Y0, picture.Width * part.X1, picture.Height * part.Y1);
}

/// <summary>A picture in its own colours, row by row from the top. A part of a picture is a picture too.</summary>
public sealed record RgbImage(int Width, int Height, Rgb[] Pixels)
{
    public Rgb this[int x, int y] => Pixels[y * Width + x];

    public Rgb Median => Rgb.Median(Pixels);
    public double Spread => Rgb.Spread(Pixels);

    /// <summary>Decodes a JPEG, PNG or WebP file. An unreadable one is an <see cref="InvalidDataException"/>.</summary>
    /// <remarks>Without a colour space of ours Skia converts nothing: the stored numbers are read, as the committed colours were. Alpha is dropped, not blended.</remarks>
    public static unsafe RgbImage Decode(byte[] file, int maxPixels = int.MaxValue)
    {
        using var data = SKData.CreateCopy(file);
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException("not a picture");
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if ((long)width * height > maxPixels) throw new InvalidDataException($"too large ({width}x{height})");

        var pixels = new SKColorRgba[width * height];
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        fixed (SKColorRgba* target = pixels)
        {
            var result = codec.GetPixels(info, (nint)target);
            if (result != SKCodecResult.Success) throw new InvalidDataException($"damaged picture ({result})");
        }
        return new RgbImage(width, height, Array.ConvertAll(pixels, p => new Rgb(p.Red, p.Green, p.Blue)));
    }

    public bool Contains(PixelBox box) => box.Left >= 0 && box.Top >= 0 && box.Right <= Width && box.Bottom <= Height;

    public RgbImage Crop(PixelBox box)
    {
        var part = new Rgb[box.Width * box.Height];
        for (var row = 0; row < box.Height; row++)
            Array.Copy(Pixels, (box.Top + row) * Width + box.Left, part, row * box.Width, box.Width);
        return new RgbImage(box.Width, box.Height, part);
    }

    /// <summary>The picture as another light would show it: <see cref="ItemImage"/> says what the numbers do.</summary>
    public RgbImage InLight(double brightness, double gamma)
    {
        var lit = new byte[256];
        for (var channel = 0; channel < lit.Length; channel++)
            lit[channel] = (byte)Math.Clamp(Math.Round(255 * Math.Pow(channel / 255.0, gamma) * brightness), 0, 255);
        return this with { Pixels = Array.ConvertAll(Pixels, pixel => new Rgb(lit[pixel.Red], lit[pixel.Green], lit[pixel.Blue])) };
    }

    /// <summary>The middle colour of the four corners, each a square of the given size: the paper, or a tile's margin.</summary>
    public Rgb CornerColour(int size) => Rgb.Median(
    [
        .. Crop(new(0, 0, size, size)).Pixels, .. Crop(new(Width - size, 0, Width, size)).Pixels,
        .. Crop(new(0, Height - size, size, Height)).Pixels, .. Crop(new(Width - size, Height - size, Width, Height)).Pixels,
    ]);

    /// <summary>Makes one pixel, their mean, of every square of factor by factor pixels.</summary>
    public RgbImage ShrinkBy(int factor)
    {
        if (factor == 1) return this;
        var (width, height) = ((Width + factor - 1) / factor, (Height + factor - 1) / factor);
        var small = new Rgb[width * height];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                small[y * width + x] = Mean(new(x * factor, y * factor, Math.Min((x + 1) * factor, Width), Math.Min((y + 1) * factor, Height)));
        return new RgbImage(width, height, small);
    }

    private Rgb Mean(PixelBox box)
    {
        // Pillow's arithmetic, which made the committed measurements: a fixed-point division that can end one lower than an exact one.
        var count = (uint)(box.Width * box.Height);
        var share = (uint)(4294967296f / (256 * count));
        uint red = count / 2, green = count / 2, blue = count / 2;
        for (var y = box.Top; y < box.Bottom; y++)
            for (var x = box.Left; x < box.Right; x++)
            {
                red += this[x, y].Red;
                green += this[x, y].Green;
                blue += this[x, y].Blue;
            }
        return new Rgb((byte)(red * share >> 24), (byte)(green * share >> 24), (byte)(blue * share >> 24));
    }

    /// <summary>One pixel as Skia writes it.</summary>
    private readonly record struct SKColorRgba(byte Red, byte Green, byte Blue, byte Alpha);
}
