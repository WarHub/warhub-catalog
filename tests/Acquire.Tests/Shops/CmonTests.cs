using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class CmonTests
{
    private static string Map(params string[] paths) => $"<urlset>{string.Concat(paths.Select(path => $"<url><loc>{Site.Address}{path}</loc></url>"))}</urlset>";

    private static async Task<Sweep> Read(string third)
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>($"{{id: cmon, kind: manufacturer, strategy: s, baseUrl: '{Site.Address}', scope: {{manufacturer: Acme}}}}", "f");
        var site = new Site(new Map<string>
        {
            ["/wp-sitemap-posts-products-line-1.xml"] = Map("/products-line/z/", "/products-line/a/", "/products-line/broken/"),
            ["/products-line/a/"] = """<h1>Zombies &amp; Co</h1><a href="https://shop.test/products/tank/">Tank</a>""",
            ["/products-line/z/"] = """<h1>Zorro</h1><a href="https://shop.test/products/tank/"></a><a href="https://shop.test/products/car/"></a>""",
            ["/products-line/broken/"] = "500",
            ["/wp-sitemap-posts-products-1.xml"] = Map("/products/tank/", "/products/car/", "/products/third/"),
            ["/products/tank/"] = """<meta property="og:image" content="http://a/i.jpg" /><h1 class="a"> Tank&nbsp; Crew </h1>""",
            ["/products/car/"] = "<h1>Car</h1>",
            ["/products/third/"] = third,
        });
        return await Cmon.Read(new(source, site.Client(), folder.Data, new(2026, 3, 1)), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_product_belongs_to_the_first_line_that_shows_it()
    {
        var sweep = await Read("<h1>Third</h1>");
        Assert.Equal("car Car Zorro , tank Tank\u00a0 Crew Zombies & Co http://a/i.jpg, third Third  ", string.Join(", ", sweep.Rows.Select(row => $"{row.Id} {row.Name} {row.Hints["productLine"].Text} {row.ImageUrl}")));
        Assert.Equal((true, "acme", Site.Address + "/products/car/"), (sweep.Full, sweep.Rows[0].Manufacturer, sweep.Rows[0].Url));
    }

    [Theory]
    [InlineData("500")]
    [InlineData("<html>")]
    public async Task Only_when_every_page_was_read_can_a_product_be_missing(string third) => Assert.Equal((2, false), ((await Read(third)) is var sweep ? sweep.Rows.Count : 0, sweep.Full));
}
