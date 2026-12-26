using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class TamiyaTests
{
    private static string Tile(string item, string name) =>
        $"""<a href="https://shop.test/{item}/index.html" class="item" data-article="{item}"><img alt="" src="//shop.test/{item}.jpg{'\n'}"><h3><span>ITEM {item}</span>{name}</h3></a>""";

    [Fact]
    public async Task Every_page_of_a_list_is_read_and_a_paint_in_two_lists_is_one_row()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("""
            {id: shop, kind: manufacturer, strategy: s, scope: {manufacturer: acme, categories: [{id: 7, label: Mini}, {id: 8, label: Lacquer}]}}
            """, "f");
        static string List(int category, int page) => $"/english/products/list.html?genre_item=e_{category}&absolutepage={page}";
        var site = new Site(new Map<string>
        {
            [List(7, 1)] = Tile("81001", " X-1<br>Black &amp; gloss") + """<a href="?absolutepage=2">2</a>""",
            [List(7, 2)] = Tile("81002", "X-2") + """<a href="?absolutepage=1">1</a><a href="?absolutepage=30">30</a>""",
            [List(8, 1)] = Tile("81001", "Another name"),
        });
        var sweep = await Tamiya.Read(new(source, site.Client(), folder.Data, default), TestContext.Current.CancellationToken);
        Assert.True(sweep.Full);
        Assert.Equal("""
            81001 X-1 Black & gloss {"category":"paint","line":"Mini","lines":["Lacquer","Mini"]}
            81002 X-2 {"category":"paint","line":"Mini"}
            """, string.Join('\n', sweep.Rows.Select(row => $"{row.Id} {row.Name} {JsonSerializer.Serialize(row.Hints, Json.Strict)}")), ignoreLineEndingDifferences: true);
        var paint = sweep.Rows[0];
        Assert.Equal(("https://shop.test/81001/index.html", "acme", "81001", "https://shop.test/81001.jpg"), (paint.Url, paint.Manufacturer, paint.Sku, paint.ImageUrl));
    }
}
