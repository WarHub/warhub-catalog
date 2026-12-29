using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class PrestaShopTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, null)]
    [InlineData(Currency.Eur, 24.5)]
    public void A_product_becomes_a_row_with_the_list_price_where_we_know_the_currency(Currency? currency, double? price)
    {
        var product = JsonSerializer.Deserialize<PrestaProduct>("""
            {"id_product":"2","reference":"B2","name":"Death &amp;  Rats","url":"https://shop.test/en/ruins/2-death.html?from=shelf#a","category_name":"Ruins &amp; more",
             "cover":{"large":{"url":"/large.jpg"},"medium":{"url":"/medium.jpg"}},"regular_price_amount":24.5,"price_amount":19.9}
            """, Json.Site)!;
        var row = PrestaShop.ToRow(product, "acme", currency);
        Assert.Equal(("2", "Death & Rats", "https://shop.test/en/ruins/2-death.html", "acme", "B2"), (row.Id, row.Name, row.Url, row.Manufacturer, row.Sku));
        Assert.Equal(("/large.jpg", new Prices(Eur: (decimal?)price)), (row.ImageUrl, row.Prices));
        Assert.Equal("""{"categories":["Ruins & more"]}""", JsonSerializer.Serialize(row.Hints, Json.Strict));
    }

    [Fact]
    public void What_a_product_lacks_is_absent()
    {
        var product = JsonSerializer.Deserialize<PrestaProduct>("""{"id_product":3,"reference":"","name":"a","url":"/3","category_name":false,"cover":{"large":null,"medium":{"url":"/medium.jpg"}}}""", Json.Site)!;
        var row = PrestaShop.ToRow(product, "acme", null);
        Assert.Equal(("3", null, "/medium.jpg", 0), (row.Id, row.Sku, row.ImageUrl, row.Hints.Names.Count()));
    }

    [Fact]
    public async Task A_product_is_of_the_maker_that_the_shop_names_and_else_of_its_own()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', makerByVendor: {Acme Colours: acme}, scope: {manufacturer: acme, shelves: [/all]}}", "f");
        string[] makers = ["null", "\"\"", "\"Acme Colours\"", "\"Nobody We Know\""];
        var products = makers.Select((maker, at) => $$$"""{"id_product":{{{at}}},"name":"a","url":"/a","manufacturer_name":{{{maker}}}}""");
        var site = new Site(new Map<string> { ["/all?page=1"] = $$$"""{"products":[{{{string.Join(',', products)}}}],"pagination":{"pages_count":1}}""" });
        var rows = (await PrestaShop.Read(new(source, site.Client(), folder.Data, default), Stop)).Rows;
        (string?, string?)[] expected = [("acme", null), ("acme", null), ("acme", "Acme Colours"), (null, "Nobody We Know")];
        Assert.Equal(expected, rows.Select(row => (row.Manufacturer, row.Hints["vendor"].Text)));
    }

    [Fact]
    public async Task Every_page_of_every_shelf_is_read_as_data_and_a_product_on_two_of_them_once()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {manufacturer: acme, shelves: [/en/all, /en/new]}}", "f");
        static string Page(int number, int last) => $$$"""{"products":[{"id_product":{{{number}}},"name":"a","url":"/a"}],"pagination":{"pages_count":{{{last}}}}}""";
        var site = new Site(new Map<string> { ["/en/all?page=1"] = Page(1, 2), ["/en/all?page=2"] = Page(2, 3), ["/en/all?page=3"] = Page(3, 3), ["/en/new?page=1"] = Page(2, 2), ["/en/new?page=2"] = Page(4, 2) });
        var sweep = await PrestaShop.Read(new(source, site.Client(), folder.Data, default), Stop);
        Assert.Equal(("1 2 3 4", true), (string.Join(' ', sweep.Rows.Select(row => row.Id)), sweep.Full));
        Assert.Equal(("XMLHttpRequest", "application/json"), (site.Headers[^1].GetValues("X-Requested-With").Single(), site.Headers[^1].GetValues("Accept").Single()));
    }
}
