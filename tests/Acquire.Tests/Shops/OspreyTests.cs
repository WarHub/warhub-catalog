using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class OspreyTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static string Isbn(int number) => $"978000000000{number}";
    private static string Path(string title, int number) => $"/uk/{title}-{Isbn(number)}/";

    /// <summary>As the site draws it, shortened. Every page has a link in its menu that leads nowhere.</summary>
    private static string Page(int number, string format, string imprint = "Games", string series = "", string formats = "", string links = "", string price = "sell-price\">&#xA3;1,025.00<") => $"""
        <a href="{Path("menu", 9)}">Menu</a><meta property="og:image" content="/a&amp;b.jpg" /><h1>Ice &amp;  Snow</h1>
        <h3>In the &#x2018;City&#x2019;</h3>{formats}<span class="stock-status in-stock">In stock</span><span class="product-detail-price__{price}/span>
        <h3>Product details</h3><table><tr><th>Published</th>
        <td>08 Oct 2026</td></tr><tr><th>Format</th><td>{format}</td></tr><tr><th>ISBN</th><td>978-{Isbn(number)[3..]}</td></tr>
        <tr><th>Series</th><td>{series}</td></tr><tr><th>Imprint</th><td>{imprint}</td></tr></table>{links}
        """;

    private static string Format(string title, int number, string kind) => $"""<a href="{Path(title, number)}" role="checkbox" class="format-option" data="1"> <span class="format-option__title">{kind}</span>""";

    [Fact]
    public void A_page_becomes_a_row()
    {
        var row = Osprey.ToRow(new("ice", Isbn(1)), Page(1, "Hardback", series: "Cold"), "acme", "https://shop.test");
        Assert.Equal((Isbn(1), "Ice & Snow", "https://shop.test" + Path("ice", 1), "acme", Isbn(1), Isbn(1)), (row.Id, row.Name, row.Url, row.Manufacturer, row.Sku, row.Ean));
        Assert.Equal((new Prices(Gbp: 1025), "in_stock", "/a&b.jpg"), (row.Prices, row.Availability, row.ImageUrl));
        Assert.Equal("""{"format":"Hardback","releaseDate":"2026-10-08","series":"Cold","subtitle":"In the ‘City’","vendor":"Cold"}""", JsonSerializer.Serialize(row.Hints, Json.Strict));
    }

    [Theory]
    [InlineData("in-stock", "in_stock")]
    [InlineData("out-of-stock", "out_of_stock")]
    [InlineData("reprinting", null)]
    public void Only_two_words_say_whether_it_can_be_bought(string printed, string? availability)
    {
        var page = Page(1, "Game").Replace("stock-status in-stock", "stock-status " + printed, StringComparison.Ordinal);
        Assert.Equal((availability, "Games"), (Osprey.ToRow(new("ice", Isbn(1)), page, "acme", "").Availability, Osprey.ToRow(new("ice", Isbn(1)), page, "acme", "").Hints["vendor"].Text));
    }

    [Fact]
    public void A_book_without_a_subtitle_has_none() =>
        Assert.True(Osprey.ToRow(new("ice", Isbn(1)), Page(1, "Game").Replace("In the &#x2018;City&#x2019;", "", StringComparison.Ordinal), "acme", "").Hints["subtitle"].IsNone);

    [Fact]
    public void The_recommended_price_goes_before_the_sites_own()
    {
        var page = Page(1, "Game", price: "sell-price discounted\">&#xA3;9.00</span><span class=\"product-detail-price__rrp-price\">RRP <b>&#xA3;12.99</b><");
        Assert.Equal(12.99m, Osprey.ToRow(new("ice", Isbn(1)), page, "acme", "").Prices.Gbp);
    }

    [Fact]
    public async Task Titles_are_followed_within_the_imprint_and_the_series()
    {
        using var folder = new TestFolder();
        folder.Write("evidence/products/shop/cursor.yaml", $"{{titles: ['{Path("old", 7)}']}}");
        var source = Yaml.Parse<Source>($$"""
            {id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test',
             scope: {manufacturer: acme, imprint: Games, series: [Early], shelves: [/shelf], titles: ['{{Path("alone", 6)}}'] } }
            """, "f");
        var answers = new Map<string>
        {
            ["/shelf"] = $"""<a href="{Path("menu", 9)}">Menu</a><div id="search-header"><a href="{Path("ice", 1)}">""",
            [Path("ice", 1)] = Page(1, "Ebook (PDF)", formats: Format("ice", 2, "Hardback") + Format("ice", 5, "Ebook (Epub)"), links: $"""<a href="{Path("ice", 8)}"><a href="{Path("early", 3)}"><a href="{Path("other", 4)}">"""),
            [Path("ice", 2)] = Page(2, "Hardback", formats: Format("ice", 1, "Ebook (PDF)")),
            [Path("early", 3)] = Page(3, "Paperback", imprint: "Books", series: "Early", formats: Format("ice", 2, "Hardback")),
            [Path("other", 4)] = Page(4, "Paperback", imprint: "Books", series: "Late", links: $"""<a href="{Path("beyond", 9)}">"""),
            [Path("alone", 6)] = "301>/uk/page-not-found/",
            [Path("old", 7)] = Page(7, "Ebook (PDF)"),
        };
        var site = new Site(answers);
        var sweep = await Osprey.Read(new(source, site.Client(), folder.Data, default), Stop);
        Assert.Equal($"{Isbn(2)} {Isbn(3)}", string.Join(' ', sweep.Rows.Select(row => row.Id).Order(StringComparer.Ordinal)));
        Assert.Equal(answers.Keys.Order(StringComparer.Ordinal).ToArray(), site.Asked.Order(StringComparer.Ordinal).ToArray()); // each once, and nothing from the menu or behind another imprint
        Assert.Equal($"{Path("ice", 2)} {Path("early", 3)}", string.Join(' ', ((Osprey.Known)sweep.Cursor!).Titles));
        Assert.Equal((1, 1, 1, true), (sweep.Counts!["gone"], sweep.Counts["other_imprints"], sweep.Counts["electronic_only"], sweep.Full));

        answers[Path("early", 3)] = "404";
        await Assert.ThrowsAsync<FetchException>(() => Osprey.Read(new(source, new Site(answers).Client(), folder.Data, default), Stop));
    }
}
