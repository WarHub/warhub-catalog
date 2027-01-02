using WarHub.Catalog.Core;
using static WarHub.Catalog.Swatches.Tests.TestPictures;

namespace WarHub.Catalog.Swatches.Tests;

public class ItemImageReaderTests
{
    private static readonly Region Left = new(0, 0, 0.4, 1);
    private static readonly Region Right = new(0.6, 0, 1, 1);
    private static readonly ItemImage Chart = new() { Id = "items", Regions = [Left, Right] };

    private static byte[] Picture(Func<int, int, Rgb> left) => Draw(100, 20, (x, y) => x < 50 ? left(x, y) : Red).ToPng();
    private static Rgb Stripes(int x, int y) => x % 2 == 0 ? White : Black;

    [Fact]
    public void The_first_region_that_shows_a_surface_is_read()
    {
        Assert.Equal(Green, ItemImageReader.Read(Picture((_, _) => Green), "1", Chart).Colour);
        Assert.Equal(Red, ItemImageReader.Read(Picture(Stripes), "1", Chart).Colour);
        Assert.Equal(Red, ItemImageReader.Read(Picture((_, _) => new Rgb(250, 250, 248)), "1", Chart).Colour); // the studio's backdrop
    }

    [Theory]
    [InlineData(10, Confidence.High)] // the grain of a surface
    [InlineData(40, Confidence.Medium)] // a brushed metal
    public void An_uneven_surface_is_read_too_but_trusted_less(int spread, Confidence confidence)
    {
        Rgb Tone(int x, int y) => new((byte)(100 + (x % 2 == 0 ? spread : -spread)), (byte)(100 + (x % 2 == 0 ? spread : -spread)), (byte)(100 + (x % 2 == 0 ? spread : -spread)));
        Assert.Equal((new Rgb(100, 100, 100), confidence), (ItemImageReader.Read(Picture(Tone), "1", Chart).Colour, ItemImageReader.Read(Picture(Tone), "1", Chart).Confidence));
    }

    [Fact]
    public void A_picture_without_a_surface_is_refused_with_every_reason()
    {
        var dot = new Region(0, 0, 0.02, 1);
        var chart = Chart with { Regions = [dot, Left] };
        Assert.Equal("region too small; busy (spread 128)", Assert.Throws<InvalidDataException>(() => ItemImageReader.Read(Picture(Stripes), "1", chart)).Message);
        Assert.Equal("region too small; backdrop-white", Assert.Throws<InvalidDataException>(() => ItemImageReader.Read(Picture((_, _) => White), "1", chart)).Message);
    }

    [Fact]
    public void A_chart_can_allow_white_and_texture()
    {
        var chart = Chart with { Regions = [], Region = Left, RejectBackdrop = false, MaxSpread = 200 };
        Assert.Equal(White, ItemImageReader.Read(Picture((_, _) => White), "1", chart).Colour);
        Assert.Equal(Confidence.Medium, ItemImageReader.Read(Picture(Stripes), "1", chart).Confidence);
    }

    [Theory]
    [InlineData(1.5, 1, 255, 150, 3)] // no channel gets brighter than white
    [InlineData(1, 2, 157, 39, 0)]
    public void A_chart_can_even_out_the_light_of_its_pictures(double brightness, double gamma, byte red, byte green, byte blue)
    {
        var chart = Chart with { Brightness = brightness, Gamma = gamma };
        var reading = ItemImageReader.Read(Picture((_, _) => new Rgb(200, 100, 2)), "1", chart);
        Assert.Equal((new Rgb(red, green, blue), new Rgb(red, green, blue)), (reading.Colour, reading.Measured.Median));
        Assert.Equal(new Rgb(200, 100, 2), reading.Crop.Median); // what a person checks is the picture as it is
    }

    [Fact]
    public void Black_and_white_stay_when_the_middle_tones_get_darker() =>
        Assert.Equal([Black, White], new RgbImage(2, 1, [Black, White]).InLight(1, 1.6).Pixels);
}
