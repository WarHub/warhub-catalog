using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class SitemapPaintsTests
{
    private const string Data = """
        <script type="application/ld+json">{"@type":"Product","name":"Dipping ink","sku":"501ES","gtin13":"05012345678900","image":["/1.jpg","/2.jpg"],
          "offers":[{"price":"2.75","priceCurrency":"eur","availability":"https://schema.org/PreOrder"},{"price":"9"}]}</script><script type="application/ld+json">{"@type":"Product","name":"Also bought"}</script>
        <span class="l">Code:</span> <span> 1709</span><div class="prose prose-product"><p>For 100 ml of water</p><p>Content: 1x Acrylic Paint 17ml</p></div>
        """;

    private static Source Shop(string more) => Yaml.Parse<Source>($"{{id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', {more}}}", "f");

    private static SitemapPaints.Options Options(Source source) => (SitemapPaints.Options)source.ScopeAs(typeof(SitemapPaints.Options));

    private static Row? RowOf(string html, Source source) =>
        SitemapPaints.FactsOf(html, new("7", "/7", "inks"), Options(source), source) is { } facts ? SitemapPaints.ToRow(new("7", "/7", "inks"), facts, "acme") : null;

    [Fact]
    public void A_page_with_data_for_search_engines_becomes_a_row()
    {
        var row = RowOf(Data, Shop("scope: {manufacturer: acme}"))!;
        Assert.Equal(("7", "Dipping ink", "/7", "acme", "1709", "05012345678900"), (row.Id, row.Name, row.Url, row.Manufacturer, row.Sku, row.Ean));
        Assert.Equal((new Prices(Eur: 2.75m), "/1.jpg", "pre_order"), (row.Prices, row.ImageUrl, row.Availability));
        Assert.Equal("""{"category":"paint","categorySlug":"inks","ml":17,"reference":"501ES"}""", JsonSerializer.Serialize(row.Hints, Json.Strict));
    }

    [Theory]
    [InlineData("""{"name":"Ink 60 ml - Red","sku":"A1","offers":{"price":0,"priceCurrency":"EUR"}}""", "Content: 17ml", 60)] // a price of 0 is none
    [InlineData("""{"name":"Html","sku":"A1","offers":{"price":9}}""", "Contents: 8x 17ml", null)] // of no currency
    [InlineData("""{"name":"Html","sku":"A1"}""", "<p>Contains pigments</p><p>For 100 ml of water</p>", null)]
    [InlineData("""{"name":"Html","sku":"A1"}""", "<p>Contains 2 brushes</p>CONTAINS 30ML", 30)]
    [InlineData("""{"name":"Html","sku":"A1"}""", "Content: a paint that is thinned with a little water, at most 5 ml", null)]
    [InlineData("""{"name":"Sample of 2.5 ml","sku":"A1"}""", "", null)] // half of a number is no size
    public void The_size_in_the_name_is_that_of_the_pot(string product, string text, int? ml)
    {
        var row = RowOf($"""<script type="application/ld+json">{product.Replace("{\"name", "{\"@type\":\"Product\",\"name", StringComparison.Ordinal)}</script><div class="prose prose-product">{text}</div>""", Shop("scope: {manufacturer: acme}"))!;
        Assert.Equal((ml, null, "A1", true), (row.Hints["ml"].Number, row.Prices.Eur, row.Sku, row.Hints["reference"].IsNone));
    }

    [Theory]
    [InlineData("<html>")]
    [InlineData("""<script type="application/ld+json">{"@type":"Product","sku":"1"}</script>""")]
    public void A_page_that_names_no_product_is_none(string html) => Assert.Null(RowOf(html, Shop("scope: {manufacturer: acme}")));

    [Fact]
    public void A_shop_without_such_data_is_read_by_patterns()
    {
        var source = Shop("""
            scope: {manufacturer: acme, currency: gbp, contents: codes, contentsCode: 'X-[0-9]', contentsOf: Set, page: {name: '<h1>(.*?)</h1>', mpn: '<i>(.*?)</i>', ean: '<b>(.*?)</b>', ml: '([0-9]+) ml', price: 'value="(.*?)"',
             imageUrl: 'href="(.*?)"', description: '<div>(.*?)</div>'}}
            """);
        var row = RowOf("<h1>\n Set &amp; more</h1><i>S1</i> <b>5060843 100102</b> 17 ml <a value=\"3.10\" href=\"/1.jpg\"><div>This set holds\nX-1, X-2 &lt;b&gt;</div>", source)!;
        Assert.Equal(("Set & more", "S1", "5060843100102", "https://shop.test/1.jpg", new Prices(Gbp: 3.1m)), (row.Name, row.Sku, row.Ean, row.ImageUrl, row.Prices));
        Assert.Equal("""{"category":"paint","categorySlug":"inks","contentCodes":["X-1","X-2"],"ml":17}""", JsonSerializer.Serialize(row.Hints, Json.Strict));
    }

    [Fact]
    public void A_shop_that_says_everything_in_its_data_needs_no_text_beside_it()
    {
        var source = Shop("""scope: {manufacturer: acme, shelves: '(?<="shelves":\[[^\]]*)"name":"([^"]*)"', contents: codes, contentsCode: 'X-[0-9]', contentsOf: Set}""");
        var row = RowOf("""
            <script type="application/ld+json">{"@type":"Product","name":"Set","sku":"S1","description":"X-1, X-2 Content: 30 ml","image":[{"@type":"ImageObject","contentUrl":"/1.jpg"},{"contentUrl":"/2.jpg"}]}</script>
            {"shelves":[{"id":2,"name":"Reds "},{"id":1,"name":"All"},{"id":3,"name":"All"},{"name":""}],"name":"Set"}
            """, source)!;
        Assert.Equal("/1.jpg", row.ImageUrl);
        Assert.Equal("""{"category":"paint","categorySlug":"inks","contentCodes":["X-1","X-2"],"ml":30,"shelves":["All","Reds"]}""", JsonSerializer.Serialize(row.Hints, Json.Strict));
    }

    [Fact]
    public void A_pattern_finds_what_the_data_leaves_out()
    {
        var source = Shop("""scope: {manufacturer: acme, page: {ml: '>([0-9]+)ml<', hex: 'background:(#[0-9a-f]{6})'}}""");
        var row = RowOf("""<b style="background:#f2cd7d"></b><i>20ml</i><script type="application/ld+json">{"@type":"Product","name":"Sand","sku":"A1","offers":{"price":4,"priceCurrency":"EUR"}}</script>""", source)!;
        Assert.Equal(("Sand", "A1", new Prices(Eur: 4m)), (row.Name, row.Sku, row.Prices));
        Assert.Equal("""{"category":"paint","categorySlug":"inks","hex":"#F2CD7D","ml":20}""", JsonSerializer.Serialize(row.Hints, Json.Strict));
    }

    [Fact]
    public void A_page_of_one_product_in_several_forms_becomes_a_row_for_each()
    {
        var source = Shop("scope: {manufacturer: acme}");
        const string page = """<script type="application/ld+json">{"@type":"ProductGroup","name":"Box","hasVariant":[{"@type":"Product","name":"Box (wood)","sku":"9"},{"@type":"Product","name":"Box (card)","sku":"10","gtin":"5012345678900"},{"@type":"Product","name":"Box"}]}</script>""";
        var rows = SitemapPaints.ToRows(new("7", "/7", null), SitemapPaints.FactsOf(page, new("7", "/7", null), Options(source), source)!, "acme");
        Assert.Equal([("7", "Box (wood)", "9", null), ("7-10", "Box (card)", "10", "5012345678900")], rows.Select(row => (row.Id, row.Name, row.Sku!, row.Ean)));
    }

    [Theory]
    [InlineData("urlInclude: shop", "https://shop.test/en/inks/8-b.html?a=1#top", "8", "inks")]
    [InlineData("productUrl: '-(?<id>[a-z0-9]+)$'", "https://shop.test/products/paint-a55105#top", "a55105", null)]
    public void An_address_says_which_product_it_is_and_on_which_shelf(string scope, string address, string id, string? shelf) =>
        Assert.Equal(new SitemapPaints.Product(id, address, shelf), Assert.Single(SitemapPaints.Products([address], Options(Shop($"scope: {{manufacturer: acme, {scope}}}")))));

    [Fact]
    public async Task Products_are_found_in_sitemaps_and_on_shelves_and_a_run_reads_some_of_their_pages()
    {
        using var folder = new TestFolder();
        var source = Shop("scope: {manufacturer: acme, sitemaps: ['https://shop.test/map.xml'], listings: ['https://shop.test/shelf?p=1'], urlInclude: /(inks|sets)/, contents: lines, contentsOf: ink}");
        var site = new Site(new Map<string>
        {
            ["/map.xml"] = "<urlset><url><loc>https://shop.test/en/inks/8-b.html</loc></url><url><loc>https://shop.test/en/inks/8-a.html</loc></url><url><loc>https://shop.test/en/brushes/9-c.html</loc></url><url><loc>https://shop.test/en/inks/</loc></url></urlset>",
            ["/shelf?p=1"] = """<a href="/en/sets/10-d.html?a=1&amp;b=2">set</a>""",
            ["/en/inks/8-a.html"] = Data.Replace("<p>For", "<p>Red</p><p>For", StringComparison.Ordinal),
            ["/en/sets/10-d.html?a=1&b=2"] = Data,
        });
        async Task<Sweep> Run() => await SitemapPaints.Read(new(source, site.Client(), folder.Data, default) { Budget = 1 }, TestContext.Current.CancellationToken);

        var first = await Run();
        Assert.Equal(("8", "https://shop.test/en/inks/8-a.html", false), (Assert.Single(first.Rows).Id, first.Rows[0].Url, first.Full));
        folder.Write("evidence/products/shop/cursor.yaml", JsonSerializer.Serialize(first.Cursor, first.Cursor!.GetType(), Json.Strict));
        var second = await Run();
        Assert.Equal((2, true), (second.Rows.Count, second.Full));
        Assert.Equal("https://shop.test/en/sets/10-d.html?a=1&b=2", second.Rows.Single(row => row.Id == "10").Url);
        Assert.Equal("""{"category":"paint","categorySlug":"inks","contentLines":["Red","For 100 ml of water","Content: 1x Acrylic Paint 17ml"],"ml":17,"reference":"501ES"}""",
            JsonSerializer.Serialize(second.Rows.Single(row => row.Id == "8").Hints, Json.Strict));
        Assert.Equal(JsonSerializer.Serialize(first.Rows[0], Json.Strict), JsonSerializer.Serialize(second.Rows.Single(row => row.Id == "8"), Json.Strict));
    }
}
