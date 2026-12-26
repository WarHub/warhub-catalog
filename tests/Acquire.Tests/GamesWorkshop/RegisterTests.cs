using System.Text.Json;
using WarHub.Catalog.Core;
using static WarHub.Catalog.Acquire.SheetKind;
using static WarHub.Catalog.Acquire.Tests.TradeRows;

namespace WarHub.Catalog.Acquire.Tests;

public class RegisterTests
{
    private const string A = "99100000001", B = "99100000002", C = "99100000003";
    private static readonly DateOnly Day = new(2026, 9, 1);

    private static string Text(IEnumerable<RegisterEvent> events) => string.Join('\n', events.Select(line => JsonSerializer.Serialize(line, Json.Strict)));

    /// <summary>What an event says of codes: "A→B" is written "A > B".</summary>
    private static string Short(IEnumerable<RegisterEvent> events) =>
        string.Join(", ", events.Select(line => $"{line.Event} {(line.OldUnitCode is { } old ? $"{old[^1]} > " : "")}{line.UnitCode[^1]}{line.PackSuffix}"));

    private static TradeRow Change(string? now, string? old, string? shortCode = null, string? oldShortCode = null, DateOnly? day = null) =>
        Row(CodeChanges, now) with { OldCode = old, Date = day ?? Day, ShortCode = shortCode, OldShortCode = oldShortCode };

    [Fact]
    public void A_row_of_the_register_is_an_event()
    {
        var pack = $"{A}06";
        var events = Register.EventsIn(
        [
            Row(RegisterInsert, A) with { Date = Day, Barcode = Ean(1), Module = "BS:A", ShortCode = "10-01" },
            Row(RegisterDelete, pack, null) with { Date = Day, Barcode = Case(pack) },
            Row(CodeChanges, B) with { Date = Day, Barcode = Ean(2), OldCode = pack, OldBarcode = Case(pack), ShortCode = "10-02", OldShortCode = "10-01" },
        ]);
        Assert.Equal($$"""
            {"date":"2026-09-01","description":"KNIGHTS","ean":"{{Ean(1)}}","event":"insert","module":"BS:A","ssc":"10-01","unitCode":"{{A}}","workbook":"Book.xlsx"}
            {"caseGtin":"{{Case(pack)}}","date":"2026-09-01","event":"delete","packCode":"{{pack}}","packSuffix":"06","unitCode":"{{A}}","workbook":"Book.xlsx"}
            {"date":"2026-09-01","description":"KNIGHTS","ean":"{{Ean(2)}}","event":"recode","oldCaseGtin":"{{Case(pack)}}","oldPackCode":"{{pack}}",
            "oldSsc":"10-01","oldUnitCode":"{{A}}","ssc":"10-02","unitCode":"{{B}}","workbook":"Book.xlsx"}
            """, Text(events).Replace(",\"oldSsc", ",\n\"oldSsc", StringComparison.Ordinal), ignoreLineEndingDifferences: true);
    }

    [Fact]
    public void What_says_nothing_of_a_code_or_a_day_is_no_event()
    {
        Assert.Empty(Register.EventsIn(
        [
            Row(TradeRange, A) with { Date = Day }, // no register
            Row(RegisterInsert, A), // no day
            Row(RegisterInsert, "991") with { Date = Day },
            Row(RegisterInsert, "A9100000001") with { Date = Day },
            Row(RegisterInsert, null) with { Date = Day },
            Change(A, A),
            Change($"{A}06", $"{A}06"),
            Change(A, "none"),
            Change(null, null),
        ]));
        // The barcode of another case says nothing of this pack.
        var other = Row(RegisterInsert, $"{A}06") with { Date = Day, Barcode = Case($"{A}03") };
        Assert.Equal((null, null), Register.EventsIn([other]).Select(line => (line.CaseGtin, line.Ean)).Single());
        Assert.Null(Register.EventsIn([other with { Code = A, Barcode = Ean(1)[..12] }]).Single().Ean); // nor is one made whole here
        // An old code can have ten digits, and a unit that takes the place of its own pack is a change.
        Assert.Equal("Insert 1", Short(Register.EventsIn([Row(RegisterInsert, "9910000001") with { Date = Day }])));
        Assert.Equal("Recode 1 > 1", Short(Register.EventsIn([Change(A, $"{A}06")])));
    }

