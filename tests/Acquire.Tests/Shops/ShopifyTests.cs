using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class ShopifyTests
{
    private static readonly Source Shop = Yaml.Parse<Source>("{id: shop, kind: retailer, strategy: shopify, baseUrl: 'https://shop.test', scope: {currency: gbp, contents: names, contentsOf: tank}}", "f");

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static ShopifyProduct Product(string json) => JsonSerializer.Deserialize<ShopifyProduct>(json, Json.Site)!;

    private static ShopifyProduct Product(string handle, string updated) => new() { Handle = handle, Title = handle, UpdatedAt = updated };

    [Theory]
    [InlineData("""{"products":[]}""", true)]
    [InlineData("400", false)] // where Shopify ends the list, there may be more
    public async Task A_list_ends_with_an_empty_page_or_where_Shopify_ends_it(string last, bool whole)
    {
        var site = new Site(new Map<string>
        {
            ["/products.json?limit=250&page=1"] = """{"products":[{"handle":"a","title":"first"},{"handle":"b","title":"b"}]}""",
            ["/products.json?limit=250&page=2"] = """{"products":[{"handle":"a","title":"again"}]}""",
            ["/products.json?limit=250&page=3"] = last,
        });
        var (products, isWhole) = await ShopifyShop.List(site.Client(), "/products.json", Stop);
        Assert.Equal("first b", string.Join(" ", products.Select(product => product.Title)));
        Assert.Equal(whole, isWhole);
    }

    [Theory]
    [InlineData("17.00", "20.00", 20)]
    [InlineData("35.00", "30.00", 35)]
    [InlineData("0.00", null, 0)]
    [InlineData("", "30.00", null)]
    [InlineData("call us", null, null)]
    public void The_price_is_the_one_without_the_sale(string price, string? before, int? listed) =>
        Assert.Equal(listed, new ShopifyVariant { Price = price, CompareAtPrice = before }.ListPrice);

    [Fact]
    public void A_product_becomes_a_row()
    {
        var product = Product("""
            {"handle":"tank","title":" Tank\u202f","vendor":"Acme","product_type":"Kit","tags":["b","A"],"body_html":"Hull<br>Gun","images":[{"src":"/1.jpg"},{"src":"/2.jpg"}],
             "created_at":"2019-03-01T10:00:00+01:00","published_at":"2019-04-01T00:30:00+01:00","variants":[{"id":1,"sku":"X 1","price":"12.50","available":false},{"id":2,"sku":"X 1","price":"9","available":true}]}
            """);
        var mapping = new Mapping { GameSystem = new Map<string> { ["Kit"] = "war" }, Category = new Map<string> { ["Kit"] = "vehicle" } };
        var row = Shopify.ToRow(Assert.Single(product.Articles()), "acme", "501", Currency.Usd, mapping, Shop);
        Assert.Equal(("tank", " Tank\u202f", "https://shop.test/products/tank", "acme", "X 1", "501"), (row.Id, row.Name, row.Url, row.Manufacturer, row.Sku, row.Ean));
        Assert.Equal((new Prices(Usd: 12.5m), "/1.jpg", "in_stock"), (row.Prices, row.ImageUrl, row.Availability));
        Assert.Equal("""{"category":"vehicle","contentNames":["Hull","Gun"],"gameSystem":"war","listedDate":"2019-04-01","productType":"Kit","tags":["A","b"],"vendor":"Acme"}""", JsonSerializer.Serialize(row.Hints, Json.Strict));
    }

    [Fact]
    public void What_a_shop_leaves_empty_is_not_said()
    {
        var row = Shopify.ToRow(Product("""{"handle":"a","title":"a","vendor":"","product_type":"","variants":[{"id":1,"sku":"","price":""}]}"""), "acme", null, Currency.Usd, new(), Shop);
        Assert.Equal((null, null, null), (row.Sku, row.ImageUrl, row.Availability));
        Assert.Empty(row.Hints.Names);
    }

    [Fact]
    public void Variants_with_codes_of_their_own_are_products_of_their_own()
    {
        var product = Product("""
            {"handle":"dice","title":"Dice","images":[{"src":"/all.jpg"}],"variants":[
             {"id":1,"title":"Red","sku":"R"},{"id":2,"title":"Blue","sku":"B","featured_image":{"src":"/b.jpg"}},{"id":3,"title":"Gift"}]}
            """);
        Assert.Equal([("dice?variant=1", "Dice: Red", "R", "/all.jpg"), ("dice?variant=2", "Dice: Blue", "B", "/b.jpg")], product.Articles().Select(article => (article.Handle, article.Title, article.Sku!, article.Picture!)));
    }

    [Fact]
    public void New_pages_are_read_first_then_the_open_ones_then_the_changed()
    {
        var known = new ShopifyBarcodes
        {
            Pages = new Map<ShopifyBarcodes.Read>
            {
                ["known"] = new("2026-01-01", "501"), ["given up"] = new("2026-01-01", DetailMisses: 3), ["open"] = new("2026-01-01", DetailMisses: 2),
                ["changed"] = new("2026-01-02", "502"), ["changed long ago"] = new("2026-01-01", DetailMisses: 3),
            },
        };
        var due = known.Due([Product("changed", "2026-02"), Product("changed long ago", "2026-02"), Product("open", "2026-01-01"), Product("known", "2026-01-01"), Product("given up", "2026-01-01"),
            Product("waiting", "2026-02"), Product("unseen b", "2026-02"), Product("unseen a", "2026-02")], new HashSet<string>(StringComparer.Ordinal) { "known", "waiting" });
        Assert.Equal("unseen a, unseen b, open, waiting, changed long ago, changed", string.Join(", ", due.Select(product => product.Handle)));
    }

    [Theory]
    [InlineData("""{"variants":[{"id":1,"barcode":""},{"id":2,"barcode":"501-1"}]}""", "a", "5011", null)]
    [InlineData("""{"variants":[{"id":1,"barcode":"501"},{"id":2,"barcode":"502"}]}""", "a?variant=2", "502", null)]
    [InlineData("""{"variants":[{"id":1,"barcode":"77"}]}""", "a", null, 3)] // a number of the shop's own
    [InlineData("""{"variants":[]}""", "a", null, 3)]
    [InlineData("""{"title":"changed","variants":[]}""", "a", null, 1)] // the shop has taken the barcode back, and it may have another soon
    [InlineData("500", "a", "500", 2)] // nothing was read, so nothing has changed
    [InlineData("429", "a", "500", 2)] // nor when the shop wants no more questions today
    public async Task A_page_decides_about_the_barcode_and_a_failure_does_not(string page, string handle, string? barcode, int? misses)
    {
        var run = new SourceRun(Shop, new Site(new Map<string> { ["/products/a.js"] = page }).Client(), new("no such folder"), new(2026, 1, 1));
        var isChanged = page is "500" or "429" || page.Contains("changed", StringComparison.Ordinal);
        var before = new ShopifyBarcodes { Pages = new Map<ShopifyBarcodes.Read> { [handle] = new("1", isChanged ? "500" : null, 2), ["not listed any more"] = new("1", "9") } };
        var after = await before.ReadDue(run, [Product(handle, isChanged ? "2" : "1")], new(), Stop, taken: "[0-9]{3,}");
        Assert.Equal((barcode, misses), (after.Of(handle), Assert.Single(after.Pages).Value.DetailMisses));
    }

    [Fact]
    public async Task What_no_run_had_time_for_stays_as_it_was()
    {
        var run = new SourceRun(Shop, new Site(new Map<string>()).Client(), new("no such folder"), new(2026, 1, 1)) { Budget = 0 };
        var known = new ShopifyBarcodes { Pages = new Map<ShopifyBarcodes.Read> { ["a"] = new("1", null, 1) } };
        var after = await known.ReadDue(run, [Product("a", "1"), Product("new", "1")], new(), Stop);
        Assert.Equal(("a", new ShopifyBarcodes.Read("1", null, 1)), (Assert.Single(after.Pages).Key, after.Pages["a"]));
    }

    [Fact]
    public async Task Shopify_gives_a_hundred_pages_and_the_shop_may_have_more()
    {
        using var folder = new TestFolder();
        var pages = Enumerable.Range(1, 101).ToDictionary(page => $"/products.json?limit=250&page={page}", page => $$"""{"products":[{"handle":"{{page}}","title":"a","vendor":"Acme"}]}""", StringComparer.Ordinal);
        var sweep = await Shopify.Read(new(Shop, new Site(pages).Client(), folder.Data, new(2026, 1, 1)) { Budget = 0 }, Stop);
        Assert.Equal((100, false), (sweep.Rows.Count, sweep.Full));
    }

    [Theory]
    [InlineData("", "dice 501")]
    [InlineData("variants: true, ", "dice?variant=1 501, dice?variant=2 502")] // both from one page
    public async Task Variants_are_rows_where_the_descriptor_says_so_and_a_makers_shop_needs_no_vendor(string variants, string rows)
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>($"{{id: shop, kind: manufacturer, strategy: shopify, baseUrl: 'https://shop.test', scope: {{{variants}currency: gbp, manufacturer: Acme}}}}", "f");
        var site = new Site(new Map<string>
        {
            ["/products.json?limit=250&page=1"] = """{"products":[{"handle":"dice","title":"Dice","vendor":"A factory","variants":[{"id":1,"sku":"R"},{"id":2,"sku":"B"}]}]}""",
            ["/products.json?limit=250&page=2"] = """{"products":[]}""",
            ["/products/dice.js"] = """{"variants":[{"id":1,"barcode":"501"},{"id":2,"barcode":"502"}]}""",
        });
        var sweep = await Shopify.Read(new(source, site.Client(), folder.Data, new(2026, 1, 1)), Stop);
        Assert.Equal((rows, 3), (string.Join(", ", sweep.Rows.Select(row => $"{row.Id} {row.Ean}")), site.Asked.Count));
        Assert.All(sweep.Rows, row => Assert.Equal("acme", row.Manufacturer));
    }

    [Fact]
    public async Task What_is_not_ours_gives_no_row_and_is_still_on_sale_and_a_number_of_the_shop_is_no_barcode()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: retailer, strategy: shopify, baseUrl: 'https://shop.test', scope: {currency: gbp, vendors: [ACME, other], tags: [ours], barcodeOf: '[0-9]{3,}'}}", "f");
        var site = new Site(new Map<string>
        {
            ["/products.json?limit=250&page=1"] = """
                {"products":[{"handle":"a","title":"a","vendor":"Acme"},{"handle":"b","title":"b","vendor":"Acme Games","tags":["ours"]},{"handle":"c","title":"c","vendor":"Other"},{"handle":"d","title":"d","vendor":"Acme Games"}]}
                """,
            ["/products.json?limit=250&page=2"] = """{"products":[]}""",
            ["/products/a.js"] = """{"variants":[{"id":1,"barcode":"77"}]}""",
        });
        var sweep = await Shopify.Read(new(source, site.Client(), folder.Data, new(2026, 1, 1)) { Budget = 1 }, Stop);
        Assert.Equal([("a", "acme", null), ("b", "acme", null)], sweep.Rows.Select(row => (row.Id, row.Manufacturer!, row.Ean)));
        Assert.Equal("a b c d", string.Join(' ', sweep.Listed!.Order(StringComparer.Ordinal)));
        Assert.True(sweep.Full);
        Assert.Equal((1, 1, 1), (sweep.Counts!["out_of_scope"], sweep.Counts["skipped_unknown_vendor"], sweep.Counts["barcodes_not_taken"]));
    }
}
