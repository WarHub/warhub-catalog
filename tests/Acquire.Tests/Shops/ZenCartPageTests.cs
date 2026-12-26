using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class ZenCartPageTests
{
    private const string Page = """
        <div id="navBreadCrumb"><a href="/">Home</a>: <a href="/?cPath=1">Paints &amp; Tools</a>: <a href="/?cPath=1_2">Paint Sets</a>: Rust Set</div>
        <h1 id="productName" class="a">Rust  Set</h1>
        <div id="productMainImage"><script>document.write('<a href="x"><img src="images/rust.jpg" alt="Rust Set" /></a>')</script></div>
        <h2 id="productPrices" class="a"><span class="normalprice">$1,025.50 </span><span class="salePrice">$20.00</span></h2>
        <div id="productDescription" class="a">Old Rust<br>Red Rust</div>
        <!--eof Product description -->
        <ul id="productDetailsList" class="a"><li>Model: A1-A2</li><li>Shipping Weight: 1lbs</li><li>Manufactured by: Acme</li></ul>
        <p>This product was added to our catalog on Tuesday 05 April, 2016.</p>
        """;

    private static readonly Source Shop = Yaml.Parse<Source>("{id: old, kind: archive, strategy: s, baseUrl: 'https://shop.test', scope: {contents: names, contentsOf: set}}", "f");

    [Fact]
    public void Each_fact_has_its_place()
    {
        var product = ZenCartPage.Read(Page, Shop, Currency.Usd)!;
        Assert.Equal(("Rust Set", "Acme", "A1-A2", 1025.50m, "/images/rust.jpg"), (product.Name, product.Maker, product.Sku, product.Prices.Usd, product.Picture));
        Assert.Equal("""{"contentNames":["Old Rust","Red Rust"],"listedDate":"2016-04-05","shelves":["Paints & Tools","Paint Sets"],"vendor":"Acme"}""", JsonSerializer.Serialize(product.Hints, Json.Strict));
    }

    [Fact]
    public void What_a_page_lacks_is_left_out()
    {
        var product = ZenCartPage.Read("""<h1 id="productName">Tank</h1><h2 id="productPrices"></h2><p>Now $5</p>""", Shop, Currency.Usd)!;
        Assert.Equal(new("Tank") { Hints = product.Hints }, product);
        Assert.Empty(product.Hints.Names);
        Assert.Null(ZenCartPage.Read("""<h1 id="productName"></h1>""", Shop, Currency.Usd));
    }

    [Theory]
    [InlineData("£5", Currency.Gbp, 5)]
    [InlineData("€ 5.00", Currency.Eur, 5)]
    [InlineData("$5", null, null)] // of which country?
    [InlineData("5", Currency.Usd, null)]
    public void A_price_has_a_sign_and_the_descriptor_says_whose_it_is(string printed, Currency? currency, int? price)
    {
        var prices = ZenCartPage.Read($"""<h1 id="productName">Tank</h1><h2 id="productPrices">{printed}</h2>""", Shop, currency)!.Prices;
        Assert.Equal(currency is { } known ? Prices.Of(known, price) : default, prices);
    }
}
