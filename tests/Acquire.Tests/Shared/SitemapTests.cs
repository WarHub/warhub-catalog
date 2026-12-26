namespace WarHub.Catalog.Acquire.Tests;

public class SitemapTests
{
    private const string Pages = """
        <?xml version="1.0"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:image="http://www.google.com/schemas/sitemap-image/1.1">
        <url><loc> https://shop.test/a?b=1&amp;c=%7E </loc><image:image><image:loc>https://shop.test/a.jpg</image:loc></image:image></url><url><loc>https://shop.test/b</loc></url></urlset>
        """;

    [Fact]
    public async Task A_sitemap_lists_pages_or_other_sitemaps()
    {
        var site = new Site(new Map<string>
        {
            ["/sitemap.xml"] = "<sitemapindex><sitemap><loc>https://shop.test/1.xml</loc></sitemap><sitemap><loc>https://shop.test/2.xml</loc></sitemap></sitemapindex>",
            ["/1.xml"] = Pages,
            ["/2.xml"] = "<urlset><url><loc>https://shop.test/b</loc></url><url><loc>https://shop.test/c</loc></url></urlset>",
        });
        Assert.Equal(["https://shop.test/a?b=1&c=%7E", "https://shop.test/b", "https://shop.test/c"], await Sitemap.Addresses(site.Client(), "/sitemap.xml", TestContext.Current.CancellationToken));
        Assert.Equal(2, (await Sitemap.Addresses(site.Client(), "/1.xml", TestContext.Current.CancellationToken)).Count);
    }
}
