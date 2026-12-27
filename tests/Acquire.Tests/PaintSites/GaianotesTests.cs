using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class GaianotesTests
{
    private const string Chart = """
        <div class="chip"><img src="img/item-pic/one.jpg" alt=""><p class="number">001</p><p class="color" style="background-color: #ffee00"></p></div>
        <div class="chip"><img src="img/item-pic/two.jpg" alt=""><p class="number">001</p><p class="color" style="background-color:#102030"></p></div>
        """;

    private static string Bottle(string title, string number, string size = "15ml", string picture = "one.png") => $"""
        <div class="left_image"><img src="img/item-pic/{picture}" alt=""></div><h2>{title}</h2>
        <dl><dt>品番</dt><dd>：{number}</dd><dt>内容量</dt><dd>：{size}</dd></dl><div class="colortype1">光沢</div>
        """;

    private static async Task<IReadOnlyList<Row>> Read(string page)
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>(@"{id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {manufacturer: acme, index: /p/all.html, series: 'series-\d\.html', chart: /p/chart.html}}", "f");
        var site = new Site(new Map<string>
        {
            ["/p/all.html"] = """<a href="series-1.html">1</a> <a href="series-1.html">again</a> <a href="tools.html">no</a> <a href="/p/series-2.html">elsewhere</a>""",
            ["/p/chart.html"] = Chart,
            ["/p/series-1.html"] = page,
        });
        var sweep = await Gaianotes.Read(new(source, site.Client(), folder.Data, default), TestContext.Current.CancellationToken);
        Assert.True(sweep.Full);
        return sweep.Rows;
    }

    [Fact]
    public async Task A_bottle_has_the_colour_that_the_chart_shows_beside_its_picture()
    {
        var row = Assert.Single(await Read(Bottle("""<span class="new">NEW</span>AB-01 ホワイト""", "39901", picture: "two.png")));
        Assert.Equal(("AB-01", "ホワイト", "https://shop.test/p/series-1.html", "acme", "AB-01", "https://shop.test/p/img/item-pic/two.png"),
            (row.Id, row.Name, row.Url, row.Manufacturer, row.Sku, row.ImageUrl));
        Assert.Equal("""{"hex":"#102030","line":"series-1.html","ml":15,"number":"39901","sheen":["光沢"],"tag":"NEW"}""", JsonSerializer.Serialize(row.Hints, Json.Strict));
    }

    [Fact]
    public async Task What_has_no_code_goes_by_its_article_number_and_what_has_neither_is_left_out() =>
        Assert.Equal(["39902"], [.. (await Read(Bottle("ブラック", "39902") + Bottle("グレー", "－"))).Select(row => row.Id)]);

    [Fact]
    public async Task Of_two_with_one_code_the_first_counts_and_a_comment_is_no_product() =>
        Assert.Equal(["one", "two"], [.. (await Read($"<!--{Bottle("001 old", "1")}-->" + Bottle("001 one", "1") + Bottle("001 late", "1") + Bottle("002 two", "2"))).Select(row => row.Name)]);

    [Fact]
    public async Task What_has_no_size_is_no_product() =>
        Assert.Empty(await Read("<h2>001 Notes</h2><dl><dt>品番</dt><dd>：1</dd></dl>"));

    [Fact]
    public async Task A_box_says_what_is_in_it_and_its_paints_are_rows_when_they_have_a_code()
    {
        var rows = await Read(
            Bottle("ABS-01 セット", "39910", "各15ml") + """<p class="setcolor_title">SET</p>""" + "<h2>AB-02 a</h2>" + Fields("－") + "<h2>AB-03 b</h2>" + Fields("－")
            + Bottle("ABS-02 セット", "39911", "3本入り各15ml") + """<p class="setcolor_title">SET</p>""" + "<h2>AB-02 a</h2>" + Fields("－") + "<h2>c</h2>" + Fields("－")
            + Bottle("AB-04 d", "39912"));
        Assert.Equal(["ABS-01", "ABS-02", "AB-04", "AB-02", "AB-03"], [.. rows.Select(row => row.Id)]);
        Assert.Equal(["""["AB-02","AB-03"]""", null], [Hint(rows[0], "contentCodes"), Hint(rows[0], "contentLines")]);
        Assert.Equal([null, """["AB-02 a","c"]"""], [Hint(rows[1], "contentCodes"), Hint(rows[1], "contentLines")]);
        Assert.Equal([null, null, "true"], [Hint(rows[2], "contentCodes"), Hint(rows[2], "onlyInBox"), Hint(rows[4], "onlyInBox")]);

        static string Fields(string number) => $"<dl><dt>品番</dt><dd>：{number}</dd><dt>内容量</dt><dd>：15ml</dd></dl>";
        static string? Hint(Row row, string name) =>
            JsonSerializer.SerializeToNode(row.Hints, Json.Strict)![name]?.ToJsonString(Json.Strict);
    }
}
