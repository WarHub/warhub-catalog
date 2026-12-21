using WarHub.CatalogStore;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Reconcile;

/// <summary>
/// The rule every stored paint id obeys, checked beside <see cref="Enrichment.RoleInvariant"/> over
/// every record a run is about to write; a violation FAILS THE RUN before anything is written. An
/// id is present, matches the published grammar (<see cref="PaintIds.Pattern"/>), is prefixed by
/// its own brand's slug, is held by one record only, and is not one the brand has retired. The
/// publisher refuses the same faults, so an archive that passes here publishes.
/// </summary>
public static class IdInvariant
{
    /// <summary>One line per violation, ready to print; empty when the brand is consistent.</summary>
    public static IReadOnlyList<string> Violations(
        string brandSlug, IEnumerable<PaintRecord> records, IEnumerable<string>? retiredIds = null)
    {
        var retired = new HashSet<string>(retiredIds ?? [], StringComparer.Ordinal);
        var holders = new Dictionary<string, int>(StringComparer.Ordinal);
        var violations = new List<string>();
        foreach (PaintRecord r in records)
        {
            string where = $"{brandSlug}: '{r.Name}' [{r.Details.Set}]"
                + (string.IsNullOrEmpty(r.ProductCode) ? "" : $" {r.ProductCode}");

            if (PaintIds.Problem(r.Id, brandSlug) is { } problem)
            {
                violations.Add($"{where}: {problem}");
                continue;
            }
            if (retired.Contains(r.Id!))
                violations.Add($"{where}: id '{r.Id}' is retired and may never name a paint again");
            holders[r.Id!] = holders.GetValueOrDefault(r.Id!) + 1;
        }

        foreach ((string id, int count) in holders.Where(h => h.Value > 1).OrderBy(h => h.Key, StringComparer.Ordinal))
            violations.Add($"{brandSlug}: id '{id}' is held by {count} records");

        return violations;
    }
}
