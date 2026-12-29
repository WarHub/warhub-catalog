using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>
/// The rows that are one product, as far as is known: each row alone at first, then merged sign by sign, the surest sign
/// first. Two products never merge when one took the other's place or holds the other.
/// </summary>
/// <param name="rows">The most believed first.</param>
/// <param name="supersessions">By the id of a product, the one that took its place.</param>
/// <param name="bundles">By the id of a bundle, the product in it.</param>
internal sealed class Groups(IReadOnlyList<Listing> rows, IReadOnlyDictionary<string, string> supersessions, IReadOnlyDictionary<string, string> bundles, Matches matches)
{
    // By the key of a row, the group that it is in now. A merge puts a new group in the place of two.
    private readonly Dictionary<string, Group> groups = rows.ToDictionary(row => row.Stated.Key, row => new Group([row], matches), StringComparer.Ordinal);
    // By two products that did not merge, the rows that would have joined them.
    private readonly Dictionary<(string Id, string Other), SortedSet<string>> keptApart = [];

    /// <summary>Each row with the first of its code and the first of its barcode. A barcode is that of the maker who has it first.</summary>
    public void JoinByCodeAndBarcode()
    {
        var firstOfCode = new Dictionary<string, Listing>(StringComparer.Ordinal);
        var firstOfBarcode = new Dictionary<string, Listing>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row.CodeId is { } id && !firstOfCode.TryAdd(id, row)) Merge(firstOfCode[id], row);
            if (row.Barcode is { } barcode && !firstOfBarcode.TryAdd(barcode, row) && firstOfBarcode[barcode].Maker == row.Maker) Merge(firstOfBarcode[barcode], row);
        }
    }

    /// <summary>
    /// The rows of one page. When their barcodes have put them into several groups, the page has sold several products: of one
    /// line they are releases, and otherwise a person has to look.
    /// </summary>
    public void JoinByPage(Review review)
    {
        foreach (var page in rows.GroupBy(row => row.Page, StringComparer.Ordinal).Where(page => page.Skip(1).Any()).OrderBy(page => page.Key, StringComparer.Ordinal))
        {
            var first = page.First();
            var withBarcode = page.Where(row => row.Barcode is not null).ToList();
            var products = withBarcode.Select(GroupOf).Distinct().ToList();
            if (products.Count < 2)
            {
                foreach (var row in page) Merge(first, row);
                continue;
            }
            var lines = products.SelectMany(product => product.CodeIds).Select(LineOf).Distinct(StringComparer.Ordinal);
            var areReleases = products.TrueForAll(product => product.CodeIds.Count > 0) && lines.Count() == 1;
            (areReleases ? review.Rehomed : review.Conflicts).Add(new()
            {
                Type = areReleases ? "listing-recoded" : "sku-group-ean-conflict", Source = first.Source.Id, Sku = first.Stated.Sku,
                Keys = Keys(page), Eans = Join.Sorted(withBarcode.Select(row => row.Barcode!)),
            });
        }
    }

    /// <summary>
    /// The rows that a person placed. A merged group has the id of one of its parts, so an id that is not there at first does
    /// not arise later. A join without effect is reported when all is done.
    /// </summary>
    public void JoinByHand()
    {
        // A row of each product and not its group, because a join before may have put another in its place.
        var withId = All().ToLookup(group => group.Id, group => group.Rows[0], StringComparer.Ordinal);
        foreach (var (row, id) in PlacedByHand())
            if (withId[id].Select(GroupOf).FirstOrDefault(group => group.Id == id) is { } product) TryMerge(product, GroupOf(row));
    }

    /// <summary>
    /// The rows without a code, with the one product that has their name. Of several releases it is the only one that was out
    /// when the row was last seen. Rows with a barcode need more: that product has none, and no other rows would give it one.
    /// </summary>
    public void JoinByName(Titles titles, Review review)
    {
        // The groups from before the first of these joins, so that no join changes what follows.
        var all = All().ToList();
        var ofName = all.Where(group => group.CodeIds.Count > 0)
            .SelectMany(group => group.Rows.Select(row => (group.Rows[0].Maker, Title: titles.Of(row))).Distinct(), (group, named) => (named.Maker, named.Title, Group: group))
            .ToLookup(named => (named.Maker, named.Title.Name), named => (named.Title, named.Group));
        var placed = PlacedByHand().Where(entry => GroupOf(entry.Row).Id == entry.Id).Select(entry => GroupOf(entry.Row)).ToHashSet();
        var withoutCode = all.Where(group => !placed.Contains(group) && group.CodeIds.Count == 0).ToLookup(group => group.HasBarcode);
        foreach (var claims in withoutCode[true].Select(group => (Group: group, Products: OfThatName(group))).Where(claim => claim.Products is [{ HasBarcode: false }]).ToLookup(claim => claim.Products[0], claim => claim.Group))
            if (claims.Count() == 1) Merge(claims.Key.Rows[0], claims.Single().Rows[0]);
        foreach (var group in withoutCode[false])
        {
            var candidates = OfThatName(group);
            if (candidates.DistinctBy(candidate => LineOf(candidate.Id), StringComparer.Ordinal).Count() == 1)
            {
                var until = group.Rows.Max(row => row.Stated.LastSeen);
                var outByThen = candidates.Where(candidate => candidate.Rows.Min(row => row.Stated.FirstSeen) <= until).ToList();
                if (outByThen.Count == 1) candidates = outByThen;
            }
            if (candidates.Count == 1) Merge(candidates[0].Rows[0], group.Rows[0]);
            else if (candidates.Count > 1)
                review.Conflicts.Add(new() { Type = "ambiguous-join", Keys = Keys(group.Rows), Name = group.Rows[0].Name, Candidates = Join.Sorted(candidates.Select(candidate => candidate.Id)) });
        }

        // Those that write the name alike, or else those that differ in what stands before it.
        List<Group> OfThatName(Group group)
        {
            var named = group.Rows.SelectMany(row => titles.Of(row) is var title ? ofName[(row.Maker, title.Name)].Where(other => title.IsOf(other.Title)).Select(other => (IsWhole: title.Whole == other.Title.Whole, other.Group)) : []).ToList();
            return [.. named.Where(other => other.IsWhole || !named.Exists(another => another.IsWhole)).Select(other => other.Group).Distinct()];
        }
    }

    /// <summary>What the codes and barcodes leave open: a barcode of two makers, a merge that was not to be, a product with two codes.</summary>
    public void Report(Review review)
    {
        foreach (var ofBarcode in rows.Where(row => row.Barcode is not null).GroupBy(row => row.Barcode, StringComparer.Ordinal))
            if (ofBarcode.DistinctBy(row => row.Maker, StringComparer.Ordinal).Skip(1).Any())
                review.Conflicts.Add(new() { Type = "cross-manufacturer-ean", Ean = ofBarcode.Key, Keys = Keys(ofBarcode) });
        foreach (var (pair, keys) in keptApart)
            review.Rehomed.Add(new() { Type = "supersession-blocked-merge", Retired = pair.Id, Surviving = pair.Other, Keys = [.. keys] });
        foreach (var group in All())
        {
            var codes = Join.Sorted(group.CodeIds.Select(Join.CodeIn));
            if (codes.Exists(code => codes.Exists(other => !AreOneCode(code, other))))
                review.Conflicts.Add(new() { Type = "multi-code-entity", Manufacturer = group.Rows[0].Maker, Codes = codes, Keys = Keys(group.Rows) });
        }
    }

    /// <summary>By id. Two groups with one id are one product too: things of a maker with one name and no number.</summary>
    public IReadOnlyList<Entity> Entities() =>
    [
        .. All().GroupBy(group => group.Id, StringComparer.Ordinal).OrderBy(product => product.Key, StringComparer.Ordinal)
            .Select(product => new Entity(product.Key, Join.InOrder(product.SelectMany(group => group.Rows)))),
    ];

    private Group GroupOf(Listing row) => groups[row.Stated.Key];

    private IEnumerable<Group> All() => rows.Select(GroupOf).Distinct();

    private string LineOf(string id) => Join.Newest(id, supersessions);

    /// <summary>In the order of the keys, each row for which a person named the product, and the id of that.</summary>
    private IEnumerable<(Listing Row, string Id)> PlacedByHand() => rows.Where(row => matches.Joins.ContainsKey(row.Stated.Key))
        .OrderBy(row => row.Stated.Key, StringComparer.Ordinal).Select(row => (row, matches.Current(matches.Joins[row.Stated.Key])));

    /// <summary>Merges the groups of two rows, or notes the two products that would have become one.</summary>
    private void Merge(Listing first, Listing row)
    {
        if (TryMerge(GroupOf(first), GroupOf(row)) is not { } pair) return;
        if (!keptApart.TryGetValue(pair, out var keys)) keptApart.Add(pair, keys = new(StringComparer.Ordinal));
        keys.UnionWith([first.Stated.Key, row.Stated.Key]);
    }

    /// <summary>Null when it is done. Otherwise the two products that would have become one.</summary>
    private (string Id, string Other)? TryMerge(Group one, Group other)
    {
        if (one == other) return null;
        var merged = new Group(Join.InOrder(one.Rows.Concat(other.Rows)), matches);
        foreach (var links in new[] { supersessions, bundles })
            foreach (var id in merged.CodeIds.Order(StringComparer.Ordinal))
                if (links.TryGetValue(id, out var linked) && merged.CodeIds.Contains(linked)) return (id, linked);
        foreach (var row in merged.Rows) groups[row.Stated.Key] = merged;
        return null;
    }

    /// <summary>Of two spellings of one code, one is the beginning of the other.</summary>
    private static bool AreOneCode(string code, string other)
    {
        var (one, two) = (Letters(code), Letters(other));
        return one.StartsWith(two, StringComparison.Ordinal) || two.StartsWith(one, StringComparison.Ordinal);

        static string Letters(string code) => string.Concat(code.ToUpperInvariant().Where(char.IsLetterOrDigit));
    }

    private static List<string> Keys(IEnumerable<Listing> rows) => Join.Sorted(rows.Select(row => row.Stated.Key));

    /// <param name="Rows">The most believed first.</param>
    private sealed class Group(IReadOnlyList<Listing> rows, Matches matches)
    {
        public IReadOnlyList<Listing> Rows { get; } = rows;

        /// <summary>The codes in it, with the maker.</summary>
        public HashSet<string> CodeIds { get; } = rows.Select(row => row.CodeId).OfType<string>().ToHashSet(StringComparer.Ordinal);

        public bool HasBarcode => Rows.Any(row => row.Barcode is not null);

        /// <summary>The maker with the first code there is, or else with the name of the first row.</summary>
        public string Id => field ??= matches.Current($"{Rows[0].Maker}/{Rows.Select(row => row.Code).FirstOrDefault(code => code is not null) ?? Slug.Product(Rows[0].Name)}");
    }
}
