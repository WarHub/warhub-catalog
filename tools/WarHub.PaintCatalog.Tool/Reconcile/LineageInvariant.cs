using WarHub.CatalogStore;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Reconcile;

/// <summary>
/// The publisher's lineage rule (<see cref="PaintLineage"/>), checked beside
/// <see cref="Enrichment.RoleInvariant"/> and <see cref="IdInvariant"/> over the archives a run is
/// about to write; a violation FAILS THE RUN before anything is written. Every
/// <c>supersedes</c>/<c>supersededBy</c> value names exactly one other paint of any brand, and the
/// two directions agree. The publisher refuses the same faults with the same code, so a broken pair
/// now fails the paint PR's own run instead of the publish after it merges.
///
/// The check is needed because the tool does not yet guarantee agreement:
/// <see cref="Enrichment.OverrideApplier.LinkSupersessions"/> links the records a source produced in
/// this run, so when a superseded predecessor's upstream row disappears, the predecessor keeps its
/// supersededBy while its fresh successor loses the back-link. Agreement holds only once lineage is
/// linked over the whole finished brand.
///
/// Lineage is stated in ids, so a run checks it only once every id has passed
/// <see cref="IdInvariant"/>. A record whose id is unusable here anyway (missing, malformed, or
/// already held by an earlier record) is left out rather than guessed at.
/// </summary>
public static class LineageInvariant
{
    /// <summary>
    /// One line per violation across <paramref name="archives"/>, ready to print; empty when the
    /// lineage holds. Pass every brand file the archive will hold after the run, because a link may
    /// name a paint of another brand.
    /// </summary>
    public static IReadOnlyList<string> Violations(IEnumerable<BrandArchive> archives)
    {
        var subjects = new List<PaintLineageSubject>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (BrandArchive archive in archives)
        {
            foreach (PaintRecord r in archive.Paints)
            {
                if (PaintIds.Problem(r.Id, archive.BrandSlug) is not null || !ids.Add(r.Id!))
                    continue;
                string where = $"{archive.BrandSlug}: '{r.Name}' [{r.Details.Set}]"
                    + (string.IsNullOrEmpty(r.ProductCode) ? "" : $" {r.ProductCode}");
                subjects.Add(new PaintLineageSubject(
                    archive.BrandSlug, r.Id!, r.Name, r.Details.Set, r.Supersedes, r.SupersededBy, where));
            }
        }

        return PaintLineage.Resolve(subjects).Problems;
    }
}
