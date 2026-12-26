using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace WarHub.Catalog.Acquire;

/// <summary>A workbook that cannot be read. The message names file, sheet, row and column, and never what a cell holds.</summary>
public sealed class WorkbookException(string message) : Exception(message);

/// <summary>
/// Reads what an Excel workbook shows: texts, numbers and days. It is our own so that a number whose format is not known to
/// be a day comes out as a number: whoever wants a day there can then refuse the file.
/// </summary>
public static partial class Xlsx
{
    public enum CellType { Text, Number, Day }

    /// <summary>A number has all its digits (5011921000005, not 5.01E+12); a day reads yyyy-MM-dd.</summary>
    public sealed record Cell(CellType Type, string Text)
    {
        public static Cell Of(double number) => new(CellType.Number, number.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Rows count from 1, as Excel shows them. A cell that shows nothing is null, and a row of such cells is left out.</summary>
    public sealed record Row(int Number, IReadOnlyList<Cell?> Cells);

    /// <summary><paramref name="State"/> is visible, hidden or veryHidden.</summary>
    public sealed record Sheet(string Title, string State, IReadOnlyList<Row> Rows);

    private static readonly XNamespace Links = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>
    /// Judged by the bytes, because a file can have any name. A damaged workbook is one too: reading it says what is wrong.
    /// </summary>
    public static bool IsWorkbook(byte[] file)
    {
        if (!file.AsSpan().StartsWith("PK\u0003\u0004"u8)) return false;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(file));
            return zip.GetEntry("xl/workbook.xml") is not null;
        }
        catch (InvalidDataException)
        {
            return true;
        }
    }

    /// <summary>Every sheet, read to its end, or an exception that names the file.</summary>
    public static IReadOnlyList<Sheet> Read(byte[] file, string name)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(file));
            var parts = Elements(zip, "xl/_rels/workbook.xml.rels", "Relationship")
                .ToDictionary(part => Attribute(part, "Id"), part => Attribute(part, "Target"), StringComparer.Ordinal);
            var cells = new CellReader(zip);
            return
            [
                .. from sheet in Elements(zip, "xl/workbook.xml", "sheet")
                   let rows = Elements(zip, $"xl/{parts[Attribute(sheet, Links + "id")]}", "row").Select(cells.ToRow)
                   select new Sheet(Attribute(sheet, "name"), (string?)sheet.Attribute("state") ?? "visible",
                       [.. rows.Where(row => row.Cells.Count > 0)]),
            ];
        }
        catch (Exception error) when (error is InvalidDataException or XmlException or FormatException
            or OverflowException or KeyNotFoundException or IndexOutOfRangeException)
        {
            // The error itself is not passed on, because its message can quote a cell.
            throw new WorkbookException($"{name}: damaged workbook ({error.GetType().Name})");
        }
    }

    /// <summary>The elements of one name in one part, one at a time: a sheet of 60 MB is never held as XML.</summary>
    private static IEnumerable<XElement> Elements(ZipArchive zip, string part, string name)
    {
        var entry = zip.GetEntry(part) ?? throw new InvalidDataException($"{part} is missing");
        using var xml = XmlReader.Create(entry.Open());
        while (!xml.EOF)
            if (xml.NodeType == XmlNodeType.Element && xml.LocalName == name) yield return (XElement)XNode.ReadFrom(xml);
            else xml.Read();
    }

    private static string Attribute(XElement element, XName name) =>
        (string?)element.Attribute(name) ?? throw new InvalidDataException($"{name} is missing");

    private static int Index(string text) => int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);

    /// <summary>Texts and formats stand once in a workbook, and the cells point to them.</summary>
    private sealed class CellReader
    {
        private readonly string[] _texts;
        private readonly bool[] _showsDay;
        private readonly DateOnly _dayZero;

        public CellReader(ZipArchive zip)
        {
            _texts = zip.GetEntry("xl/sharedStrings.xml") is null ? [] : [.. Elements(zip, "xl/sharedStrings.xml", "si").Select(TextOf)];
            var own = Elements(zip, "xl/styles.xml", "numFmts").Elements()
                .ToDictionary(format => Index(Attribute(format, "numFmtId")), format => Attribute(format, "formatCode"));
            _showsDay =
            [
                .. from style in Elements(zip, "xl/styles.xml", "cellXfs").Elements()
                   let format = Index(Attribute(style, "numFmtId"))
                   select own.TryGetValue(format, out var code) ? ShowsDay(code) : format is >= 14 and <= 22,
            ];
            // A workbook that began on an old Mac counts its days from 1904, and says so.
            var from1904 = Elements(zip, "xl/workbook.xml", "workbookPr").Any(book => (string?)book.Attribute("date1904") is "1" or "true");
            _dayZero = from1904 ? new DateOnly(1904, 1, 1) : new DateOnly(1899, 12, 30);
        }

        public Row ToRow(XElement row)
        {
            var cells = new List<Cell?>();
            foreach (var element in row.Elements(row.Name.Namespace + "c"))
            {
                if (ToCell(element) is not { } cell) continue;
                var column = Column(Attribute(element, "r"));
                while (cells.Count <= column) cells.Add(null);
                cells[column] = cell;
            }
            return new Row(Index(Attribute(row, "r")), cells);
        }

        private Cell? ToCell(XElement cell)
        {
            var value = cell.Element(cell.Name.Namespace + "v")?.Value ?? "";
            var type = (string?)cell.Attribute("t") ?? "n";
            if (type == "n") return value.Length == 0 ? null : ToNumber(value, (string?)cell.Attribute("s") ?? "0");
            var text = type switch
            {
                "s" => _texts[Index(value)],
                "inlineStr" => string.Concat(cell.Elements().Select(TextOf)),
                _ => value,
            };
            return string.IsNullOrWhiteSpace(text) ? null : new Cell(CellType.Text, text);
        }

        /// <summary>A number too small or too large for a day stays a number, whatever its format.</summary>
        private Cell ToNumber(string value, string style)
        {
            var number = double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
            return _showsDay[Index(style)] && number is >= 1 and < 1_000_000
                ? new Cell(CellType.Day, _dayZero.AddDays((int)number).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                : Cell.Of(number);
        }

        /// <summary>A text is one t, or several r when parts of it have a format of their own.</summary>
        private static string TextOf(XElement text) =>
            string.Concat(text.Elements().Where(part => part.Name.LocalName is "t" or "r").Select(part => part.Value));

        /// <summary>AB12 stands in column 27: columns count from 0.</summary>
        private static int Column(string place) =>
            place.TakeWhile(char.IsAsciiLetterUpper).Aggregate(0, (column, letter) => column * 26 + letter - 'A' + 1) - 1;

        private static bool ShowsDay(string format) => Literals().Replace(format, "").AsSpan().IndexOfAny("dDyY") >= 0;
    }

    /// <summary>What a number format shows as it stands, and its colours and languages: "CNY ", \-, [Red].</summary>
    [GeneratedRegex(@"""[^""]*""|\[[^\]]*\]|[\\_*].", RegexOptions.CultureInvariant)]
    private static partial Regex Literals();
}
