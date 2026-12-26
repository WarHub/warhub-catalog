using System.Text.Json;
using System.Xml.Linq;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class TradeSheetsTests
{
    private static readonly DateOnly Today = new(2026, 9, 15);
    private const string Code = "99100000001", Barcode = "5011921000005";

    private static IReadOnlyList<TradeSheet> Read(TestWorkbook workbook, string name = "Book.xlsx", string uploaded = "", DateOnly? today = null) =>
        TradeSheets.Read(workbook.ToBytes(), name, uploaded, today ?? Today);

    private static TradeRow Row(string title, object?[] header, object?[] row, string name = "Book.xlsx", DateOnly? today = null) =>
        Read(new TestWorkbook().Sheet(title, header, row), name, today: today).Single().Rows.Single();

    /// <summary>Headers as Games Workshop writes them, with its wholesale columns and its slips.</summary>
    public static TheoryData<string, string, string> Headers => new()
    {
        { "Insertions", "Product Code|Description|SS Code|Barcode|Module|Date", "register-insert" },
        { " DELETIONS", "Product Code|Description|SS Code|Barcode|Trade range|Date", "register-delete" },
        { "Changes", "New Product Code|Old Product Code|Description|New SS Code|Old SSC Code|New Barcode|Old Barcode|Trade Range|Date",
            "code-changes" },
        { "Paints", "Range|PRODUCT NAME|SIZE|SSC|Pack Code|Barcode (6-Pack)|Unit Code|Barcode (Single)", "unit-barcodes" },
        { "Paint", "Original SKU|New SKU|New Pack SKU|SSC|Product Description|New Individual barcode|New pack barcode|Type|Range", "rebrand-map" },
        { "Hobby", "Individual Code|Pack Code|SSC|Product Name|Barcode", "rebrand-hobby" },
        { "Sheet1", "Product \u00a0Code|Description| Barcode |Release Date|UKR", "trade-range" },
        { "14.09.2026", "Release Date (China)|Product Cod|Module|Order|Short Code|Cost|RRP|"
            + "Description (ENG)|Category (ENG)|Qty in Pack|Barcode|Release Date (Global)", "china-order-form" },
        { "Paint", "SKU|Pack SKU|SSC|Product Description|Individual Barcode|Pack Barcode", "tone-pro" },
        { "Export", "Release Date (Last 4 Weeks)|Module|System|Race|SS Code|Product Code|"
            + "Order|Qty in Pack|Barcode|OLD OZ MRP|NEW OZ MRP|OLD NZ MRP|NEW NZ MRP", "price-changes-anz" },
        { "Sheet1", "SS Code|Product Code|Description|Barcode|Qty|Current CNB|New CNB|Current CNR|New CNR", "price-changes-china" },
        { "Sheet1", "Product Code|Description|Pots per Pack|Global Release Date|SS Code|New UK RRP 1 Pot|New EU RRP 1 Pot|New CHR RRP 1 Pot", "price-list-tone-pro" },
        { "Sheet1", "Prodduct Code(single)|Barcode(single)|Description|"
            + "Pots per Pack|Global Release Date|SS Code|MRP AUD (single pot)|NZD MRP (single pot)", "price-list-tone-pro-anz" },
    };

    [Theory]
    [MemberData(nameof(Headers))]
    public void A_sheet_is_known_by_its_header(string title, string header, string kind)
    {
        // Notes and an empty row stand above it.
        var sheet = Read(new TestWorkbook().Sheet(title, ["Prices include tax", "See below"], [], [.. header.Split('|')])).Single();
        Assert.Equal(kind, sheet.Kind?.Name);
    }

    /// <summary>What comes of a row in which every cell holds the number of its column.</summary>
    private static readonly Map<string> Columns = new()
    {
        ["register-insert"] = "Code 1, Name 2, Barcode 4, ShortCode 3, Module 5, Date 06",
        ["register-delete"] = "Code 1, Name 2, Barcode 4, ShortCode 3, Module 5, Date 06",
        ["code-changes"] = "Code 1, Name 3, Barcode 6, OldCode 2, OldBarcode 7, ShortCode 4, OldShortCode 5, Module 8, Date 09",
        ["unit-barcodes"] = "Code 7, Name 2, Barcode 8, PackCode 5, PackBarcode 6, ShortCode 4, Category 1, Size 3",
        ["rebrand-map"] = "Code 2, Name 5, Barcode 6, PackCode 3, PackBarcode 7, OldCode 1, ShortCode 4, Module 9, Type 8",
        ["rebrand-hobby"] = "Code 1, Name 4, Barcode 5, PackCode 2, ShortCode 3",
        ["trade-range"] = "Code 1, Name 2, Barcode 3, Released 04, GBP 5",
        ["china-order-form"] = "Code 2, Name 8, Barcode 11, ShortCode 5, Category 9, Module 3, Released 12, CNY 7",
        ["tone-pro"] = "Code 1, Name 4, Barcode 5, PackCode 2, PackBarcode 6, ShortCode 3",
        ["price-changes-anz"] = "Code 6, Name 7, Barcode 9, PackQuantity 8, ShortCode 5, Module 2, System 3, Released 01, AUD 10, NZD 12",
        ["price-changes-china"] = "Code 2, Name 3, Barcode 4, PackQuantity 5, ShortCode 1, CNY 8",
        ["price-list-tone-pro"] = "Code 1, Name 2, PackQuantity 3, ShortCode 5, Released 04, GBP 6, EUR 7, CHF 8",
        ["price-list-tone-pro-anz"] = "Code 1, Name 3, Barcode 2, PackQuantity 4, ShortCode 6, Released 05, AUD 7, NZD 8",
    };

    [Theory]
    [MemberData(nameof(Headers))]
    public void Every_column_of_a_sheet_goes_where_it_belongs(string title, string header, string kind)
    {
        string[] columns = header.Split('|');
        var row = Row(title, [.. columns], [.. columns.Select<string, object?>((column, index) => column.Contains("Date", StringComparison.Ordinal) ? $"2026-01-{index + 1:00}" : index + 1)]);
        var said = JsonSerializer.SerializeToElement(row).EnumerateObject().SkipWhile(cell => cell.Name != nameof(row.Code))
            .Where(cell => cell.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number).Select(cell => $"{cell.Name} {cell.Value}");
        Assert.Equal(Columns[kind], string.Join(", ", said.Concat(row.Retail.Select(price => $"{price.Key} {price.Value}"))).Replace("2026-01-", "", StringComparison.Ordinal));
    }

    [Fact]
    public void A_sheet_that_fits_two_kinds_is_a_list_of_goods() =>
        Assert.Equal("trade-range", Read(new TestWorkbook().Sheet("Sheet1", ["Product Code", "Barcode", "Release Date", "Current CNR", "New CNR"])).Single().Kind?.Name);

    /// <summary>The rule that must never break: neither a price for dealers nor its neighbourhood gets out of this class.</summary>
    [Theory]
    [MemberData(nameof(Headers))]
    public void A_wholesale_price_reaches_no_row_and_no_message(string title, string header, string kind)
    {
        string[] columns = [.. header.Split('|'), "Trade Price", "Wholesale AUD (GST EXCLUSIVE)", "Price Pack Without Discount"];
        object?[] Line(object price, Func<string, int, object?> other) => [.. columns.Select((column, index) =>
            index >= columns.Length - 3 || column is "Cost" or "Current CNB" or "New CNB" ? price : other(column, index))];
        TestWorkbook Book(object price) => new TestWorkbook().Sheet(title, [.. columns],
            Line(price, (column, index) => column.Contains("Date", StringComparison.Ordinal) ? Today : 991_000_000_00L + index),
            Line(price, (_, _) => null)); // nor does it fill a gap

        var sheet = Read(Book(7731.77)).Single();
        Assert.Equal(2, sheet.Rows.Count);
        Assert.DoesNotContain("7731", JsonSerializer.Serialize(sheet), StringComparison.Ordinal);
        Assert.DoesNotContain("7731", sheet.ToString() + sheet.Rows[0], StringComparison.Ordinal);

        var error = Assert.Throws<WorkbookException>(() => Read(Book(XElement.Parse("<c><v>7731.77 net</v></c>"))));
        Assert.DoesNotContain("7731", error.ToString(), StringComparison.Ordinal);
        Assert.Equal(kind, sheet.Kind?.Name);
    }

    [Fact]
    public void A_register_under_another_title_is_no_list_of_goods_on_sale()
    {
        object?[] header = ["Product Code", "SS Code", "Barcode", "Date"];
        var sheet = Read(new TestWorkbook().Sheet("Archive", header, [Code, "10-01", Barcode, Today])).Single();
        Assert.Null(sheet.Kind);
        Assert.Empty(sheet.Rows);
        Assert.Equal(["Product Code", "SS Code", "Barcode", "Date"], sheet.Header);
    }

    [Fact]
    public void Of_two_columns_with_one_name_the_last_counts_and_empty_rows_are_none()
    {
        var sheet = Read(new TestWorkbook().Sheet("Paints", ["Unit Code", "Barcode (Single)", "SSC", "SSC"], [Code, Barcode, "old", "10-01"], [], ["99100000002", Barcode, "old", null])).Single();
        Assert.Equal("99100000001 10-01, 99100000002 ", string.Join(", ", sheet.Rows.Select(row => $"{row.Code} {row.ShortCode}")));
    }

    [Fact]
    public void A_sheet_without_a_header_shows_its_first_row_with_two_texts()
    {
        var sheets = Read(new TestWorkbook()
            .HiddenSheet("Shelf", "veryHidden", ["Rack 1", 7], [], ["Red  one", 5, "Blue"], ["a", "b", "c"])
            .Sheet("Title only", [["Rack 2"], .. Enumerable.Repeat<object?[]>([], 19), ["Row 21", "KNIGHTS"]])
            .Sheet("Empty"));
        Assert.Equal(["Red one", "Blue"], sheets[0].Header);
        Assert.Equal("veryHidden", sheets[0].State);
        Assert.Equal(["Rack 2"], sheets[1].Header);
        Assert.Empty(sheets[2].Header);
    }

    [Theory]
    [InlineData("#N/A")]
    [InlineData("#REF!")]
    [InlineData("#VALUE!")]
    [InlineData("#DIV/0!")]
    [InlineData("#NAME?")]
    [InlineData("#NULL!")]
    [InlineData("#NUM!")]
    public void Codes_and_barcodes_are_digits_however_Excel_stores_them_and_its_errors_are_nothing(string error)
    {
        var row = Row("Changes", ["New Product Code", "Old Product Code", "New Barcode", "Old Barcode", "Date"],
            [XElement.Parse("<c><v>9.9100000001E10</v></c>"), " 991000 00002 ",
                XElement.Parse("<c><v>5.011921000005E12</v></c>"), error, "3/7/2026"]);
        Assert.Equal((Code, "99100000002", Barcode, null), (row.Code, row.OldCode, row.Barcode, row.OldBarcode));
        Assert.Equal(new DateOnly(2026, 7, 3), row.Date);
    }

    [Fact]
    public void What_a_column_means_depends_on_the_sheet()
    {
        var form = Row("14.09.2026",
            ["Product Code", "Short Code", "Category (ENG)", "Barcode", "Order", "Qty in Pack", "RRP", "Description (ENG)",
                "Release Date (Global)", "Release Date (China)", "Module"],
            [Code, "10-01", " AOS  - Testers", Barcode, 3, 6, "1,234.50", " TEST\u00a0 KNIGHTS ", "2026-09-05 00:00:00", Today, "BS:A"]);
        Assert.Equal(("TEST\u00a0 KNIGHTS", "AOS - Testers", "BS:A", null), (form.Name, form.Category, form.Module, form.PackQuantity));
        Assert.Equal((new DateOnly(2026, 9, 5), new DateOnly(2026, 9, 14)), (form.Released, form.InForce));
        Assert.Equal(("CNY", 1234.5m), (form.Retail.Single().Key, form.Retail.Single().Value));

        // The Chinese day says when the row may be used, not when the product came out: it can be later.
        Assert.Null(Row("14.09.2026", ["Product Code", "Short Code", "Category (ENG)", "Barcode", "Release Date (China)"], [Code, "10-01", "AOS", Barcode, Today]).Released);

        // A price change names the product under Order, and its race is a category only when it is a path.
        object?[] prices = ["Product Code", "Order", "Barcode", "Race", "Qty in Pack"];
        var change = Row("Export", prices, [Code, "TEST KNIGHTS", Barcode, "AOS - Testers", 6]);
        Assert.Equal(("TEST KNIGHTS", "AOS - Testers", 6), (change.Name, change.Category, change.PackQuantity));
        var single = Row("Export", prices, [Code, "TEST KNIGHTS", Barcode, "Testers", 1]);
        Assert.Equal((null, null), (single.Category, single.PackQuantity));

        // The range of the rebrand is a shelf, that of a list of barcodes is a range.
        var rebrand = Row("Paint", ["New SKU", "Original SKU", "New Individual barcode", "Range"], [Code, "99100000002", Barcode, "BS:A"]);
        Assert.Equal((null, "BS:A"), (rebrand.Category, rebrand.Module));
        var barcodes = Row("Paints", ["Unit Code", "Barcode (Single)", "Range"], [Code, Barcode, "Paint - Layer"]);
        Assert.Equal(("Paint - Layer", null), (barcodes.Category, barcodes.Module));

        // The short code that an old code had stands under one of two names.
        Assert.Equal("22-03", Row("Changes", ["New Product Code", "Old Product Code", "New Barcode", "Old SS Code", "Date"], [Code, "99100000002", Barcode, "22-03", Today]).OldShortCode);
    }

    [Theory]
    [InlineData("Release Date (Global)")]
    [InlineData("Global Release Date")]
    [InlineData("Release Date")]
    [InlineData("Release Date (China)")]
    [InlineData("Release Date (Last 4 Weeks)")]
    [InlineData("Date")]
    public void A_row_dated_after_the_run_waits_for_its_day(string column)
    {
        var book = new TestWorkbook().Sheet("Paints", ["Unit Code", "Barcode (Single)", column],
            [Code, Barcode, Today.AddDays(1)], ["99100000002", Barcode, Today], ["99100000003", Barcode, null], ["99100000004", Barcode, "soon"]);
        Assert.Equal("99100000002 99100000003 99100000004", string.Join(' ', Read(book).Single().Rows.Select(row => row.Code)));
        Assert.Equal(4, Read(book, today: Today.AddDays(1)).Single().Rows.Count);
    }

    [Theory]
    [InlineData("21.09.2026", "Form - 14.09.2026.xlsx", "", "2026-09-21")]
    [InlineData("Sheet1", "Form - 21.09.2026__1.xlsx", "", "2026-09-21")]
    [InlineData("Sheet1", "2026_10 Trade Direct Range.xlsx", "", "2026-10-01")]
    [InlineData("Sheet1", "2026_09_20 Trade Direct Range__2.xlsx", "", "2026-09-20")]
    public void A_list_of_goods_waits_for_its_week(string title, string name, string uploaded, string day)
    {
        var inForce = DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture);
        var book = new TestWorkbook().Sheet(title, ["Product Code", "Barcode", "Release Date"], [Code, Barcode, null]);
        Assert.Empty(Read(book, name, uploaded, inForce.AddDays(-1)).Single().Rows);
        Assert.Equal(inForce, Read(book, name, uploaded, inForce).Single().Rows.Single().InForce);
    }

    [Theory]
    [InlineData("ANZ Price Changes September 2026__1.xlsx")]
    [InlineData("价格调整 - 2026年9月__1.xlsx")]
    public void New_prices_wait_for_their_month(string name)
    {
        var book = new TestWorkbook().Sheet("Export",
            ["Product Code", "Order", "Barcode", "Race", "OLD OZ MRP", "NEW OZ MRP", "OLD NZ MRP", "NEW NZ MRP"],
            [Code, "KNIGHTS", Barcode, null, 10, 88.25, 0, 99.5]);
        TradeRow On(DateOnly today) => Read(book, name, "2026-08-20 10:50:45", today).Single().Rows.Single();

        var before = On(new DateOnly(2026, 8, 31));
        Assert.Equal((10m, new DateOnly(2026, 8, 20)), (before.Retail.Single().Value, before.InForce));
        Assert.DoesNotContain("88.25", JsonSerializer.Serialize(before), StringComparison.Ordinal);
        Assert.DoesNotContain("99.5", JsonSerializer.Serialize(before), StringComparison.Ordinal);
        var after = On(new DateOnly(2026, 9, 1));
        Assert.Equal((88.25m, 99.5m, new DateOnly(2026, 9, 1)), (after.Retail["AUD"], after.Retail["NZD"], after.InForce));
        var chinese = Row("Sheet1", ["Product Code", "Description", "Barcode", "Current CNR", "New CNR"], [Code, "KNIGHTS", Barcode, "n/a", 9], name, new DateOnly(2026, 9, 1));
        Assert.Equal(9, chinese.Retail["CNY"]);
        Assert.Empty(Read(book, name, "2026-08-20 10:50:45", new DateOnly(2026, 8, 19)).Single().Rows);
    }

    /// <summary>Without its day a row dated after the run would look like any other, so the whole workbook is refused.</summary>
    [Fact]
    public void A_day_in_a_format_we_do_not_know_refuses_the_workbook()
    {
        var book = new TestWorkbook { DayFormat = "0" }.Sheet("Insertions",
            ["Product Code", "SS Code", "Barcode", "Date"], [Code, "10-01", Barcode, Today]);
        var error = Assert.Throws<WorkbookException>(() => Read(book));
        Assert.Equal("Book.xlsx, sheet 'Insertions', row 2: a number where a day belongs (date)", error.Message);
    }

    [Fact]
    public void A_code_gets_back_the_zero_that_Excel_took()
    {
        TradeRow[] rows = [TradeRows.Row(SheetKind.CodeChanges, "9910000002") with { OldCode = "9910000003" }, TradeRows.Row(SheetKind.CodeChanges, "9910000001") with { OldCode = "99100000004" },
            TradeRows.Row(SheetKind.TradeRange, "99100000015"), TradeRows.Row(SheetKind.TradeRange, "9910000001506"), TradeRows.Row(SheetKind.TradeRange, null)];
        // The second has lost its last digit instead, as the third shows.
        Assert.Equal("09910000002<09910000003, 9910000001<99100000004, 99100000015<, 9910000001506<, <",
            string.Join(", ", TradeSheets.WithLostZeros(rows).Select(row => $"{row.Code}<{row.OldCode}")));
    }

    [Fact]
    public void An_extract_gives_the_rows_of_its_workbook()
    {
        object?[] header = ["Product Code", "SS Code", "Barcode", "Description", "Date"];
        object?[][] rows =
        [
            [Code, null, Barcode, "KNIGHTS", new DateOnly(2026, 9, 1)],
            [99100000002, "10-02", null, "LORDS", Today.AddDays(1)],
            [99100000003, "10-03", null, "GUARD", Today],
        ];
        // No single row has every column of the header, because an extract leaves empty cells out.
        var extract = rows.Select(row => new ExtractLine
        {
            Workbook = "Book.xlsx",
            Sheet = "Insertions",
            Row = header.Zip(row).Where(cell => cell.Second is not null)
                .ToDictionary(cell => (string)cell.First!, cell => JsonSerializer.SerializeToElement(cell.Second), StringComparer.Ordinal),
        });

        var read = TradeSheets.Read(extract, Today);
        Assert.Equal(2, read.Count);
        var workbook = new TestWorkbook().Sheet("Insertions", [header, .. rows]);
        Assert.Equal(JsonSerializer.Serialize(Read(workbook).Single().Rows), JsonSerializer.Serialize(read));
    }
}
