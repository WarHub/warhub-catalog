using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class CorvusBelliTests
{
    private static readonly HashSet<string> Games = new(["infinity", "warcrow"], StringComparer.Ordinal);

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static CorvusProduct Product(string json) => JsonSerializer.Deserialize<CorvusProduct>(json, Json.Site)!;

    private static string Language(string name, string number, string soldOut = "false") => $$"""{"group":"lang","option":"{{name}}","outstock":{{soldOut}},"reference":"{{number}}"}""";

    [Fact]
    public void A_product_becomes_a_row()
    {
        var product = Product("""
            {"price":45.5,"shortname":" Stormo &amp; Co","reference":"282037-1257 ","outstock":false,"slug":"stormo","preorder":null,
             "category":{"cat":"miniatures","game":"wargame","type":"warcrow"},"img":{"front":{"img":"stormo.png"}},"meta":{"options":[]}}
            """);
        var row = CorvusBelli.ToRow(product, Assert.Single(CorvusBelli.Editions(product, new Map<int>())), new("part", "infinity") { GameSystem = "infinity" }, Games, "acme");
        Assert.Equal(("part:stormo", "Stormo & Co", "https://store.corvusbelli.com/en/warcrow/wargame/miniatures/stormo", "acme", "282037-1257"), (row.Id, row.Name, row.Url, row.Manufacturer, row.Sku));
        Assert.Equal(("https://assets.corvusbelli.net/store/products/warcrow/wargame/front/xl/stormo.png", new Prices(Eur: 45.5m), "in_stock"), (row.ImageUrl, row.Prices, row.Availability));
        Assert.Equal("""{"gameSystem":"warcrow","shelf":"warcrow > wargame > miniatures"}""", JsonSerializer.Serialize(row.Hints, Json.Strict));
    }

    [Theory]
    [InlineData("\"preorder\":true", "out_of_stock")]
    [InlineData("\"outstock\":true", "out_of_stock")]
    [InlineData("\"price\":0", "in_stock")]
    public void What_cannot_be_had_now_is_not_in_stock_and_nothing_costs_nothing(string field, string availability)
    {
        var product = Product($$"""{"slug":"a","shortname":"a",{{field}}}""");
        var row = CorvusBelli.ToRow(product, CorvusBelli.Editions(product, new Map<int>())[0], new("part", "hobby") { GameSystem = "infinity" }, Games, "acme");
        Assert.Equal((availability, default, null, null, "infinity"), (row.Availability, row.Prices, row.Sku, row.ImageUrl, row.Hints["gameSystem"].Text));
    }

    [Fact]
    public void Of_two_games_on_its_shelf_a_product_is_of_the_second()
    {
        var product = Product("""{"slug":"a","shortname":"a","category":{"type":"infinity","game":"warcrow"}}""");
        var row = CorvusBelli.ToRow(product, CorvusBelli.Editions(product, new Map<int>())[0], new("part", "hobby"), Games, "acme");
        Assert.Equal("warcrow", row.Hints["gameSystem"].Text);
    }

    [Fact]
    public void Each_language_is_a_row()
    {
        var product = Product($$$"""{"slug":"book","shortname":"Book","reference":"SAND","meta":{"options":[{{{Language("Spanish", "280052", "true")}}},{{{Language("English", "280053 ")}}},{{{Language("German", " ")}}},{"group":"size","option":"L","reference":"1"}]}}""");
        var rows = CorvusBelli.Editions(product, new Map<int> { ["280052"] = 1, ["280053"] = 1 }).Select(edition => CorvusBelli.ToRow(product, edition, new("books", "infinity"), Games, "acme"));
        Assert.Equal("books:book:spanish|Book (Spanish)|280052|out_of_stock, books:book|Book|280053|in_stock", string.Join(", ", rows.Select(row => $"{row.Id}|{row.Name}|{row.Sku}|{row.Availability}")));
    }

    [Fact]
    public void Without_English_the_first_language_keeps_the_id()
    {
        var product = Product($$$"""{"slug":"book","shortname":"Book","meta":{"options":[{{{Language("Spanish", "1")}}},{{{Language("German", "2")}}}]}}""");
        var rows = CorvusBelli.Editions(product, new Map<int> { ["1"] = 1, ["2"] = 1 }).Select(edition => CorvusBelli.ToRow(product, edition, new("b", "infinity"), Games, "acme"));
        Assert.Equal("b:book Book (Spanish), b:book:german Book (German)", string.Join(", ", rows.Select(row => $"{row.Id} {row.Name}")));
    }

    [Theory]
    [InlineData("28760-1", "287601 287603")] // the book itself
    [InlineData("HYPER-O12", "HYPER-O12")] // a bundle with the book in it
    public void A_number_that_several_products_offer_belongs_to_the_one_whose_own_begins_alike(string own, string numbers)
    {
        var product = Product($$$"""{"slug":"a","shortname":"a","reference":"{{{own}}}","meta":{"options":[{{{Language("Spanish", "287601")}}},{{{Language("English", "287603")}}}]}}""");
        Assert.Equal(numbers, string.Join(' ', CorvusBelli.Editions(product, new Map<int> { ["287601"] = 2, ["287603"] = 2 }).Select(edition => edition.Number)));
    }

    [Fact]
    public async Task Every_section_is_read_to_its_last_page_and_a_product_belongs_to_its_first()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("""
            {id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test',
             scope: {manufacturer: acme, notOurs: '^JT[0-9]', sections: [{as: war, type: infinity, game: wargame}, {as: hobby, type: hobby}]}}
            """, "f");
        static string Question(string category, int page) => $$"""{"category":{{category}},"lang":"en","filters":[],"page":{{page}}}""";
        static string Page(string pages, string products) => $$$"""{"data":{"products":{"products":[{{{products}}}],"pages":{{{pages}}} } } }""";
        static string Item(string slug, string name, string number = "1") => $$"""{"slug":"{{slug}}","shortname":"{{name}}","reference":"{{number}}"}""";
        const string War = """{"type":"infinity","game":"wargame"}""", Hobby = """{"type":"hobby"}""";
        var site = new Site(new Map<string>
        {
            [Question(War, 1)] = Page("\"2.0\"", $"{Item("a", "One")},{Item("", "No page")},{Item("b", "")}"),
            [Question(War, 2)] = Page("2.0", Item("c", "Two")),
            [Question(Hobby, 1)] = Page("3.0", $"{Item("a", "One")},{Item("d", "Doll", "JT1")}"),
            [Question(Hobby, 2)] = Page("3.0", ""),
        });
        var sweep = await CorvusBelli.Read(new(source, site.Client(), folder.Data, default), Stop);
        Assert.Equal(("war:a war:c", 4, true), (string.Join(' ', sweep.Rows.Select(row => row.Id)), site.Asked.Count, sweep.Full));
        Assert.Equal((1, 1), (sweep.Counts!["skipped_missing_name"], sweep.Counts["skipped_not_ours"]));
        Assert.All(site.Headers, headers => Assert.True(headers.Contains("x-api-key")));
    }
}
