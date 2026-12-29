using System.Text.Json;
using WarHub.Catalog.Core;
using static WarHub.Catalog.Acquire.SheetKind;
using static WarHub.Catalog.Acquire.Tests.TradeRows;

namespace WarHub.Catalog.Acquire.Tests;

public class TradeProductsTests
{
    private const string A = "99100000001", B = "99100000002", C = "99100000003", D = "99100000004";
    private static readonly DateOnly Day = new(2026, 9, 14);

    private static IReadOnlyList<Row> Products(params TradeRow[] rows) => TradeProducts.Of(rows, [], "gw");

    private static string Hints(Row row) => JsonSerializer.Serialize(row.Hints, Json.Strict);

    [Fact]
    public void The_first_row_names_a_product_and_the_others_add_what_it_leaves_open()
    {
        var product = Products(
            Row(PriceChangesAnz, A, "PRICE") with { Barcode = Ean(9), PackQuantity = 6, System = "40K", ShortCode = "0" },
            Row(UnitBarcodes, A, "FIRST  KNIGHTS 24ML") with { Barcode = Ean(1), Sheet = " Paints ", Category = "Paint - Layer", PackCode = $"{A}-06", Size = "12ml" },
            Row(ChinaOrderForm, A, "SECOND") with { Barcode = Ean(2), ShortCode = "10-01", Category = "Other", Module = "BS:A", Released = Day, PackBarcode = Case($"{A}03") },
            Row(RebrandMap, A, "THIRD") with { Barcode = Ean(1), Sheet = "Paints", Type = "ROW" }).Single();
        Assert.Equal((A, "FIRST  KNIGHTS 24ML", "gw", A, Ean(1), false), (product.Id, product.Name, product.Manufacturer, product.Sku, product.Ean, product.Archived));
        Assert.Equal($$"""{"caseGtin":"{{Case($"{A}03")}}","packCode":"{{A}}06","packQuantity":6,"releaseDate":"2026-09-14","sheets":["Paints","china-order-form","price-changes-anz"]"""
            + ""","sscCode":"10-01","tradeCategory":"Paint - Layer","tradeModule":"BS:A","tradeSystem":"40K","tradeType":"ROW","volumeMl":12}""", Hints(product));
    }

    [Theory]
    [InlineData("99100000001", "06", "06")]
    [InlineData("9910000000106", "06", "06")]
    [InlineData("9910000000103", null, "03")]
    [InlineData("9910000000120", "20", null)] // a thing of its own
    [InlineData("99100000001", "20", null)]
    [InlineData("99100000002", "06", null)] // the case of another product
    public void A_row_about_a_pack_adds_to_the_product_in_it(string code, string? ofCase, string? pack)
    {
        var row = Row(ChinaOrderForm, code, "SIX KNIGHTS 24ML") with { Barcode = ofCase is null ? null : Case(A + ofCase), ShortCode = "10-01" };
        var unit = Row(UnitBarcodes, A) with { Barcode = Ean(1) };
        var product = Products(row, unit).Single();
        Assert.Equal(("KNIGHTS", Ean(1)), (product.Name, product.Ean));
        Assert.Equal((pack is null ? null : A + pack, pack is null || ofCase is null ? null : Case(A + pack), pack is null ? null : "10-01"),
            (product.Hints["packCode"].Text, product.Hints["caseGtin"].Text, product.Hints["sscCode"].Text));
        Assert.Equal(pack is null ? null : 24, product.Hints["volumeMl"].Number);
        // Nothing else says that there is such a product, and the register says nothing but when.
        Assert.Empty(Products(row));
        Assert.Equal(["unit-barcodes"], Products(row with { Kind = RegisterInsert }, unit).Single().Hints["sheets"].Texts);
    }

    [Fact]
    public void Packs_are_heard_after_the_product_itself()
    {
        var unit = Row(UnitBarcodes, A) with { Barcode = Ean(1) };
        var pack = Row(ChinaOrderForm, $"{A}06") with { ShortCode = "10-01" };
        Assert.Equal("10-02", Products(unit, pack, unit with { ShortCode = "10-02" }).Single().Hints["sscCode"].Text);
        // Even when only a price list has it.
        var product = Products(pack, Row(PriceChangesAnz, A) with { Barcode = Ean(1), ShortCode = "10-02" }).Single();
        Assert.Equal("""{"packCode":"9910000000106","sheets":["price-changes-anz","china-order-form"],"sscCode":"10-02"}""", Hints(product));
    }

