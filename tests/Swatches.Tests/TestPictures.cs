using System.Runtime.InteropServices;
using SkiaSharp;

namespace WarHub.Catalog.Swatches.Tests;

/// <summary>Pictures of known colours.</summary>
internal static class TestPictures
{
    public static readonly Rgb White = new(255, 255, 255);
    public static readonly Rgb Black = new(0, 0, 0);
    public static readonly Rgb Red = new(200, 30, 40);
    public static readonly Rgb Green = new(0, 120, 60);

    public static RgbImage Draw(int width, int height, Func<int, int, Rgb> colourAt)
    {
        var pixels = new Rgb[width * height];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = colourAt(i % width, i / width);
        return new RgbImage(width, height, pixels);
    }

    public static bool Holds(this PixelBox box, int x, int y) => x >= box.Left && x < box.Right && y >= box.Top && y < box.Bottom;

    public static byte[] ToPng(this RgbImage picture) => picture.Encode(SKEncodedImageFormat.Png, new Func<int, byte>(_ => 255));

    public static byte[] Encode(this RgbImage picture, SKEncodedImageFormat format, Func<int, byte> alphaAt)
    {
        var pixels = picture.Pixels.Select((p, i) => new SKColor(p.Red, p.Green, p.Blue, alphaAt(i))).ToArray();
        using var image = SKImage.FromPixelCopy(new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul), MemoryMarshal.AsBytes(pixels.AsSpan()));
        using var file = image.Encode(format, 100);
        return file.ToArray();
    }
}
