using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class ContractTests
{
    [Theory]
    [InlineData(7, true, "{maxDropPct: 30}", null)] // of 10 before: just what may be lost
    [InlineData(6, true, "{maxDropPct: 30}", "6 rows after 10: a loss of 40 %, and 30 % may be lost")]
    [InlineData(6, false, "{maxDropPct: 30}", null)] // a part of the list says nothing about its length
    [InlineData(1, true, "{minCount: 1}", null)] // no word of a loss: any is allowed
    [InlineData(3, false, "{minCount: 4}", "3 rows, and the source has at least 4")]
    [InlineData(4, true, "{minCount: 4, maxDropPct: 60, requiredFieldRates: {sku: 0.5}}", null)]
    [InlineData(4, true, "{maxDropPct: 60, requiredFieldRates: {sku: 0.51, ean: 1.0}}", "ean is set in 0 of 4 rows, and must be in 100 %")]
    public void Too_few_rows_or_too_many_holes_break_the_promise(int count, bool full, string contract, string? fault)
    {
        var source = Yaml.Parse<Source>($"{{id: shop, kind: retailer, strategy: s, contract: {contract}}}", "f");
        // Every second row has a code, and a row that no page had is not asked for one.
        var rows = Enumerable.Range(0, count).Select(n => new Row($"{n}", "x") { Sku = n % 2 == 0 ? "1" : "", Ean = "" }).ToList();
        if (count == 4) Assert.Null(Contract.Broken(source with { Contract = new() { RequiredFieldRates = new Map<decimal> { ["sku"] = 1 } } }, [new("x", "x") { Hints = new() { ["lineageDerived"] = true } }], full, null));
        Assert.Equal(fault, Contract.Broken(source, rows, full, lastGoodCount: 10));
    }

    /// <summary>A page that has changed often gives an empty text or a price of 0, and not nothing.</summary>
    [Fact]
    public void Each_field_is_asked_for_by_its_name_and_neither_an_empty_text_nor_0_fills_it()
    {
        static string? Fault(string field, Row row) =>
            Contract.Broken(Yaml.Parse<Source>($"{{id: shop, kind: retailer, strategy: s, contract: {{requiredFieldRates: {{{field}: 1}}}}}}", "f"), [row], full: false, lastGoodCount: null);

        var whole = new Row("1", "Tank") { Sku = "1", Ean = "1", ImageUrl = "/1", Prices = new(1, 1, 1, 1) };
        foreach (var (field, row) in new Map<Row>
        {
            ["name"] = whole with { Name = "" },
            ["sku"] = whole with { Sku = "" },
            ["ean"] = whole with { Ean = "" },
            ["imageUrl"] = whole with { ImageUrl = "" },
            ["priceGbp"] = whole with { Prices = whole.Prices with { Gbp = 0 } },
            ["priceUsd"] = whole with { Prices = whole.Prices with { Usd = 0 } },
            ["priceEur"] = whole with { Prices = whole.Prices with { Eur = 0 } },
            ["priceCad"] = whole with { Prices = whole.Prices with { Cad = 0 } },
        })
            Assert.Equal((null, $"{field} is set in 0 of 1 rows, and must be in 100 %"), (Fault(field, whole), Fault(field, row)));
        Assert.Contains("'nmae' cannot be asked for", Assert.Throws<DataException>(() => Fault("nmae", whole)).Message, StringComparison.Ordinal);
    }
}
