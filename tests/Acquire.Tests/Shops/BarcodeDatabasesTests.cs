using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class BarcodeDatabasesTests
{
    private static async Task<(Sweep Sweep, Site Site)> Read(string database, Map<string> answers, int? budget = null)
    {
        using var folder = new TestFolder();
        folder.Write("catalog/taxonomy/manufacturers.yaml", "manufacturers: [{slug: acme, name: Acme, vendorNames: [Zenith]}]");
        static string Product(string code, string barcode, string confidence) =>
            $"{{id: acme/{code}, name: a, manufacturer: acme, category: other, categoryBasis: unknown, status: current, ean: '{barcode}', eanConfidence: {confidence}, firstSeen: '2026-01-01', evidence: ['shop:{code}']}}";
        folder.Write("catalog/products/acme.yaml", $"{{manufacturer: acme, products: [{Product("C", "3", "provisional")}, {Product("B", "2", "provisional")}, {Product("A", "1", "confirmed")}]}}");
        var source = Yaml.Parse<Source>($"{{id: db, kind: barcode-db, strategy: s, baseUrl: '{Site.Address}', scope: {{db: {database}}}}}", "f");
        var site = new Site(answers);
        return (await BarcodeDatabases.Read(new(source, site.Client(), folder.Data, new(2026, 3, 1)) { Budget = budget }, TestContext.Current.CancellationToken), site);
    }

    [Fact]
    public async Task Uncertain_barcodes_are_asked_for_in_the_order_of_their_products()
    {
        var (sweep, site) = await Read("upcitemdb", new() { ["/prod/trial/lookup?upc=2"] = """{"items":[{"title":" Tank ","brand":"ACME"},{"title":"Other"}]}""" }, budget: 1);
        Assert.Equal(new("2", "Tank") { Ean = "2", Manufacturer = "acme", Hints = sweep.Rows[0].Hints }, sweep.Rows.Single());
        Assert.Equal((1, false), (site.Asked.Count, sweep.Full));
    }

    [Fact]
    public async Task An_article_of_somebody_else_is_no_witness()
    {
        var (sweep, _) = await Read("upcitemdb", new() { ["/prod/trial/lookup?upc=2"] = """{"items":[{"title":"Tank","brand":"Nobody"}]}""", ["/prod/trial/lookup?upc=3"] = """{"items":[]}""" });
        Assert.Empty(sweep.Rows);
        Assert.Equal((1, 1), (sweep.Counts!["mismatched_title"], sweep.Counts["misses"]));
    }

    [Fact]
    public async Task A_page_states_the_title_and_the_brand()
    {
        var (sweep, _) = await Read("go-upc", new()
        {
            ["/search?q=2"] = """<h1 class="product-name">Tank &amp; Crew</h1><table><tr><td class="metadata-label">Brand</td> <td>Zenith Ltd</td></tr></table>""",
            ["/search?q=3"] = "<h1>Not found</h1><p>Acme</p>",
        });
        Assert.Equal("Tank & Crew", sweep.Rows.Single().Name);
        Assert.Equal(1, sweep.Counts!["misses"]);
    }
}
