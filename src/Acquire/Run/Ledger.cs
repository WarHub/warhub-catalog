using System.Collections.ObjectModel;
using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// The rows we hold of a source. A row stays when the site drops the item, because the item existed; what changes is how
/// often it was missed. Only what never was a product is taken out.
/// </summary>
public static class Ledger
{
    private const string Cursor = "cursor.yaml";

    /// <summary>What one reading made of the rows we had.</summary>
    /// <param name="Missed">Rows of items that the site no longer lists.</param>
    /// <param name="Excluded">Rows taken out because the descriptor says that they are no products.</param>
    /// <param name="Misread">Rows taken out because the page they were made from shows no product.</param>
    public sealed record Folded(IReadOnlyList<Observation> Rows, int Missed, int Excluded, int Misread);

    public static Folded Fold(Source source, string extractor, DateOnly today, IReadOnlyList<Observation> stored, Sweep sweep)
    {
        string KeyOf(string id) => $"{source.Id}:{id}";
        var rows = stored.ToDictionary(row => row.Key, StringComparer.Ordinal);
        var excluded = source.ExcludeKeys.Count(id => rows.Remove(KeyOf(id)));
        // Another copy of the page may well have shown a product, and then the row is right.
        var misread = (sweep.Misread ?? ReadOnlyDictionary<string, string>.Empty)
            .Count(page => rows.TryGetValue(KeyOf(page.Key), out var row) && row.Hints["archiveTimestamp"].Text == page.Value && rows.Remove(row.Key));

        var present = (sweep.Listed?.Select(KeyOf) ?? []).ToHashSet(StringComparer.Ordinal);
        foreach (var row in sweep.Rows)
        {
            var key = KeyOf(row.Id);
            present.Add(key);
            rows[key] = ToObservation(row, key, extractor, today, rows.GetValueOrDefault(key));
        }

        var missed = sweep.Full ? rows.Values.Where(row => !present.Contains(row.Key)).ToList() : [];
        foreach (var row in missed) rows[row.Key] = row with { MissStreak = row.MissStreak + 1 };
        return new([.. rows.Values.OrderBy(row => row.Key, StringComparer.Ordinal)], missed.Count, excluded, misread);
    }

    /// <summary>
    /// Writes the source's folder, the cursor last: a run that is killed before it reads the same pages again, and one that
    /// is killed after it has lost nothing.
    /// </summary>
    public static void Save(string root, EvidenceHead head, IReadOnlyList<Observation> rows, Sweep sweep)
    {
        var files = new OutputFiles(root);
        files.Text(DataFolder.EvidencePath(head.Source, DataFolder.Observations), EvidenceFile.Write(head, rows));
        foreach (var (name, text) in sweep.SideFiles?.OrderBy(file => file.Key, StringComparer.Ordinal).AsEnumerable() ?? []) files.Text(DataFolder.EvidencePath(head.Source, name), text);
        if (sweep.Cursor is { } cursor) files.Yaml(DataFolder.EvidencePath(head.Source, Cursor), Json.Sorted(JsonSerializer.SerializeToNode(cursor, cursor.GetType(), Json.Strict)), dense: true);
        files.OwnFolder($"{DataFolder.EvidenceFolder}/{head.Source}", Cursor);
        files.Save();
    }

    /// <summary>The site's newest word replaces the whole row: what it no longer says is gone. Only the dates are of both.</summary>
    private static Observation ToObservation(Row row, string key, string extractor, DateOnly today, Observation? before) => new()
    {
        Key = key,
        Name = row.Name,
        Url = row.Url,
        Manufacturer = row.Manufacturer,
        Sku = row.Sku,
        Ean = row.Ean,
        ImageUrl = row.ImageUrl,
        Availability = row.Availability,
        Extractor = row.Extractor ?? extractor,
        PriceGbp = row.Prices.Gbp,
        PriceUsd = row.Prices.Usd,
        PriceEur = row.Prices.Eur,
        PriceCad = row.Prices.Cad,
        PriceSince = before is null || row.Archived || row.Prices == default ? null
            : row.Prices == new Prices(before.PriceGbp, before.PriceUsd, before.PriceEur, before.PriceCad) ? before.PriceSince : today,
        Archived = row.Archived,
        Hints = row.Hints,
        MissStreak = 0,
        FirstSeen = before?.FirstSeen < today ? before.FirstSeen : today,
        LastSeen = before?.LastSeen > today ? before.LastSeen : today,
    };
}
