using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// One row of Games Workshop's trade workbooks. Its properties are all that may be published of a row: a wholesale price has
/// none, so it cannot reach a file, a message or a log.
/// </summary>
public sealed record TradeRow
{
    public required string Workbook { get; init; }
    public required string Sheet { get; init; }
    public required SheetKind Kind { get; init; }
    /// <summary>When the workbook was put on the site, as the site writes it.</summary>
    public required string Uploaded { get; init; }
    /// <summary>The day from which the sheet's offers and prices hold; null when nothing states one.</summary>
    public DateOnly? InForce { get; init; }

    /// <summary>As printed, without white space: it may have lost a zero, and with 13 digits it is a pack's.</summary>
    public string? Code { get; init; }
    public string? Name { get; init; }
    /// <summary>As printed. Beside a pack's code it is the barcode of the case.</summary>
    public string? Barcode { get; init; }
    public string? PackCode { get; init; }
    public string? PackBarcode { get; init; }
    public int? PackQuantity { get; init; }
    /// <summary>The code that <see cref="Code"/> took the place of.</summary>
    public string? OldCode { get; init; }
    public string? OldBarcode { get; init; }

    public string? ShortCode { get; init; }
    public string? OldShortCode { get; init; }
    public string? Category { get; init; }
    /// <summary>The shelf that holds the product, such as BS:A.</summary>
    public string? Module { get; init; }
    public string? System { get; init; }
    public string? Type { get; init; }
    public string? Size { get; init; }

    /// <summary>In the register: the day on which the code was added, withdrawn or replaced.</summary>
    public DateOnly? Date { get; init; }
    public DateOnly? Released { get; init; }
    /// <summary>The retail prices in force on the day of the run, by currency.</summary>
    public required IReadOnlyDictionary<string, decimal> Retail { get; init; }
}

/// <summary>
/// A sheet as the inventory lists it. <paramref name="Header"/> shows a person what stands in a sheet that has no kind, and
/// therefore no rows.
/// </summary>
public sealed record TradeSheet(string Title, string State, SheetKind? Kind, IReadOnlyList<string> Header, IReadOnlyList<TradeRow> Rows);

/// <summary>
/// Turns trade sheets into rows. It reads no column that is not named here or in <see cref="SheetKind"/>, and what is dated
/// after the run ends here, before anything else sees it.
/// </summary>
public static partial class TradeSheets
{
    private static readonly string[] CodeColumns =
        ["product code", "new product code", "unit code", "individual code", "new sku", "sku", "product code (single)"];
    private static readonly string[] BarcodeColumns =
        ["barcode", "new barcode", "barcode (single)", "individual barcode", "new individual barcode"];
    private static readonly HashSet<string> HeaderColumns = new([.. CodeColumns, .. BarcodeColumns], StringComparer.Ordinal);

    public static IReadOnlyList<TradeSheet> Read(byte[] workbook, string name, string uploaded, DateOnly today) =>
        [.. Xlsx.Read(workbook, name).Select(sheet => Read(sheet, name, uploaded, today))];

    /// <summary>The rows of the saved extract. It has no headers, so a sheet has every column that one of its rows has.</summary>
    public static IReadOnlyList<TradeRow> Read(IEnumerable<ExtractLine> extract, DateOnly today)
    {
        var rows = new List<TradeRow>();
        foreach (var sheet in extract.GroupBy(line => (line.Workbook, line.Sheet)))
        {
            var (workbook, title) = sheet.Key;
            var columns = sheet.SelectMany(line => line.Row.Keys).Select(ColumnName).ToHashSet(StringComparer.Ordinal);
            if (SheetKind.Of(columns, title) is not { } kind) continue;
            rows.AddRange(Rows(workbook, "", title, kind, today, sheet.Select(ToCells)));
        }
        return rows;
    }

    /// <summary>
    /// Excel takes a zero from the front of a code. It is put back where 11 digits are missing one, unless a code of these
    /// rows begins with the same ten: then it is the last digit that somebody lost, and nobody can tell which.
    /// </summary>
    public static IReadOnlyList<TradeRow> WithLostZeros(IReadOnlyList<TradeRow> rows)
    {
        var known = rows.Select(row => row.Code).Where(code => code?.Length == 11).Select(code => code![..10]).ToHashSet(StringComparer.Ordinal);
        string? Whole(string? code) => code is null || known.Contains(code) ? code : code.PadLeft(11, '0');
        return [.. rows.Select(row => row with { Code = Whole(row.Code), OldCode = Whole(row.OldCode) })];
    }

    /// <summary>
    /// How a column is called here. Games Workshop writes one column in several ways: Barcode(single) and Barcode (Single),
    /// Trade Range and Trade range, Prodduct Code, Product Cod.
    /// </summary>
    public static string ColumnName(string header)
    {
        var name = Bracket().Replace(Html.Spaced(header).ToLowerInvariant(), " (");
        return ClippedCode().Replace(DoubledLetter().Replace(name, "product"), "product code");
    }

