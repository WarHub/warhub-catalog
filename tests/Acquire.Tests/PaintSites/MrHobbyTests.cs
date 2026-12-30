using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class MrHobbyTests
{
    private static string Tile(int id, string inside, string language = "en") => $"""<li class="products__item"><a href="https://shop.test/{language}/products/detail/{id}">{inside}</a></li>""";

    private const string Primer = """<img alt="" src="https://shop.test/old.jpg"><p class="products__item-tag -new"> NEW </p><p class="products__item-code">B515</p><p class="products__item-text">Primer &amp; more</p>""";

    [Fact]
    public async Task Every_page_of_a_list_is_read_in_both_languages_and_a_page_that_is_not_there_leaves_the_tile()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("""
            {id: shop, kind: manufacturer, strategy: s, scope: {manufacturer: acme, categories: [{id: 1, label: Paint}, {id: 2, label: Spray}]}}
            """, "f");
        var site = new Site(new Map<string>
        {
            ["/en/products/category/1"] = Tile(7, Primer) + """<a href="https://shop.test/en/products/category/1?page=2">2</a>""",
            ["/en/products/category/1?page=2"] = Tile(9, """<img src="/images/products/no-image.png"><p class="products__item-code">MM-81</p>""") + """<a href="https://shop.test/en/products/category/1?page=30">30</a>""",
            ["/en/products/category/2"] = Tile(7, Primer.Replace("B515", "B-0", StringComparison.Ordinal)),
            ["/ja/products/category/1"] = Tile(7, Primer, "ja") + Tile(12, """<p class="products__item-code">XGP101</p>""", "ja"),
            ["/ja/products/category/2"] = "",
            ["/ja/products/detail/12"] = """<h3 class="common__square-title">下地</h3><p>製品番号 : XGP101~XGP103</p>""",
            ["/en/products/detail/7"] = """<h3 class="common__square-title">Primer</h3>""",
        });
        var sweep = await MrHobby.Read(new(source, site.Client(), folder.Data, default), TestContext.Current.CancellationToken);
        Assert.True(sweep.Full);
        Assert.Equal("""
            7 Primer B515 https://shop.test/old.jpg {"category":"paint","line":"Paint","lines":["Paint","Spray"],"tag":"NEW"}
            9 MM-81 MM-81  {"category":"paint","line":"Paint"}
            12 下地 XGP101~XGP103  {"category":"paint","line":"Paint"}
            """, string.Join('\n', sweep.Rows.Select(row => $"{row.Id} {row.Name} {row.Sku} {row.ImageUrl} {JsonSerializer.Serialize(row.Hints, Json.Strict)}")), ignoreLineEndingDifferences: true);
        Assert.Equal(("https://shop.test/en/products/detail/7", "acme"), (sweep.Rows[0].Url, sweep.Rows[0].Manufacturer));
        Assert.Equal(DetailQueue.MostMisses, ((PagesReadOnce<MrHobby.Facts>)sweep.Cursor!).Details["9"].DetailMisses);
    }

    [Fact]
    public void An_items_own_page_is_nearer_the_truth_than_the_list()
    {
        var facts = MrHobby.FactsOf("""
            <img class="products__img js-thumb" alt="" data-src="https://shop.test/new.jpg">
            <h3 class="common__square-title"> Primer  (10ml x 3)</h3><p>Product Number : B-515 <br>NET：18ml</p>
            """);
        var row = MrHobby.ToRow(new("7", "/7", "B515", "Primer", null, "/old.jpg"), facts, "acme", ["Paint"]);
        Assert.Equal(("Primer  (10ml x 3)", "B-515", "https://shop.test/new.jpg", 18m), (row.Name, row.Sku, row.ImageUrl, row.Hints["volumeMl"].Number));
    }

    [Fact]
    public void What_an_items_page_does_not_say_is_taken_from_the_list()
    {
        var facts = MrHobby.FactsOf("""<img class="products__img js-thumb" alt="" data-src="/images/products/no-image.png"><p>Product Number : B-515 <br>Net Amount: 10ML</p>""");
        var row = MrHobby.ToRow(new("7", "/7", "B515", "Primer", null, "/old.jpg"), facts, "acme", ["Paint"]);
        Assert.Equal(("Primer", "B-515", "/old.jpg", 10m), (row.Name, row.Sku, row.ImageUrl, row.Hints["volumeMl"].Number));
    }

    [Fact]
    public void A_page_with_neither_name_nor_number_is_no_items_page() =>
        Assert.Null(MrHobby.FactsOf("<h1>Back soon</h1>"));
}
