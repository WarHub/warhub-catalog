using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>A source to read, by which reader, and how many pages of its queue it may read.</summary>
public sealed record Errand(Source Source, Reader Reader, int? Budget);

/// <summary>What a run shall read. Every fault in that is told before the first request.</summary>
public static class Errands
{
    /// <summary>The sources without a group: each is read when a person names it.</summary>
    private const string Manual = "manual";

    /// <summary>The ids of a group's sources. Those that are read once a week are left out on other days, unless they are named.</summary>
    /// <param name="only">If any, only the named ones: a person may ask all groups for one source.</param>
    public static IReadOnlyList<string> InGroup(IReadOnlyDictionary<string, Source> sources, string group, bool weekly, IReadOnlyList<string> only)
    {
        foreach (var id in only) Named(sources, id);
        var members = sources.Values.Where(source => (source.Schedule.Group ?? Manual) == group).ToList();
        if (members.Count == 0) throw new DataException("data/catalog/sources", null, $"no source is in the group '{group}'");
        bool IsDue(Source source) => group != Manual && (weekly || !source.Schedule.WeeklyOnly);
        return [.. members.Where(source => only.Count == 0 ? IsDue(source) : only.Contains(source.Id, StringComparer.Ordinal)).Select(source => source.Id)];
    }

    /// <summary>In the order of the ids, each once.</summary>
    /// <param name="budget">Takes the place of the scheduled one, but never exceeds the most that a source is asked for.</param>
    public static IReadOnlyList<Errand> For(IReadOnlyDictionary<string, Source> sources, IEnumerable<string> ids, bool weekly, int? budget) =>
        [.. ids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(id => For(Named(sources, id), weekly, budget))];

    private static Errand For(Source source, bool weekly, int? budget)
    {
        var file = $"data/{DataFolder.SourceFile(source.Id)}";
        var reader = Readers.Named(source.Strategy) ?? throw new DataException(file, null, $"nothing reads a source with the strategy '{source.Strategy}'");
        var scope = source.ScopeAs(reader.Scope);
        Contract.Check(source);
        var schedule = source.Schedule;
        var pages = schedule.MaxBudget is { } most ? Math.Min(budget ?? most, most) : budget ?? (weekly ? schedule.WeeklyBudget : null) ?? schedule.Budget;
        // Without one it would read for hours and lose all of it when the job is cut off.
        if (pages is null && reader.Queue?.Invoke(scope) == true) throw new DataException(file, null, "more pages than one run can read: give --budget, or a budget in its schedule");
        return new(source, reader, pages);
    }

    private static Source Named(IReadOnlyDictionary<string, Source> sources, string id) =>
        sources.GetValueOrDefault(id) ?? throw new DataException($"data/{DataFolder.SourceFile(id)}", null, "there is no such source");
}
