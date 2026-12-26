using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>What is wrong in the rows themselves: another maker, a barcode or a code of another product, rows that say too little.</summary>
internal static class Corrections
{
    /// <summary>
    /// The maker of every row. One shop's "manufacturer" is only the shelf it found the product on; when all others who read
    /// the same page name one maker, that is who made it. A row that stays without a maker cannot be placed.
    /// </summary>
    public static IReadOnlyList<Listing> Makers(IReadOnlyList<Listing> rows, Matches matches, Review review)
    {
        var makersOn = rows.Where(row => !row.Source.ManufacturerIsShelf && row.Maker is not null).ToLookup(AddressOf, row => row.Maker, StringComparer.Ordinal);
        var corrected = new List<Listing>(rows.Count);
        foreach (var row in rows)
        {
            var maker = row.Maker;
            if (row.Source.ManufacturerIsShelf && OnlyMakerOn(AddressOf(row)) is { } other && other != maker)
            {
                review.Rehomed.Add(new() { Type = "shelf-manufacturer-corrected", Key = row.Stated.Key, Name = row.Name, Shelf = maker, Maker = other, Url = AddressOf(row) });
                maker = other;
            }
            maker = matches.ReassignManufacturer.GetValueOrDefault(row.Stated.Key) ?? maker;
            if (maker is null) review.Conflicts.Add(new() { Type = "unattributed", Key = row.Stated.Key, Name = row.Name });
            else corrected.Add(row with { Maker = maker });
        }
        return corrected;

        string? OnlyMakerOn(string? address) => address is not null && makersOn[address].Distinct(StringComparer.Ordinal).ToList() is [var only] ? only : null;
    }

    /// <summary>A barcode that a person rejected, for the row or for all rows that the shop files under a code, is none.</summary>
    public static IReadOnlyList<Listing> RejectedBarcodes(IReadOnlyList<Listing> rows, Matches matches)
    {
        return [.. rows.Select(row => row.Barcode is not null && RejectedFor(row).Any(barcode => Barcode.Canonical(barcode) == row.Barcode) ? row with { Barcode = null } : row)];

        IEnumerable<string> RejectedFor(Listing row)
        {
            var byKey = matches.RejectEans.GetValueOrDefault(row.Stated.Key) ?? [];
            var byCode = row.CodeId is { } id ? matches.RejectEansByCode.GetValueOrDefault(row.Source.Id)?.GetValueOrDefault(id) ?? [] : [];
            return byKey.Concat(byCode);
        }
    }

    /// <summary>A product with two codes is known by one of them, and keeps the other as its second.</summary>
    /// <param name="mainCodes">By the id with the second code, the id with the main one.</param>
    public static IReadOnlyList<Listing> SecondCodes(IReadOnlyList<Listing> rows, IReadOnlyDictionary<string, string> mainCodes) =>
        [.. rows.Select(row => row.CodeId is { } id && mainCodes.TryGetValue(id, out var main) ? row with { Code = Join.CodeIn(main), OtherCode = row.Code } : row)];

    /// <summary>
    /// The rows that can be placed. A barcode database supports what a shop says and founds no product of its own; and a row
    /// without code, barcode and a letter in its name is about nothing. A person may place both by hand.
    /// </summary>
    public static IReadOnlyList<Listing> Usable(IReadOnlyList<Listing> rows, Matches matches, Review review)
    {
        var known = rows.Where(row => row.Speaker != SourceKind.BarcodeDb && row.Barcode is not null).Select(row => (row.Maker, row.Barcode)).ToHashSet();
        var usable = new List<Listing>(rows.Count);
        foreach (var row in rows)
        {
            if (matches.Joins.ContainsKey(row.Stated.Key))
                usable.Add(row);
            else if (row.Speaker == SourceKind.BarcodeDb && !known.Contains((row.Maker, row.Barcode)))
                review.Conflicts.Add(new() { Type = "barcode-db-unjoined", Key = row.Stated.Key, Name = row.Name, Ean = row.Stated.Ean });
            else if (row.Code is null && row.Barcode is null && Slug.Product(row.Name).Length == 0)
                review.Conflicts.Add(new() { Type = "degenerate-name", Key = row.Stated.Key, Name = row.Name });
            else
                usable.Add(row);
        }
        return usable;
    }

    /// <summary>The page of a bundle quotes the barcode of the product in it. The barcode stays with that product.</summary>
    /// <param name="bundles">By the id of a bundle, the product in it.</param>
    public static IReadOnlyList<Listing> ComponentsBarcodes(IReadOnlyList<Listing> rows, IReadOnlyDictionary<string, string> bundles, Review review)
    {
        var idsOnPage = rows.Where(row => row.Code is not null).ToLookup(row => row.Page, row => row.CodeId, StringComparer.Ordinal);
        var barcodesOf = rows.Where(row => row.Barcode is not null).ToLookup(IdOf, row => row.Barcode, StringComparer.Ordinal);
        return [.. rows.Select(row =>
        {
            var bundle = row.Barcode is null ? null : IdOf(row);
            if (bundle is null || !bundles.TryGetValue(bundle, out var component) || !barcodesOf[component].Contains(row.Barcode, StringComparer.Ordinal)) return row;
            review.Rehomed.Add(new() { Type = "bundle-shared-barcode", Key = row.Stated.Key, Ean = row.Barcode, Bundle = bundle, Component = component });
            return row with { Barcode = null };
        })];

        // A row without a code has the only one of its page.
        string? IdOf(Listing row) => row.CodeId ?? (idsOnPage[row.Page].Distinct(StringComparer.Ordinal).ToList() is [var only] ? only : null);
    }

    /// <summary>
    /// A shop that sells the new release under the number of the old one. A barcode that the maker states for only one of two
    /// products belongs to that one, whatever number a shop has beside it, so the number does not count.
    /// </summary>
    public static IReadOnlyList<Listing> OutdatedCodes(IReadOnlyList<Listing> rows, IReadOnlyDictionary<string, string> supersessions, Review review)
    {
        var barcodesOf = rows.Where(row => row.Speaker == SourceKind.Manufacturer && row.Code is not null && row.Barcode is not null)
            .ToLookup(row => row.CodeId, row => (row.Maker, row.Barcode), StringComparer.Ordinal);
        // By barcode, the product it belongs to and the one under whose number it may stand.
        var owners = new Dictionary<(string? Maker, string? Barcode), (string Id, string Other)>();
        foreach (var (old, successor) in supersessions.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            foreach (var barcode in barcodesOf[old].Except(barcodesOf[successor])) owners.TryAdd(barcode, (old, successor));
            foreach (var barcode in barcodesOf[successor].Except(barcodesOf[old])) owners.TryAdd(barcode, (successor, old));
        }
        return [.. rows.Select(row =>
        {
            if (row.Barcode is null || !owners.TryGetValue((row.Maker, row.Barcode), out var owner) || row.CodeId != owner.Other) return row;
            review.Rehomed.Add(new()
            {
                Type = "supersession-stale-code", Key = row.Stated.Key, Ean = row.Barcode, ListedCode = row.Code, BarcodeCode = Join.CodeIn(owner.Id), Manufacturer = row.Maker,
            });
            return row with { Code = null };
        })];
    }

    /// <summary>The address of the page, in one spelling. Null when the row has none.</summary>
    private static string? AddressOf(Listing row)
    {
        var address = (row.Stated.Url ?? "").Split('?', '#')[0].TrimEnd('/').ToLowerInvariant();
        return address.Length > 0 ? address : null;
    }
}
