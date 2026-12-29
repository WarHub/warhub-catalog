using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class IcmTests
{
    private static string Tile(string id, string name, int code, string tag = "") => $"""
        <div class="catalog-item"><div class="catalog-item-shadow" data-bg="/no.jpg"></div> <a href="https://shop.test/paint/{id}/" class="catalog-item-card" style="background-image: url( https://shop.test/{code}.jpg );">
        <div class="item-tags tags">{tag}</div><div class="desc-tit">{name}<br><p></p></div><div class="desc-size"></div><div class="desc-size">№{code}</div></a></div>
        """;

    private static string Page(int code, string volume, string below) => $"""
        <div class="product-aside-section sku "><div class="tit">Item number</div><div class="text"> {code}</div></div>
        <div class="product-aside-section volume "><div class="tit">Volume</div><div class="text"> {volume}</div></div>{below}
        """;

    [Fact]
    public async Task The_parts_of_the_list_are_read_until_one_brings_nothing_new_and_a_box_names_its_paints()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("""
            {id: shop, kind: manufacturer, strategy: s, excludeKeys: [glue], scope: {manufacturer: acme, type: paint}}
            """, "f");
        var site = new Site(new Map<string>
        {
            ["action=myfilter&type=paint&page=0"] = Tile("a-set", "Set &#8220;Sky&#8221;", 3001, """<span class="tag_soon">Soon on sale</span>""") + Tile("glue", "Glue", 2011),
            ["action=myfilter&type=paint&page=1"] = Tile("white", "White", 1001) + Tile("a-set", "Set again", 3001),
            ["action=myfilter&type=paint&page=2"] = "",
            ["/paint/a-set/"] = Page(3001, "12 ml х 6", $"<span>Consists of</span>{Tile("white", "White", 1001)}{Tile("grey", "Grey", 1033)}<span>Similar products</span>{Tile("b-set", "Other", 3002)}"),
            ["/paint/white/"] = Page(1001, "12 ml", $"<span>Similar products</span>{Tile("a-set", "Set", 3001)}"),
        });
        var sweep = await Icm.Read(new(source, site.Client(), folder.Data, default) { Budget = 9 }, TestContext.Current.CancellationToken);
        Assert.True(sweep.Full);
        Assert.Equal("""
            a-set Set “Sky” 3001 https://shop.test/3001.jpg preorder {"category":"paint","contentCodes":["1001","1033"],"volumeMl":12}
            white White 1001 https://shop.test/1001.jpg  {"category":"paint","volumeMl":12}
            """, string.Join('\n', sweep.Rows.Select(row => $"{row.Id} {row.Name} {row.Sku} {row.ImageUrl} {row.Availability} {JsonSerializer.Serialize(row.Hints, Json.Strict)}")), ignoreLineEndingDifferences: true);
        Assert.Equal(("https://shop.test/paint/white/", "acme"), (sweep.Rows[1].Url, sweep.Rows[1].Manufacturer));
    }

    [Fact]
    public void A_page_without_a_number_is_no_products() => Assert.Null(Icm.FactsOf("<h1>Back soon</h1>"));
}
