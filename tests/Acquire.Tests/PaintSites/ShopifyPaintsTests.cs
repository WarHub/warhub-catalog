using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class ShopifyPaintsTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static Source Shop(string scope) => Yaml.Parse<Source>($"{{id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {{currency: eur, {scope}}}}}", "f");

    private static ShopifyPaints.Options Options(string scope) => (ShopifyPaints.Options)Shop(scope).ScopeAs(typeof(ShopifyPaints.Options));

    [Theory]
    [InlineData("", true)]
    [InlineData("vendors: [other, acme games]", true)]
    [InlineData("vendors: [other]", false)]
    [InlineData("includeTypes: [Paint]", false)]
    [InlineData("includeTypes: ['']", true)] // the product has no type
    [InlineData("includeTypes: [Paint], includeTags: [Matt]", true)]
    [InlineData("includeTags: [Gloss]", false)]
    [InlineData("includeTags: [Matt], vendors: [other]", false)]
    [InlineData("includeCodes: '[0-9]{2}'", false)]
    [InlineData("includeCodes: '[0-9]{3}'", true)]
    public void A_shop_that_sells_more_than_paint_is_read_in_part(string scope, bool isRead)
    {
        Assert.Equal(isRead, Options(scope).Takes(new() { Handle = "a", Title = "a", Vendor = "Acme Games", ProductType = "", Tags = ["Matt"], Variants = [new() { Sku = "123" }] }));
    }

    [Fact]
    public void A_product_without_a_number_is_none_of_those_with_the_wanted_numbers() =>
        Assert.False(Options("includeCodes: '[0-9]+'").Takes(new() { Handle = "a", Title = "a" }));

    [Fact]
    public async Task Shelves_and_then_the_whole_shop_are_read_and_each_product_once()
    {
        using var folder = new TestFolder();
        const string Paint = """{"handle":"red","title":"Red 18ml","vendor":"Acme Games","product_type":"Paint","tags":["b","A"],"body_html":"<img alt=\"5 ml\">\n3&nbsp;x 18ML, 18 ml<p>Powder</p>30 g","images":[{"src":"/1.jpg"}],"variants":[{"sku":"R1","price":"3.50","grams":25,"available":true}]}""";
        static string Products(params string[] products) => $$"""{"products":[{{string.Join(',', products)}}]}""";
        var site = new Site(new Map<string>
        {
            ["/en/collections/matt/products.json?limit=250&page=1"] = Products(Paint),
            ["/en/collections/matt/products.json?limit=250&page=2"] = Products(),
            ["/en/collections/basic/products.json?limit=250&page=1"] = Products(Paint.Replace("Red 18ml", "Another name", StringComparison.Ordinal)),
            ["/en/collections/basic/products.json?limit=250&page=2"] = Products(),
            ["/en/products.json?limit=250&page=1"] = Products("""{"handle":"shirt","title":"Shirt with paint","vendor":"Acme Games","product_type":"paint"}""", """{"handle":"cup","title":"Cup","vendor":"Unknown","product_type":"Paint"}""",
                """{"handle":"blue","title":"Blue","vendor":"Acme Games","product_type":"Paint","variants":[{"sku":"","grams":0}]}"""),
            ["/en/products.json?limit=250&page=2"] = "400",
            ["/en/products/red.js"] = """{"variants":[{"barcode":"5012345678900"}]}""",
        });
        var source = Shop("pathPrefix: /en, collections: [matt, basic], storeWide: true, includeTypes: [Paint], sizes: true");
        var sweep = await ShopifyPaints.Read(new(source, site.Client(), folder.Data, default), Stop);
        Assert.False(sweep.Full); // Shopify ended the list
        Assert.Equal("blue cup red shirt", string.Join(" ", sweep.Listed!.Order(StringComparer.Ordinal)));
        Assert.Equal("""
            red Red 18ml R1 5012345678900 {"category":"paint","collections":["basic","matt"],"grams":25,"productType":"Paint","sizes":["18 ml","3 x 18 ml","30 g"],"tags":["A","b"]}
            blue Blue   {"category":"paint","productType":"Paint"}
            """, string.Join('\n', sweep.Rows.Select(row => $"{row.Id} {row.Name} {row.Sku} {row.Ean} {JsonSerializer.Serialize(row.Hints, Json.Strict)}")), ignoreLineEndingDifferences: true);
        Assert.Null(sweep.Rows[1].Sku);
        var paint = sweep.Rows[0];
        Assert.Equal(("https://shop.test/en/products/red", "acme", "/1.jpg", "in_stock", new Prices(Eur: 3.5m)), (paint.Url, paint.Manufacturer, paint.ImageUrl, paint.Availability, paint.Prices));
    }

    [Fact]
    public void The_text_of_a_box_is_kept_as_the_list_in_it()
    {
        var row = ShopifyPaints.ToRow(new(new() { Handle = "set", Title = "Red Set", Description = "Red<br>Blue" }, []), "acme", null, Options("manufacturer: acme"), Shop("contents: lines, contentsOf: set"));
        Assert.Equal(["Red", "Blue"], row.Hints["contentLines"].Texts);
    }

    [Fact]
    public async Task A_list_that_breaks_off_fails_the_source()
    {
        using var folder = new TestFolder();
        var site = new Site(new Map<string> { ["/products.json?limit=250&page=1"] = """{"products":[{"handle":"red","title":"Red"}]}""", ["/products.json?limit=250&page=2"] = "500" });
        await Assert.ThrowsAsync<FetchException>(() => ShopifyPaints.Read(new(Shop("manufacturer: acme"), site.Client(), folder.Data, default), Stop));
    }

    [Fact]
    public async Task A_shop_that_fills_its_bottles_elsewhere_and_states_no_barcode()
    {
        using var folder = new TestFolder();
        var site = new Site(new Map<string>
        {
            ["/products.json?limit=250&page=1"] = """{"products":[{"handle":"red-nº3","title":"Red  18ml ","vendor":"A factory","product_type":""}]}""",
            ["/products.json?limit=250&page=2"] = """{"products":[]}""",
        });
        var sweep = await ShopifyPaints.Read(new(Shop("manufacturer: acme, skipDetails: true"), site.Client(), folder.Data, default), Stop);
        var row = Assert.Single(sweep.Rows);
        Assert.Equal(("Red  18ml ", "https://shop.test/products/red-nº3", "acme", """{"category":"paint","productType":""}"""), (row.Name, row.Url, row.Manufacturer, JsonSerializer.Serialize(row.Hints, Json.Strict)));
        Assert.Equal(2, site.Asked.Count);
        Assert.True(sweep.Full);
    }
}
