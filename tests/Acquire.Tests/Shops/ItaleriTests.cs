using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class ItaleriTests
{
    private const string Price = "<strong>€ 14.00</strong>";

    /// <summary>As the shop draws it, shortened.</summary>
    private static string Tile(int id, string label, string name, string price = Price) => $"""
        <!-- singolo prodotto --><div class="col"><a href="https://shop.test/en/product/{id}"><img src="https://shop.test/{id} (l'a)&amp;b%20c.jpg"></a>
        <label class="lighter">{label}</label><h3 class="card-title fs-6">{name}</h3>{price}</div><!-- fine singolo prodotto -->
        """;

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(Price, 14.0, "in_stock")]
    [InlineData("<b>SOLD OUT</b><strike>€ 14.50</strike> € 9.80", 14.5, "out_of_stock")] // on sale: the list price
    [InlineData("", null, null)]
    public void A_tile_becomes_a_row(string printed, double? price, string? availability)
    {
        var tile = Assert.Single(Italeri.Tiles(Tile(100, "6047\n - Scale 1 : 72", "Roman  Infantry &amp; Archers", printed) + """<!-- singolo prodotto --><a href="https://shop.test/en/product/7">an advertisement</a><!-- fine singolo prodotto -->"""));
        var row = Italeri.ToRow(tile, "acme", ["A", "B"], "Rome");
        Assert.Equal(("100", "Roman Infantry & Archers", "https://shop.test/en/product/100", "acme", "6047"), (row.Id, row.Name, row.Url, row.Manufacturer, row.Sku));
        Assert.Equal(("https://shop.test/100%20(l%27a)%26b%20c.jpg", new Prices(Eur: (decimal?)price), availability), (row.ImageUrl, row.Prices, row.Availability));
        Assert.Equal("""{"period":"Rome","scale":"1:72","shelves":["A","B"]}""", JsonSerializer.Serialize(row.Hints, Json.Strict));
    }

    [Fact]
    public void A_paint_has_no_scale() => Assert.Equal(("444AP", null), (Italeri.Tiles(Tile(9, "444AP ", "Set"))[0].Code, Italeri.Tiles(Tile(9, "444AP ", "Set"))[0].Scale));

    [Fact]
    public async Task Every_page_of_a_shelf_is_read_and_a_period_only_marks_what_a_shelf_holds()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("""
            {id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {manufacturer: acme,
             shelves: [{id: 34, label: Vehicles}, {id: 47, label: Sets}], periods: [{id: 2, label: Rome}, {id: 3, label: Later}]}}
            """, "f");
        static string Address(int shelf, int period, int page) => $"/en/risultati?idCategoria={shelf}&scala=0&periodo={period}&nazione=0&decals=0&linea=0&skill=0&page={page}";
        var site = new Site(new Map<string>
        {
            [Address(34, 0, 1)] = Tile(100, "1", "Kit") + Tile(100, "1", "Kit") + """<a href="?vis=1&amp;page=3">3</a>""",
            [Address(34, 0, 2)] = Tile(101, "2", "Kit") + """<a href="?vis=1&amp;page=1">1</a>""",
            [Address(34, 0, 3)] = Tile(102, "4", "Kit") + Tile(100, "1", "Kit"), // again, since the shelf has moved on between two pages
            [Address(47, 0, 1)] = Tile(101, "2", "Another name"),
            [Address(0, 2, 1)] = Tile(101, "2", "Kit") + Tile(555, "3", "An aeroplane"),
            [Address(0, 3, 1)] = Tile(101, "2", "Kit"),
        });
        var sweep = await Italeri.Read(new(source, site.Client(), folder.Data, default), Stop);
        Assert.Equal("""100 Kit {"shelves":["Vehicles"]}; 101 Kit {"period":"Rome","shelves":["Vehicles","Sets"]}; 102 Kit {"shelves":["Vehicles"]}""",
            string.Join("; ", sweep.Rows.Select(row => $"{row.Id} {row.Name} {JsonSerializer.Serialize(row.Hints, Json.Strict)}")));
        Assert.True(sweep.Full);
    }
}
