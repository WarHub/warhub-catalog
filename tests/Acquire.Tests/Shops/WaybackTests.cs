using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class WaybackTests
{
    private const string Index = "/cdx/search/cdx?url=old.test%2F%2A";
    private const string Page = """<script type="application/ld+json">{"@type":"Product","name":"Tank","sku":"A1","gtin13":"5-0","brand":"Acme Games"}</script>""";

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static Source Shop(string scope) => Yaml.Parse<Source>($"{{id: old, kind: archive, strategy: s, baseUrl: '{Site.Address}', makerByVendor: {{Old Acme: acme}}, scope: {{cdxUrlPattern: old.test/*, {scope}}}}}", "f");

    /// <summary>Reads with an index of today that has <paramref name="copies"/>.</summary>
    private static async Task<(Sweep Sweep, Site Site)> Read(string copies, Map<string> answers, string cursor = "", int? budget = null, string extractor = "shopify-jsonld")
    {
        using var folder = new TestFolder();
        folder.Write("catalog/taxonomy/manufacturers.yaml", "manufacturers: [{slug: acme, name: Acme, vendorNames: [Acme Games]}, {slug: other, name: Other, vendorNames: [], gs1Prefixes: ['501']}]");
        folder.Write("evidence/products/old/cursor.yaml", $"{{url_index: {{{copies}}}, last_enumerated: '2026-03-01', {cursor}}}");
        var site = new Site(answers);
        return (await Wayback.Read(new(Shop($"extractor: {extractor}"), site.Client(), folder.Data, new(2026, 3, 1)) { Budget = budget }, Stop), site);
    }

    private static string Copy(string path, string time = "20200101000000") => $"{path}: {{original: 'http://old.test{path}', timestamp: '{time}'}}";

    [Fact]
    public async Task The_index_is_asked_and_then_every_page_once()
    {
        using var folder = new TestFolder();
        folder.Write("evidence/products/old/cursor.yaml", "{url_index: {/p/gone: {original: 'http://old.test/p/gone', timestamp: '20190101000000'}}, read: {/p/gone: '20190101000000', /p/b: '20200101000000'}, reader: shopify-jsonld@1, last_enumerated: '2026-01-30'}");
        var source = Shop("extractor: shopify-jsonld, snapshotFrom: '2019', snapshotTo: '2021', urlInclude: '/p/', reEnumerateAfterDays: 30");
        var site = new Site(new Map<string>
        {
            [Index + "&from=2019&to=2021&showNumPages=true"] = "2\n",
            [Index + "&from=2019&to=2021&output=json&collapse=urlkey&fl=original,timestamp,statuscode&page=0"] =
                """[["original","timestamp","statuscode"],["http://old.test/p/a?x=1","20200101000000","200"],["http://old.test/p/a","20200301000000","200"],["http://old.test/p/a","20200401000000","404"]]""",
            [Index + "&from=2019&to=2021&output=json&collapse=urlkey&fl=original,timestamp,statuscode&page=1"] =
                """[["original","timestamp","statuscode"],["http://old.test/about","20200101000000","200"],["http://old.test/p/b","20200101000000","200"]]""",
            ["/web/20200301000000id_/http://old.test/p/a"] = Page,
        });
        var sweep = await Wayback.Read(new(source, site.Client(), folder.Data, new(2026, 3, 1)), Stop);
        Assert.Equal(new("/p/a", "Tank") { Url = "http://old.test/p/a", Manufacturer = "acme", Sku = "A1", Ean = "50", Archived = true, Hints = sweep.Rows[0].Hints }, sweep.Rows.Single());
        Assert.Equal(("20200301000000", false), (sweep.Rows[0].Hints["archiveTimestamp"].Text, sweep.Full));
        var cursor = (Wayback.Index)sweep.Cursor!;
        Assert.Equal("/p/a 20200301000000, /p/b 20200101000000", string.Join(", ", cursor.Read.OrderBy(page => page.Key, StringComparer.Ordinal).Select(page => $"{page.Key} {page.Value}")));
        Assert.Equal((new DateOnly(2026, 3, 1), "shopify-jsonld@1", 2), (cursor.AskedOn, cursor.Reader, cursor.Pages.Count));
    }

    [Fact]
    public async Task A_page_may_have_had_several_addresses_and_its_picture_may_still_be_at_the_shop()
    {
        using var folder = new TestFolder();
        folder.Write("catalog/taxonomy/manufacturers.yaml", "manufacturers: [{slug: acme, name: Acme, vendorNames: [Acme Games]}]");
        var source = Shop(@"extractor: shoper, everyCapture: true, manufacturer: Acme Games, servesPictures: true, pageNumber: '^/p/[^/]+/(\d+)$'");
        var site = new Site(new Map<string>
        {
            [Index + "&showNumPages=true"] = "1\n",
            [Index + "&output=json&fl=original,timestamp,statuscode&page=0"] =
                """[["original","timestamp","statuscode"],["http://old.test/p/tank/7","20200101000000","200"],["http://old.test/p/big-tank/7","20210101000000","200"]]""",
            ["/web/20210101000000id_/http://old.test/p/big-tank/7"] = """<h1 itemprop="name">Big Tank</h1><link itemprop="image" href="/gfx/7.jpg" />""",
        });
        var sweep = await Wayback.Read(new(source, site.Client(), folder.Data, new(2026, 3, 1)), Stop);
        Assert.Equal(("7", "Big Tank", "http://old.test/gfx/7.jpg"), sweep.Rows.Select(row => (row.Id, row.Name, row.ImageUrl)).Single());
    }

    [Fact]
    public async Task What_has_no_page_of_its_own_is_read_where_the_shop_shows_it()
    {
        static string Tile(string title, int number) => $"""<div data-product-id="{number}" data-category="Tanks" class="product"><a href="/p/tank-{number}/{number}" title="{title}"></a></div>""";
        using var folder = new TestFolder();
        folder.Write("catalog/taxonomy/manufacturers.yaml", "manufacturers: [{slug: acme, name: Acme, vendorNames: [Acme Games]}]");
        var source = Shop(@"extractor: shoper, everyCapture: true, manufacturer: Acme Games, urlInclude: '/p/', pageNumber: '^/p/[^/]+/(\d+)$', shownCode: '^(T\d+)', cdxShelves: [old.test/c/*], shelfInclude: '/c/tanks$'");
        var site = new Site(new Map<string>
        {
            [Index + "&showNumPages=true"] = "1\n",
            [Index + "&output=json&fl=original,timestamp,statuscode&page=0"] =
                """[["original","timestamp","statuscode"],["http://old.test/p/tank-1/1","20200101000000","200"],["http://old.test/p/tank-2/2","20200101000000","200"]]""",
            ["/cdx/search/cdx?url=old.test%2Fc%2F%2A&showNumPages=true"] = "1\n",
            ["/cdx/search/cdx?url=old.test%2Fc%2F%2A&output=json&fl=original,timestamp,statuscode&page=0"] =
                """[["original","timestamp","statuscode"],["http://old.test/c/tanks","20210101000000","200"],["http://old.test/c/tanks?sort=1","20210101000000","200"]]""",
            ["/web/20200101000000id_/http://old.test/p/tank-1/1"] = """<h1 itemprop="name">T1 Own Page</h1><meta itemprop="sku" content="T9_2020">""" + Tile("T3 Old Name", 3),
            ["/web/20210101000000id_/http://old.test/c/tanks"] = Tile("T1 Tile", 1) + Tile("T2 Lost Page", 2) + Tile("T3 New Name", 3) + Tile("No Number", 4),
        });
        var sweep = await Wayback.Read(new(source, site.Client(), folder.Data, new(2026, 3, 1)), Stop);
        Assert.Equal([("1", "T1 Own Page", "T1", "20200101000000"), ("T2", "T2 Lost Page", "T2", "20210101000000"), ("T3", "T3 New Name", "T3", "20210101000000")],
            sweep.Rows.Select(row => (row.Id, row.Name, row.Sku, row.Hints["archiveTimestamp"].Text)));
        Assert.Empty(sweep.Misread!);
    }

    [Theory]
    [InlineData("", 29, 0)]
    [InlineData("", 30, 1)]
    [InlineData(", reEnumerateAfterDays: 365", 364, 0)]
    public async Task The_index_is_asked_for_again_when_it_is_a_month_old(string scope, int days, int asked)
    {
        using var folder = new TestFolder();
        var today = new DateOnly(2026, 3, 1);
        folder.Write("evidence/products/old/cursor.yaml", $"last_enumerated: '{today.AddDays(-days):yyyy-MM-dd}'");
        var site = new Site(new Map<string> { [Index + "&showNumPages=true"] = "0" });
        await Wayback.Read(new(Shop($"extractor: shopify-jsonld{scope}"), site.Client(), folder.Data, today), Stop);
        Assert.Equal(asked, site.Asked.Count);
    }

    [Fact]
    public async Task An_archive_that_has_nothing_of_a_shop_has_no_pages()
    {
        using var folder = new TestFolder();
        var site = new Site(new Map<string> { [Index + "&showNumPages=true"] = "0\n" });
        var sweep = await Wayback.Read(new(Shop("extractor: shopify-jsonld"), site.Client(), folder.Data, new(2026, 3, 1)), Stop);
        Assert.Equal((0, 1), (sweep.Rows.Count, site.Asked.Count));
    }

    [Fact]
    public async Task A_page_of_several_products_gives_a_row_for_each_and_the_last_page_counts()
    {
        static string Guide(params int[] pots) => $$"""[{"bundles":[{"paints":[{{string.Join(',', pots.Select(pot => $$"""{"id":"9910000000{{pot}}","title":"Red {{pot}}","productTitle":"Citadel Base"}"""))}}]}]}]""";
        var (sweep, _) = await Read($"{Copy("/a")}, {Copy("/b")}, {Copy("/c")}", new()
        {
            ["/web/20200101000000id_/http://old.test/a"] = Guide(1, 2), ["/web/20200101000000id_/http://old.test/b"] = Guide(2, 3), ["/web/20200101000000id_/http://old.test/c"] = Guide(),
        }, extractor: "gw-paint-guides, manufacturer: Acme, potsMl: {Base: 12}");
        Assert.Equal(["99100000001 /a", "99100000002 /b", "99100000003 /b"], sweep.Rows.Select(row => $"{row.Id} {new Uri(row.Url!).AbsolutePath}").ToList());
        Assert.Empty(sweep.Misread!);
    }

    [Theory]
    [InlineData(null, 2)]
    [InlineData("'20050101000000/p': '20050101000000', '20090101000000/p': '20090101000000'", 0)]
    [InlineData("'20090101000000/p': '20090101000000'", 2)] // or the older copy would have the last word
    public async Task Copies_that_a_person_chose_are_read_without_the_index_and_the_newest_counts(string? read, int asked)
    {
        using var folder = new TestFolder();
        folder.Write("catalog/taxonomy/manufacturers.yaml", "manufacturers: [{slug: acme, name: Acme, vendorNames: []}]");
        if (read is not null) folder.Write("evidence/products/old/cursor.yaml", $"reader: reaper-paints@1\nread: {{{read}}}");
        var source = Yaml.Parse<Source>($"{{id: old, kind: archive, strategy: s, baseUrl: '{Site.Address}', scope: {{extractor: reaper-paints, manufacturer: Acme, copies: ['20090101000000 http://old.test/p', '20050101000000 http://old.test/p']}}}}", "f");
        var site = new Site(new Map<string>
        {
            ["/web/20050101000000id_/http://old.test/p"] = "<img alt=\"9001: RED\"><img alt=\"9002: BLUE\">", ["/web/20090101000000id_/http://old.test/p"] = "<img alt=\"09001: Red\">",
        });
        var sweep = await Wayback.Read(new(source, site.Client(), folder.Data, new(2026, 3, 1)), Stop);
        Assert.Equal(asked, site.Asked.Count);
        if (asked > 0) Assert.Equal(["09001 Red 20090101000000", "09002 BLUE 20050101000000"], sweep.Rows.Select(row => $"{row.Id} {row.Name} {row.Hints["archiveTimestamp"].Text}").Order(StringComparer.Ordinal).ToList());
        Assert.Equal(2, ((Wayback.Index)sweep.Cursor!).Read.Count);
    }

    [Theory]
    [InlineData("shopify-jsonld@1", "20200101000000", 0)]
    [InlineData("shopify-jsonld@1", "20190101000000", 1)] // the index has a better copy now
    [InlineData("shopify-jsonld@0", "20200101000000", 1)] // read by a reader that saw less
    [InlineData("gw-legacy@3", "20200101000000", 0)] // these words stand in the stored cursors
    [InlineData("zen-cart@1", "20200101000000", 0)]
    public async Task A_page_is_read_again_only_for_a_reason(string reader, string read, int asked)
    {
        var (_, site) = await Read(Copy("/p"), new() { ["/web/20200101000000id_/http://old.test/p"] = Page }, cursor: $"reader: {reader}, read: {{/p: '{read}'}}", extractor: reader.Split('@')[0]);
        Assert.Equal(asked, site.Asked.Count);
    }

    [Theory]
    [InlineData("302>https://web.archive.org/web/20190101000000id_/http://old.test/EN-gb/tank", "20190101000000")]
    [InlineData("302>/web/20190101000000id_/https://old.test/tank", null, "302>/web/20180101000000id_/https://old.test/en-GB/Tank")] // without the country and back
    [InlineData("302>/web/20190101000000id_/https://old.test/tank", null)] // the page without the country is another
    [InlineData("302>/web/20190101000000id_/http://old.test/", null)]
    [InlineData("404", null)]
    public async Task The_archive_may_send_us_to_another_copy_of_the_page(string answer, string? time, string? second = null)
    {
        var (sweep, site) = await Read(Copy("/en-GB/Tank"), new()
        {
            ["/web/20200101000000id_/http://old.test/en-GB/Tank"] = answer,
            ["/web/20190101000000id_/http://old.test/EN-gb/tank"] = Page,
            ["/web/20190101000000id_/http://old.test/"] = Page,
            ["/web/20190101000000id_/https://old.test/tank"] = second ?? Page,
            ["/web/20180101000000id_/https://old.test/en-GB/Tank"] = Page,
        });
        time ??= second is null ? null : "20180101000000";
        Assert.Equal(time, sweep.Rows.SingleOrDefault()?.Hints["archiveTimestamp"].Text);
        Assert.Equal(time is null ? 1 : 0, sweep.Counts!.GetValueOrDefault("moved"));
        Assert.Equal("20200101000000", ((Wayback.Index)sweep.Cursor!).Read["/en-GB/Tank"]);
        Assert.DoesNotContain(site.Asked, page => page.EndsWith("old.test/", StringComparison.Ordinal)); // it cannot lead back
    }

    [Theory]
    [InlineData("500", 3)]
    [InlineData("302>/web/20200101000000id_/http://old.test/p", 5)] // round and round
    public async Task A_page_that_could_not_be_had_stays_in_the_queue(string answer, int asked)
    {
        var (sweep, site) = await Read(Copy("/p"), new() { ["/web/20200101000000id_/http://old.test/p"] = answer });
        Assert.Empty(((Wayback.Index)sweep.Cursor!).Read);
        Assert.Equal((1, asked), (sweep.Counts!["detail_fetch_errors"], site.Asked.Count));
    }

    [Theory]
    [InlineData("<html>")]
    [InlineData("""<script type="application/ld+json">{"@type":"Product","sku":"A1"}</script>""")] // of which it does not say what it is
    public async Task A_copy_without_a_product_takes_back_what_was_read_from_it(string page)
    {
        var (sweep, _) = await Read(Copy("/none"), new() { ["/web/20200101000000id_/http://old.test/none"] = page });
        Assert.Equal("[/none, 20200101000000]", string.Join(' ', sweep.Misread!));
        Assert.Equal((0, 1), (sweep.Rows.Count, sweep.Counts!["extraction_failed"]));
    }

    [Theory]
    [InlineData("Acme Games", "5", "acme")]
    [InlineData("Old Acme", "5", "acme")] // a name that only this shop has for it
    [InlineData("Nobody", "5-01", "other")] // whose barcode it is
    [InlineData("Nobody", "5", null)]
    public async Task The_maker_is_known_by_its_name_or_its_barcode(string brand, string barcode, string? maker)
    {
        var page = Page.Replace("Acme Games", brand, StringComparison.Ordinal).Replace("5-0", barcode, StringComparison.Ordinal);
        var (sweep, _) = await Read(Copy("/p"), new() { ["/web/20200101000000id_/http://old.test/p"] = page });
        Assert.Equal(maker, sweep.Rows.SingleOrDefault()?.Manufacturer);
        Assert.Empty(sweep.Misread!); // it did hold a product
    }

    [Fact]
    public async Task A_run_reads_the_first_pages_of_the_queue()
    {
        var (_, site) = await Read($"{Copy("/b")}, {Copy("/a")}", [], budget: 1);
        Assert.Equal("/web/20200101000000id_/http://old.test/a", site.Asked.Single());
    }

    [Fact]
    public async Task Pictures_have_an_index_of_their_own()
    {
        using var folder = new TestFolder();
        const string images = "/cdx/search/cdx?url=old.test%2Fimages%2F%2A";
        var page = """<h1 id="productName">Tank</h1><div id="productMainImage"><img src="images/a.jpg"></div><h2 id="productPrices">$5</h2>""";
        var site = new Site(new Map<string>
        {
            [Index + "&from=2019&showNumPages=true"] = "1",
            [Index + "&from=2019&output=json&fl=original,timestamp,statuscode&page=0"] = """[["http://old.test/index.php?s=1&id=7","20210701000000","200"],["http://old.test/index.php?id=7","20210801000000","200"],["http://old.test/index.php?id=8","20210701000000","200"]]""",
            [images + "&showNumPages=true"] = "1",
            [images + "&output=json&fl=original,timestamp,statuscode,mimetype&page=0"] =
                """[["http://old.test/images/a.jpg","2019","200","image/jpeg"],["http://old.test/images/a.jpg","2020","200","image/jpeg"],["http://old.test/images/a.jpg","2021","200","text/html"],["http://old.test/images/a.jpg","2022","404","image/jpeg"]]""",
            ["/web/20210701000000id_/http://old.test/index.php?s=1&id=7"] = page,
            ["/web/20210701000000id_/http://old.test/index.php?id=8"] = page.Replace("a.jpg", "b.jpg", StringComparison.Ordinal),
        });
        var source = Shop("extractor: zen-cart, snapshotFrom: '2019', manufacturer: Acme, currency: usd, pageParam: id, asOf: '20210731', everyCapture: true, pictures: old.test/images/*");
        var sweep = await Wayback.Read(new(source, site.Client(), folder.Data, new(2026, 3, 1)), Stop);
        Assert.Equal($"/index.php?id=7 acme 5 {Site.Address}/web/2020id_/http://old.test/images/a.jpg; /index.php?id=8 acme 5 ", string.Join("; ", sweep.Rows.Select(row => $"{row.Id} {row.Manufacturer} {row.Prices.Usd} {row.ImageUrl}")));
    }

    [Theory]
    [InlineData("2020 2021 2022", null, "2022")]
    [InlineData("20200101120000 20210731120000 20210801000000", "20210731", "20210731120000")]
    [InlineData("202203 202201 202202", "2021", "202201")] // none so early: the first after it
    public void The_best_copy_is_the_newest_up_to_the_day(string times, string? asOf, string expected) =>
        Assert.Equal(expected, Wayback.Best(times.Split(' ').Select(time => new Wayback.Copy("http://a/", time)), asOf).Timestamp);

    [Theory]
    [InlineData("https://old.test:80/en-GB/Tank;jsessionid=1?a=1#b", null, "/en-GB/Tank")]
    [InlineData("HTTP://old.test/%C5%82", null, "/%C5%82")]
    [InlineData("http://old.test", null, "")]
    [InlineData("http://old.test/index.php?main_page=a&id=7&id=8", "id", "/index.php?id=7")]
    [InlineData("http://old.test/index.php?id=", "id", "/index.php")]
    [InlineData("http://old.test/index.php?main_page=a", "id", "/index.php")]
    public void A_page_is_known_by_its_path(string address, string? pageParam, string id) => Assert.Equal(id, Wayback.IdOf(address, pageParam));
}
