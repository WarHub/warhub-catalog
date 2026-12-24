using WarHub.CatalogStore;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Reconcile;

/// <summary>
/// Gives a paint whose source states no colour the one its archived record has. A maker's list of names
/// and codes says nothing about colours, and saying nothing takes none away. The hex is part of the
/// identity, so this is settled before the two are matched. A paint that is declared colourless keeps
/// having none, and a release of a roster is matched by its key instead.
/// </summary>
public static class KeptColours
{
    /// <summary>
    /// <paramref name="fresh"/> with those colours. The archived record is the one an alias in
    /// <paramref name="stated"/> renames to this paint in that colour, or else the only one of that set
    /// and name with the same code, or else the only one without a code. One that another fresh paint
    /// matches is that paint's.
    /// </summary>
    public static List<PaintRecord> Fill(
        IReadOnlyList<PaintRecord> archived, IReadOnlyList<PaintRecord> fresh, PaintRecordAdapter adapter,
        IReadOnlyDictionary<string, string> stated)
    {
        HashSet<string> matched = [.. fresh.Select(adapter.IdentityKey)];
        var coloured = new Dictionary<string, PaintRecord>(StringComparer.Ordinal);
        foreach (PaintRecord record in archived.Where(r => !string.IsNullOrWhiteSpace(r.Details.Hex) && string.IsNullOrWhiteSpace(r.ReleaseKey)))
        {
            if (adapter.IdentityKey(record) is var key && !matched.Contains(key))
                coloured.TryAdd(key, record);
        }
        ILookup<string, PaintRecord> byName = coloured.Values.ToLookup(r => WithoutColour(r, adapter));
        HashSet<string> known = [.. archived.Select(adapter.IdentityKey)];
        // Both sides of a rename name the colour, which ends the key; the paint is looked up without it.
        ILookup<string, PaintRecord> renamed = stated
            .Where(a => coloured.TryGetValue(a.Value, out PaintRecord? record)
                && a.Key.EndsWith('|' + NameNormalizer.Normalize(record.Details.Hex), StringComparison.Ordinal))
            .ToLookup(a => a.Key[..(a.Key.LastIndexOf('|') + 1)], a => coloured[a.Value]);

        return [.. fresh.Select(record =>
        {
            string key = adapter.IdentityKey(record);
            if (!string.IsNullOrWhiteSpace(record.Details.Hex) || record.Colourless == true
                || !string.IsNullOrWhiteSpace(record.ReleaseKey) || known.Contains(key))
                return record;

            PaintRecord? older = Only(renamed[key]) ?? Only(byName[key]) ?? Only(byName[adapter.IdentityKey(record with { ProductCode = null })]);
            return older is null ? record : record with
            {
                Details = record.Details with
                {
                    R = older.Details.R,
                    G = older.Details.G,
                    B = older.Details.B,
                    Hex = older.Details.Hex,
                    HexBasis = older.Details.HexBasis,
                },
            };
        })];
    }

    private static string WithoutColour(PaintRecord record, PaintRecordAdapter adapter) =>
        adapter.IdentityKey(record with { Details = record.Details with { Hex = "" } });

    private static PaintRecord? Only(IEnumerable<PaintRecord> records) => records.Take(2).ToList() is [var one] ? one : null;
}
