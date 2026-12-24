using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Reconcile;

/// <summary>
/// Where a retired id leads. overrides.yaml <c>formerIds:</c> is the one place that says it, so
/// every run writes <see cref="PaintRecord.FormerIds"/> anew from there: an entry taken out of the
/// file leaves the archive with the next run. A violation FAILS THE RUN, beside
/// <see cref="IdInvariant"/>: an entry whose id is not retired, or whose paint the brand does not hold.
/// </summary>
public static class FormerIds
{
    public static (List<PaintRecord> Records, IReadOnlyList<string> Violations) Apply(
        string brandSlug, IReadOnlyList<PaintRecord> records, IEnumerable<string>? retiredIds,
        IReadOnlyDictionary<string, string?> declared)
    {
        var retired = new HashSet<string>(retiredIds ?? [], StringComparer.Ordinal);
        var held = records.Select(r => r.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var violations = new List<string>();
        foreach ((string former, string? current) in declared.OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            if (!retired.Contains(former))
                violations.Add($"{brandSlug}: overrides.yaml formerIds '{former}' is not a retired id of the brand");
            if (current is not null && !held.Contains(current))
                violations.Add($"{brandSlug}: overrides.yaml formerIds '{former}' leads to '{current}', which no paint of the brand holds");
        }

        ILookup<string, string> byCurrent = declared.Where(d => d.Value is not null).ToLookup(d => d.Value!, d => d.Key);
        List<PaintRecord> written = [.. records.Select(r =>
        {
            List<string> former = r.Id is null ? [] : [.. byCurrent[r.Id].Order(StringComparer.Ordinal)];
            return former.Count == 0 && r.FormerIds is null ? r : r with { FormerIds = former.Count > 0 ? former : null };
        })];
        return (written, violations);
    }
}