    [Fact]
    public void Only_a_barcode_makes_a_product()
    {
        var digits = Ean(1);
        Assert.Empty(Products(Row(TradeRange, A), Row(TradeRange, A) with { Barcode = "4006381333931" }, Row(RegisterInsert, $"{A}06") with { Barcode = Case($"{A}06") },
            Row(TradeRange, null) with { Barcode = digits }, Row(TradeRange, A, null) with { Barcode = digits }));
        // One list drops the last digit.
        Assert.Equal((digits, "rebuilt"), (Products(Row(PriceChangesAnz, A) with { Barcode = digits[..12] }).Select(row => (row.Ean, row.Hints["eanCheckDigit"].Text)).Single()));
        var both = Products(Row(PriceChangesAnz, A) with { Barcode = digits[..12] }, Row(TradeRange, A) with { Barcode = digits }).Single();
        Assert.Equal((digits, null), (both.Ean, both.Hints["eanCheckDigit"].Text));
    }

    [Fact]
    public void The_newest_price_stands_and_a_price_list_only_fills()
    {
        TradeRow[] rows =
        [
            Row(ChinaOrderForm, A, Day.AddDays(-7), "CNY", 1), Row(ChinaOrderForm, A, Day, "CNY", 2), Row(ChinaOrderForm, A, Day.AddDays(-14), "CNY", 3),
            Row(PriceChangesChina, A, Day.AddDays(7), "CNY", 4),
            Row(PriceListTonePro, A, Day, "GBP", 5) with { Uploaded = "2026-09-01 10:00:00" }, Row(PriceListTonePro, A, Day, "GBP", 6) with { Uploaded = "2026-09-01 11:00:00" },
            Row(PriceListTonePro, A, Day, "EUR", 7), Row(PriceListTonePro, A, Day, "CHF", 8),
        ];
        var product = Products([.. rows.Select(row => row with { Barcode = Ean(1) })]).Single();
        Assert.Equal((new Prices(Gbp: 6, Eur: 7), """{"CHF":8.0,"CNY":2.0}"""), (product.Prices, JsonSerializer.Serialize(product.Hints["rrp"].As<Dictionary<string, decimal>>(), Json.Strict)));
    }

    [Fact]
    public void The_price_beside_a_pack_is_that_of_a_single_one_only_on_some_lists()
    {
        var unit = Row(UnitBarcodes, A) with { Barcode = Ean(1) };
        decimal? Price(SheetKind kind) => Products(unit, Row(kind, $"{A}06", Day, "GBP", 5)).Single().Prices.Gbp;
        Assert.Equal((5m, 5m, 5m, null, null), (Price(ChinaOrderForm), Price(PriceChangesChina), Price(PriceListTonePro), Price(PriceChangesAnz), Price(TradeRange)));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(0, true)] // drawn up days before
    [InlineData(1, false)]
    public void A_withdrawn_product_is_archived_unless_a_later_list_offers_it(int? days, bool isArchived)
    {
        var events = new[] { new RegisterEvent { Event = RegisterEventKind.Delete, Date = Day, UnitCode = A, Workbook = "" } };
        DateOnly? listed = days is { } later ? Day.AddDays(later) : null;
        var row = Row(TradeRange, A) with { Barcode = Ean(1), InForce = listed };
        Assert.Equal(isArchived, TradeProducts.Of([row], events, "gw").Single().Archived);
        // A price for it is no offer, and a pack is one.
        Assert.True(TradeProducts.Of([row with { Kind = PriceChangesAnz }], events, "gw").Single().Archived);
        Assert.Equal(isArchived, TradeProducts.Of([row with { Kind = UnitBarcodes }, Row(ChinaOrderForm, $"{A}06") with { InForce = listed }], events, "gw").Single().Archived);
    }

    private static TradeRow Change(string now, int barcode, string old, int? oldBarcode, DateOnly? day = null) => Row(CodeChanges, now) with
    {
        Barcode = Ean(barcode), OldCode = old, OldBarcode = oldBarcode is { } number ? Ean(number) : null, Date = day, OldShortCode = "10-01",
    };

    [Fact]
    public void A_product_names_the_codes_it_had_before()
    {
        // Neither a pack nor an old barcode that has lost a digit says anything of them.
        var products = Products(Row(RebrandMap, $"{C}06") with { OldCode = "99100000006" }, Change(C, 3, B, null) with { OldBarcode = Ean(2)[..12] }, Change(C, 3, B, 2, Day), Change(C, 3, B, 2, Day), Change(C, 3, A, 9), Change(C, 3, C, 3), Change(D, 4, "99100000005", 9));
        Assert.Equal($$"""[{"productCode":"{{A}}","ssc":"10-01"},{"changedOn":"2026-09-14","ean":"{{Ean(2)}}","productCode":"{{B}}","ssc":"10-01"}]""", // two codes had Ean(9), so it is of neither
            JsonSerializer.Serialize(products[0].Hints["supersedes"].As<JsonElement[]>(), Json.Strict));
    }