    [Fact]
    public void Two_halves_of_a_change_are_joined_when_no_other_row_can_be_meant()
    {
        var old = Change(null, A, oldShortCode: "10-01") with { OldBarcode = Ean(1), Name = "OLD" };
        var now = Change(B, null, "10-01") with { Barcode = Ean(2) };
        // Each workbook repeats them.
        Assert.Equal(new RegisterEvent
        {
            Event = RegisterEventKind.Recode, Date = Day, UnitCode = B, Ean = Ean(2), Ssc = "10-01", OldUnitCode = A, OldEan = Ean(1), OldSsc = "10-01",
            Description = "KNIGHTS", Workbook = "Book.xlsx",
        }, Register.EventsIn([old, now, old, now]).Single());
    }

    [Theory]
    [InlineData("10-01", "10-02", 1)] // another product
    [InlineData(null, null, 1)] // nothing in common
    [InlineData("10-01", "10-01", 2)] // which of the two?
    [InlineData("10-01", "10-01", 0)]
    public void A_half_that_may_belong_elsewhere_stays_alone(string? oldShortCode, string? shortCode, int copies)
    {
        var others = new[] { B, C }.Take(copies).Select(code => Change(code, null, shortCode)).Append(Change(B, null, "10-01", day: Day.AddDays(1)));
        var events = Register.EventsIn([Change(null, A, oldShortCode: oldShortCode), .. others]);
        Assert.Equal((1, copies + 1), (events.Count(line => line.Event == RegisterEventKind.RecodeFrom), events.Count(line => line.Event == RegisterEventKind.RecodeTo)));
    }

    [Fact]
    public void The_first_to_state_an_event_stands()
    {
        var now = new RegisterEvent { Event = RegisterEventKind.Insert, Date = Day, UnitCode = B, Workbook = "Book.xlsx", Description = "NAME" };
        RegisterEvent[] events =
        [
            now with { PackCode = $"{B}06", PackSuffix = "06" }, now, now with { Event = RegisterEventKind.Delete },
            now with { Date = Day.AddDays(-1) }, now with { UnitCode = A },
            now with { Event = RegisterEventKind.Recode, OldUnitCode = C }, now with { Event = RegisterEventKind.Recode, OldUnitCode = A },
        ];
        Assert.Equal("Insert 1, Insert 2, Delete 2, Insert 2, Insert 206, Recode 1 > 2, Recode 3 > 2", Short(Register.Fold(events)));
        Assert.Equal(now, Register.Fold([now, now with { Workbook = "Later.xlsx", Description = "OTHER" }]).Single());
    }

    [Fact]
    public void What_a_workbook_leaves_out_of_an_event_a_later_one_may_add()
    {
        var full = new RegisterEvent
        {
            Event = RegisterEventKind.Recode, Date = Day, Workbook = "First.xlsx", UnitCode = A, Description = "NAME", Module = "40K", CaseGtin = "1", Ean = "2", Ssc = "3",
            OldUnitCode = B, OldPackCode = "4", OldCaseGtin = "5", OldEan = "6", OldSsc = "7",
        };
        var bare = new RegisterEvent { Event = full.Event, Date = Day, Workbook = "First.xlsx", UnitCode = A, OldUnitCode = B };
        Assert.Equal(full, Register.Fold([bare, full with { Workbook = "Later.xlsx" }]).Single());
    }

    [Theory]
    [InlineData("-1", true)]
    [InlineData("+1 -2", true)]
    [InlineData("-3 +2 -1", true)]
    [InlineData("-1 +1", false)] // on one day
    [InlineData("-1 +2", false)]
    [InlineData("+3 -2 -1", false)]
    [InlineData("+1 <2", true)] // half a change
    [InlineData("-1 >2", false)]
    [InlineData("+1 o2", true)] // another code took its place
    [InlineData("-1 n2", false)] // it took the place of another
    [InlineData("+1", false)]
    public void A_code_is_withdrawn_when_nothing_adds_it_later(string history, bool isWithdrawn)
    {
        var events = history.Split(' ').Select(step => new RegisterEvent
        {
            Date = new(2026, 9, step[1] - '0'),
            Workbook = "",
            UnitCode = step[0] == 'o' ? B : A,
            OldUnitCode = step[0] switch { 'o' => A, 'n' => B, _ => null },
            Event = step[0] switch
            {
                '+' => RegisterEventKind.Insert,
                '-' => RegisterEventKind.Delete,
                '<' => RegisterEventKind.RecodeFrom,
                '>' => RegisterEventKind.RecodeTo,
                _ => RegisterEventKind.Recode,
            },
        }).ToList();
        Assert.Equal(isWithdrawn, Register.Withdrawn(events).ContainsKey(A));
        if (isWithdrawn) Assert.Equal(events.Max(line => line.Date), Register.Withdrawn(events)[A]);
    }
}
