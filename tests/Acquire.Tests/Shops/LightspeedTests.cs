using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class LightspeedTests
{
    private static readonly MakerCodes Codes = new(new Map<Maker>
    {
        ["acme"] = new() { Slug = "acme", Name = "Acme", VendorNames = [], CodeStrip = ["ACM"], CodePattern = "[0-9]{5}" },
        ["other"] = new() { Slug = "other", Name = "Other", VendorNames = [] },
    });

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public void An_article_becomes_a_row()
    {
        var article = JsonSerializer.Deserialize<LightspeedArticle>("""
            {"id":1,"brand":{"title":"Acme "},"code":" W1P","sku":"no","ean":" 501 ","title":"Primer - W1","url":"primer.html","available":true,"image":77,"price":{"price_incl":3.75,"price_excl":3}}
            """, Json.Site)!;
        var row = Lightspeed.ToRow(article, "acme", new("7221", "eur"), "https://shop.test/en/", Codes);
        Assert.Equal(("1", "Primer", "https://shop.test/en/primer.html", "acme", " W1P", "501"), (row.Id, row.Name, row.Url, row.Manufacturer, row.Sku, row.Ean));
        Assert.Equal((new Prices(Eur: 3.75m), "in_stock", "https://cdn.webshopapp.com/shops/7221/files/77/image.jpg"), (row.Prices, row.Availability, row.ImageUrl));
        Assert.Equal("Acme ", row.Hints["vendor"].Text);

        var bare = Lightspeed.ToRow(article with { Code = "", Sku = "S", Ean = " ", Available = false, Image = "0", Price = new(0) }, "acme", new("7221", "eur"), "", Codes);
        Assert.Equal(("S", null, default, "out_of_stock", null), (bare.Sku, bare.Ean, bare.Prices, bare.Availability, bare.ImageUrl));
        Assert.Equal(default, Lightspeed.ToRow(article, "acme", new("7221", "pln"), "", Codes).Prices);
    }

    [Theory]
    [InlineData("Wet Palette - TL5051", "TL5051", "other", "Wet Palette")]
    [InlineData("Wet Palette - tl 5051", "ACM-TL5051P", "other", "Wet Palette")] // the pack's P
    [InlineData("Pigment - 35ml - 71391", "ACM 73191", "acme", "Pigment - 35ml")] // misprinted, but a code of the maker's
    [InlineData("Pigment - 35ml - 71391", "ACM 73191", "other", "Pigment - 35ml - 71391")]
    [InlineData("Sea Blue - 18ml -70898", "ACM 70898", "acme", "Sea Blue - 18ml")]
    [InlineData("Set – 12 colors – 70266", "70266", "acme", "Set – 12 colors")]
    [InlineData("Shade Paint - 24-15", "24-15", "other", "Shade Paint")]
    [InlineData(" Volume 2 - 154pag ", "75010", "acme", "Volume 2 - 154pag")]
    [InlineData("Drill - !", "TL5031", "acme", "Drill - !")]
    public void The_number_at_the_end_is_no_part_of_the_name(string title, string number, string maker, string name) =>
        Assert.Equal(name, Lightspeed.NameOf(title, number, maker, Codes));

    [Theory]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public async Task All_pages_are_read_by_title_and_a_listing_shorter_than_it_says_is_not_whole(int count, bool full)
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: retailer, strategy: s, baseUrl: 'https://shop.test', scope: {listing: /en/all/}}", "f");
        string Page(int pages, string products) => $$$"""{"shop":{"id":1,"currency":"eur"},"collection":{"count":{{{count}}},"pages":{{{pages}}},"products":{{{products}}}}}""";
        static string Article(int id, string brand) => $$"""{"id":{{id}},"title":"a","url":"a.html","brand":{{brand}}}""";
        var site = new Site(new Map<string>
        {
            ["/en/all/?format=json&limit=100&sort=asc"] = Page(2, $$"""{"1":{{Article(1, """{"title":"Acme Games"}""")}},"2":{{Article(2, "false")}}}"""),
            ["/en/all/page2.html?format=json&limit=100&sort=asc"] = Page(3, $$"""{"2":{{Article(2, "false")}}}"""),
            ["/en/all/page3.html?format=json&limit=100&sort=asc"] = Page(4, $$"""{"3":{{Article(3, """{"title":"Nobody"}""")}}}"""),
            ["/en/all/page4.html?format=json&limit=100&sort=asc"] = Page(4, "[]"),
        });
        var sweep = await Lightspeed.Read(new(source, site.Client(), folder.Data, default), Stop);
        Assert.Equal(("1", "https://shop.test/en/a.html"), (Assert.Single(sweep.Rows).Id, sweep.Rows[0].Url));
        Assert.Equal(("1 2 3", full), (string.Join(' ', sweep.Listed!.Order(StringComparer.Ordinal)), sweep.Full));
    }

    [Fact]
    public async Task An_answer_that_is_no_listing_is_a_fault()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: retailer, strategy: s, baseUrl: 'https://shop.test', scope: {listing: /en/all/}}", "f");
        var site = new Site(new Map<string> { ["/en/all/?format=json&limit=100&sort=asc"] = """{"shop":{"id":1},"collection":{"pages":1,"products":[]}}""" });
        await Assert.ThrowsAsync<JsonException>(() => Lightspeed.Read(new(source, site.Client(), folder.Data, default), Stop));
    }
}
