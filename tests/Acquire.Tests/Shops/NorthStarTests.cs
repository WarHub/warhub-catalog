using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class NorthStarTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static string MenuEntry(string query, string label) => $"<li class=\"m\">\n<a href=\"/list.php?{query}&amp;page=1\">{label}</a></li>";

    /// <summary>As the shops draw it, shortened.</summary>
    private static string Tile(int number, string title, string price = """<span class="rbp">&pound;1.00</span>""") => $"""
        <p class="prodpara"><a href="prod.php?prod={number}"><img src="product-images/{number}/th/1.webp" alt="Photo"></a><br />
        <a href="prod.php?prod={number}">{title}</a><br />Our Price:{price}<br /></p>
        """;

    private static string Line(string code, string name) => $"""<p class="multi"><span>{code}</span><span class="text">{name}</span><span>&pound;1.00</span></p>""";

    [Theory]
    [InlineData("BP-WAABW003", "WAABW003")]
    [InlineData("bp-12345", "12345")]
    [InlineData("BP-1717", "BP-1717")]
    [InlineData("BP1717", "BP1717")]
    [InlineData("ABP-X", "ABP-X")]
    [InlineData("", null)]
    public void The_shops_prefix_is_no_part_of_a_makers_number(string printed, string? code) =>
        Assert.Equal(code, NorthStar.ToRow(new("1", printed, "a", 1), null, [new("man=1", "Acme", "acme")], NorthStar.ShelfKind.Makers, "").Sku);

    [Fact]
    public void A_heading_without_words_says_nothing_of_a_product() =>
        Assert.Equal("shelves vendor", string.Join(' ', NorthStar.ToRow(new("1", "A1", "a", 1), new("", "", false), [new("man=1", "Acme", "acme")], NorthStar.ShelfKind.Makers, "").Hints.Names));

    [Fact]
    public void A_sale_has_its_normal_price_and_the_next_product_its_own()
    {
        var tiles = NorthStar.Tiles(Tile(1, "AAU001 - Unit Deal - II ", """<span class="rbpwas">&pound;1,036.00</span><span class="sop">&pound;32.00</span>""") + Tile(2, "No price", "") + Tile(3, "ANC001 - Celt&#039;s"));
        Assert.Equal([new("1", "AAU001", "Unit Deal - II", 1036m), new("3", "ANC001", "Celt's", 1m)], tiles);
    }

    [Fact]
    public void Headings_say_what_a_product_is_part_of()
    {
        var places = NorthStar.Places($"""
            {Line("0", "a")}<h2>Fantasy - Halflings - Metal</h2>{Line("1 ", "a")}<h2>Fantasy - Halflings - Metal (CONTINUED...)</h2>{Line("2", "a <strong>(Out of Stock)</strong>")}{Line("1", "a <strong>(Out of Stock)</strong>")}
            <h2> - </h2>{Line("3", "a")}<h2>Paint Set - </h2>{Line("4", "a")}
            """);
        Assert.Equal("0 //False, 1 Fantasy/Halflings - Metal/False, 2 Fantasy/Halflings - Metal/True, 3 //False, 4 Paint Set//False",
            string.Join(", ", places.Select(place => $"{place.Key} {place.Value.Section}/{place.Value.Theme}/{place.Value.IsSoldOut}")));
    }

    [Fact]
    public void A_makers_shelf_claims_a_product_before_the_shops_own()
    {
        var source = Yaml.Parse<Source>("{id: s, kind: manufacturer, strategy: s, makes: [own], makerByVendor: {Zulu: own, Wargames & Co: other, Alpha: own}}", "f");
        var taxonomy = new Taxonomy(new Map<Maker> { ["acme"] = new() { Slug = "acme", Name = "Acme", VendorNames = ["Acme"] } });
        var menu = MenuEntry("man=1", "Alpha") + MenuEntry("man=1", "Alpha") + MenuEntry("man=2", "Nobody") + MenuEntry("man=3", "Acme") + MenuEntry("cat=4", " Wargames &amp; Co") + MenuEntry("man=5", "Zulu");
        Assert.Equal("Wargames & Co other, Nobody , Acme acme, Zulu own, Alpha own", string.Join(", ", NorthStar.Shelves(menu, source, NorthStar.ShelfKind.Makers, taxonomy).Select(shelf => $"{shelf.Label} {shelf.Maker}")));
        Assert.All(NorthStar.Shelves(menu, source, NorthStar.ShelfKind.Ranges, taxonomy), shelf => Assert.Equal("own", shelf.Maker));
    }

    [Fact]
    public async Task A_product_has_the_facts_of_its_first_shelf_and_the_names_of_all()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {shelf: /menu}, makes: [own], makerByVendor: {Game: own}}", "f");
        const string Whole = """<a href="multilist.php?man=1">Multi-buy</a>""";
        var site = new Site(new Map<string>
        {
            ["/menu"] = MenuEntry("man=1", "Game") + MenuEntry("man=2", "Nobody") + MenuEntry("man=3", "Acme"),
            ["/list.php?man=1&page=1"] = "You are on page 1 of 2" + Tile(1, "A1 - One"),
            ["/list.php?man=1&page=2"] = "You are on page 2 of 2" + Whole + Tile(2, "A2 - Two") + Tile(3, "A3 - Three"),
            ["/multilist.php?man=1"] = $"<h2>Figures - Dice</h2>{Line("A1", "One")}{Line("A2", "Two <strong>(Out of Stock)</strong>")}",
            ["/list.php?man=3&page=1"] = Whole + Tile(1, "A1 - One"),
            ["/multilist.php?man=3"] = $"<h2>Sets - Acme</h2>{Line("A1", "One")}",
        });
        var sweep = await NorthStar.Read(new(source, site.Client(), folder.Data, default), Stop);
        var rows = sweep.Rows.OrderBy(row => row.Id, StringComparer.Ordinal).Select(row => $"{row.Id} {row.Name} {row.Manufacturer} {row.Availability} {JsonSerializer.Serialize(row.Hints, Json.Strict)}");
        Assert.Equal("""
            1 One acme in_stock {"section":"Sets","shelves":["Acme","Game"],"theme":"Acme","vendor":"Acme"}
            2 Two own out_of_stock {"section":"Figures","shelves":["Game"],"theme":"Dice","vendor":"Game"}
            3 Three own  {"shelves":["Game"],"vendor":"Game"}
            """, string.Join('\n', rows));
        Assert.Equal(("https://shop.test/prod.php?prod=1", "https://shop.test/product-images/1/lg/1.webp", new Prices(Gbp: 1)), (sweep.Rows[0].Url, sweep.Rows[0].ImageUrl, sweep.Rows[0].Prices));
        Assert.Equal((true, 1), (sweep.Full, sweep.Counts!["skipped_shelves"]));
    }

    [Fact]
    public async Task Without_a_list_of_the_whole_shelf_its_parts_are_read()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {shelf: /, shelves: ranges}, makes: [own]}", "f");
        var site = new Site(new Map<string>
        {
            ["/"] = MenuEntry("cat=1", "Ancients ") + MenuEntry("cat=1&amp;sub=59", "Celts") + MenuEntry("cat=1&amp;sub=59", "Celts") + MenuEntry("cat=1&amp;sub=60", "Others"),
            ["/list.php?cat=1&page=1"] = Tile(1, "A1 - One") + Tile(2, "A2 - Two"),
            ["/list.php?cat=1&sub=59&page=1"] = Tile(1, "A1 - One"),
            ["/list.php?cat=1&sub=60&page=1"] = Tile(1, "A1 - One"),
        });
        var sweep = await NorthStar.Read(new(source, site.Client(), folder.Data, default), Stop);
        Assert.Equal("""own  {"section":"Celts","shelves":["Ancients"]}; own  {"shelves":["Ancients"]}""",
            string.Join("; ", sweep.Rows.Select(row => $"{row.Manufacturer} {row.Availability} {JsonSerializer.Serialize(row.Hints, Json.Strict)}")));
        Assert.Equal(4, site.Asked.Count); // the menu names a part twice, and it is read once
    }
}