    private static TradeSheet Read(Xlsx.Sheet sheet, string workbook, string uploaded, DateOnly today)
    {
        // Above the header stand banners and notes; it is the first row that names a code or a barcode.
        var header = sheet.Rows.FirstOrDefault(row => Texts(row).Any(text => HeaderColumns.Contains(ColumnName(text))));
        if (header is null) return new TradeSheet(sheet.Title, sheet.State, null, MostTelling(sheet.Rows), []);

        var columns = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (index, cell) in header.Cells.Index())
            if (cell is not null) columns[ColumnName(cell.Text)] = index;
        var kind = SheetKind.Of(columns.Keys.ToHashSet(StringComparer.Ordinal), sheet.Title);
        if (kind is null) return new TradeSheet(sheet.Title, sheet.State, null, Texts(header), []);

        var rows = sheet.Rows.Where(row => row.Number > header.Number).Select(row => new RowCells(
            $"{workbook}, sheet '{sheet.Title}', row {row.Number}",
            column => columns.TryGetValue(column, out var index) ? row.Cells.ElementAtOrDefault(index) : null));
        return new TradeSheet(sheet.Title, sheet.State, kind, Texts(header), [.. Rows(workbook, uploaded, sheet.Title, kind, today, rows)]);
    }

    private static RowCells ToCells(ExtractLine line)
    {
        var cells = line.Row.ToDictionary(cell => ColumnName(cell.Key), cell => cell.Value, StringComparer.Ordinal);
        return new RowCells($"extract of {line.Workbook}, sheet '{line.Sheet}'", column =>
            !cells.TryGetValue(column, out var value) ? null
            : value.ValueKind == JsonValueKind.Number ? Xlsx.Cell.Of(value.GetDouble())
            : new Xlsx.Cell(Xlsx.CellType.Text, value.GetString()!));
    }

    /// <summary>The rows of a sheet that may be used on the day of the run.</summary>
    private static IEnumerable<TradeRow> Rows(
        string workbook, string uploaded, string title, SheetKind kind, DateOnly today, IEnumerable<RowCells> rows)
    {
        // A price change names the month of its new prices. Until that month the old ones hold and the new ones are not read.
        var isPriceList = kind.Group == SheetGroup.PriceList;
        var newPrices = isPriceList && MonthIn(workbook) is { } month && month <= today ? month : (DateOnly?)null;
        // The title before the file name, which is sometimes a week behind.
        var inForce = newPrices ?? DayIn(title) ?? DayIn(workbook) ?? (isPriceList ? ToDay(uploaded) : null);
        if (kind.Group is SheetGroup.Listing or SheetGroup.PriceList && inForce > today) yield break;

        foreach (var cells in rows)
        {
            var available = cells.Day("release date (global)", "global release date", "release date", "release date (china)",
                "release date (last 4 weeks)");
            var date = cells.Day("date");
            if (available > today || date > today) continue;

            // One price list has the name under Order. Where that is how many to order, a description stands beside it.
            var name = cells.First("description", "description (eng)", "product name", "product description", "order");
            var range = cells.Text("range");
            var rangeIsShelf = kind == SheetKind.RebrandMap;
            yield return new TradeRow
            {
                Workbook = workbook,
                Sheet = title,
                Kind = kind,
                Uploaded = uploaded,
                InForce = inForce,
                Code = cells.Code(CodeColumns),
                Name = name?.Text.Trim(),
                Barcode = cells.Text(BarcodeColumns),
                PackCode = cells.Text("pack sku", "pack code", "new pack sku"),
                PackBarcode = cells.Text("pack barcode", "barcode (6-pack)", "new pack barcode"),
                PackQuantity = isPriceList ? cells.Quantity("qty in pack", "qty", "pots per pack") : null,
                OldCode = cells.Code("old product code", "original sku"),
                OldBarcode = cells.Text("old barcode"),
                ShortCode = cells.Text("ss code", "ssc", "new ss code", "short code"),
                OldShortCode = cells.Text("old ssc code", "old ss code"),
                Category = cells.Text("category (eng)") ?? (rangeIsShelf ? null : range) ?? PathOf(cells.Text("race")),
                Module = cells.Text("module", "trade range") ?? (rangeIsShelf ? range : null),
                System = cells.Text("system"),
                Type = cells.Text("type"),
                Size = cells.Text("size"),
                Date = date,
                // Without the Chinese date, which can be later than the launch.
                Released = cells.Day("release date (global)", "global release date", "release date", "release date (last 4 weeks)"),
                Retail = Retail(kind, cells, newPrices is not null),
            };
        }
    }

    private static Dictionary<string, decimal> Retail(SheetKind kind, RowCells cells, bool newPrices)
    {
        var retail = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var price in kind.Retail)
            if (cells.Price(newPrices && price.New is not null ? price.New : price.Column) is { } amount) retail[price.Currency] = amount;
        return retail;
    }

    /// <summary>A race says what a category does only when it is a path, such as AOS - Destruction - Ogor Mawtribes.</summary>
    private static string? PathOf(string? race) => race?.Contains(" - ", StringComparison.Ordinal) == true ? race : null;

    /// <summary>The cells of one row. Of several columns it takes the first that holds something.</summary>
    private sealed class RowCells(string place, Func<string, Xlsx.Cell?> cell)
    {
        public Xlsx.Cell? First(params ReadOnlySpan<string> columns)
        {
            foreach (var column in columns)
                if (cell(column) is { } found && !Errors.Contains(found.Text.Trim())) return found;
            return null;
        }

        public string? Text(params ReadOnlySpan<string> columns) => First(columns) is { } found ? Html.Spaced(found.Text) : null;

        public string? Code(params ReadOnlySpan<string> columns) => Text(columns)?.Replace(" ", "", StringComparison.Ordinal);

        /// <summary>
        /// A number means that the format of the day is one we do not know. The row could be dated after the run, so the whole
        /// workbook is refused.
        /// </summary>
        public DateOnly? Day(params ReadOnlySpan<string> columns) => First(columns) switch
        {
            null => null,
            { Type: Xlsx.CellType.Number } =>
                throw new WorkbookException($"{place}: a number where a day belongs ({string.Join(", ", columns)})"),
            var found => ToDay(found.Text),
        };

        public decimal? Price(string column) =>
            decimal.TryParse(Text(column)?.Replace(",", "", StringComparison.Ordinal), NumberStyles.Float, CultureInfo.InvariantCulture,
                out var price) && price > 0 ? price : null;

        /// <summary>How many units a pack holds; 1 is no pack.</summary>
        public int? Quantity(params ReadOnlySpan<string> columns) =>
            int.TryParse(Text(columns), NumberStyles.None, CultureInfo.InvariantCulture, out var quantity) && quantity > 1 ? quantity : null;
    }

    /// <summary>What a formula shows that found nothing.</summary>
    private static readonly HashSet<string> Errors =
        new(["#N/A", "#REF!", "#VALUE!", "#DIV/0!", "#NAME?", "#NULL!", "#NUM!"], StringComparer.Ordinal);

    private static List<string> Texts(Xlsx.Row row) =>
        [.. row.Cells.Where(cell => cell?.Type == Xlsx.CellType.Text).Select(cell => Html.Spaced(cell!.Text))];

    /// <summary>Without a header, the row near the top that looks most like one. Goods further down are not for the inventory.</summary>
    private static List<string> MostTelling(IReadOnlyList<Xlsx.Row> rows)
    {
        var top = rows.TakeWhile(row => row.Number <= 20).Select(Texts).Where(texts => texts.Count > 0).ToList();
        return top.Find(texts => texts.Count > 1) ?? top.FirstOrDefault() ?? [];
    }

    /// <summary>A day as text: yyyy-MM-dd with or without a time after it, or the British 3/7/2026.</summary>
    private static DateOnly? ToDay(string text) =>
        DateOnly.TryParseExact(text.Length > 10 ? text[..10] : text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
        || DateOnly.TryParseExact(text, "d/M/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out day) ? day : null;

    /// <summary>The day in a title or file name. A month alone is its first day.</summary>
    private static DateOnly? DayIn(string name) => ToDay(DottedDay().Match(name)) ?? ToDay(UnderscoredDay().Match(name));

    private static DateOnly? MonthIn(string name) => ToDay(EnglishMonth().Match(name)) ?? ToDay(ChineseMonth().Match(name));

    private static DateOnly? ToDay(Match name) =>
        DateOnly.TryParseExact($"{name.Groups["y"]}-{name.Groups["m"]}-{(name.Groups["d"] is { Success: true } day ? day.Value : "1")}",
            ["yyyy-M-d", "yyyy-MMMM-d"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    // GW adds __1 to a name it uses again, so no pattern ends at a word's end.
    [GeneratedRegex(@"(?<![0-9])(?<d>[0-9]{2})\.(?<m>[0-9]{2})\.(?<y>[0-9]{4})(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex DottedDay();
    [GeneratedRegex(@"(?<![0-9])(?<y>[0-9]{4})_(?<m>[0-9]{2})(_(?<d>[0-9]{2}))?(?![0-9_])", RegexOptions.CultureInvariant)]
    private static partial Regex UnderscoredDay();
    [GeneratedRegex(@"(?<m>january|february|march|april|may|june|july|august|september|october|november|december)[\s_-]+(?<y>[0-9]{4})(?![0-9])",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex EnglishMonth();
    [GeneratedRegex(@"(?<y>[0-9]{4})\s*年\s*(?<m>[0-9]{1,2})\s*月", RegexOptions.CultureInvariant)]
    private static partial Regex ChineseMonth();

    [GeneratedRegex(@" ?\( ?", RegexOptions.CultureInvariant)] private static partial Regex Bracket();
    [GeneratedRegex(@"\bprod+uct\b", RegexOptions.CultureInvariant)] private static partial Regex DoubledLetter();
    [GeneratedRegex(@"\bproduct cod\b", RegexOptions.CultureInvariant)] private static partial Regex ClippedCode();
}
