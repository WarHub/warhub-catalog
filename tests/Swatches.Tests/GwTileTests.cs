using System.Buffers.Binary;
using WarHub.Catalog.Core;
using static WarHub.Catalog.Swatches.Tests.TestPictures;

namespace WarHub.Catalog.Swatches.Tests;

public class GwTileTests
{
    private const int Width = 460, Height = 475; // a quarter of the shop's size
    private static readonly PixelBox Tile = new(15, 15, 445, 460);
    private static readonly PixelBox Pot = new(350, 340, 430, 450);
    private static readonly PixelBox Age = new(25, 420, 75, 455);

    /// <summary>A tile whose paint is given at fractions of the tile, with outline, pot and 16+.</summary>
    internal static byte[] Picture(Func<double, double, Rgb> paint, PixelBox? tile = null, Rgb? margin = null, bool outlined = true, int width = Width)
    {
        var box = tile ?? Tile;
        return Draw(width, Height, (x, y) =>
        {
            if (!box.Holds(x, y)) return margin ?? White;
            if (outlined && (x == box.Left || y == box.Top || x == box.Right - 1 || y == box.Bottom - 1)) return new Rgb(40, 40, 40);
            if (Pot.Holds(x, y) || Age.Holds(x, y)) return (x + y) % 2 == 0 ? Black : White;
            return paint((double)(x - box.Left) / box.Width, (double)(y - box.Top) / box.Height);
        }).ToPng();
    }

    private static Rgb Fade(double share) => new((byte)(220 * share), (byte)(100 + 100 * share), 60);

    [Fact]
    public void A_flat_tile_is_its_paint_also_when_that_is_white()
    {
        Assert.Equal(Red, GwTile.Measure(Picture((_, _) => Red), TileLayout.Flat).Colour);
        Assert.Equal(White, GwTile.Measure(Picture((_, _) => White), TileLayout.Flat).Colour);
    }

    [Fact]
    public void Noise_and_a_speck_in_the_margin_do_not_matter_on_a_big_tile()
    {
        var tile = RgbImage.Decode(Picture((_, _) => new Rgb(100, 100, 100)));
        var measurement = GwTile.Measure(Draw(2 * Width, 2 * Height, (x, y) =>
        {
            var pixel = tile[x / 2, y / 2];
            var isEven = (x + y) % 2 == 0;
            if (x < 8 && y > Height || (x, y) == (0, 0)) return Black;
            return pixel == White ? isEven ? White : new Rgb(249, 249, 249) : pixel.Red == 100 ? isEven ? new Rgb(110, 110, 110) : new Rgb(90, 90, 90) : pixel;
        }).ToPng(), TileLayout.Flat);
        Assert.Equal(new Rgb(100, 100, 100), measurement.Colour);
        Assert.InRange(measurement.Thumbnail!.Width, 52, 104);
    }

    [Theory]
    [InlineData(TileLayout.Horizontal)]
    [InlineData(TileLayout.Vertical)]
    public void A_gradient_is_five_stops_along_its_axis(TileLayout layout)
    {
        // Beside the strip that is read stands something else, and a streak of light lies across it.
        var measurement = GwTile.Measure(Picture((x, y) =>
        {
            var (along, across, end) = layout == TileLayout.Horizontal ? (x, y, 0.62) : (y, x, 0.72);
            return across > end ? Black : Fade(along is > 0.49 and < 0.51 && (int)(across * 200) % 3 == 0 ? 1 : along);
        }), layout);
        Assert.Null(measurement.Colour);
        Assert.Equal(5, measurement.Stops.Count);
        Assert.All(measurement.Stops, stop => Assert.InRange(Rgb.Parse(stop.Hex).DistanceTo(Fade((double)stop.Pos)), 0, 3));
        Assert.Equal((0.02m, 0.98m), (measurement.Stops[0].Pos, measurement.Stops[^1].Pos));
    }

    public static TheoryData<TileLayout, string, byte[]> Refusals => new()
    {
        { TileLayout.Flat, "image too small", Draw(184, 190, (_, _) => White).ToPng() },
        { TileLayout.Flat, "too large (8000x7000)", Enlarged() },
        { TileLayout.Flat, "aspect", Picture((_, _) => Red, width: 500) },
        { TileLayout.Flat, "margin #C8C8C8 is not white", Picture((_, _) => Red, margin: new Rgb(200, 200, 200)) },
        { TileLayout.Flat, "no tile outline on the left side", Picture((_, _) => White, outlined: false) },
        { TileLayout.Flat, "is not the GW template's", Picture((_, _) => Red, new PixelBox(25, 15, 445, 460)) },
        { TileLayout.Flat, "core is not a flat colour", Picture((x, _) => Fade(x)) },
        { TileLayout.Horizontal, "cross-axis", Picture((_, y) => Fade(y)) },
        { TileLayout.Vertical, "moves dE00 0.00", Picture((_, _) => Red) },
        { TileLayout.Svg, "the tile is a raster", Picture((_, _) => Red) },
    };

    /// <summary>A small JPEG whose header says that it is a big one.</summary>
    private static byte[] Enlarged()
    {
        var file = Draw(8, 8, (_, _) => Red).Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, _ => 255);
        var size = file.AsSpan(file.AsSpan().IndexOf((ReadOnlySpan<byte>)[0xFF, 0xC0]) + 5);
        BinaryPrimitives.WriteUInt16BigEndian(size, 7000);
        BinaryPrimitives.WriteUInt16BigEndian(size[2..], 8000);
        return file;
    }

    [Theory, MemberData(nameof(Refusals), DisableDiscoveryEnumeration = true)]
    public void What_is_not_the_expected_tile_is_refused(TileLayout layout, string reason, byte[] file) =>
        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => GwTile.Measure(file, layout)).Message, StringComparison.Ordinal);

    [Fact]
    public void A_drawing_is_read_under_any_layout()
    {
        var file = "\uFEFF<?xml version='1.0'?>\n<!-- a tile --><SVG xmlns='http://www.w3.org/2000/svg'><g clip-path='url(#pot)'><rect fill='#FFF55A'/></g></SVG>"u8.ToArray();
        var measurement = GwTile.Measure(file, TileLayout.Flat);
        Assert.Equal((TileLayout.Svg, new Rgb(0xFF, 0xF5, 0x5A)), (measurement.Layout, measurement.Colour));
    }
}
