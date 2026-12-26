using SkiaSharp;
using static WarHub.Catalog.Swatches.Tests.TestPictures;

namespace WarHub.Catalog.Swatches.Tests;

public class RgbImageTests
{
    [Theory]
    [InlineData(new byte[] { 200, 10, 10 }, 10)] // a highlight does not count
    [InlineData(new byte[] { 13, 10 }, 12)] // 11.5
    [InlineData(new byte[] { 11, 10 }, 10)] // 10.5
    public void The_median_of_two_middle_values_is_rounded_to_even(byte[] values, byte median) =>
        Assert.Equal(new Rgb(median, 0, 255), Rgb.Median([.. values.Select(value => new Rgb(value, 0, 255))]));

    [Fact]
    public void Spread_is_the_mean_of_the_channels_deviations() =>
        Assert.Equal((5 + 10 + 0) / 3.0, Rgb.Spread([new Rgb(0, 20, 7), new Rgb(10, 0, 7)]));

    [Fact]
    public void The_edges_of_a_box_are_rounded_a_half_to_the_even_pixel() => Assert.Equal(new PixelBox(0, 2, 2, 3), PixelBox.Round(0.5, 1.5, 2.4, 2.6));

    [Fact]
    public void Shrinking_divides_as_the_program_did_that_made_the_committed_measurements()
    {
        // Nine pixels with a mean of 10.56: that program made 10 of it.
        var small = Draw(3, 3, (x, y) => x + 3 * y < 5 ? new Rgb(11, 11, 11) : new Rgb(10, 10, 10)).ShrinkBy(3);
        Assert.Equal([new Rgb(10, 10, 10)], small.Pixels);
    }

    [Fact]
    public void The_last_column_and_row_average_the_pixels_there_are()
    {
        var small = Draw(3, 3, (x, y) => x == 2 || y == 2 ? Red : White).ShrinkBy(2);
        Assert.Equal((2, 2), (small.Width, small.Height));
        Assert.Equal([White, Red, Red, Red], small.Pixels);
    }

    [Fact]
    public void Alpha_is_dropped_not_blended()
    {
        var file = Draw(2, 1, (_, _) => Red).Encode(SKEncodedImageFormat.Png, i => i == 0 ? (byte)0 : (byte)128);
        Assert.Equal([Red, Red], RgbImage.Decode(file).Pixels);
    }

    [Fact]
    public void The_stored_numbers_are_read_also_when_the_picture_names_a_wide_colour_space()
    {
        using var space = SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Srgb, SKColorSpaceXyz.DisplayP3);
        using var image = SKImage.FromPixelCopy(new SKImageInfo(1, 1, SKColorType.Rgba8888, SKAlphaType.Opaque, space), new byte[] { Red.Red, Red.Green, Red.Blue, 255 });
        using var file = image.Encode(SKEncodedImageFormat.Png, 100);
        Assert.NotEqual(-1, file.AsSpan().IndexOf("iCCP"u8));
        Assert.Equal(Red, RgbImage.Decode(file.ToArray()).Median);
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Webp)]
    public void A_picture_is_read_in_its_own_colours(SKEncodedImageFormat format)
    {
        var image = RgbImage.Decode(Draw(32, 32, (_, _) => Red).Encode(format, _ => 255));
        Assert.Equal((32, 32), (image.Width, image.Height));
        Assert.InRange(image.Median.DistanceTo(Red), 0, 3);
    }

    [Fact]
    public void What_cannot_be_read_whole_is_refused()
    {
        var file = Draw(64, 64, (x, y) => new Rgb((byte)(x * y), (byte)x, (byte)y)).ToPng();
        Assert.Throws<InvalidDataException>(() => RgbImage.Decode(file[..(file.Length / 2)]));
        Assert.Throws<InvalidDataException>(() => RgbImage.Decode("<html>gone</html>"u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => RgbImage.Decode(file, maxPixels: 64 * 64 - 1));
    }
}
