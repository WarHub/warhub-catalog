using System.Collections.ObjectModel;
using System.Text.Json;
using System.Xml;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>How a run goes about its sources.</summary>
/// <param name="Connect">Opens the web for a source: the real one, a browser, or a recording.</param>
public sealed record RunSettings(DateOnly Today, Func<Errand, HttpMessageHandler> Connect)
{
    /// <summary>For all sources together. After it nothing is asked for any more, and what was read is kept.</summary>
    public TimeSpan? TimeLimit { get; init; }
    public bool FromSnapshot { get; init; }
    /// <summary>False for a recording, which has nobody to spare.</summary>
    public bool Waits { get; init; } = true;
}

/// <summary>Reads sources one after another into the evidence. One that fails keeps the files it had and does not stop the others.</summary>
public static class Runner
{
    /// <summary>The exit code: 0 all read, 1 one is broken, 3 a site or the clock kept us from one.</summary>
    public static async Task<int> Run(DataFolder data, IReadOnlyList<Errand> errands, RunSettings settings, TimeProvider time, TextWriter log, CancellationToken stop)
    {
        var before = data.SourceHealth.Sources;
        var fresh = new Dictionary<string, SourceHealth>(StringComparer.Ordinal);
        var start = time.GetTimestamp();
        try
        {
            for (var index = 0; index < errands.Count; index++)
            {
                // An equal share of what is left, so that a slow site cannot starve those after it and a quick one leaves them more.
                var share = (settings.TimeLimit - time.GetElapsedTime(start)) / (errands.Count - index);
                var id = errands[index].Source.Id;
                var entry = fresh[id] = await Read(data, errands[index], settings, share, time, stop);
                log.WriteLine(entry.Status == ReadStatus.Ok ? $"{id}: ok, {entry.Observations} rows; {Health.Counts(entry)}" : $"{id}: {Json.WordOf(entry.Status)}: {entry.Detail}; {Health.LastRead(entry)}");
            }
        }
        finally
        {
            // Also when the run is stopped in between: the evidence of the sources before that is written already.
            Health.Save(data, Health.Record(before, fresh));
        }
        return ExitCode(fresh.Values.Select(entry => entry.Status));
    }

    private static int ExitCode(IEnumerable<ReadStatus> statuses)
    {
        var all = statuses.ToHashSet();
        if (all.Contains(ReadStatus.Error) || all.Contains(ReadStatus.ContractViolation)) return 1;
        return all.Any(status => status != ReadStatus.Ok) ? 3 : 0;
    }

    private static async Task<SourceHealth> Read(DataFolder data, Errand errand, RunSettings settings, TimeSpan? limit, TimeProvider time, CancellationToken stop)
    {
        var source = errand.Source;
        IReadOnlyList<Observation> stored = [];
        try
        {
            stored = data.Evidence(source.Id);
            var notes = data.Cursor<RunNotes>(source.Id);
            using var site = SiteClient.For(settings.Connect(errand), time, source.BaseUrl ?? "", source.Politeness, limit, settings.Waits);
            var delay = source.Politeness.IgnoreRobots ? null : await site.ObeyRobots(stop);
            var sweep = await errand.Reader.Read(new(source, site, data, settings.Today) { Budget = errand.Budget, FromSnapshot = settings.FromSnapshot }, stop);
            var read = sweep.Rows.DistinctBy(row => row.Id, StringComparer.Ordinal).ToList(); // what a site shows twice is the same item, a moment later
            var rows = read.Where(row => !source.ExcludeKeys.Contains(row.Id, StringComparer.Ordinal)).ToList();

            // Nothing is written before this, so a bad reading can fail to refresh what we hold but never damage it.
            if (Contract.Broken(source, rows, sweep.Full, notes.LastGoodCount) is { } fault) return Failed(ReadStatus.ContractViolation, fault);
            var folded = Ledger.Fold(source, errand.Reader.Extractor, settings.Today, stored, sweep with { Rows = rows });
            Ledger.Save(data.Root, source.Id, folded.Rows, sweep, new() { LastRunDate = settings.Today, LastGoodCount = sweep.Full ? rows.Count : notes.LastGoodCount });

            var counts = new SortedDictionary<string, double>(StringComparer.Ordinal)
            {
                ["excluded_keys"] = read.Count - rows.Count,
                ["excluded_retracted"] = folded.Excluded,
                ["misread_retracted"] = folded.Misread,
                ["robots_crawl_delay_applied"] = delay ?? 0,
            };
            foreach (var (name, count) in sweep.Counts ?? ReadOnlyDictionary<string, int>.Empty) counts[name] = count;
            foreach (var (name, _) in counts.Where(count => count.Value == 0).ToList()) counts.Remove(name);
            return new()
            {
                Status = ReadStatus.Ok,
                LastRun = settings.Today,
                LastRead = settings.Today,
                Observations = rows.Count,
                FullSweep = sweep.Full,
                MarkedMissed = folded.Missed,
                Stats = counts,
                History = [new(settings.Today, ReadStatus.Ok, rows.Count)],
            };
        }
        catch (Exception error) when (!stop.IsCancellationRequested) // whatever it is, the other sources can still be read
        {
            return error switch
            {
                FetchException { Kind: FetchKind.RateLimited } => Failed(ReadStatus.RateLimited, error.Message),
                FetchException { Kind: FetchKind.Blocked } => Failed(ReadStatus.Blocked, error.Message),
                FetchException { Kind: FetchKind.OutOfTime } => Failed(ReadStatus.OutOfTime, error.Message),
                FetchException or RobotsException or DataException or JsonException or XmlException => Failed(ReadStatus.Error, error.Message),
                _ => Failed(ReadStatus.Error, $"{error.GetType().Name}: {error.Message}"), // nobody expected it, so the message may not explain itself
            };
        }

        SourceHealth Failed(ReadStatus status, string detail) => new()
        {
            Status = status,
            LastRun = settings.Today,
            LastRead = stored.Select(row => (DateOnly?)row.LastSeen).Max(),
            Detail = detail,
            History = [new(settings.Today, status)],
        };
    }
}
