using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Reconcile;

/// <summary>Finds the archived record of a paint that has since gained a hex or a product code, both of which are part of its identity.</summary>
public static class GainedIdentities
{
    /// <summary>
    /// <paramref name="stated"/> with an alias added for each such paint, from its new identity to the
    /// one its record is archived under. A record that lacks only the hex is taken before one that
    /// lacks the code, and one that lacks both comes last. A stated alias wins while the record it
    /// names is archived; once that rename is done, it says nothing about a later gain.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Aliases(
        IEnumerable<PaintRecord> archived, IEnumerable<PaintRecord> fresh, PaintRecordAdapter adapter,
        IReadOnlyDictionary<string, string> stated)
    {
        HashSet<string> known = [.. archived.Select(adapter.IdentityKey)];
        var aliases = new Dictionary<string, string>(stated, StringComparer.Ordinal);
        foreach (PaintRecord record in fresh)
        {
            string key = adapter.IdentityKey(record);
            if (stated.TryGetValue(key, out string? named) && known.Contains(named))
                continue;
            PaintRecord hexless = record with { Details = record.Details with { Hex = "" } };
            PaintRecord[] older = [hexless, record with { ProductCode = null }, hexless with { ProductCode = null }];
            if (older.Select(adapter.IdentityKey).FirstOrDefault(k => k != key && known.Contains(k)) is { } oldKey)
                aliases[key] = oldKey;
        }
        return aliases;
    }
}
