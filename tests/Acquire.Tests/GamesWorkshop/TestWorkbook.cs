using System.IO.Compression;
using System.Xml.Linq;

namespace WarHub.Catalog.Acquire.Tests;

/// <summary>An Excel workbook built in memory, stored as Excel stores one. A cell is a text, a number, a day, XML or null.</summary>
internal sealed class TestWorkbook
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Links = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private readonly List<(string Title, string? State, List<XElement> Rows)> _sheets = [];
    private readonly List<XElement> _texts = [];

    public bool CountsFrom1904 { get; init; }
    /// <summary>The number format of a day; null is Excel's own short date.</summary>
    public string? DayFormat { get; init; }

    public TestWorkbook Sheet(string title, params object?[][] rows) => HiddenSheet(title, null, rows);

    public TestWorkbook HiddenSheet(string title, string? state, params object?[][] rows)
    {
        _sheets.Add((title, state, [.. rows.Select((cells, row) => new XElement(Main + "row", new XAttribute("r", row + 1),
            cells.Select((cell, column) => Cell(cell, $"{(char)('A' + column)}{row + 1}"))))]));
        return this;
    }

    private XElement? Cell(object? value, string place)
    {
        if (value is null) return null;
        var cell = new XElement(Main + "c", new XAttribute("r", place));
        switch (value)
        {
            case string text:
                _texts.Add(new XElement(Main + "si", new XElement(Main + "t", text)));
                cell.Add(new XAttribute("t", "s"), new XElement(Main + "v", _texts.Count - 1));
                break;
            case DateOnly day:
                var zero = CountsFrom1904 ? new DateOnly(1904, 1, 1) : new DateOnly(1899, 12, 30);
                cell.Add(new XAttribute("s", 1), new XElement(Main + "v", day.DayNumber - zero.DayNumber));
                break;
            case XElement stored:
                cell.Add(stored.Attributes(), stored.Elements().Select(InMain));
                break;
            default:
                cell.Add(new XElement(Main + "v", value));
                break;
        }
        return cell;
    }

    private static XElement InMain(XElement element) =>
        new(Main + element.Name.LocalName, element.HasElements ? element.Elements().Select(InMain) : element.Value);

    public byte[] ToBytes()
    {
        var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create))
        {
            Add(zip, "xl/workbook.xml", new XElement(Main + "workbook",
                new XElement(Main + "workbookPr", CountsFrom1904 ? new XAttribute("date1904", 1) : null),
                new XElement(Main + "sheets", _sheets.Select((sheet, index) => new XElement(Main + "sheet", new XAttribute("name", sheet.Title),
                    sheet.State is null ? null : new XAttribute("state", sheet.State), new XAttribute(Links + "id", $"rId{index}"))))));
            Add(zip, "xl/_rels/workbook.xml.rels", new XElement("Relationships", _sheets.Select((_, index) =>
                new XElement("Relationship", new XAttribute("Id", $"rId{index}"), new XAttribute("Target", $"worksheets/sheet{index}.xml")))));
            Add(zip, "xl/styles.xml", new XElement(Main + "styleSheet",
                new XElement(Main + "numFmts",
                    new XElement(Main + "numFmt", new XAttribute("numFmtId", 164), new XAttribute("formatCode", DayFormat ?? ""))),
                new XElement(Main + "cellXfs", new XElement(Main + "xf", new XAttribute("numFmtId", 0)),
                    new XElement(Main + "xf", new XAttribute("numFmtId", DayFormat is null ? 14 : 164)))));
            Add(zip, "xl/sharedStrings.xml", new XElement(Main + "sst", _texts));
            foreach (var (index, sheet) in _sheets.Index())
                Add(zip, $"xl/worksheets/sheet{index}.xml", new XElement(Main + "worksheet", new XElement(Main + "sheetData", sheet.Rows)));
        }
        return bytes.ToArray();
    }

    private static void Add(ZipArchive zip, string part, XElement content)
    {
        using var stream = zip.CreateEntry(part).Open();
        content.Save(stream, SaveOptions.DisableFormatting);
    }
}
