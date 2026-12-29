namespace WarHub.Catalog.Core.Tests;

public class CodesTests
{
    [Theory]
    [InlineData("4006381333931", "4006381333931", "4006381333931")]
    [InlineData("4 006381-333931", "4006381333931", "4006381333931")]
    [InlineData("4006381333932", "4006381333932", null)] // wrong check digit
    [InlineData("036000291452", "0036000291452", "0036000291452")]
    [InlineData("96385074", "96385074", "96385074")]
    [InlineData("0000096385074", "96385074", "96385074")]
    [InlineData("000096385074", "96385074", "96385074")]
    [InlineData("04006381333931", "4006381333931", "4006381333931")]
    [InlineData("14006381333938", null, null)] // a case
    [InlineData("9771234567898", "9771234567898", null)] // a magazine
    [InlineData("0000000000000", null, null)]
    [InlineData("400638133393X", null, null)]
    [InlineData("12345", null, null)]
    [InlineData("", null, null)]
    [InlineData(null, null, null)]
    public void A_barcode_has_8_or_13_digits(string? printed, string? normalized, string? canonical) =>
        Assert.Equal((normalized, canonical), (Barcode.Normalize(printed), Barcode.Canonical(printed)));

    [Theory]
    [InlineData("4006381333931", "4006381333931")]
    [InlineData("4006381333931ES", "4006381333931")]
    [InlineData("4006381333931es", null)]
    [InlineData("4006381333932", null)]
    [InlineData("4006381333931E", null)]
    [InlineData("036000291452", null)] // too short to be sure
    [InlineData("9910000000105", null)] // a code of Games Workshop with two digits more
    [InlineData(null, null)]
    public void A_shop_can_have_the_barcode_for_its_number(string? number, string? barcode) => Assert.Equal(barcode, Barcode.InNumber(number));

    [Fact]
    public void A_reader_stores_the_digits_unchecked()
    {
        Assert.Equal("12345", Barcode.Digits(" EAN 123-45 "));
        Assert.Null(Barcode.Digits("n/a"));
    }

    [Fact]
    public void A_paint_key_is_written_with_three_parts()
    {
        Assert.Equal("Red|Base|", PaintKey.Parse("Red|Base").ToString());
        Assert.Equal(PaintKey.Parse("Red|Base"), PaintKey.Parse("Red|Base|"));
        Assert.Equal("Red|Base|70.1", PaintKey.Parse("Red|Base|70.1").ToString());
        Assert.Equal("release:21-01", PaintKey.Parse("release:21-01").ToString());
        Assert.Throws<FormatException>(() => PaintKey.Parse("Red"));
    }

    [Theory]
    [InlineData("Red|Base|A1", "RED|base|a1", true)]
    [InlineData("Red|Base|", " 'Red' |Base", true)]
    [InlineData("Red  Brown|Base|A1", "Red Brown|Base|A1", true)]
    [InlineData("Red-Brown|Base|A1", "Red Brown|Base|A1", false)]
    [InlineData("Red|Base|A-01.5", "Red|Base|a 015", true)]
    [InlineData("Red|Base|A1", "Red|Base|A2", false)]
    [InlineData("Red|Base|A1", "Red|Base", false)]
    [InlineData("release:21-01", "Release:21-01|", false)]
    public void Two_keys_are_equal_when_they_mean_the_same_paint(string one, string other, bool same) =>
        Assert.Equal((same, same), (PaintKey.Parse(one) == PaintKey.Parse(other), PaintKey.Parse(one).GetHashCode() == PaintKey.Parse(other).GetHashCode()));

    [Fact]
    public void An_archived_key_begins_with_the_set()
    {
        Assert.Equal(new(new("Red", "Base", "70.1"), "#FF0000"), RecordKey.Parse("Base|Red|70.1|#ff0000"));
        Assert.Equal(new(new("Red", "Base", null), ""), RecordKey.Parse("Base|Red||"));
        Assert.Equal(new(new("", "", null, "21-01"), ""), RecordKey.Parse("release:21-01"));
        Assert.Equal("Base|Red||#FF0000", RecordKey.Parse("Base|Red||#FF0000").ToString());
    }

    [Theory]
    [InlineData("#a1b2c3", "#A1B2C3")]
    [InlineData("fc0", "#FFCC00")]
    [InlineData("#12345", null)]
    [InlineData("#gggggg", null)]
    [InlineData(null, null)]
    public void A_colour_is_written_with_six_capitals(string? text, string? hex) => Assert.Equal(hex, Colour.Hex(text));

    // From the table by which Sharma, Wu and Dalal test the formula (2005), each case for another turn of the hue.
    [Theory]
    [InlineData(50, 2.6772, -79.7751, 50, 0, -82.7485, 2.0425)]
    [InlineData(50, 0, 0, 50, -1, 2, 2.3669)]
    [InlineData(50, 2.49, -0.001, 50, -2.49, 0.0009, 7.1792)]
    [InlineData(50, 2.49, -0.001, 50, -2.49, 0.0011, 7.2195)]
    [InlineData(50, 2.5, 0, 73, 25, -18, 27.1492)]
    [InlineData(90.8027, -2.0831, 1.4410, 91.1528, -1.6435, 0.0447, 1.4441)]
    [InlineData(2.0776, 0.0795, -1.1350, 0.9033, -0.0636, -0.5514, 0.9082)]
    public void Distances_are_those_of_the_published_table(double l1, double a1, double b1, double l2, double a2, double b2, double distance)
    {
        Assert.Equal(distance, Colour.DeltaE2000(new(l1, a1, b1), new(l2, a2, b2)), 4);
        Assert.Equal(distance, Colour.DeltaE2000(new(l2, a2, b2), new(l1, a1, b1)), 4);
    }

    [Fact]
    public void A_colour_has_its_place_to_the_last_digit()
    {
        Assert.Equal((10, 11, 12), Colour.Rgb("#0A0B0C"));
        Assert.Equal(new Lab(2.984630041904012, -0.11700077249761354, -0.5059173414530382), Colour.ToLab("#0A0B0C"));
    }
}
