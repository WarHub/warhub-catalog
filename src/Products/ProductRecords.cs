using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>What people decided about products, and the words that our files know.</summary>
/// <param name="Contents">By product, what is in the box.</param>
public sealed record Decisions(
    Matches Matches, ProductOverrides Overrides, IReadOnlyDictionary<string, IReadOnlyList<BoxItem>> Contents, RetainedEans Retained, IReadOnlyDictionary<string, Classification> Classifications, Taxonomy Taxonomy);

/// <summary>Makes the record of each product: what its rows say, then what we published before, then what was decided.</summary>
public static class ProductRecords
{
    /// <summary>By id. A retracted product has no record.</summary>
    public static IReadOnlyList<Product> Fill(JoinResult joined, Decisions decisions, Review review)
    {
        var (matches, taxonomy) = (decisions.Matches, decisions.Taxonomy);
        var retracted = decisions.Overrides.Retract.ToHashSet(StringComparer.Ordinal);
        CheckRetracted(matches, retracted);

        var entities = joined.Entities.Where(entity => !retracted.Contains(entity.Id)).ToList();
        // Asked before the records are made, because that is done side by side, and an error would come out of it wrapped.
        var roles = entities.SelectMany(entity => entity.Members).Select(row => (row.Stated.Key, row.Stated.Hints["role"].Text));
        DataException.ThrowIfAny([.. Unknown("role", DataFolder.WordsFile, Enum.GetValues<Role>().Select(Json.WordOf), roles)]);

        var ids = entities.Select(entity => entity.Id).ToHashSet(StringComparer.Ordinal);
        // A decision about a product that is not there has no effect, most often because the product has another id by now.
        foreach (var id in decisions.Overrides.Products.Keys.Where(id => !ids.Contains(id)))
            review.Notices.Add(new($"data/{DataFolder.ProductOverridesFile}", null, $"products: there is no product {id}"));
        foreach (var id in decisions.Contents.Keys.Where(id => !ids.Contains(id)))
            review.Notices.Add(new($"data/{DataFolder.SetContentsFile}", null, $"there is no product {id}"));

        var stated = entities.AsParallel().AsOrdered().Select(entity => StatedRecord.Of(entity, matches.PreferEans.GetValueOrDefault(entity.Id), taxonomy)).ToList();
        review.Conflicts.AddRange(stated.Select(record => record.BarcodeDoubt).OfType<Remark>());
        ReportSharedBarcodes(stated.Select(record => record.Product), review);

        var (successors, components) = (BetweenProducts(joined.Supersessions), BetweenProducts(matches.Current(matches.Bundles)));
        var predecessors = successors.ToLookup(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);
        var products = entities.Zip(stated, (entity, record) =>
        {
            var product = Linked(record.Product);
            product = WithRetained(product);
            product = Classified(product, entity);
            return Overridden(product);
        }).ToList();
        DataException.ThrowIfAny(
        [
            .. Unknown("category", DataFolder.WordsFile, taxonomy.Words.Categories.Select(word => word.Slug), products.Select(product => (product.Id, product.Category))),
            .. Unknown("packaging", DataFolder.WordsFile, taxonomy.Words.Packaging.Select(word => word.Slug), products.Select(product => (product.Id, product.Packaging))),
            .. Unknown("game", DataFolder.GamesFile, taxonomy.Games.Keys, products.SelectMany(product => product.GameSystems, (product, game) => (product.Id, (string?)game))),
        ]);
        return products;

        Dictionary<string, string> BetweenProducts(IReadOnlyDictionary<string, string> links) =>
            links.Where(pair => ids.Contains(pair.Key) && ids.Contains(pair.Value)).ToDictionary(StringComparer.Ordinal);

        Product Linked(Product product) => product with
        {
            SupersededBy = successors.GetValueOrDefault(product.Id), Supersedes = Join.Sorted(predecessors[product.Id]), BundleOf = components.GetValueOrDefault(product.Id),
        };

        // A barcode that we published stays findable after its source changed it.
        Product WithRetained(Product product) => decisions.Retained.Retained.TryGetValue(product.Id, out var barcodes)
            ? product with { AdditionalEans = Join.Sorted(product.AdditionalEans.Concat(barcodes).Where(barcode => barcode != product.Ean)) }
            : product;

        // The guess was filed under the id of its day. Without a code that id came from a name, and the name may read otherwise today.
        Product Classified(Product product, Entity entity)
        {
            if (product.GameSystems.Count > 0) return product;
            var filedUnder = product.ProductCode is null ? entity.Members.Select(row => $"{product.Manufacturer}/{Slug.Product(row.Stated.Name)}").Prepend(product.Id) : [product.Id];
            if (filedUnder.Select(decisions.Classifications.GetValueOrDefault).FirstOrDefault(guess => guess is not null) is not { } guess) return product;
            return product with { GameSystems = [guess.GameSystem], GameSystemsBasis = Basis.Classified, Faction = product.Faction ?? taxonomy.KnownFaction(guess.Faction) };
        }

        Product Overridden(Product product)
        {
            if (decisions.Contents.TryGetValue(product.Id, out var contents)) product = product with { Contents = contents, ContentsFrom = contents.Count > 0 ? ContentsFrom.Stated : null };
            return decisions.Overrides.Products.TryGetValue(product.Id, out var decided) ? decided.Apply(product) : product;
        }
    }

    /// <summary>Two products cannot have one barcode.</summary>
    private static void ReportSharedBarcodes(IEnumerable<Product> products, Review review)
    {
        var byBarcode = products.SelectMany(product => product.Barcodes, (product, barcode) => (Barcode: barcode, Product: product))
            .GroupBy(held => held.Barcode, held => held.Product, StringComparer.Ordinal);
        foreach (var holders in byBarcode.Where(holders => holders.Skip(1).Any()))
            review.Conflicts.Add(new()
            {
                Type = "ean-shared", Ean = holders.Key,
                Entities = [.. holders.Select(product => product.Id)], AdditionalIn = [.. holders.Where(product => product.Ean != holders.Key).Select(product => product.Id)],
            });
    }

    /// <summary>A decision that leads to a product which is none is a mistake in one of the two files.</summary>
    private static void CheckRetracted(Matches matches, HashSet<string> retracted)
    {
        DataException.ThrowIfAny(
        [
            .. Among("aliases", matches.Aliases.Values), .. Among("joins", matches.Joins.Values),
            .. Among("supersessions", matches.Supersessions.Keys.Concat(matches.Supersessions.Values)),
        ]);

        IEnumerable<Problem> Among(string part, IEnumerable<string> ids) => ids.Where(retracted.Contains).Distinct(StringComparer.Ordinal)
            .Select(id => new Problem($"data/{DataFolder.MatchesFile}", null, $"{part}: {id} is retracted in data/{DataFolder.ProductOverridesFile}"));
    }

    /// <param name="file">The one that lists the words.</param>
    /// <param name="given">The id of who has it, and the word.</param>
    private static IEnumerable<Problem> Unknown(string field, string file, IEnumerable<string> words, IEnumerable<(string Id, string? Word)> given)
    {
        var known = words.ToHashSet(StringComparer.Ordinal);
        return given.Where(one => one.Word is not null && !known.Contains(one.Word))
            .Select(one => new Problem($"data/{file}", null, $"{one.Id} has the {field} '{one.Word}', which is not in the list"));
    }
}
