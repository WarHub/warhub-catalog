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
}
