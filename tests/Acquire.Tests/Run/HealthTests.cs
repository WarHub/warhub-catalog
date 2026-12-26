using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class HealthTests
{
    private static DateOnly Day(int day) => new(2026, 3, day);

    private static SourceHealth Entry(int day, ReadStatus status = ReadStatus.Ok, int? lastRead = null, params int[] before) => new()
    {
        Status = status, LastRun = Day(day), LastRead = status == ReadStatus.Ok ? Day(day) : lastRead is { } read ? Day(read) : null,
        History = [new(Day(day), status), .. before.Select(other => new HealthDay(Day(other), ReadStatus.Ok))],
    };

    private static Dictionary<string, SourceHealth> File(params (string Source, SourceHealth Entry)[] entries) => entries.ToDictionary(entry => entry.Source, entry => entry.Entry, StringComparer.Ordinal);

    private static IEnumerable<int> Days(SourceHealth entry) => entry.History.Select(day => day.Date.Day);

    [Fact]
    public void A_failure_does_not_forget_when_the_source_was_last_read()
    {
        var entry = Health.Record(File(("a", Entry(1))), File(("a", Entry(2, ReadStatus.Error))))["a"];
        Assert.Equal((ReadStatus.Error, Day(1)), (entry.Status, entry.LastRead));
        Assert.Equal([2, 1], Days(entry));
    }

    [Fact]
    public void A_day_has_one_line_and_two_weeks_are_kept()
    {
        var before = Entry(20, before: [.. Enumerable.Range(1, 19).Reverse()]);
        var entry = Health.Record(File(("a", before)), File(("a", Entry(20, ReadStatus.Blocked))))["a"];
        Assert.Equal(Enumerable.Range(7, 14).Reverse(), Days(entry));
        Assert.Equal(ReadStatus.Blocked, entry.History[0].Status);
    }

    [Fact]
    public void A_night_is_what_each_group_read_and_what_the_open_pull_request_knew()
    {
        var main = File(("a", Entry(1)), ("b", Entry(1)), ("c", Entry(3)), ("d", Entry(1)), ("same", Entry(2, ReadStatus.Error)));
        var branch = File(("a", Entry(2)), ("b", Entry(2)), ("c", Entry(2)), ("same", Entry(2)), ("new", Entry(2)));
        // Each group's file is a copy of main's with its own sources read.
        var first = File(("a", Entry(4, ReadStatus.Error, lastRead: 1, before: 1)), ("b", Entry(1)), ("c", Entry(3)), ("d", Entry(1)));
        var second = File(("a", Entry(1)), ("b", Entry(1)), ("c", Entry(3)), ("d", Entry(4, before: 1)));

        var merged = Health.Merge(main, branch, [first, second]);
        Assert.Equal([4, 2, 1], Days(merged["a"]));
        Assert.Equal((ReadStatus.Error, Day(2)), (merged["a"].Status, merged["a"].LastRead));
        Assert.Equal([2, 1], Days(merged["b"])); // no group read it, and the branch is newer
        Assert.Equal([3, 2], Days(merged["c"])); // main is newer
        Assert.Equal((Day(2), Day(3), Day(4)), (merged["b"].LastRun, merged["c"].LastRun, merged["d"].LastRun));
        Assert.Equal((ReadStatus.Error, ReadStatus.Ok), (merged["same"].Status, merged["new"].Status)); // on one day main's stands
    }

    [Fact]
    public void The_report_begins_with_what_was_not_read()
    {
        var good = Entry(4, before: [3]) with { FullSweep = true, Observations = 12, MarkedMissed = 0, Stats = new Map<double> { ["pages"] = 2, ["seen"] = 13 } };
        var bad = Entry(4, ReadStatus.RateLimited, lastRead: 3, before: [3, 2]) with { Detail = "a | b\nc" };
        Assert.Equal("""
            ## Acquisition health

            3 of 5 sources were not read by their latest run:

            | source | status | run | why | recent runs |
            |---|---|---|---|---|
            | b | rate-limited | 2026-03-04 | a \| b c; last read 2026-03-03, 1 day ago | ok 2, rate-limited 1 |
            | c | error | 2026-03-04 | never read | error 1 |
            | d | error | 2026-03-04 | last read 2026-03-01, 3 days ago | error 1 |

            | source | run | full sweep | observations | marked missed | recent runs | stats |
            |---|---|---|---|---|---|---|
            | a | 2026-03-04 | True | 12 | 0 | ok 2 | pages=2, seen=13 |
            | e | 2026-03-04 | True | 12 | 0 | ok 2 | pages=2, seen=13 |

            """, Health.Report(File(("e", good), ("d", Entry(4, ReadStatus.Error, lastRead: 1)), ("c", Entry(4, ReadStatus.Error)), ("b", bad), ("a", good))));
    }
}
