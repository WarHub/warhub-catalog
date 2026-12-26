using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class ItaleriColoursTests
{
    private const string Paint = """
        <tr id="color12" class="x"><td class="dot"><i style="background-color: #aBc"></i></td><td class="proprieta">Flat</td><td class="nome big">Bla<wbr>ck<br></td>
        <td class="referenza"></td><td class="art">4302AP</td><td class="federal d-none">F.S.37038</td><td class="cc">20</td><td class="cc">€ 2.50</td></tr>
        """;

    [Fact]
    public async Task A_row_says_all_there_is_of_a_paint()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {manufacturer: acme, page: /colours}}", "f");
        var site = new Site(new Map<string> { ["/colours"] = $"""<tr id="head"><td>Name</td></tr>{Paint}""" });
        var sweep = await ItaleriColours.Read(new(source, site.Client(), folder.Data, default), TestContext.Current.CancellationToken);
        var row = Assert.Single(sweep.Rows);
        Assert.Equal(("12", "Black", "https://shop.test/colours#color12", "acme", "4302AP", new Prices(Eur: 2.5m)), (row.Id, row.Name, row.Url, row.Manufacturer, row.Sku, row.Prices));
        Assert.Equal("""{"federalStandard":"F.S.37038","hex":"#AABBCC","ml":20,"sheen":"Flat"}""", JsonSerializer.Serialize(row.Hints, Json.Strict));
        Assert.True(sweep.Full);
    }

    [Theory]
    [InlineData("referenza")]
    [InlineData("nome")]
    public void A_row_without_one_of_its_cells_is_a_fault(string cell) =>
        Assert.ThrowsAny<InvalidOperationException>(() => ItaleriColours.ToRow("12", Paint.Replace(cell, "other", StringComparison.Ordinal), "acme", "/"));

    [Theory]
    [InlineData(">20<")]
    [InlineData(">€ 2.50<")]
    public void A_size_or_a_price_that_is_no_number_is_a_fault(string cell) =>
        Assert.Throws<FormatException>(() => ItaleriColours.ToRow("12", Paint.Replace(cell, "><", StringComparison.Ordinal), "acme", "/"));
}
