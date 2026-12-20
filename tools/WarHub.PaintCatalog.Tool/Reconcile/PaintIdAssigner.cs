using WarHub.CatalogStore;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Reconcile;

/// <summary>
/// Stored paint ids on the archive's records: the shared rule (<see cref="PaintIds"/>) applied to
/// <see cref="PaintRecord"/>, plus the bookkeeping of ids that leave.
///
/// A run calls <see cref="AssignMissing"/> twice per brand. First on the archive AS LOADED, before
/// reconcile: that is the SEED, and on an archive that has never stored an id it is exactly the
/// rule the publisher used to run, over exactly the records it ran on, so every id it writes is
/// the one already published. Seeding after reconcile instead would let this run's insertions
/// change which names collide -- re-qualifying a published bare id so that nobody keeps it. Then
/// again after reconcile, for the records the reconciler inserted: those are MINTED, qualified
/// only against what is taken (stored ids, retired ids, and each other).
/// </summary>
public static class PaintIdAssigner
{
    /// <summary>
    /// What the id rule reads from a record. Every identity field the rule qualifies by is passed,
    /// the release key included: it is the last qualifier, and the only one that tells apart two
    /// releases of a colour that agree on name, set, code and hex. Leave it out and minting stops
    /// at hex and refuses the run for exactly the records it was added for.
    /// </summary>
    public static PaintIdSubject Subject(PaintRecord r) =>
        new(r.Id, r.Name, r.Details.Set, r.ProductCode, r.Details.Hex, r.ReleaseKey);

    /// <summary>
    /// The records with an id on every one: stored ids untouched, missing ones minted. Order is
    /// preserved; the list is returned as is (copied) when nothing is missing.
    /// </summary>
    public static List<PaintRecord> AssignMissing(
        string brandSlug, IReadOnlyList<PaintRecord> records, IEnumerable<string>? retiredIds)
    {
        if (!records.Any(r => PaintIds.IsMissing(r.Id)))
            return [.. records];

        IReadOnlyList<string> ids = PaintIds.AssignMissing(brandSlug, [.. records.Select(Subject)], retiredIds);
        return [.. records.Select((r, i) => PaintIds.IsMissing(r.Id) ? r with { Id = ids[i] } : r)];
    }

    /// <summary>
    /// The archive's retired ids after a run: those already retired plus every id a record held
    /// <paramref name="before"/> the run that no record holds <paramref name="after"/> it -- a
    /// <c>retract:</c>, or two archived records the reconciler folded into one. Sorted, distinct,
    /// and null when empty so the key stays out of the YAML.
    /// </summary>
    public static List<string>? Retire(
        IEnumerable<string>? alreadyRetired, IEnumerable<PaintRecord> before, IEnumerable<PaintRecord> after)
    {
        var kept = after.Select(r => r.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);
        List<string> retired = [.. (alreadyRetired ?? [])
            .Concat(before.Select(r => r.Id).OfType<string>().Where(id => !PaintIds.IsMissing(id) && !kept.Contains(id)))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
        return retired.Count > 0 ? retired : null;
    }
}
