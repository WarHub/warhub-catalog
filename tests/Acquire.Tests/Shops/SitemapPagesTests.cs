using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class SitemapPagesTests
{
    private const string Script = """<script>var BCData = {"product_attributes":{"sku":" B&amp;1 ","upc":"501-2"}}; var other = {};</script>""";

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static string Data(string fields) => $$"""<script type="application/ld+json">{"@type":"Product",{{fields}}}</script>""";

    [Theory]
    [InlineData("""{"@type":"Product","name":"Tank &amp; Crew | Shop","sku":"A1","gtin13":"5-0","brand":{"name":"Acme"}}""", true, "Tank & Crew", "A1", "50", "Acme")]
    [InlineData("""{"@type":"Product","name":"Tank - big"}""", true, "Tank - big", "B&1", "5012", null)] // what one source lacks, the other states
    [InlineData("""{"@type":"Product","sku":"A1"}""", true, "Headline", "B&1", "5012", null)] // a product without a name is none
    [InlineData("""{"@type":"Product","name":"| Shop"}""", false, "| Shop", null, null, null)]
    public void A_page_states_a_product_in_two_ways(string product, bool script, string name, string? sku, string? ean, string? brand) =>
        Assert.Equal(new(name, sku, ean, brand), SitemapPages.FactsOf($"<title>Title | Shop</title><h1 class=\"a\"> <b>Headline</b></h1><script type=\"application/ld+json\">{product}</script>{(script ? Script : "")}"));

    [Fact]
    public void Without_a_headline_the_title_is_the_name() => Assert.Equal("Tank", SitemapPages.FactsOf($"<title>Tank | Shop</title><h1><img></h1>{Script}")?.Name);

    [Theory]
    [InlineData("""<script type="application/ld+json">{"@type":"Brand","name":"a"}</script>""")]
    [InlineData("var BCData = {broken")]
    [InlineData("var BCData = [];")]
    [InlineData("var BCData = {\"product_attributes\":null};")]
    public void A_page_about_something_else_states_no_product(string page) => Assert.Null(SitemapPages.FactsOf($"<h1>Headline</h1>{page}"));

    [Fact]
    public void Pages_never_read_come_first_and_then_the_oldest() => Assert.Equal("/n1 /n2 /z /b /c", string.Join(' ', SitemapPages.Due(["/c", "/b", "/n2", "/z", "/n1"],
        new Map<DateOnly> { ["/z"] = new(2026, 1, 1), ["/b"] = new(2026, 1, 2), ["/c"] = new(2026, 1, 2) })));

    [Fact]
    public async Task Pages_are_read_as_far_as_the_budget_goes()
    {
        using var folder = new TestFolder();
        folder.Write("catalog/taxonomy/manufacturers.yaml", "manufacturers: [{slug: acme, name: Acme, vendorNames: [Acme]}, {slug: other, name: Other, vendorNames: [], gs1Prefixes: ['501']}]");
        folder.Write("evidence/products/shop/cursor.yaml", "{fetched: {/gone: '2026-01-01', /p/late: '2026-01-02', /p/failed: '2026-01-01'}}");
        var source = Yaml.Parse<Source>("{id: shop, kind: retailer, strategy: s, baseUrl: 'https://shop.test', scope: {sitemaps: ['https://shop.test/map'], urlInclude: /p/}}", "f");
        static string Page(string brand, string barcode) => Data($"\"name\":\"a\",\"brand\":\"{brand}\",\"gtin\":\"{barcode}\"");
        var site = new Site(new Map<string>
        {
            ["/map"] = $"<urlset>{string.Concat(new[] { "/p/%c5%82?a=1", "/p/2", "/p/3", "/p/4", "/p/failed", "/p/late", "/about" }.Select(path => $"<url><loc>https://shop.test{path}</loc></url>"))}</urlset>",
            ["/p/%c5%82?a=1"] = Page("Acme", "501") + """<script type="application/ld+json">{"@type":"BreadcrumbList","itemListElement":[{"name":"Home"}]}</script>""",
            ["/about"] = Page("Acme", "1"),
            ["/p/2"] = Page("Nobody", "5010"),
            ["/p/3"] = Page("Nobody", "4"),
            ["/p/4"] = "<html>",
            ["/p/failed"] = "500",
        });
        var sweep = await SitemapPages.Read(new(source, site.Client(), folder.Data, new(2026, 3, 1)) { Budget = 5 }, Stop);
        Assert.Equal("/p/%c5%82 acme, /p/2 other", string.Join(", ", sweep.Rows.Select(row => $"{row.Id} {row.Manufacturer}")));
        Assert.Equal(("https://shop.test/p/%c5%82?a=1", "501", "Home"), (sweep.Rows[0].Url, sweep.Rows[0].Ean, sweep.Rows[0].Hints["breadcrumbs"].Texts.Single()));
        Assert.Equal("/p/%c5%82 03-01, /p/2 03-01, /p/3 03-01, /p/4 03-01, /p/failed 01-01, /p/late 01-02",
            string.Join(", ", ((SitemapPages.Pages)sweep.Cursor!).Fetched.OrderBy(page => page.Key, StringComparer.Ordinal).Select(page => $"{page.Key} {page.Value:MM-dd}")));
        Assert.Equal((1, 1, false), (sweep.Counts!["extraction_failed"], sweep.Counts["skipped_unknown_manufacturer"], sweep.Full));
    }
}
