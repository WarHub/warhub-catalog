using System.Globalization;
using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class GwOldPageTests
{
    private const string Id = """<body class="test-page-prod-tmpl_product-prod1"> """;
    private const string Sold = """<button data-productid="prod1" data-skuid="99100000001" data-gtm-type="single product">""";
    private const string Another = """<button data-productid="prod12" data-skuid="99100000012" data-gtm-type="subscription"><span class="price">£9</span>""";

    private static string Title(string name) => $"""<meta property="og:title" content="{name}"/>""";

    private static string Own(string after) => $"""{Id}{Title("Tank | Games Workshop Webstore")}<h2 class="test-product-title">Tank</h2>{after}""";

    private static string Detail(string fields) => $$$"""<script>if (a) { x(); } var page = {"more":[{"skuId":"99100000012"}],"main":{"note":"{0} of {1}","part":{"skuId":"99100000013","name":"éééé"},"@type" : "ProductDetail","text":"} {",{{{fields}}}},"after":{"skuId":"99100000014"}};</script>""";

    private static string Record(string attributes) => $$$"""<script>gw.page = [{"attributes":{"product.title":["Other"]}},{"@type":"RecordDetail","record":{"attributes":{ {{{attributes}}} } } }];</script>""";

    private static readonly Source Shop = Yaml.Parse<Source>("{id: shop, kind: archive, strategy: s}", "f");
    private static readonly Source Boxes = Yaml.Parse<Source>("{id: boxes, kind: archive, strategy: s, scope: {contents: names, contentsOf: tank, contentsNot: brush}}", "f");

    private static string? Read(string html) => GwOldPage.Read(html, Shop) is not { } product ? null
        : string.Create(CultureInfo.InvariantCulture, $"{product.Sku ?? "?"} {product.Name} £{product.Prices.Gbp} {JsonSerializer.Serialize(product.Hints, Json.Strict)}");

    [Theory]
    [InlineData("""<span class="price a">£44</span>""" + Sold + Another, "99100000001 Tank £44 {\"soldAs\":\"single product\"}")]
    [InlineData("""<a href="/x?skuId=99100000001&amp;type=a&amp;productId=prod1">""" + Another, "99100000001 Tank £ {}")] // the price that follows is another product's
    [InlineData("""<a href="/x?skuId=99100000012&productId=prod12"><h4><span class="price">£9</span>""", "? Tank £ {}")]
    [InlineData("""<div id="main-details"><span class="price">£9</span>""", "? Tank £ {}")]
    public void In_the_markup_the_products_own_number_leads_to_its_code(string html, string expected) => Assert.Equal(expected, Read(Own(html)));

    [Theory]
    [InlineData("£20<sup>.50</sup>", "£20.50")]
    [InlineData(" £1,250", "£1250")]
    [InlineData("£0", "£")]
    public void A_price_in_the_markup_has_several_spellings(string markup, string expected) => Assert.Equal($"99100000001 Tank {expected} {{}}", Read(Own($"""<span class="price">{markup}</span><a data-productid="prod1" data-skuid="99100000001">""")));

    [Theory]
    [InlineData("Codex: Orks &amp; Goblins (All Languages) | Games Workshop | Webstore", "Codex: Orks & Goblins")]
    [InlineData("Tank - Big | Games Workshop Webstore", "Tank - Big")]
    [InlineData("Tank – Games Workshop - UK", "Tank")]
    [InlineData("", "In the title")]
    public void The_name_is_the_title_without_the_shop(string title, string expected) => Assert.Equal($"? {expected} £ {{}}", Read($"{Id}{Title(title)}<title>In the title | Games Workshop Webstore</title>"));

    [Theory]
    [InlineData("""<meta property="og:image" content="http://a/50x50/99100000002_Tank.jpg"/>""")]
    [InlineData("""<img src="http://a/50x50/99100000003_Other.jpg" class="small"/><img src="http://a/600x620/99100000002_Tank.jpg" class="main-image test-main-image"/>""")]
    [InlineData("""<script>var productMedia = [{"imgPath":"99100000002_a.jpg"},{"imgPath":"99100000003_b.jpg"}]</script>""")]
    public void Without_a_code_of_its_own_it_has_the_one_its_picture_is_named_after(string picture) =>
        Assert.Equal("99100000002 Tank £ {\"codeFrom\":\"picture\"}", Read(Own("""<a data-productid="prod1" data-skuid="123">""" + picture)));

    [Fact]
    public void A_page_of_several_products_or_of_none_is_no_products_page()
    {
        Assert.Null(Read($"{Id}<title></title>"));
        Assert.Null(Read(Own("""<a data-gtm-type="multi product bundle">""")));
        Assert.Null(Read(Own("").Replace("tmpl_product", "tmpl_multi_sku_product", StringComparison.Ordinal)));
        Assert.Null(Read(Title("Search results")));
    }

    [Fact]
    public void Without_the_products_title_every_price_is_another_products() => Assert.Equal("? Tank £ {}", Read($"""{Id}{Title("Tank")}<span class="price">£9</span>"""));

    [Theory]
    [InlineData("""
        "skuId":"99100000001","productName":"Codex:  Orks","displayName":"Codex: Orks (hb)","price":"25.0","currencyCode":"GBP","launchDate":"22/9/2017","isExternalDigital":false,"isMadeToOrder":false,
        "productFieldObject":{"dimension10":"GW: 40K - Orks|GW: 40K - Codexes","category":"GW: New|GW: 40K"},"gtmAttributes":{"type":"single product"}
        """, """99100000001 Codex: Orks £25.0 {"departments":["GW: New","GW: 40K"],"launchDate":"2017-09-22","shelves":["GW: 40K - Orks","GW: 40K - Codexes"],"soldAs":"single product"}""")]
    [InlineData("""
        "skuId":"99100000001","productName":"","displayName":"Codex: Orks &amp; Goblins","price":"25.0","currencyCode":"EUR","launchDate":"1/1/1975","isExternalDigital":true,"isMadeToOrder":true,"productFieldObject":null,"gtmAttributes":{"type":"single product"}
        """, """99100000001 Codex: Orks & Goblins £ {"madeToOrder":true,"soldAs":"external digital product"}""")]
    public void From_2017_the_smallest_object_around_the_mark_states_the_product(string fields, string expected) => Assert.Equal(expected, Read(Id + Detail(fields)));

    [Theory]
    [InlineData("""
        "sku.repositoryId":["99100000001"],"product.title":["Tank"],"product.displayName":["Tank (hb) (2015)"],"sku.price":["£1,050.00"],"sku.productType":["singleProductBundle"],
        "product.launchDate":["1560592500000"],"product.isMadeToOrder":["0"],"product.isExternalDigital":["0"],"analytics.productFieldObject":[{"category":"GW: New|GW: 40K"}]
        """, """99100000001 Tank £1050.00 {"departments":["GW: New","GW: 40K"],"launchDate":"2019-06-15","soldAs":"single product bundle"}""")]
    [InlineData("""
        "sku.repositoryId":["99100000001"],"product.title":["Brown"],"product.displayName":["Air: Brown (24ml) (2019)"],"product.specifiedDimensionValue":["Air"],"sku.price":["$5"],"sku.productType":[],"product.isMadeToOrder":["1"]
        """, """99100000001 Air: Brown (24ml) £ {"madeToOrder":true,"shelves":["Air"]}""")]
    [InlineData("\"product.displayName\":[\"Tank (2015)\"],\"product.isExternalDigital\":[\"1\"]", """? Tank £ {"soldAs":"external digital product"}""")]
    public void In_the_end_every_fact_is_a_list_of_one(string attributes, string expected) => Assert.Equal(expected, Read(Record(attributes)));

    [Theory]
    [InlineData("This pot contains 24ml of paint", 24)]
    [InlineData("Each can contains 400 ml of primer", 400)]
    [InlineData("One tub contains 40ml", 40)]
    [InlineData("Our primer, in a handy 400 ml can", 400)]
    [InlineData("Thin it with 5ml of water", null)]
    public void The_text_says_what_a_pot_holds(string text, int? size) => Assert.Equal($"? Tank £ {(size is null ? "{}" : $"{{\"volumeMl\":{size}}}")}", Read(Own(text)));

    [Theory]
    [InlineData("<p>Two paints are included:</p><p>Red<br/>Blue</p>", "Red,Blue")]
    [InlineData("All for a tank. This collection includes: 1 Red, 2 Dark&nbsp;Blue , 1&nbsp;‘Grey,1 Black and 1 Large Brush. It's non-toxic, and safe.", "1x Red,2x Dark Blue,1x ‘Grey,1x Black")]
    [InlineData("The best - red, blue and more. It includes three paints - Red, Blue, and Green.", "Red,Blue,Green")]
    [InlineData("All you need, which includes Red, Blue and Green.", "Red,Blue,Green")]
    [InlineData("This set contains:<br>1 pot of Red<br>2 pots of Blue<br>1 Brush", "1x Red,2x Blue")]
    [InlineData("For your tank: big, green and mean.", "")]
    public void A_box_says_what_is_in_it_on_lines_or_in_a_sentence(string text, string paints)
    {
        var markup = Own($"""<div class="test-description"><h3>About</h3><div class="content">{text}</div></div><div class="content">Red<br>Blue</div>""");
        var script = $$"""{{Id}}{{Detail("\"skuId\":\"99100000001\",\"productName\":\"Tank\"")}}<script>x = {"productInfoDescription": {{JsonSerializer.Serialize(text)}}};</script>""";
        Assert.All([markup, script], html => Assert.Equal(paints, string.Join(',', GwOldPage.Read(html, Boxes)!.Hints["contentNames"].Texts)));
        Assert.Empty(GwOldPage.Read(markup, Shop)!.Hints["contentNames"].Texts);
    }
}
