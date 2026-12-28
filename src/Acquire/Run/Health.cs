using System.Globalization;
using System.Text;
using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

using Entries = IReadOnlyDictionary<string, SourceHealth>;

/// <summary>How the last reading of each source ended, what of that a night of several jobs leaves, and how people see it.</summary>
public static class Health
{
    private const int DaysKept = 14;

    /// <summary>The entries with this run's in their place.</summary>
    public static Entries Record(Entries entries, Entries fresh)
    {
        var all = entries.ToDictionary(StringComparer.Ordinal);
        foreach (var (source, entry) in fresh) all[source] = WithDaysOf(entry, all.GetValueOrDefault(source));
        return all;
    }

    /// <summary>
    /// The entries after a night in which each group read some of the sources, with its own copy of the file on main. What a
    /// group left as it was says nothing. The branch is the last night's, not merged yet: it may know a newer day of a source
    /// that no group read tonight.
    /// </summary>
    public static Entries Merge(Entries main, Entries branch, IEnumerable<Entries> groups)
    {
        var merged = main.ToDictionary(StringComparer.Ordinal);
        foreach (var (source, entry) in branch)
        {
            var known = merged.GetValueOrDefault(source);
            merged[source] = known is null || entry.LastRun > known.LastRun ? WithDaysOf(entry, known) : WithDaysOf(known, entry);
        }
        Entries all = merged;
        foreach (var group in groups)
            all = Record(all, group.Where(entry => !IsSame(entry.Value, main.GetValueOrDefault(entry.Key))).ToDictionary(StringComparer.Ordinal));
        return all;
    }

    /// <summary>Writes the file and the report. A source that we no longer have leaves both.</summary>
    public static void Save(DataFolder data, Entries entries)
    {
        var ours = new SortedDictionary<string, SourceHealth>(entries.Where(entry => data.Sources.ContainsKey(entry.Key)).ToDictionary(StringComparer.Ordinal), StringComparer.Ordinal);
        var files = new OutputFiles(data.Root);
        files.Yaml(DataFolder.SourceHealthFile, new HealthFile(1, ours), dense: true);
        files.Text(DataFolder.HealthReportFile, Report(ours));
        files.Save();
    }

    /// <summary>For people: the sources that were not read, then the numbers of the others.</summary>
    public static string Report(Entries entries)
    {
        var text = new StringBuilder("## Acquisition health\n\n");
        var unread = entries.Where(entry => entry.Value.Status != ReadStatus.Ok).OrderBy(entry => entry.Key, StringComparer.Ordinal).ToList();
        if (unread.Count > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"{unread.Count} of {entries.Count} sources were not read by their latest run:\n\n");
            AddTable(text, ["source", "status", "run", "why", "recent runs"], unread.Select(entry => new[]
            {
                entry.Key, Json.WordOf(entry.Value.Status), Day(entry.Value.LastRun), Why(entry.Value).Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" "), Recent(entry.Value),
            }));
            text.Append('\n');
        }
        AddTable(text, ["source", "run", "full sweep", "observations", "marked missed", "recent runs", "stats"],
            entries.Where(entry => entry.Value.Status == ReadStatus.Ok).OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => new[]
            {
                entry.Key, Day(entry.Value.LastRun), $"{entry.Value.FullSweep}", $"{entry.Value.Observations}", $"{entry.Value.MarkedMissed}", Recent(entry.Value), Counts(entry.Value),
            }));
        return text.ToString();
    }

    /// <summary>One bad night means nothing and a hundred mean that the source has stopped, so whoever hears of a failure hears this too.</summary>
    public static string LastRead(SourceHealth entry)
    {
        if (entry.LastRead is not { } day) return "never read";
        var days = entry.LastRun.DayNumber - day.DayNumber;
        return $"last read {Day(day)}, {days} day{(days == 1 ? "" : "s")} ago";
    }

    public static string Counts(SourceHealth entry) =>
        string.Join(", ", entry.Stats?.Select(count => string.Create(CultureInfo.InvariantCulture, $"{count.Key}={count.Value}")) ?? []);

    /// <summary>The entry with the days that only the other one knows. Of one day, its own line counts.</summary>
    private static SourceHealth WithDaysOf(SourceHealth entry, SourceHealth? other) => other is null ? entry : entry with
    {
        LastRead = entry.LastRead > other.LastRead || other.LastRead is null ? entry.LastRead : other.LastRead,
        History = [.. entry.History.Concat(other.History).DistinctBy(day => day.Date).OrderByDescending(day => day.Date).Take(DaysKept)],
    };

    private static bool IsSame(SourceHealth entry, SourceHealth? other) =>
        other is not null && JsonSerializer.Serialize(entry, Json.Strict) == JsonSerializer.Serialize(other, Json.Strict);

    private static string Why(SourceHealth entry) => string.IsNullOrEmpty(entry.Detail) ? LastRead(entry) : $"{entry.Detail}; {LastRead(entry)}";

    private static string Recent(SourceHealth entry) => string.Join(", ", entry.History.CountBy(day => day.Status)
        .OrderBy(count => count.Key != ReadStatus.Ok).ThenBy(count => Json.WordOf(count.Key), StringComparer.Ordinal).Select(count => $"{Json.WordOf(count.Key)} {count.Value}"));

    private static string Day(DateOnly day) => day.ToString("O", CultureInfo.InvariantCulture);

    private static void AddTable(StringBuilder text, string[] heads, IEnumerable<string[]> rows)
    {
        text.Append("| ").AppendJoin(" | ", heads).Append(" |\n|").Insert(text.Length, "---|", heads.Length).Append('\n');
        foreach (var row in rows) text.Append("| ").AppendJoin(" | ", row).Append(" |\n");
    }
}
