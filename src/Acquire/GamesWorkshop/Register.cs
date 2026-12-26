using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// The register: on which day Games Workshop added a code, withdrew it, or gave its product another. Every workbook repeats
/// the whole history, so what one of them states once is kept once.
/// </summary>
public static class Register
{
    /// <summary>Every event as the rows state it, repetitions included.</summary>
    public static IReadOnlyList<RegisterEvent> EventsIn(IEnumerable<TradeRow> rows)
    {
        var events = new List<RegisterEvent>();
        var halves = new List<RegisterEvent>();
        foreach (var row in rows.Where(row => row.Kind.Group == SheetGroup.Register && row.Date is not null))
        {
            var (side, old) = (Side.Of(row.Code, row.Barcode), Side.Of(row.OldCode, row.OldBarcode));
            if (row.Kind != SheetKind.CodeChanges)
            {
                if (side is not null) events.Add(Event(row, row.Kind == SheetKind.RegisterInsert ? RegisterEventKind.Insert : RegisterEventKind.Delete, side));
            }
            else if (row.OldCode is null)
            {
                if (side is not null) halves.Add(Event(row, RegisterEventKind.RecodeTo, side));
            }
            else if (row.Code is null)
            {
                if (old is not null) halves.Add(Event(row, RegisterEventKind.RecodeFrom, old) with { Ssc = row.OldShortCode });
            }
            else if (side is not null && old is not null)
            {
                events.Add(Replacing(Event(row, RegisterEventKind.Recode, side), old, row.OldShortCode));
            }
        }
        // A change is sometimes split over two rows. They belong together when no other row of that day has their short code.
        foreach (var group in halves.GroupBy(half => (half.Date, half.Ssc)))
        {
            var parts = Fold(group).OrderBy(part => part.Event).ToList();
            if (group.Key.Ssc is not null && parts is [{ Event: RegisterEventKind.RecodeFrom } old, { Event: RegisterEventKind.RecodeTo } now])
                events.Add(Replacing(now with { Event = RegisterEventKind.Recode }, new(old.UnitCode, old.PackCode, old.CaseGtin, old.Ean), old.Ssc));
            else
                events.AddRange(parts);
        }
        // Most rows of a list of changes give a code in place of itself.
        return [.. events.Where(change => change.OldUnitCode != change.UnitCode || change.OldPackCode != change.PackCode)];
    }

    /// <summary>
    /// Each event once, in the order of the file: as the first workbook states it, and what that one leaves out as a later one
    /// does. A barcode that comes to light years after its product is kept too.
    /// </summary>
    public static IReadOnlyList<RegisterEvent> Fold(IEnumerable<RegisterEvent> events) =>
    [
        .. events.GroupBy(line => (line.UnitCode, line.Date, line.Event, line.OldUnitCode, line.PackSuffix)).Select(line => line.Aggregate(Completed))
            .OrderBy(line => line.UnitCode, StringComparer.Ordinal).ThenBy(line => line.Date).ThenBy(line => line.Event.ToString(), StringComparer.Ordinal)
            .ThenBy(line => line.OldUnitCode, StringComparer.Ordinal).ThenBy(line => line.PackSuffix, StringComparer.Ordinal),
    ];

    private static RegisterEvent Completed(RegisterEvent first, RegisterEvent later) => first with
    {
        Description = first.Description ?? later.Description,
        Module = first.Module ?? later.Module,
        CaseGtin = first.CaseGtin ?? later.CaseGtin,
        Ean = first.Ean ?? later.Ean,
        Ssc = first.Ssc ?? later.Ssc,
        OldPackCode = first.OldPackCode ?? later.OldPackCode,
        OldCaseGtin = first.OldCaseGtin ?? later.OldCaseGtin,
        OldEan = first.OldEan ?? later.OldEan,
        OldSsc = first.OldSsc ?? later.OldSsc,
    };

    /// <summary>The codes that were withdrawn and not added again later, each with the day. A pack's code counts for its unit.</summary>
    public static IReadOnlyDictionary<string, DateOnly> Withdrawn(IEnumerable<RegisterEvent> events)
    {
        var starts = new Dictionary<string, DateOnly>(StringComparer.Ordinal);
        var stops = new Dictionary<string, DateOnly>(StringComparer.Ordinal);
        foreach (var line in events)
        {
            Note(line.Event is RegisterEventKind.Delete or RegisterEventKind.RecodeFrom ? stops : starts, line.UnitCode, line.Date);
            if (line.OldUnitCode is { } old) Note(stops, old, line.Date);
        }
        return stops.Where(stop => stop.Value > starts.GetValueOrDefault(stop.Key)).ToDictionary(StringComparer.Ordinal);

        static void Note(Dictionary<string, DateOnly> last, string code, DateOnly day)
        {
            if (day > last.GetValueOrDefault(code)) last[code] = day;
        }
    }

    private static RegisterEvent Event(TradeRow row, RegisterEventKind kind, Side side) => new()
    {
        Event = kind,
        Date = row.Date!.Value,
        Workbook = row.Workbook,
        Description = row.Name,
        Module = row.Module,
        UnitCode = side.UnitCode,
        PackCode = side.PackCode,
        PackSuffix = side.PackCode?[11..],
        CaseGtin = side.CaseGtin,
        Ean = side.Ean,
        Ssc = row.ShortCode,
    };

    private static RegisterEvent Replacing(RegisterEvent change, Side old, string? shortCode) => change with
    {
        OldUnitCode = old.UnitCode,
        OldPackCode = old.PackCode,
        OldCaseGtin = old.CaseGtin,
        OldEan = old.Ean,
        OldSsc = shortCode,
    };

    /// <summary>What a row says of one code. With 13 digits it is that of a pack: the unit's code, and two digits for the size.</summary>
    private sealed record Side(string UnitCode, string? PackCode, string? CaseGtin, string? Ean)
    {
        public static Side? Of(string? code, string? barcode)
        {
            if (code?.Length is not (10 or 11 or 13) || !code.All(char.IsAsciiDigit)) return null;
            var pack = code.Length == 13 ? code : null;
            var caseGtin = pack is not null && GwBarcode.Case(barcode) is { } gtin && gtin.StartsWith(pack, StringComparison.Ordinal) ? gtin : null;
            return new(pack?[..11] ?? code, pack, caseGtin, GwBarcode.Read(barcode));
        }
    }
}
