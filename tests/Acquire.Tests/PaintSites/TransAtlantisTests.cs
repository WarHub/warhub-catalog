using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class TransAtlantisTests
{
    [Fact]
    public async Task Each_line_of_the_table_is_a_paint()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {manufacturer: acme, page: /chart/}}", "f");
        static string Line(string picture, string number, string name, string barcode) => $"""
            <tr><td class="column-1">{picture}</td><td class="column-2">{number}</td><td class="column-3"> {name}</td>
            <td class="column-4">Wave One</td><td class="column-5">{barcode}</td></tr>
            """;
        var site = new Site(new Map<string>
        {
            ["/chart/"] = """<tr><th class="column-1">Pic</th><th class="column-2">SKU</th></tr>""" + Line("""<img width="9" src="/a&#038;b.png">""", "10001", "Doom &#038; Night<br>Black", "501") + Line("", "10002", "White", ""),
        });
        var sweep = await TransAtlantis.Read(new(source, site.Client(), folder.Data, default), TestContext.Current.CancellationToken);
        Assert.True(sweep.Full);
        Assert.Equal([("10001", "Doom & Night Black", "10001", "501", "https://shop.test/a&b.png"), ("10002", "White", "10002", null, null)],
            sweep.Rows.Select(row => (row.Id, row.Name, row.Sku!, row.Ean, row.ImageUrl)));
        Assert.Equal(("https://shop.test/chart/", "acme", """{"category":"paint","line":"Wave One"}"""), (sweep.Rows[0].Url, sweep.Rows[0].Manufacturer, JsonSerializer.Serialize(sweep.Rows[0].Hints, Json.Strict)));
    }
}
