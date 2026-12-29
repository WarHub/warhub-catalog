using System.Globalization;
using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class WooTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static readonly Source Shop = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, scope: {manufacturer: acme}}", "f");

    private static WooProduct Product(string json) => JsonSerializer.Deserialize<WooProduct>(json, Json.Site)!;

    [Fact]
    public void A_product_becomes_a_row()
    {
        var product = Product("""
            {"id":15,"name":"Tank &#8211; big\u00a0","permalink":"https://shop.test/tank/","sku":"T1","global_unique_id":"501-2","is_in_stock":false,"images":[{"src":"/1.jpg"}],
             "prices":{"price":"4999","regular_price":"5999","currency_minor_unit":2},"categories":[{"slug":"tanks"},{"slug":"army"}],"short_description":"<p>One resin tank.</p>","description":"<p>A story.</p>"}
            """);
        var mapping = new Mapping { GameSystem = new Map<string> { ["tanks"] = "war" }, Faction = new Map<string> { ["tanks"] = "blue", ["army"] = "red" } };
        var pages = new Woo.Pages { Gtin = new Map<string> { ["15"] = "9" }, Gone = new Map<string> { ["15"] = "410" } };
        var row = Woo.ToRow(product, "acme", pages, new("Acme", Currency.Eur), mapping, Shop);
        Assert.Equal(("15", "Tank – big\u00a0", "https://shop.test/tank/", "acme", "T1", "5012"), (row.Id, row.Name, row.Url, row.Manufacturer, row.Sku, row.Ean));
        Assert.Equal((new Prices(Eur: 59.99m), "/1.jpg", "out_of_stock"), (row.Prices, row.ImageUrl, row.Availability));
        Assert.Equal("""{"boxText":["One resin tank."],"categories":["army","tanks"],"faction":"red","gameSystem":"war","pageGone":"410"}""", JsonSerializer.Serialize(row.Hints, Json.Strict));
    }

    [Theory]
    [InlineData("TA 36 Brazilian  casualties", "Brazilian casualties", "TA 36")]
    [InlineData("TA 36 &#8211; Casualties", "Casualties", "TA 36")]
    [InlineData("TA 36", "TA 36", "77")]
    [InlineData("Set TA 36 Casualties", "Set TA 36 Casualties", "77")]
    public void A_number_at_the_start_of_the_name_is_the_code_if_a_name_is_left(string printed, string name, string sku)
    {
        var row = Woo.ToRow(new() { Id = 1, Name = printed, Sku = "77" }, "acme", new(), new("Acme", Currency.Gbp) { SkuInName = "[A-Z]{2} [0-9]+" }, new(), Shop);
        Assert.Equal((name, sku), (row.Name, row.Sku));
    }

    [Theory]
    [InlineData("5900", null, null, "59")]
    [InlineData("", "5900", 3, "5.9")]
    [InlineData("0", "100", 2, "0")]
    [InlineData(null, "by letter", 2, null)]
    public void Prices_count_the_smallest_coins(string? regular, string? price, int? decimals, string? amount) =>
        Assert.Equal(amount is null ? null : decimal.Parse(amount, CultureInfo.InvariantCulture), new WooPrices { RegularPrice = regular, Price = price, Decimals = decimals }.ListPrice);

    [Fact]
    public void Open_barcodes_come_first_and_every_page_has_its_turn()
    {
        var today = new DateOnly(2026, 3, 10);
        var turn = (today.DayNumber + 1) % 90;
        WooProduct Numbered(int id, string? barcode = null) => new() { Id = id, Name = "x", Permalink = "/", Barcode = barcode };
        var known = new Woo.Pages
        {
            DetailMisses = new Map<int> { ["1000"] = 2, [$"{turn + 90}"] = 3, [$"{turn + 91}"] = 3 },
            Gtin = new Map<string> { [$"{turn + 180}"] = "501", [$"{turn + 181}"] = "501" },
            Gone = new Map<string> { [$"{turn + 270}"] = "404" },
        };
        var due = Woo.Due([.. new[] { 270, 180, 181, 90, 91 }.Select(more => Numbered(turn + more)), Numbered(1000), Numbered(2000), Numbered(1500), Numbered(3000, "501"),
            Numbered(4000) with { Permalink = null }], known, today);
        Assert.Equal([1500, 2000, 1000, turn + 90, turn + 180, turn + 270], due.Select(product => product.Id));
    }

    [Theory]
    [InlineData("""<script type="application/ld+json">[{"@type":"Product"},{"@type":"Product","gtin":"501"}]</script>""", "501", null, null)]
    [InlineData("<html>", "9", null, null)] // a barcode we know stays
    [InlineData("<html>", null, 3, null)]
    [InlineData("301>/other", "9", null, "/other")]
    [InlineData("410", null, 2, "410")]
    [InlineData("404", null, 2, "404")]
    [InlineData("500", "9", null, null)]
    public async Task A_page_gives_a_barcode_or_is_gone(string page, string? barcode, int? misses, string? gone)
    {
        using var folder = new TestFolder();
        folder.Write("evidence/products/shop/cursor.yaml", barcode switch
        {
            "501" => "{gtin: {'1': '9'}, detailMisses: {'1': 1, '8': 1}}",
            "9" => "{gtin: {'1': '9', '8': '8'}}",
            _ => "{detailMisses: {'1': 2}, gone: {'1': '/old', '8': '404'}}",
        });
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {manufacturer: acme games, currency: gbp, gtinFromJsonLd: true}}", "f");
        var site = new Site(new Map<string>
        {
            ["/wp-json/wc/store/products?per_page=100&page=1"] = """[{"id":1,"name":"a","permalink":"https://shop.test/a","sku":""},{"id":1,"name":"again","permalink":"https://shop.test/a"}]""",
            ["/wp-json/wc/store/products?per_page=100&page=2"] = "[]",
            ["/a"] = page,
        });
        var turn = DateOnly.FromDayNumber(90 * 8000); // of product 1
        var sweep = await Woo.Read(new(source, site.Client(), folder.Data, turn), Stop);
        var pages = (Woo.Pages)sweep.Cursor!;
        Assert.Equal((barcode, barcode), (Assert.Single(sweep.Rows).Ean, pages.Gtin.GetValueOrDefault("1")));
        Assert.Equal((misses, gone), (pages.DetailMisses.TryGetValue("1", out var count) ? count : null, pages.Gone.GetValueOrDefault("1")));
        Assert.False(pages.Gtin.ContainsKey("8") || pages.Gone.ContainsKey("8") || pages.DetailMisses.ContainsKey("8")); // it is not listed any more
        Assert.Equal(("a", "acme", null, null, null), (sweep.Rows[0].Name, sweep.Rows[0].Manufacturer, sweep.Rows[0].Sku, sweep.Rows[0].Availability, sweep.Rows[0].ImageUrl));
    }

    [Fact]
    public async Task Pages_are_read_only_where_the_descriptor_says_so()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {manufacturer: acme, currency: gbp}}", "f");
        var site = new Site(new Map<string>
        {
            ["/wp-json/wc/store/products?per_page=100&page=1"] = """[{"id":1,"name":"a","permalink":"https://shop.test/a"}]""",
            ["/wp-json/wc/store/products?per_page=100&page=2"] = "[]",
        });
        var sweep = await Woo.Read(new(source, site.Client(), folder.Data, default), Stop);
        Assert.Equal((1, 2, true), (sweep.Rows.Count, site.Asked.Count, sweep.Full));
    }
}
