using static WarHub.Catalog.Paints.Tests.Small;

namespace WarHub.Catalog.Paints.Tests;

public class FoundBarcodesTests
{
    private const string First = "9900000010010", Second = "9900000010027", Third = "9900000010034";

    [Fact]
    public void A_paint_without_a_barcode_gets_the_one_that_a_page_states()
    {
        var small = new Small { Upstream = ["Red|A1|Base|#FF0000", "Blue|A2|Base|#0000FF"], Found = $"{{red: {{url: https://a, ean: '{First}'}}}}" };
        Assert.Equal((First, null), (small["acme/red"].Ean, small["acme/blue"].Ean));
    }

    [Fact]
    public void A_barcode_that_the_paint_has_stays_the_first()
    {
        var small = new Small { Upstream = ["Red|A1|Base|#FF0000"], Published = [Was("acme/red", "Red", code: "A1", ean: Second)], Found = $"{{red: {{url: https://a, ean: '{First}', otherEans: ['{Second}', '{Third}']}}}}" };
        Assert.Equal(Second, small.Paint.Ean);
        Assert.Equal([First, Third], small.Paint.AdditionalEans);
    }

    [Theory]
    [InlineData("{pink: {url: https://a}}", "no paint has the id acme/pink")]
    [InlineData("{red: {url: https://a, ean: '9900000010011'}}", "9900000010011 is no barcode")]
    public void A_slip_stops_the_build(string found, string says) =>
        Assert.Equal([says], new Small { Upstream = ["Red|A1|Base|#FF0000"], Found = found }.Faults);
}
