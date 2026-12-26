using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class ReaperTests
{
    private static string Page(string products) => $"<script>\n  window.data = {{\n    paints: {products},\n    other: [1],\n  }};</script>";

    [Fact]
    public async Task A_paint_that_only_a_set_names_is_a_row_after_all_that_are_listed()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("""
            {id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {manufacturer: acme,
             linePages: [{path: /sets, line: Sets, kind: set}, {path: /core, line: Core, kind: single}]}}
            """, "f");
        var site = new Site(new Map<string>
        {
            ["/sets"] = Page("""
                [{"sku":"08900","name":"Triad","price":1250,"inventory":0,"images":[{"filename":"a.jpg"},{"filename":"b.jpg"}],"meta":{"color":["red","blue"]},"associatedProducts":[
                  {"sku":"09002","name":"Red","category":["Core"],"material":"paint","filename":false},{"sku":"09001","name":"Old Red","category":["Core","Old"],"material":"Paint"},
                  {"sku":"07001","name":"A figure","category":["Bones"],"material":"plastic"},{"sku":"07002","name":"?","category":["?"],"material":null}]}]
                """.Replace("\n", "", StringComparison.Ordinal)),
            ["/core"] = Page("""[{"sku":"09002","name":"Fire Red","price":359,"inventory":4,"images":[],"meta":{"color":[]}}]"""),
        });
        var sweep = await Reaper.Read(new(source, site.Client(), folder.Data, default), TestContext.Current.CancellationToken);
        Assert.True(sweep.Full);
        Assert.Equal("""
            08900 Triad {"category":"paint-set","colorTags":["blue","red"],"contentSkus":["09001","09002"],"line":"Sets"}
            09002 Fire Red {"category":"paint","line":"Core"}
            09002 Red {"category":"paint","line":"Core","namedInSet":"08900","namedOnlyInSets":true}
            09001 Old Red {"category":"paint","line":"Core","namedInSet":"08900","namedOnlyInSets":true}
            """, string.Join('\n', sweep.Rows.Select(row => $"{row.Id} {row.Name} {JsonSerializer.Serialize(row.Hints, Json.Strict)}")), ignoreLineEndingDifferences: true);
        var (set, single) = (sweep.Rows[0], sweep.Rows[1]);
        Assert.Equal(("08900", "https://shop.test/sets", "acme", new Prices(Usd: 12.5m), "out_of_stock", "https://images.reapermini.com/4/a.jpg"), (set.Sku, set.Url, set.Manufacturer, set.Prices, set.Availability, set.ImageUrl));
        Assert.Equal(("https://shop.test/core", "in_stock", null), (single.Url, single.Availability, single.ImageUrl));
        Assert.Equal(("09001", "https://shop.test/sets", "acme"), (sweep.Rows[3].Sku, sweep.Rows[3].Url, sweep.Rows[3].Manufacturer));
    }

    [Fact]
    public void A_page_without_the_list_is_a_fault() => Assert.Throws<JsonException>(() => Reaper.Products("<html>"));
}
