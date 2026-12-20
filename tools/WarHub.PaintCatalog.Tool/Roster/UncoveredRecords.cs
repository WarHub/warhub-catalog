using WarHub.PaintCatalog.Tool.Enrichment;
using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;

namespace WarHub.PaintCatalog.Tool.Roster;

/// <summary>What <see cref="UncoveredRecords.Apply"/> did to one roster brand's records.</summary>
public sealed record UncoveredResult(List<PaintRecord> Records, IReadOnlyList<PaintRecord> Uncovered, IReadOnlyList<string> Changes);

/// <summary>
/// The records of a roster brand that no release covers: archived records that hold no release key
/// once adoption has run (the Foundation range, the Glazes and the like, which GW's evidence never
/// lists). The roster decides no status for them, and a roster brand is outside the liveness
/// ledger, so without this they would keep whatever status they last had for good, unreported.
///
/// The roster's own rule 4 is applied to them instead: when the roster carries storefront evidence
/// (some release's status rests on it), a record it does not list under any release is absent
/// from GW's storefront, so a <c>current</c> or <c>upcoming</c> one becomes
/// <c>suspected-discontinued</c> with basis <c>absent-from-gw-storefront</c> and unknown
/// availability, and a <c>suspected-discontinued</c> one without a basis takes that basis. No date
/// is written: there is no sighting to date it by. A <c>discontinued</c> record keeps its status
/// (and the basis it has, usually none: it predates GW's evidence), and a status overrides.yaml
/// states (<c>isDiscontinued</c>, either way, by any of the record's names) is never replaced.
/// </summary>
public static class UncoveredRecords
{
    private const string GwStorefront = "gw-storefront";
    private const string AbsentFromGwStorefront = "absent-from-gw-storefront";

    public static UncoveredResult Apply(
        string brandSlug, IReadOnlyList<PaintRecord> records, PaintRoster roster,
        OverrideKeys declaredStatus, Func<Paint, string, bool>? namesAnother = null)
    {
        bool storefrontEvidence = roster.Releases.Any(r =>
            r.StatusBasis is GwStorefront or AbsentFromGwStorefront);
        var result = new List<PaintRecord>(records.Count);
        var uncovered = new List<PaintRecord>();
        var changes = new List<string>();
        foreach (PaintRecord r in records)
        {
            if (!string.IsNullOrWhiteSpace(r.ReleaseKey))
            {
                result.Add(r);
                continue;
            }

            PaintRecord next = r;
            Paint asPaint = PaintRecordMapper.ToPaint(r);
            bool declared = declaredStatus.Find(r.Name, r.Details.Set,
                (r.FormerNames ?? []).Select(f => (f, r.Details.Set)), key => namesAnother?.Invoke(asPaint, key) == true).Count > 0;
            if (storefrontEvidence && !declared)
            {
                if (r.Status is "current" or "upcoming")
                {
                    next = r with
                    {
                        Status = "suspected-discontinued",
                        StatusBasis = AbsentFromGwStorefront,
                        StatusDate = null,
                        Availability = "unknown",
                    };
                }
                else if (r.Status == "suspected-discontinued" && string.IsNullOrWhiteSpace(r.StatusBasis))
                {
                    next = r with { StatusBasis = AbsentFromGwStorefront, StatusDate = null };
                }
            }
            if (!ReferenceEquals(next, r))
            {
                changes.Add($"{brandSlug}: '{r.Name}' [{r.Details.Set}] ({r.Id}) is covered by no roster release and listed by "
                    + $"none of the storefront evidence the roster carries: {r.Status}"
                    + (string.IsNullOrWhiteSpace(r.StatusBasis) ? "" : $" ({r.StatusBasis})")
                    + $" -> {next.Status} ({next.StatusBasis})");
            }
            result.Add(next);
            uncovered.Add(next);
        }
        return new UncoveredResult(result, uncovered, changes);
    }
}