    [Fact]
    public void An_old_code_stays_known_when_its_workbook_has_left_the_site()
    {
        Observation Stored(string code, params string[] old) => new()
        {
            Key = $"gw:{code}", Name = "OLD", FirstSeen = Day, Hints = new() { ["supersedes"] = Hint.Of(old.Select(was => new OldCode(was, Ssc: "10-01", ChangedOn: Day)).ToList()) },
        };
        var products = Products(Change(C, 3, B, 2), Row(UnitBarcodes, D) with { Barcode = Ean(4) }, Change("99100000005", 5, "99100000008", 8));
        // The first keeps A beside B. The second had B, which is the first one's now, and the last is not in the files any more.
        var rows = TradeProducts.WithFormerCodes(products, [Stored(C, A, B), Stored(D, B), Stored("99100000007", "99100000006")]);
        var former = rows.Where(row => !row.Archived).Select(row => (row.Id, Old: row.Hints["supersedes"].As<List<OldCode>>() ?? [])).ToList();
        Assert.Equal([$"{C}: {A} {B}", $"{D}: ", "99100000005: 99100000008"], former.Select(row => $"{row.Id}: {string.Join(' ', row.Old.Select(old => old.ProductCode))}").ToList());
        Assert.Equal(Day, rows[0].Hints["supersedes"].As<List<OldCode>>()![0].ChangedOn);

        // The files have a change the other way round now.
        products = Products(Change(C, 3, D, 4), Row(UnitBarcodes, D) with { Barcode = Ean(4) });
        Assert.Null(TradeProducts.WithFormerCodes(products, [Stored(D, C)]).Single(row => row.Id == D).Hints["supersedes"].As<List<OldCode>>());
    }

    [Theory]
    [InlineData("979-10-90636-07-1", "9791090636071")] // a book
    [InlineData("036000291452", null)] // somebody's whole barcode of 12 digits
    public void Only_its_own_barcode_has_lost_a_digit(string cell, string? barcode) =>
        Assert.Equal((barcode, false), (GwBarcode.ReadOrRebuild(cell, out var rebuilt), rebuilt));

    [Theory]
    [InlineData("991000-00001-06-0", "99100000001060")]
    [InlineData("99100000001061", null)]
    [InlineData("5011921991006", null)]
    public void The_barcode_of_a_case_has_14_digits(string cell, string? read) => Assert.Equal(read, GwBarcode.Case(cell));

    [Fact]
    public void A_code_that_only_its_successor_names_gets_a_row_of_its_own()
    {
        var products = Products(Change(B, 2, A, 1, Day));
        Assert.Equal(new Row(A, "KNIGHTS") { Manufacturer = "gw", Sku = A, Ean = Ean(1), Archived = true, Extractor = "gw-trade-sheets-lineage", Hints = products[1].Hints }, products[1]);
        Assert.Equal("""{"lineageDerived":true,"withdrawnDate":"2026-09-14"}""", Hints(products[1]));

        Assert.Single(Products(Change(B, 2, "9910000001", 1))); // no whole code
        Assert.Equal($"{B} {C}", string.Join(' ', Products(Change(B, 2, A, 1), Change(C, 3, A, 1)).Select(row => row.Id))); // which of the two?
        Assert.Equal("ONE", Products(Change(B, 2, A, 1), Row(TradeRange, A, "ONE") with { Barcode = Ean(1) }).Single(row => row.Id == A).Name); // it has a row
    }

    [Fact]
    public void The_register_says_when_a_code_came_and_went_and_not_that_it_is_sold()
    {
        RegisterEvent On(RegisterEventKind kind, string code, int day) => new() { Event = kind, UnitCode = code, Date = new(2026, 9, day), Workbook = "w" };
        string Said(params TradeRow[] rows) => Hints(TradeProducts.Of(rows, [On(RegisterEventKind.Insert, A, 7), On(RegisterEventKind.Insert, A, 1), On(RegisterEventKind.Insert, B, 1), On(RegisterEventKind.Delete, B, 14)], "gw").Single());
        var (known, listed) = (Row(RegisterInsert, A) with { Barcode = Ean(1) }, Row(TradeRange, A) with { Barcode = Ean(1) });
        Assert.Equal("""{"listedDate":"2026-09-01","registerOnly":true,"sheets":["register-insert"]}""", Said(known));
        Assert.Equal("""{"listedDate":"2026-09-01","sheets":["register-insert","trade-range"]}""", Said(known, listed));
        Assert.Equal("""{"listedDate":"2026-09-01","sheets":["register-delete"],"withdrawnDate":"2026-09-14"}""", Said(Row(RegisterDelete, B) with { Barcode = Ean(2) }));
    }
}
