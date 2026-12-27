using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class SetPagesTests
{
    [Fact]
    public async Task A_set_is_a_line_with_its_number_and_the_list_below_it()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("""
            id: shop
            kind: manufacturer
            catalog: paints
            strategy: s
            baseUrl: https://shop.test
            scope:
              manufacturer: acme
              pages: [/sets/, /tanks/]
              heading: '(?:Stock # )?(?<code>10[0-9]{3}):? ?(?<name>.*?)(?: \([0-9]{4}\))?'
              contents: codes
              contentsCode: 'P-[0-9]+'
              contentsAfter: '^contains'
            crossoverToProducts: {reason: r, category: paint-set, anyOf: [{codeMatches: '^10'}]}
            """, "f");
        var site = new Site(new Map<string>
        {
            ["/sets/"] = "<p>P-1 White<br>10001 Sea &amp; Sky (2022)</p>\n<p><img src='a.jpg'><b>Contains:</b><br>P-1 White<br>P-2; Red</p><h3>10002</h3><p>Contains<br>P-3<br>P-4</p><p>10001 Another</p>",
            ["/tanks/"] = "<p>10002 Known</p><p>Stock # 10003: Tanks</p><p>All colours</p><p>P-5<br>P-6</p>",
        });
        var sweep = await SetPages.Read(new(source, site.Client(), folder.Data, default), TestContext.Current.CancellationToken);
        Assert.True(sweep.Full);
        Assert.Equal(
            [
                ("10001", "Sea & Sky", "https://shop.test/sets/", """{"category":"paint-set","contentCodes":["P-1","P-2"]}"""),
                ("10002", "10002", "https://shop.test/sets/", """{"category":"paint-set","contentCodes":["P-3","P-4"]}"""),
                ("10003", "Tanks", "https://shop.test/tanks/", """{"category":"paint-set"}"""),
            ],
            sweep.Rows.Select(row => (row.Id, row.Name, row.Url!, JsonSerializer.Serialize(row.Hints, Json.Strict))));
        Assert.All(sweep.Rows, row => Assert.Equal((row.Id, "acme"), (row.Sku, row.Manufacturer)));
    }
}
