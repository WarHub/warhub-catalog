using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli.DataRules;

/// <summary>
/// Decisions that decide nothing: misspelt, or overtaken by what the sources say today. They are never an error, because a
/// decision on main may be about a row that so far only the bot's branch has.
/// </summary>
public static class DecisionRules
{
    public static IEnumerable<Problem> AreAboutARow(DataFolder data)
    {
        var decided = data.Matches;
        var rows = data.AllEvidence.Values.SelectMany(source => source).Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
        (string Section, IEnumerable<string> Keys)[] sections =
        [
            ("joins", decided.Joins.Keys), ("reassignManufacturer", decided.ReassignManufacturer.Keys), ("rejectEans", decided.RejectEans.Keys),
            ("reassignCodes", decided.ReassignCodes.Keys), ("rejectCodes", decided.RejectCodes),
        ];
        return sections.SelectMany(section => section.Keys.Where(key => !rows.Contains(key)).Select(key => new Problem($"data/{DataFolder.MatchesFile}", null, $"{section.Section}: no row has the key '{key}'")));
    }

    /// <summary>A row of a paint shop comes with the category that its descriptor gives it, so a table is not asked for one.</summary>
    public static IEnumerable<Problem> AreAskedFor(DataFolder data) =>
        from table in data.Taxonomy.Tables.Values
        where table.Source is { } source && data.Sources.GetValueOrDefault(source)?.Catalog == Core.Catalog.Paints
        from clause in table.Clauses
        where clause.Category is not null
        select new Problem($"data/catalog/taxonomy/category-rules/{table.About}.yaml", null, $"{clause}: the category of a paint shop's row is that of crossoverToProducts in the descriptor");

    public static IEnumerable<Problem> AreAboutAProduct(DataFolder data)
    {
        const string Retained = "data/catalog/retained-eans.yaml", Withdrawn = "data/catalog/withdrawn-eans.yaml";
        var products = data.Products.ToDictionary(product => product.Id, StringComparer.Ordinal);
        var holders = data.Products.SelectMany(product => product.Barcodes.Select(barcode => (barcode, product.Id))).ToLookup(held => held.barcode, held => held.Id, StringComparer.Ordinal);
        // Both are looked up by the id a product has now, whatever `aliases` says of an older one.
        foreach (var (id, barcode) in data.Matches.PreferEans)
            if (products.GetValueOrDefault(id)?.Ean != barcode)
                yield return new($"data/{DataFolder.MatchesFile}", null, $"preferEans: {barcode} is not the first barcode of {id}. Only one that a source gives the product can be");
        foreach (var id in data.Matches.RejectSupersessions.Where(id => !products.ContainsKey(data.Matches.Current(id))))
            yield return new($"data/{DataFolder.MatchesFile}", null, $"rejectSupersessions: there is no product {id}");
        foreach (var id in data.RetainedEans.Retained.Keys.Where(id => !products.ContainsKey(id)))
            yield return new(Retained, null, $"there is no product {id} to keep a barcode");
        foreach (var (id, barcodes) in data.WithdrawnEans.Withdrawn)
        {
            if (!products.ContainsKey(data.Matches.Current(id))) yield return new(Withdrawn, null, $"there is no product {id}");
            // The entry would let the barcode go a second time, and nobody would hear of it.
            foreach (var barcode in barcodes.Where(holders.Contains)) yield return new(Withdrawn, null, $"{id}: {string.Join(", ", holders[barcode])} has {barcode} again. Remove the entry");
        }
    }

    public static IEnumerable<Problem> AreAboutABox(DataFolder data)
    {
        const string File = "data/catalog/set-refs.yaml";
        var products = data.Products.ToDictionary(product => product.Id, StringComparer.Ordinal);
        foreach (var (id, corrections) in data.SetRefs.Corrections)
        {
            var printed = (products.GetValueOrDefault(id)?.Contents ?? []).Select(item => item.Code ?? item.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var wrong in corrections.Keys.Where(wrong => !printed.Contains(wrong))) yield return new(File, null, $"setRefs: the contents of {id} do not list '{wrong}'");
        }
        var ranges = data.Brands.SelectMany(brand => brand.Paints).Select(paint => paint.Details.Set).ToHashSet(StringComparer.Ordinal);
        foreach (var (maker, orders) in data.SetRefs.Ranges)
            foreach (var range in orders.SelectMany(order => order.Order.Concat(order.PotsMl.Keys)).Distinct(StringComparer.Ordinal).Where(range => !ranges.Contains(range)))
                yield return new(File, null, $"ranges: {maker}: no paint is in the range '{range}'");
    }
}
