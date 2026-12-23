using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Reconcile;

/// <summary>
/// A paint's <c>additionalEans</c> keep every barcode it was ever published with. One that turns out
/// to be another paint's stays there too, and then the same barcode finds two paints: correcting
/// Mr Hobby's Gundam colours, whose names had all moved up by one, left each of them holding its
/// neighbour's.
///
/// A barcode that is another record's own <c>ean</c> belongs to that record, so every other record
/// of the brand lets go of it. It stays in the archive, on the paint it is printed on.
/// </summary>
public static class MisplacedBarcodes
{
    public static IReadOnlyList<PaintRecord> Remove(IReadOnlyList<PaintRecord> records)
    {
        HashSet<string> own = records
            .Where(r => !string.IsNullOrWhiteSpace(r.Ean))
            .Select(r => r.Ean!.Trim())
            .ToHashSet(StringComparer.Ordinal);
        return
        [
            .. records.Select(r =>
            {
                if (r.AdditionalEans is not { } extra || !extra.Any(e => IsAnothers(r, e)))
                    return r;
                List<string> kept = [.. extra.Where(e => !IsAnothers(r, e))];
                return r with { AdditionalEans = kept.Count > 0 ? kept : null };
            }),
        ];

        bool IsAnothers(PaintRecord record, string barcode) =>
            own.Contains(barcode.Trim()) && !string.Equals(barcode.Trim(), record.Ean?.Trim(), StringComparison.Ordinal);
    }
}
