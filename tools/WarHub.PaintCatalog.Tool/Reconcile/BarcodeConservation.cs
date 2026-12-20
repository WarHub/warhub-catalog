using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Reconcile;

/// <summary>
/// A BARCODE MOVES; IT IS NEVER DROPPED (docs/OBJECTIVES.md: keep every published barcode). A
/// roster is authoritative for a release's barcodes, so a record built from one may lose a barcode
/// -- legitimately, when GW now sells that barcode under the relabelled pot, whose Warhammer
/// Colour record takes it. What may not happen is a barcode leaving the archive altogether: every
/// barcode a roster brand's records held when the run loaded them must be held by some paint
/// record, of any brand, in what the run would write (and, on a --brand run, the brand files it
/// only reads). A run that would lose one writes nothing.
/// </summary>
public static class BarcodeConservation
{
    /// <param name="loaded">Each roster brand's records as the run loaded them, by brand slug.</param>
    /// <param name="output">Every archive the run would leave on disk.</param>
    public static IReadOnlyList<string> Violations(
        IReadOnlyDictionary<string, IReadOnlyList<PaintRecord>> loaded, IEnumerable<BrandArchive> output)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);
        foreach (PaintRecord r in output.SelectMany(a => a.Paints))
        {
            foreach (string barcode in Barcodes(r))
                held.Add(barcode);
        }

        var violations = new List<string>();
        foreach ((string slug, IReadOnlyList<PaintRecord> records) in loaded.OrderBy(l => l.Key, StringComparer.Ordinal))
        {
            foreach (PaintRecord r in records)
            {
                foreach (string barcode in Barcodes(r).Where(b => !held.Contains(b)))
                {
                    violations.Add($"{slug}: barcode {barcode}, held by '{r.Name}' [{r.Details.Set}]"
                        + (string.IsNullOrWhiteSpace(r.Id) ? "" : $" ({r.Id})")
                        + " when the run loaded it, is held by no record after it; a barcode may move to another record, never leave the archive");
                }
            }
        }
        return violations;
    }

    private static IEnumerable<string> Barcodes(PaintRecord r) =>
        new[] { r.Ean }.Concat(r.AdditionalEans ?? [])
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Select(b => b!.Trim())
            .Distinct(StringComparer.Ordinal);
}
