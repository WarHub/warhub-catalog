using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class StoreBarcodesTests
{
    private static readonly DateOnly Today = new(2026, 3, 10);

    private static Store Shop(string id, string more) => Yaml.Parse<Store>($"{{id: {id}, baseUrl: 'https://shop.test', rps: 1, {more}}}", "f");

    private static Task<StoreFile> Read(Site site, params Store[] stores) =>
        StoreBarcodes.Read(stores, stores.Select(store => store.Id).ToHashSet(StringComparer.Ordinal), null, Today, _ => site.Client(), TestContext.Current.CancellationToken);

    private static string Items(StoreFile file) => string.Join('\n', file.Items.Select(item => $"{item.Sku} {item.Ean} {item.Name} {item.Url} {item.Store}"));

    private static string Page(string sku, string barcode) => $"""<h1><b>Paint</b> {sku}</h1><i itemprop="sku" content="{sku}"></i><i itemprop="gtin13" content="{barcode}"></i>""";

    [Theory]
    [InlineData("""<a href="/shelf/3/">3</a>""")] // an empty page that links to itself
    [InlineData("""<a href="/blue-paint">Blue</a>""")] // the last page again
    [InlineData("301>/shelf")]
    [InlineData("404")]
    public async Task A_shelf_ends_where_nothing_new_is_and_what_the_shop_has_dropped_is_passed_over(string end)
    {
        var site = new Site(new Map<string>
        {
            ["/shelf"] = """<a href="/about">About</a>""", // nothing of ours, and yet not the end
            ["/shelf/2/"] = """<a href="https://shop.test/red-paint?a=1&amp;b=2">Red</a><a href="/blue-paint">Blue</a><a href="/old-paint">Old</a><a href="/a-kit">Kit</a>""",
            ["/shelf/3/"] = end,
            ["/red-paint?a=1&b=2"] = Page("R 1", "501"),
            ["/blue-paint"] = Page("B 1", ""),
            ["/old-paint"] = "410",
        });
        var file = await Read(site, Shop("one", "platform: pages, listings: [/shelf], nextPage: '/{n}/', urlMatches: paint"));
        Assert.Equal("R 1 501 Paint R 1 https://shop.test/red-paint?a=1&b=2 one", Items(file));
        Assert.Equal(new StoreSnapshot("https://shop.test", Today, Scanned: 3, WithBarcode: 1, Contributed: 1), file.Stores["one"]);
        Assert.Equal(7, site.Asked.Count); // with robots.txt
    }

    [Fact]
    public async Task A_shelf_that_never_ends_is_a_failure()
    {
        var site = new Site(Enumerable.Range(1, 501).ToDictionary(page => page == 1 ? "/shelf" : $"/shelf?p={page}", page => $"""<a class="product" href="/{page}">x</a><a href="/other">x</a>""", StringComparer.Ordinal));
        await Assert.ThrowsAsync<DataException>(() => Read(site, Shop("one", "platform: pages, listings: [/shelf], nextPage: '?p={n}'")));
    }

    [Fact]
    public async Task A_shelf_that_is_not_there_is_a_failure() =>
        await Assert.ThrowsAsync<FetchException>(() => Read(new Site(new Map<string>()), Shop("one", "platform: pages, listings: [/shelf]")));

    [Fact]
    public async Task A_page_that_fails_is_not_the_end_of_a_shelf()
    {
        var site = new Site(new Map<string> { ["/shelf"] = """<a href="/red">Red</a>""", ["/shelf?p=2"] = "500", ["/red"] = Page("R 1", "501") });
        await Assert.ThrowsAsync<FetchException>(() => Read(site, Shop("one", "platform: pages, listings: [/shelf], nextPage: '?p={n}'")));
    }

    [Fact]
    public async Task Only_links_to_products_are_followed_where_the_shop_marks_them()
    {
        var site = new Site(new Map<string> { ["/shelf"] = """<a href="/red" class="name">Red</a><a href="/like-paint">Also bought</a>""", ["/red"] = Page("R 1", "501") });
        var file = await Read(site, Shop("one", """platform: pages, listings: [/shelf], productLink: '<a href="([^"]+)" class="name"'"""));
        Assert.Equal((1, 1), (file.Stores["one"].Scanned, file.Items.Count));
        site = new(new Map<string> { ["/map.xml"] = "<url><loc>https://shop.test/red</loc></url>", ["/red"] = Page("R 1", "501") });
        Assert.Single((await Read(site, Shop("one", "platform: pages, listings: [/map.xml]"))).Items);
    }

    [Fact]
    public async Task What_the_address_says_is_not_asked_for()
    {
        var site = new Site(new Map<string>
        {
            ["/maps.xml"] = "<sitemapindex><sitemap><loc>https://shop.test/map-1.xml.gz</loc></sitemap></sitemapindex>",
            ["/map-1.xml.gz"] = "<urlset><url><loc>https://shop.test/acmea1-dark-red-501.html</loc></url><url><loc>https://shop.test/acmea2-blue-.html</loc></url><url><loc>https://shop.test/kit</loc></url></urlset>",
            ["/acmea2-blue-.html"] = Page("77", "502"),
        });
        var file = await Read(site, Shop("one", "platform: pages, sitemaps: [/maps.xml], inAddress: '^/acme(?<sku>a\\d+)-(?<name>.*)-(?<ean>\\d*)\\.html'"));
        Assert.Equal("A1 501 dark red https://shop.test/acmea1-dark-red-501.html one\nA2 502 Paint 77 https://shop.test/acmea2-blue-.html one", Items(file));
        Assert.Equal(["/robots.txt", "/maps.xml", "/map-1.xml.gz", "/acmea2-blue-.html"], site.Asked);
        Assert.Equal((2, 2), (file.Stores["one"].Scanned, file.Stores["one"].WithBarcode));
    }

    [Theory]
    [InlineData("""{"@type":"Product","name":"Red &amp; Blue","mpn":"M1","sku":"77","gtin":"501"}""", "M1 501 Red & Blue")]
    [InlineData("""{"@type":"Product","name":"Red","sku":"77","gtin13":"501;502"}""", "77 501;502 Red")]
    [InlineData("""{"@type":"Product","name":"Red","sku":"77"}""", "S1 509 Red heading")] // so the attributes are looked at
    [InlineData("""{"@type":"Product","name":"Red","gtin":"501"}""", null)]
    public void A_page_states_number_and_barcode_or_is_none(string product, string? expected)
    {
        var html = $"""<h1>Red<br>heading</h1><script type="application/ld+json">{product}</script><i itemprop="sku" content="S1"></i><i itemprop="gtin13" content="509"></i>""";
        var item = StoreBarcodes.ItemOn(html, "/red", Shop("one", "platform: pages"));
        Assert.Equal(expected, item is null ? null : $"{item.Sku} {item.Ean} {item.Name}");
    }

    [Theory]
    [InlineData("<dt>Capacity</dt> <dd>17ml</dd>", 17)]
    [InlineData("<dt>Capacity</dt> <dd>1,5l</dd>", null)]
    [InlineData("", null)]
    public void A_page_may_state_the_size(string size, int? expected)
    {
        const string Product = """<script type="application/ld+json">{"@type":"Product","name":"Red","sku":"77","gtin":"501"}</script>""";
        Assert.Equal(expected, StoreBarcodes.ItemOn(Product + size, "/red", Shop("one", "platform: pages, sizeOnPage: '<dt>Capacity</dt> *<dd>([0-9]+)ml</dd>'"))?.VolumeMl);
        Assert.Null(StoreBarcodes.ItemOn(Product + size, "/red", Shop("one", "platform: pages"))?.VolumeMl);
    }

    [Fact]
    public async Task Of_a_Shopify_shop_only_the_pages_of_paints_are_read_and_every_variant_counts()
    {
        const string Paint = """{"handle":"red","title":"Red 500ml","vendor":"ACME","product_type":"Paint"}""";
        var site = new Site(new Map<string>
        {
            ["/collections/cans/products.json?limit=250&page=1"] = $$"""
                {"products":[{{Paint}},{"handle":"a","title":"a 500ml","vendor":"Other","product_type":"Paint"},
                 {"handle":"b","title":"b 500ml","vendor":"Acme","product_type":"Kit"},{"handle":"c","title":"c 17ml","vendor":"Acme","product_type":"Paint"}]}
                """,
            ["/collections/cans/products.json?limit=250&page=2"] = """{"products":[]}""",
            ["/collections/new/products.json?limit=250&page=1"] = $$"""{"products":[{{Paint}}]}""",
            ["/collections/new/products.json?limit=250&page=2"] = """{"products":[]}""",
            ["/products/red.js"] = """{"title":"Red","variants":[{"sku":" R1 ","barcode":"501 "},{"sku":"R2","barcode":""},{"sku":"","barcode":"503"},{"sku":"R4","barcode":"504"}]}""",
        });
        var file = await Read(site, Shop("one", "platform: shopify, collections: [cans, new], vendors: [acme], includeTypes: [Paint], titleMatches: 500ml"));
        Assert.Equal("R1 501 Red https://shop.test/products/red one\nR4 504 Red https://shop.test/products/red one", Items(file));
        Assert.Equal((5, 2), (file.Stores["one"].Scanned, file.Stores["one"].WithBarcode));
    }

    [Fact]
    public async Task Where_the_shops_number_is_the_barcode_the_title_has_the_article_and_no_page_is_read()
    {
        var site = new Site(new Map<string>
        {
            ["/products.json?limit=250&page=1"] = """
                {"products":[{"handle":"red","title":"Red a-01 15ml","variants":[{"sku":"501 "}]},{"handle":"kit","title":"Kit","variants":[{"sku":"502"}]},
                 {"handle":"tape","title":"Tape A-02","variants":[{"sku":"503"},{"sku":"504"}]}]}
                """,
            ["/products.json?limit=250&page=2"] = """{"products":[]}""",
        });
        var file = await Read(site, Shop("one", "platform: shopify, titleMatches: '(?i)(?<sku>A-[0-9]+)'"));
        Assert.Equal("A-01 501 Red a-01 15ml https://shop.test/products/red one", Items(file));
    }

    [Fact]
    public async Task A_page_may_sell_a_whole_range()
    {
        var site = new Site(new Map<string>
        {
            ["/shelf"] = """<a href="/colors">x</a>""",
            ["/colors"] = """{"name":"Colors-a1 Red","sku":"501"},{"name":"Colors-a2 Blue","sku":"502"},{"name":"Tape","sku":"503"}""",
        });
        var file = await Read(site, Shop("one", """platform: pages, listings: [/shelf], onPage: '"name":"Colors-(?<sku>a[0-9]+) (?<name>[^"]*)","sku":"(?<ean>[0-9]+)"'"""));
        Assert.Equal("A1 501 Red https://shop.test/colors one\nA2 502 Blue https://shop.test/colors one", Items(file));
        Assert.Equal((2, 2), (file.Stores["one"].Scanned, file.Stores["one"].WithBarcode));
    }

    [Fact]
    public async Task The_first_shop_wins_an_article_and_a_shop_that_is_not_asked_keeps_what_it_said()
    {
        Site Selling(params (string Sku, string Barcode)[] paints) => new(paints.ToDictionary(paint => $"/{paint.Barcode}", paint => Page(paint.Sku, paint.Barcode), StringComparer.Ordinal)
            .Append(new("/shelf", string.Concat(paints.Select(paint => $"""<a href="/{paint.Barcode}">x</a>""")))).ToDictionary(StringComparer.Ordinal));
        Store[] stores = [Shop("one", "platform: pages, listings: [/shelf]"), Shop("two", "platform: pages, listings: [/shelf]")];
        var shops = new Map<Site> { ["one"] = Selling(("b", "502"), ("a", "503"), ("a", "501")), ["two"] = Selling(("a", "501"), ("c", "504")) };
        Task<StoreFile> Run(StoreFile? held, params string[] asked) =>
            StoreBarcodes.Read(stores, asked.ToHashSet(StringComparer.Ordinal), held, Today, store => shops[store.Id].Client(), TestContext.Current.CancellationToken);
        static string Short(StoreFile file) => string.Join(", ", file.Items.Select(item => $"{item.Sku} {item.Ean} {item.Store}"));

        var all = await Run(null, "one", "two");
        Assert.Equal("a 501 one, a 503 one, b 502 one, c 504 two", Short(all));
        Assert.Equal("one 3 of 3, two 1 of 2", string.Join(", ", all.Stores.Select(store => $"{store.Key} {store.Value.Contributed} of {store.Value.WithBarcode}")));

        shops["one"] = Selling(("d", "505"));
        var again = await Run(all, "one");
        Assert.Equal("c 504 two, d 505 one", Short(again));
        Assert.Equal(all.Stores["two"], again.Stores["two"]);

        shops["two"] = Selling(("e", "506"));
        Assert.Equal("d 505 one, e 506 two", Short(await Run(again, "two")));
    }
}
