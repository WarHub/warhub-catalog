using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <param name="Entities">By id.</param>
/// <param name="Supersessions">By the id of a product, the one that took its place: what people declared, and what the makers' shops show.</param>
public sealed record JoinResult(IReadOnlyList<Entity> Entities, IReadOnlyDictionary<string, string> Supersessions);

/// <summary>
/// Finds the rows that are one product. Rows of one maker belong together when they have the same code or the same barcode;
/// before that, codes that stand elsewhere are read, and codes and barcodes that are not the product's own are taken off.
/// What the rows do not settle is not guessed: it becomes a remark, and a person decides it in <c>matches.yaml</c>.
/// </summary>
public static class Join
{
    public static JoinResult Run(IReadOnlyList<Listing> listings, Matches matches, Taxonomy taxonomy, Review review)
    {
        var (bundles, declared) = (matches.Current(matches.Bundles), matches.Current(matches.Supersessions));
        CheckForCircles(declared);

        var rows = Corrections.Makers(listings, matches, review);
        rows = Codes.Stated(rows, matches, taxonomy.Codes);
        rows = Corrections.RejectedBarcodes(rows, matches);
        rows = InOrder(rows);
        // A database that states codes comes in at the end, so that its mistakes join no two products. One without helps by its names.
        var numbers = Corrections.SecondCodes([.. rows.Where(IsPairOfNumbers)], matches.Current(matches.CodeAliases));
        rows = [.. rows.Where(row => !IsPairOfNumbers(row))];
        rows = Codes.ReadElsewhere(rows, bundles, taxonomy.Codes);
        rows = Corrections.SecondCodes(rows, matches.Current(matches.CodeAliases));
        rows = Corrections.Usable(rows, matches, review);
        rows = Corrections.ComponentsBarcodes(rows, bundles, review);
        var supersessions = Releases.AddTo(declared, [.. matches.RejectSupersessions.Select(matches.Current)], rows, taxonomy, review);
        rows = Corrections.OutdatedCodes(rows, supersessions, review);

        var groups = new Groups(rows, supersessions, bundles, matches);
        groups.JoinByCodeAndBarcode();
        groups.JoinByPage(review);
        // Before the joins by hand: what a person put together needs no remark.
        groups.Report(review);
        groups.JoinByHand();
        groups.JoinByName(new(taxonomy), review);
        var entities = Supported(groups.Entities(), numbers, review);
        ReportWithoutEffect(matches, listings, entities, review);
        return new(entities, supersessions);

        bool IsPairOfNumbers(Listing row) => row is { Speaker: SourceKind.BarcodeDb, Code: not null } && !matches.Joins.ContainsKey(row.Stated.Key);
    }

    /// <summary>
    /// With the codes and barcodes of the databases, which support a product and found none. Each row belongs to the product that has
    /// its code or its barcode. Where these are two, or the product goes by another code, a person has to look.
    /// </summary>
    private static IReadOnlyList<Entity> Supported(IReadOnlyList<Entity> entities, IReadOnlyList<Listing> numbers, Review review)
    {
        var ofCode = entities.SelectMany(CodesOf, (entity, code) => (Code: code, Entity: entity)).ToLookup(pair => pair.Code, pair => pair.Entity, StringComparer.Ordinal);
        var ofBarcode = entities.SelectMany(entity => entity.Members.Where(row => row.Barcode is not null).Select(row => (row.Maker, row.Barcode)).Distinct(), (entity, barcode) => (Barcode: barcode, Entity: entity))
            .ToLookup(pair => pair.Barcode, pair => pair.Entity);
        var found = numbers.ToLookup(row => ProductOf(row)?.Id, StringComparer.Ordinal);
        foreach (var row in found[null]) review.Conflicts.Add(new() { Type = "barcode-db-unjoined", Key = row.Stated.Key, Name = row.Name, Ean = row.Stated.Ean });
        return [.. entities.Select(entity => found.Contains(entity.Id) ? entity with { Members = InOrder([.. entity.Members, .. found[entity.Id]]) } : entity)];

        static IEnumerable<string> CodesOf(Entity entity) => entity.Members.Select(row => row.CodeId).OfType<string>().Distinct(StringComparer.Ordinal);

        Entity? ProductOf(Listing row)
        {
            var products = ofBarcode[(row.Maker, row.Barcode)].Concat(ofCode[row.CodeId!]).DistinctBy(entity => entity.Id, StringComparer.Ordinal).ToList();
            return products is [var only] && CodesOf(only).All(code => code == row.CodeId) ? only : null;
        }
    }

    /// <summary>The most believed first.</summary>
    internal static IReadOnlyList<Listing> InOrder(IEnumerable<Listing> rows) =>
        [.. rows.OrderBy(row => row.Speaker).ThenBy(row => row.Stated.Key, StringComparer.Ordinal)];

    /// <summary>Each once.</summary>
    internal static List<string> Sorted(IEnumerable<string> texts) => [.. texts.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>The last of the products that took each other's place. All products of one line have the same.</summary>
    internal static string Newest(string id, IReadOnlyDictionary<string, string> supersessions)
    {
        while (supersessions.TryGetValue(id, out var next)) id = next;
        return id;
    }

    /// <summary>What stands in an id behind the maker: a code, or the slug of a name where no row has one.</summary>
    internal static string CodeIn(string id) => id[(id.IndexOf('/', StringComparison.Ordinal) + 1)..];

    private static void CheckForCircles(IReadOnlyDictionary<string, string> supersessions)
    {
        foreach (var start in supersessions.Keys)
        {
            var id = start;
            for (var step = 0; supersessions.TryGetValue(id, out var next); step++, id = next)
                if (step == supersessions.Count) throw new DataException($"data/{DataFolder.MatchesFile}", null, $"supersessions: from {start} on, the products take each other's place in a circle");
        }
    }

    /// <summary>A decision that changes nothing must be seen: it names a product that nobody has, or its row went elsewhere.</summary>
    private static void ReportWithoutEffect(Matches matches, IReadOnlyList<Listing> listings, IReadOnlyList<Entity> entities, Review review)
    {
        var ids = entities.Select(entity => entity.Id).ToHashSet(StringComparer.Ordinal);
        var idOf = entities.SelectMany(entity => entity.Members, (entity, row) => (row.Stated.Key, entity.Id)).ToDictionary(row => row.Key, row => row.Id, StringComparer.Ordinal);
        foreach (var key in listings.Select(row => row.Stated.Key))
            if (matches.Joins.TryGetValue(key, out var target) && idOf.GetValueOrDefault(key) != matches.Current(target))
                review.Conflicts.Add(new() { Type = "unresolved-forced-join", Key = key, Target = target });
        foreach (var (retired, surviving) in matches.Supersessions)
            if (Missing(retired, surviving) is { Count: > 0 } missing)
                review.Conflicts.Add(new() { Type = "unresolved-supersession", Retired = retired, Surviving = surviving, Missing = missing });
        foreach (var (bundle, component) in matches.Bundles)
            if (Missing(bundle, component) is { Count: > 0 } missing)
                review.Conflicts.Add(new() { Type = "unresolved-bundle", Bundle = bundle, Component = component, Missing = missing });
        foreach (var (alias, canonical) in matches.CodeAliases)
            if (Missing(canonical).Count > 0)
                review.Conflicts.Add(new() { Type = "unresolved-code-alias", Alias = alias, Canonical = canonical });

        List<string> Missing(params IEnumerable<string> named) => Sorted(named.Select(id => matches.Current(id)).Where(id => !ids.Contains(id)));
    }
}
