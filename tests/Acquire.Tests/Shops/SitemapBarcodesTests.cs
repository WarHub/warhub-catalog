using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class SitemapBarcodesTests
{
    private static string Sitemap(params string[] addresses) => $"<urlset>{string.Concat(addresses.Select(address => $"<url><loc>{address}</loc></url>"))}</urlset>";

    [Fact]
    public async Task An_address_states_the_barcode_of_a_product_that_we_have()
    {
        using var folder = new TestFolder();
        folder.Write("catalog/taxonomy/manufacturers.yaml", """manufacturers: [{slug: acme, name: Acme, codePattern: '[A-Z][0-9]+', vendorNames: []}, {slug: other, name: Other, codePattern: '[A-Z][0-9]+', vendorNames: []}]""");
        folder.Write("catalog/products/acme.yaml", "{manufacturer: acme, products: [{id: acme/T1, productCode: T1, name: Tank, category: other, status: current, evidence: ['shop:1']}]}");
        var source = Yaml.Parse<Source>("""
            id: db
            kind: barcode-db
            strategy: s
            scope:
              sitemaps: [/one.xml, /two.xml]
              makers:
                Acme: '/(?<id>[0-9]+)-acme-(?<sku>[a-z][0-9]+)-(?<name>.*)-(?<ean>[0-9]{8,14})\.html$'
                Other: '/(?<id>[0-9]+)-other-(?<sku>[a-z][0-9]+)-(?<name>.*)-(?<ean>[0-9]{8,14})\.html$'
            """, "f");
        var site = new Site(new Map<string>
        {
            ["/one.xml"] = Sitemap("https://shop.test/a/7-acme-t1-big-tank-5012345678900.html", "https://shop.test/a/8-acme-t1-no-barcode.html", "https://shop.test/a/9-acme-t2-unknown-5012345678917.html"),
            ["/two.xml"] = Sitemap("https://shop.test/b/7-acme-t1-again-5012345678900.html", "https://shop.test/a/10-other-t1-boat-5012345678924.html"),
        });
        var sweep = await SitemapBarcodes.Read(new(source, site.Client(), folder.Data, default), TestContext.Current.CancellationToken);
        Assert.True(sweep.Full);
        Assert.Equal(new("7", "big tank") { Url = "https://shop.test/a/7-acme-t1-big-tank-5012345678900.html", Manufacturer = "acme", Sku = "T1", Ean = "5012345678900", Hints = sweep.Rows[0].Hints }, sweep.Rows.Single());
        Assert.Equal((2, 2), (sweep.Counts!["skipped_unknown_code"], site.Asked.Count));
    }

    [Fact]
    public async Task Where_the_address_lacks_the_barcode_the_page_of_a_product_without_one_is_read()
    {
        using var folder = new TestFolder();
        folder.Write("catalog/taxonomy/manufacturers.yaml", """manufacturers: [{slug: acme, name: Acme, codePattern: '[A-Z][0-9]+', vendorNames: [Acme Hobby]}, {slug: other, name: Other, codePattern: '[A-Z][0-9]+', vendorNames: []}]""");
        folder.Write("catalog/products/acme.yaml", """
            manufacturer: acme
            products:
            - {id: acme/T1, productCode: T1, name: Tank, category: other, status: current, evidence: ['shop:1']}
            - {id: acme/T2, productCode: T2, name: Boat, ean: '5012345678917', eanConfidence: provisional, category: other, status: current, evidence: ['shop:2']}
            - {id: acme/T3, productCode: T3, name: Cart, category: other, status: current, evidence: ['shop:3']}
            - {id: acme/T4, productCode: T4, name: Ship, category: other, status: current, evidence: ['shop:4']}
            """);
        var source = Yaml.Parse<Source>("""
            id: db
            kind: barcode-db
            strategy: s
            scope: {sitemaps: [/one.xml], makers: {Acme: '/p/(?<sku>T[0-9]+)-'}}
            """, "f");
        static string Page(string brand, string rest) => $$"""<script type="application/ld+json">{"@type": "Product", "name": "The Page", "brand": {"name": "{{brand}}"}{{rest}}}</script>""";
        var site = new Site(new Map<string>
        {
            ["/one.xml"] = Sitemap([.. Enumerable.Range(1, 5).Select(n => $"https://shop.test/p/T{n}-Thing.html")]),
            ["/p/T1-Thing.html"] = Page("Acme Hobby", ", \"gtin13\": \"5012345678900\""), ["/p/T3-Thing.html"] = Page("Acme", ""), ["/p/T4-Thing.html"] = Page("Other", ", \"gtin13\": \"5012345678931\""),
        });
        Assert.True(((SitemapBarcodes.Options)source.ScopeAs(typeof(SitemapBarcodes.Options))).ReadsPages);
        var sweep = await SitemapBarcodes.Read(new(source, site.Client(), folder.Data, new(2026, 1, 2)) { Budget = 9 }, TestContext.Current.CancellationToken);
        Assert.False(sweep.Full);
        var row = sweep.Rows.Single();
        Assert.Equal(("/p/T1-Thing.html", "The Page", "T1", "5012345678900"), (row.Id, row.Name, row.Sku, row.Ean));
        Assert.Equal((1, 1, 1, 4), (sweep.Counts!["skipped_unknown_code"], sweep.Counts["without_barcode"], sweep.Counts["skipped_other_maker"], site.Asked.Count));
        Assert.Equal(["/p/T1-Thing.html", "/p/T3-Thing.html", "/p/T4-Thing.html"], ((SitemapPages.Pages)sweep.Cursor!).Fetched.Keys.Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }
}
