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

    [Fact]
    public void What_a_page_states_counts_before_the_barcode_made_of_an_item_number()
    {
        var small = new Small
        {
            Maker = "barcodeBlock: '9900000'\nbarcodeCodes: '85[0-9]{3}'", Upstream = ["Red|TS-1|Sprays|#FF0000", "Blue|TS-2|Sprays|#0000FF"],
            Enrich = "{Red|Sprays: {itemNumber: '85001', source: mfr-acme, sourceUrl: https://a}, Blue|Sprays: {itemNumber: '85002', source: mfr-acme, sourceUrl: https://a}}",
            Found = $"{{red: {{url: https://a, ean: '{First}'}}}}",
        };
        Assert.Equal((First, "9900000850029"), (small["acme/red"].Ean, small["acme/blue"].Ean));
        Assert.Empty(small["acme/red"].AdditionalEans);
    }

    [Fact]
    public void A_barcode_made_of_an_item_number_goes_to_no_paint_when_two_could_have_it_or_another_has_it()
    {
        var small = new Small
        {
            Maker = "barcodeBlock: '9900000'\nbarcodeCodes: '85[0-9]{3}'", Upstream = ["Red|TS-1|Sprays|#FF0000", "Blue|TS-2|Sprays|#0000FF", "Pink|TS-3|Sprays|#FF00FF", "Grey|G4|Base|#888888"],
            Enrich = "{Red|Sprays: {itemNumber: '85001', source: mfr-acme, sourceUrl: https://a}, Blue|Sprays: {itemNumber: '85001', source: mfr-acme, sourceUrl: https://a}, "
                + "Pink|Sprays: {itemNumber: '85003', source: mfr-acme, sourceUrl: https://a}}",
            Found = "{grey: {url: https://a, ean: '9900000850036'}}",
        };
        Assert.Equal((null, null, null, "9900000850036"), (small["acme/red"].Ean, small["acme/blue"].Ean, small["acme/pink"].Ean, small["acme/grey"].Ean));
    }

    [Theory]
    [InlineData("{pink: {url: https://a}}", "no paint has the id acme/pink")]
    [InlineData("{red: {url: https://a, ean: '9900000010011'}}", "9900000010011 is no barcode")]
    public void A_slip_stops_the_build(string found, string says) =>
        Assert.Equal([says], new Small { Upstream = ["Red|A1|Base|#FF0000"], Found = found }.Faults);
}
