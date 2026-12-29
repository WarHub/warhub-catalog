using Microsoft.Extensions.Time.Testing;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class RunnerTests
{
    private static readonly DateOnly Today = new(2026, 3, 10);

    private const string Stored = """
        {"source":"shop","lastRead":"2026-03-01","extractor":"lines@1","lastFullCount":2}
        {"id":"a","name":"A","firstSeen":"2026-01-01"}
        {"id":"b","name":"B","firstSeen":"2026-01-01"}

        """;

    private sealed record NoSettings;

    /// <summary>A site whose list has one id a line. An empty line is a fault that no reader foresaw.</summary>
    private static readonly Reader Lines = new("lines", "lines@1", typeof(NoSettings), async (run, stop) =>
    {
        var ids = (await run.Site.GetText("/list", stop)).Split('\n');
        return ids.Contains("", StringComparer.Ordinal) ? throw new InvalidOperationException("an empty line") : new([.. ids.Select((id, line) => new Row(id, $"{id} of line {line}"))], Full: true) { Cursor = new { page = ids.Length } };
    });

    private static Errand ErrandOf(DataFolder data, string source, Reader? reader = null) => new(data.Sources[source], reader ?? Lines, null);

    private static async Task<(int Exit, IReadOnlyDictionary<string, SourceHealth> Health)> Run(TestFolder folder, HttpMessageHandler site, TimeSpan? limit, params string[] sources)
    {
        var data = folder.Data;
        var exit = await Runner.Run(data, [.. sources.Select(source => ErrandOf(data, source))], new(Today, _ => site) { TimeLimit = limit, Waits = false }, TimeProvider.System, TextWriter.Null, TestContext.Current.CancellationToken);
        return (exit, folder.Data.SourceHealth.Sources);
    }

    private static string SourceNamed(string id, string more = "") => $"{{id: {id}, kind: retailer, strategy: lines, baseUrl: '{Site.Address}'{more}}}";

    /// <summary>The whole contract with the automation: what ends a source how, that it keeps its files, and that the next one is read.</summary>
    [Theory]
    [InlineData("a\nc", "404", "", null, 0, ReadStatus.Ok)]
    [InlineData("a", "403", ", politeness: {ignoreRobots: true}", null, 0, ReadStatus.Ok)]
    [InlineData("429", "404", "", null, 3, ReadStatus.RateLimited)]
    [InlineData("403+cf-ray=1", "404", "", null, 3, ReadStatus.RateLimited)]
    [InlineData("a", "429", "", null, 3, ReadStatus.RateLimited)]
    [InlineData("403+cf-mitigated=challenge", "404", "", null, 3, ReadStatus.Blocked)]
    [InlineData("a", "404", "", 0, 3, ReadStatus.OutOfTime)]
    [InlineData("a", "404", ", contract: {minCount: 2}", null, 1, ReadStatus.ContractViolation)]
    [InlineData("a\nb", "404", ", contract: {minCount: 2}, excludeKeys: [b]", null, 1, ReadStatus.ContractViolation)]
    [InlineData("a", "404", ", contract: {maxDropPct: 10}", null, 1, ReadStatus.ContractViolation)]
    [InlineData("403", "404", "", null, 1, ReadStatus.Error)]
    [InlineData("503", "404", "", null, 1, ReadStatus.Error)]
    [InlineData("a", "403", "", null, 1, ReadStatus.Error)]
    [InlineData("a", "User-agent: *\nDisallow: /list", "", null, 1, ReadStatus.Error)]
    [InlineData("a\n\nb", "404", "", null, 1, ReadStatus.Error)]
    public async Task A_source_that_is_not_read_keeps_its_files_and_stops_no_other(string list, string robots, string more, int? minutes, int exit, ReadStatus status)
    {
        using var folder = new TestFolder(SourceNamed("shop", more), "{id: zoo, kind: retailer, strategy: lines, baseUrl: 'https://shop.test/zoo'}");
        folder.Write("evidence/products/shop/observations.jsonl", Stored);
        folder.Write("evidence/products/shop/cursor.yaml", "{page: 1}\n");
        var site = new Site(new Map<string> { ["/list"] = list, ["/robots.txt"] = robots });

        var (code, health) = await Run(folder, site, minutes is null ? null : TimeSpan.FromMinutes(minutes.Value), "shop");

        Assert.Equal((exit, status), (code, health["shop"].Status));
        Assert.Contains($"| shop | {(status == ReadStatus.Ok ? "" : Json.WordOf(status))}", folder.Read("review/acquisition-health.md"), StringComparison.Ordinal);
        if (status == ReadStatus.Ok) return;
        Assert.Equal(Stored, folder.Read("evidence/products/shop/observations.jsonl"));
        Assert.StartsWith("{page: 1", folder.Read("evidence/products/shop/cursor.yaml"), StringComparison.Ordinal);
        Assert.Equal((new(2026, 3, 1), false), (health["shop"].LastRead, string.IsNullOrEmpty(health["shop"].Detail)));
        Assert.Equal(list == "a\n\nb", health["shop"].Detail!.StartsWith("InvalidOperationException: ", StringComparison.Ordinal)); // only what nobody foresaw is named
    }

    [Theory]
    [InlineData("good", 0)]
    [InlineData("good slow", 3)]
    [InlineData("broken good slow", 1)]
    public async Task One_broken_source_makes_the_run_fail_and_the_others_are_read(string sources, int exit)
    {
        using var folder = new TestFolder(SourceNamed("good"), SourceNamed("slow"), SourceNamed("broken"));
        var (data, ids) = (folder.Data, sources.Split(' '));
        var answers = new Map<string> { ["good"] = "a", ["slow"] = "429", ["broken"] = "500" };
        var settings = new RunSettings(Today, errand => new Site(new Map<string> { ["/list"] = answers[errand.Source.Id] })) { Waits = false };
        Assert.Equal(exit, await Runner.Run(data, [.. ids.Select(id => ErrandOf(data, id))], settings, TimeProvider.System, TextWriter.Null, TestContext.Current.CancellationToken));
        Assert.Equal(string.Join(" ", ids.Order(StringComparer.Ordinal)), string.Join(" ", folder.Data.SourceHealth.Sources.Keys));
        Assert.NotNull(folder.Read("evidence/products/good/observations.jsonl"));
    }

    [Fact]
    public async Task What_a_reading_brings_is_stored_with_the_notes_for_the_next()
    {
        using var folder = new TestFolder(SourceNamed("shop", ", excludeKeys: [test, b]"));
        folder.Write("evidence/products/shop/observations.jsonl", Stored);
        folder.Write("state/source-health.yaml", "{schemaVersion: 1, sources: {given-up: {status: ok, lastRun: '2026-01-01', history: []}}}");
        var (exit, health) = await Run(folder, new Site(new Map<string> { ["/list"] = "c\ntest\nc", ["/robots.txt"] = "User-agent: *\nCrawl-delay: 180.5" }), null, "shop");

        Assert.Equal(0, exit);
        Assert.Equal([("shop:a", "A", 1), ("shop:c", "c of line 0", 0)], folder.Data.Evidence("shop").Select(row => (row.Key, row.Name, row.MissStreak)));
        Assert.Equal((new EvidenceHead("shop", Today, "lines@1", 1), "page: 3\n"), (folder.Data.LastReading("shop"), folder.Read("evidence/products/shop/cursor.yaml")));
        var entry = Assert.Single(health).Value; // a source that we no longer have is gone
        Assert.Equal((1, 1, Today, true), (entry.Observations, entry.MarkedMissed, entry.LastRead, entry.FullSweep));
        Assert.Equal("excluded_keys=1, excluded_retracted=1, robots_crawl_delay_applied=180.5", Health.Counts(entry));
    }

    [Fact]
    public async Task A_part_of_the_list_does_not_say_how_long_it_is()
    {
        using var folder = new TestFolder(SourceNamed("shop"));
        folder.Write("evidence/products/shop/observations.jsonl", Stored);
        folder.Write("evidence/products/shop/cursor.yaml", "page: 2\n");
        var data = folder.Data;
        var part = Lines with { Read = async (run, stop) => await Lines.Read(run, stop) with { Full = false, Cursor = null } };
        var site = new Site(new Map<string> { ["/list"] = "a" });
        await Runner.Run(data, [ErrandOf(data, "shop", part)], new(Today, _ => site) { Waits = false }, TimeProvider.System, TextWriter.Null, TestContext.Current.CancellationToken);
        Assert.Equal((Today, 2), (folder.Data.LastReading("shop")!.LastRead, folder.Data.LastReading("shop")!.LastFullCount));
        Assert.Null(folder.Read("evidence/products/shop/cursor.yaml")); // a reader without notes leaves none
    }

    [Fact]
    public async Task A_row_that_goes_because_its_page_was_misread_is_counted()
    {
        using var folder = new TestFolder(SourceNamed("shop"));
        folder.Write("evidence/products/shop/observations.jsonl", Stored.Replace("\"name\":\"B\"", "\"name\":\"B\",\"hints\":{\"archiveTimestamp\":\"2014\"}", StringComparison.Ordinal));
        var data = folder.Data;
        var archive = Lines with { Read = (_, _) => Task.FromResult(new Sweep([], Full: false) { Misread = new Map<string> { ["b"] = "2014" } }) };
        await Runner.Run(data, [ErrandOf(data, "shop", archive)], new(Today, _ => new Site(new Map<string>())) { Waits = false }, TimeProvider.System, TextWriter.Null, TestContext.Current.CancellationToken);
        var entry = folder.Data.SourceHealth.Sources["shop"];
        Assert.Equal(("misread_retracted=1", Today), (Health.Counts(entry), entry.LastRead)); // it was read, though nothing was found
    }

    /// <summary>Ten minutes for two sources: the first may take five, and the second whatever is left.</summary>
    [Theory]
    [InlineData(4, 5, "Ok Ok")]
    [InlineData(5, 4, "OutOfTime Ok")]
    [InlineData(5, 5, "OutOfTime OutOfTime")]
    public async Task Sources_share_the_time_that_is_left(int first, int second, string statuses)
    {
        using var folder = new TestFolder(SourceNamed("a"), SourceNamed("b"));
        var (data, time, minutes) = (folder.Data, new FakeTimeProvider(), new Queue<int>([first, second]));
        var slow = Lines with { Read = (run, stop) => { time.Advance(TimeSpan.FromMinutes(minutes.Dequeue())); return Lines.Read(run, stop); } };
        var site = new Site(new Map<string> { ["/list"] = "x" });
        await Runner.Run(data, [ErrandOf(data, "a", slow), ErrandOf(data, "b", slow)], new(Today, _ => site) { TimeLimit = TimeSpan.FromMinutes(10), Waits = false }, time, TextWriter.Null, TestContext.Current.CancellationToken);
        Assert.Equal(statuses, string.Join(' ', folder.Data.SourceHealth.Sources.Values.Select(entry => entry.Status)));
    }

    [Fact]
    public async Task A_run_that_is_stopped_tells_of_the_sources_before()
    {
        using var folder = new TestFolder(SourceNamed("a"), SourceNamed("b"));
        using var stop = new CancellationTokenSource();
        var data = folder.Data;
        var stopped = Lines with { Read = (_, token) => { stop.Cancel(); token.ThrowIfCancellationRequested(); return null!; } };
        var site = new Site(new Map<string> { ["/list"] = "x" });
        await Assert.ThrowsAsync<OperationCanceledException>(() => Runner.Run(data, [ErrandOf(data, "a"), ErrandOf(data, "b", stopped)], new(Today, _ => site) { Waits = false }, TimeProvider.System, TextWriter.Null, stop.Token));
        Assert.Equal("a", string.Join(" ", folder.Data.SourceHealth.Sources.Keys));
    }
}
