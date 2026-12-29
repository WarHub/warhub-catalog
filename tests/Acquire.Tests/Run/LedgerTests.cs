using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class LedgerTests
{
    private static readonly DateOnly Today = new(2026, 3, 10);

    private static readonly Source Shop = Yaml.Parse<Source>("{id: shop, kind: retailer, strategy: s}", "f");

    private static Observation Stored(string id, string? copy = null, int missed = 0, string lastSeen = "2026-03-01") => new()
    {
        Key = $"shop:{id}", Name = "old", Ean = "1", Extractor = "s@1", Archived = false, MissStreak = missed,
        FirstSeen = new(2025, 1, 1), LastSeen = DateOnly.ParseExact(lastSeen, "O"), Hints = new() { ["archiveTimestamp"] = copy },
    };

    private static Ledger.Folded Fold(Sweep sweep, params Observation[] stored) => Ledger.Fold(Shop, "s@2", Today, stored, sweep);

    [Theory]
    [InlineData("2026-03-01", "2026-03-10")]
    [InlineData("2026-04-01", "2026-04-01")] // a run over an old recording takes nothing back
    public void The_newest_word_replaces_the_row_and_the_dates_are_of_both(string before, string after)
    {
        var row = Assert.Single(Fold(new([new("a", "new")], Full: true), Stored("a", missed: 3, lastSeen: before)).Rows);
        Assert.Equal(("new", null, "s@2", 0), (row.Name, row.Ean, row.Extractor, row.MissStreak));
        Assert.Equal((new(2025, 1, 1), DateOnly.ParseExact(after, "O")), (row.FirstSeen, row.LastSeen));
        Assert.Equal("inferred", Assert.Single(Fold(new([new("a", "new") { Extractor = "inferred" }], Full: true)).Rows).Extractor); // no page had this one
    }

    [Theory]
    [InlineData(5, null, 5, null)]
    [InlineData(5, "2026-02-01", 5, "2026-02-01")]
    [InlineData(5, "2026-02-01", 6, "2026-03-10")]
    [InlineData(null, null, 6, "2026-03-10")]
    [InlineData(5, "2026-02-01", null, null)]
    public void A_price_keeps_its_day_until_it_changes(int? before, string? since, int? now, string? expected)
    {
        var stored = Stored("a") with { PriceGbp = before, PriceSince = since is null ? null : DateOnly.ParseExact(since, "O") };
        Row row = new("a", "A") { Prices = new(Gbp: now) };
        Assert.Equal(expected, Assert.Single(Fold(new([row], Full: true), stored).Rows).PriceSince?.ToString("O", null));
        Assert.Null(Assert.Single(Fold(new([row], Full: true)).Rows).PriceSince); // since we know it
        Assert.Null(Assert.Single(Fold(new([row with { Archived = true }], Full: true), stored).Rows).PriceSince); // the copy has a day of its own
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void An_item_is_missed_when_the_whole_list_was_read_and_does_not_have_it(bool full, int missed)
    {
        var folded = Fold(new([new("z", "Z")], full) { Listed = new HashSet<string>(StringComparer.Ordinal) { "listed" } }, Stored("z"), Stored("gone", missed: 1), Stored("listed", missed: 1));
        Assert.Equal(missed, folded.Missed);
        Assert.Equal([("shop:gone", 1 + missed), ("shop:listed", 1), ("shop:z", 0)], folded.Rows.Select(row => (row.Key, row.MissStreak)));
    }

    [Fact]
    public void When_the_writing_breaks_off_the_cursor_does_not_say_that_the_pages_were_read()
    {
        using var folder = new TestFolder();
        folder.Write("evidence/products/shop/side.jsonl/in the way", "");
        Assert.ThrowsAny<SystemException>(() => Ledger.Save(folder.Data.Root, new("shop", Today, "s@2"), [], new([], Full: true) { SideFiles = new Map<string> { ["side.jsonl"] = "x" }, Cursor = new { page = 1 } }));
        Assert.NotNull(folder.Read("evidence/products/shop/observations.jsonl"));
        Assert.Null(folder.Read("evidence/products/shop/cursor.yaml"));
    }

    [Fact]
    public void A_misread_row_goes_only_if_it_was_made_from_that_very_copy()
    {
        var folded = Fold(new([], Full: false) { Misread = new Map<string> { ["a"] = "2014", ["b"] = "2014", ["c"] = "2014" } }, Stored("a", "2014"), Stored("b", "2015"));
        Assert.Equal((1, "shop:b"), (folded.Misread, Assert.Single(folded.Rows).Key));
    }
}
