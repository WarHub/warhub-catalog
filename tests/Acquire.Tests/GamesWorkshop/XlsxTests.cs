using System.Xml.Linq;

namespace WarHub.Catalog.Acquire.Tests;

public class XlsxTests
{
    private static string?[] Read(TestWorkbook workbook) =>
        [.. Xlsx.Read(workbook.ToBytes(), "book.xlsx").Single().Rows.Single().Cells.Select(cell => cell is null ? null : $"{cell.Type} {cell.Text}")];

    [Fact]
    public void Cells_read_as_Excel_shows_them()
    {
        var formatted = XElement.Parse("<c t='inlineStr'><is><r><rPr><b/></rPr><t>two </t></r><r><t>parts</t></r></is></c>");
        var formula = XElement.Parse("<c t='str'><f>A1</f><v>found</v></c>");
        var scientific = XElement.Parse("<c><f>A1*1</f><v>9.910000000105E12</v></c>");
        Assert.Equal(
            ["Text  a\u00a0b ", null, "Text two parts", "Text found", "Number 9910000000105", "Number 12.5", "Day 2026-11-30", null, "Text #N/A"],
            Read(new TestWorkbook().Sheet("S", [" a\u00a0b ", null, formatted, formula, scientific, 12.5, new DateOnly(2026, 11, 30), " ",
                XElement.Parse("<c t='e'><v>#N/A</v></c>")])));
    }

    [Theory]
    [InlineData("dd/mm/yyyy", true)]
    [InlineData(@"[$-F800]dddd\,\ mmmm\ dd\,\ yyyy", true)]
    [InlineData("D/M/YYYY", true)]
    [InlineData("""
        "CNY "#,##0.00
        """, false)]
    [InlineData(@"0_);[Red]\(0\)", false)]
    public void A_number_is_a_day_only_by_its_format(string format, bool isDay)
    {
        var day = new DateOnly(2026, 11, 30);
        Assert.Equal(isDay ? "Day 2026-11-30" : "Number 46356", Read(new TestWorkbook { DayFormat = format }.Sheet("S", [day])).Single());
    }

    /// <summary>Read by the other calendar, a day is four years early, and a row of next month looks old.</summary>
    [Fact]
    public void A_workbook_may_count_its_days_from_1904() =>
        Assert.Equal("Day 2026-11-30", Read(new TestWorkbook { CountsFrom1904 = true }.Sheet("S", [new DateOnly(2026, 11, 30)])).Single());

    /// <summary>The errors of .NET quote the text they stumble over, and that can be a price.</summary>
    [Theory]
    [InlineData("<c><v>77.31x</v></c>")]
    [InlineData("<c t='s'><v>7731</v></c>")]
    public void A_damaged_workbook_is_named_without_its_content(string cell)
    {
        var error = Assert.Throws<WorkbookException>(() => Read(new TestWorkbook().Sheet("S", [XElement.Parse(cell)])));
        Assert.Matches(@"^book\.xlsx: damaged workbook \([A-Za-z]+\)\z", error.Message);
        Assert.Null(error.InnerException);
    }
}
