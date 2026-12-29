using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class AtomicMassTests
{
    private static readonly AtomicMass.Words Words = new(
        new Dictionary<int, string> { [1] = "Star Wars: Legion", [2] = "Marvel" }, new Dictionary<int, string> { [9] = "Unit" },
        new Dictionary<int, string> { [5] = "Star Wars: Legion Scum & Villainy", [6] = "Star Wars: Legion Rebels", [7] = "Avengers", [8] = "Marvel Rebels", [4] = "Marvel Wakanda" });

    private static readonly Source Shop = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, scope: {manufacturer: acme}}", "f");

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static AtomicMassProduct Product(string number, string button = "Buy Now", string more = "\"game_line\":[]") => JsonSerializer.Deserialize<AtomicMassProduct>($$"""
        {"slug":"wing","link":"https://shop.test/character/wing/","title":{"rendered":"X-Wing &amp;  Pilot"},{{more}},"yoast_head_json":{"og_image":[{"url":"/wing.webp"}]},
         "content":{"rendered":{{JsonSerializer.Serialize($"""
            <section><h1>{number}X-Wing</h1><a class="btn btn-style mt-3" href="/shop"
             target="_blank">{button}</a></section><section><span class="product-code">SWQ999</span><a class="btn btn-style" href="/">Buy Now</a></section>
            """)}} } }
        """, Json.Site)!;

    [Fact]
    public void A_product_becomes_a_row()
    {
        var row = AtomicMass.ToRow(Product("<span class=\"product-code\"> SWQ164 </span>", more: """ "game_line":[1,2],"product_type":[9],"faction":[4,5,6,7,8] """), "acme", Words, Shop)!;
        Assert.Equal(("wing", "X-Wing & Pilot", "https://shop.test/character/wing/", "acme", "SWQ164", "/wing.webp"), (row.Id, row.Name, row.Url, row.Manufacturer, row.Sku, row.ImageUrl));
        Assert.Equal("""{"factions":["Avengers","Rebels","Scum & Villainy","Wakanda"],"game":["Marvel","Star Wars: Legion"],"type":["Unit"]}""", JsonSerializer.Serialize(row.Hints, Json.Strict));
    }

    [Theory]
    [InlineData("Buy now", "in_stock")]
    [InlineData("Order Now", "in_stock")]
    [InlineData("Currently Unavailable", "out_of_stock")]
    [InlineData("Pre-Order Now", null)]
    public void The_button_in_the_banner_says_whether_it_can_be_bought(string button, string? availability) =>
        Assert.Equal(availability, AtomicMass.ToRow(Product("<span class=\"product-code\">A1</span>", button), "acme", Words, Shop)!.Availability);

    [Fact]
    public void The_number_of_another_product_further_down_is_not_this_ones() => Assert.Null(AtomicMass.ToRow(Product(""), "acme", Words, Shop));

    [Fact]
    public async Task Every_page_is_read()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {manufacturer: acme}}", "f");
        const string Fields = "slug%2Clink%2Ctitle%2Ccontent%2Cyoast_head_json.og_image%2Cgame_line%2Cproduct_type%2Cfaction";
        static string List(string kind, int page = 1, string fields = "id%2Cname") => $"/wp-json/wp/v2/{kind}?per_page=100&page={page}&_fields={fields}";
        static string Page(int pages, string items) => $"200+X-WP-TotalPages={pages}\n[{items}]";
        static string Item(string slug, string text) => $$$"""{"slug":"{{{slug}}}","link":"/","title":{"rendered":"a"},"content":{"rendered":"{{{text}}}"},"game_line":[3]}""";
        var site = new Site(new Map<string>
        {
            [List("game_line")] = Page(1, """{"id":3,"name":"Armada &amp; more"}"""),
            [List("product_type")] = Page(1, ""),
            [List("faction")] = Page(1, ""),
            [List("character", 1, Fields)] = Page(2, Item("a", "<span class='product-code'>1</span>")),
            [List("character", 2, Fields)] = Page(2, Item("b", """<span class=\"product-code\">2</span>""")),
        });
        var sweep = await AtomicMass.Read(new(source, site.Client(), folder.Data, default), Stop);
        Assert.Equal(("b", "Armada & more"), (Assert.Single(sweep.Rows).Id, sweep.Rows[0].Hints["game"].Texts.Single()));
        Assert.Equal((1, true), (sweep.Counts!["skipped_no_code"], sweep.Full));

        // Without its number of pages a list may be the first of many.
        var silent = new Site(new Map<string> { [List("game_line")] = "[]", [List("product_type")] = Page(1, ""), [List("faction")] = Page(1, ""), [List("character", 1, Fields)] = Page(1, "") });
        await Assert.ThrowsAsync<JsonException>(() => AtomicMass.Read(new(source, silent.Client(), folder.Data, default), Stop));
    }
}
