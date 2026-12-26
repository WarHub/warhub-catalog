using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class OpenCartPaintsTests
{
    private static string Tile(int id, string name, string price) => $"""
        <div class="product-thumb"><div class="image"><a href="https://shop.test/shelf?product_id={id}"><img src="/wait.gif" data-src="https://shop.test/image/cache/a%20{id} b-228x228.jpg" alt="{name}"></a></div><p>{price}</p></div>
        <div class="product-thumb quick"><a href="https://shop.test/shelf?product_id={id}">{name}</a></div>
        """;

    [Fact]
    public async Task Every_page_of_a_shelf_is_read_and_the_first_shelf_names_the_range()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("""
            {id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {manufacturer: acme, currency: eur, code: 'MRP-[0-9]+', codes: {Thinner: T-1},
             shelves: [{path: new paints, label: New}, {path: paints, label: All}]}}
            """, "f");
        var site = new Site(new Map<string>
        {
            ["/new%20paints?limit=100&page=1"] = Tile(5, "MRP-5  Red &amp; Blue", "4.50€") + "Showing 1 to 1 of 2 (2 Pages)",
            ["/new%20paints?limit=100&page=2"] = Tile(6, "Thinner", "0.00€") + "(2 Pages)",
            ["/paints?limit=100&page=1"] = Tile(5, "Another name", "1€") + Tile(7, "A cap for MRP-5", "") + "(1 Pages)",
        });
        var sweep = await OpenCartPaints.Read(new(source, site.Client(), folder.Data, default), TestContext.Current.CancellationToken);
        Assert.True(sweep.Full);
        Assert.Equal("""
            5 MRP-5 Red & Blue MRP-5 4.50 {"category":"paint","line":"New","lines":["All","New"]}
            6 Thinner T-1  {"category":"paint","line":"New"}
            7 A cap for MRP-5   {"category":"paint","line":"All"}
            """, string.Join('\n', sweep.Rows.Select(row => FormattableString.Invariant($"{row.Id} {row.Name} {row.Sku} {row.Prices.Eur} {JsonSerializer.Serialize(row.Hints, Json.Strict)}"))), ignoreLineEndingDifferences: true);
        Assert.Equal(("https://shop.test/index.php?route=product/product&product_id=5", "acme", "https://shop.test/image/a%205%20b.jpg"),
            (sweep.Rows[0].Url, sweep.Rows[0].Manufacturer, sweep.Rows[0].ImageUrl));
        site = new(new Map<string> { ["/new%20paints?limit=100&page=1"] = Tile(5, "MRP-5", "4.50€") }); // and it does not say how many pages there are
        await Assert.ThrowsAsync<FormatException>(() => OpenCartPaints.Read(new(source, site.Client(), folder.Data, default), TestContext.Current.CancellationToken));
    }
}
