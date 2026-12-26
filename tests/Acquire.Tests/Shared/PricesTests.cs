namespace WarHub.Catalog.Acquire.Tests;

public class PricesTests
{
    [Fact]
    public void A_price_stands_in_its_currency_and_a_foreign_one_nowhere()
    {
        Assert.Equal(new Prices(Usd: 4.5m), Prices.Of(Prices.Parse("usd")!.Value, 4.5m));
        Assert.Null(Prices.Parse("SEK"));
    }

    [Theory]
    [InlineData("12.50", 12.5)]
    [InlineData("0.00", null)]
    [InlineData("", null)]
    public void A_printed_nought_is_no_price(string printed, double? price) => Assert.Equal((decimal?)price, Prices.Printed(printed));

    [Theory]
    [InlineData("12,50")]
    [InlineData("1,250.00")]
    public void A_comma_in_a_price_is_not_guessed_at(string printed) => Assert.Throws<FormatException>(() => Prices.Printed(printed));
}
