using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>Decides what each product is and where it belongs, as far as its sources did not say so themselves.</summary>
public static class Categorize
{
    /// <summary>The longest list of words that a person still reads.</summary>
    private const int MostWords = 40;

    // Hints that state a fact and are no shelf. A new source's shelves show up by themselves.
    private static readonly HashSet<string> Facts = new(StringComparer.Ordinal)
    {
        "archiveTimestamp", "boxText", "caseGtin", "category", "contentCodes", "contentLines", "contentNames", "contentSkus", "description", "eanCheckDigit", "eanSource",
        "faction", "gameSystem", "grams", "launchDate", "legacyProductCode", "lineageDerived", "listedDate", "material", "ml", "modified", "namedInSet", "namedOnlyInSets", "packCode", "packQuantity",
        "packaging", "quantity", "reference", "registerOnly", "releaseDate", "rrp", "sscCode", "status", "supersedes", "volumeMl", "weightG", "withdrawnDate",
    };

    public static (IReadOnlyList<Product> Products, CategorizeReport Report) Apply(
        IReadOnlyList<Product> products, IReadOnlyList<Entity> entities, Taxonomy taxonomy, PaintIndex paints, ProductOverrides decided)
    {
        var membership = new Membership(taxonomy);
        var (kinds, places) = (new Kinds(taxonomy, paints), new Places(taxonomy, membership, decided));
        // Asked of all rows, also those of products that people struck out: a clause that fits one is not dead.
        var asked = entities.AsParallel().Select(entity => (entity.Id, Rows: entity.Members, Tables: TableReading.Of(entity.Members, taxonomy))).ToDictionary(entity => entity.Id, StringComparer.Ordinal);
        // Settled before and after: a novel whose game was guessed keeps the setting of that game when a maker's code takes the game away.
        var subjects = products.AsParallel().AsOrdered().Select(membership.Settle)
            .Select(product => new Subject(product, asked[product.Id].Rows, asked[product.Id].Tables, TableReading.Of(product, taxonomy))).ToList();
        IReadOnlyList<Product> result = subjects.AsParallel().AsOrdered().Select(subject =>
        {
            // The order matters: the category decides whether there is a role and a size, the games whether an army and a setting.
            var product = kinds.Category(subject.Found, subject);
            product = Kinds.Packaging(product, subject);
            product = kinds.Role(product, subject);
            product = kinds.Size(product, subject);
            product = places.Games(product, subject);
            product = places.Army(product, subject);
            product = places.Settings(product, subject);
            product = Places.Nowhere(product, subject);
            return membership.Settle(product);
        }).ToList();
        result = Editions.Link(result, taxonomy, decided);
        var readings = asked.Values.SelectMany(entity => entity.Tables).Concat(subjects.Select(subject => subject.MakersTable).OfType<TableReading>());
        return (result, Report(result, subjects, DeadClauses(taxonomy, readings)));
    }

    private static CategorizeReport Report(IReadOnlyList<Product> products, IReadOnlyList<Subject> subjects, IReadOnlyList<string> deadClauses)
    {
        var undecided = products.Where(product => product.CategoryBasis == Basis.Unknown).Select(product => product.Id).ToHashSet(StringComparer.Ordinal);
        return new()
        {
            Summary = new()
            {
                Products = products.Count,
                Undecided = undecided.Count,
                ByBasis = Count(products, product => product.CategoryBasis),
                DecidedThisRun = products.Count(product => product.CategoryBasis is Basis.Mapped or Basis.Code or Basis.PaintBarcode or Basis.Lexicon),
                GameSystemsByBasis = Count(products, product => product.GameSystemsBasis),
                SettingsByBasis = Count(products, product => product.SettingsBasis),
                RolesByBasis = Count(products, product => product.RoleBasis),
            },
            Conflicts =
            [
                .. subjects.SelectMany(subject => subject.Disagreements).OrderBy(conflict => conflict.Entity, StringComparer.Ordinal)
                    .ThenBy(conflict => conflict.Type, StringComparer.Ordinal).ThenBy(conflict => conflict.Detail, StringComparer.Ordinal),
            ],
            DeadClauses = deadClauses,
            Unmapped = Unmapped(subjects.Where(subject => undecided.Contains(subject.Found.Id)).SelectMany(subject => subject.Rows)),
        };
    }

    private static SortedDictionary<string, int> Count(IReadOnlyList<Product> products, Func<Product, Basis?> basis) =>
        new(products.CountBy(product => basis(product) is { } value ? Json.WordOf(value) : "none", StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal), StringComparer.Ordinal);

    /// <summary>A clause lives when somewhere it is the first of its table to answer one of its questions, silenced or not.</summary>
    private static List<string> DeadClauses(Taxonomy taxonomy, IEnumerable<TableReading> readings)
    {
        var questions = Enum.GetValues<Question>();
        var live = new HashSet<Clause>(ReferenceEqualityComparer.Instance);
        foreach (var reading in readings)
        {
            foreach (var question in questions)
                if (reading.Fitting.FirstOrDefault(clause => TableReading.Settles(clause, question)) is { } first) live.Add(first);
            // A maker's clause that only says "for any game" is always listed, though it may decide.
            if (reading.Table.Source is not null && reading.Fitting.FirstOrDefault(clause => clause.Generic) is { } generic) live.Add(generic);
        }
        // Clauses of a table with the same sign have one name here. None of them is dead while one lives, and each has its line.
        var named = taxonomy.Tables.Values.SelectMany(table => table.Clauses, (table, clause) => (Name: $"{table.About} {clause}", IsLive: live.Contains(clause))).ToList();
        var living = named.Where(clause => clause.IsLive).Select(clause => clause.Name).ToHashSet(StringComparer.Ordinal);
        return [.. named.Select(clause => clause.Name).Where(name => !living.Contains(name)).Order(StringComparer.Ordinal)];
    }

    private static SortedDictionary<string, IReadOnlyList<UnusedWord>> Unmapped(IEnumerable<Listing> rows)
    {
        var words = rows.GroupBy(row => row.Source.Id, StringComparer.Ordinal).ToDictionary(source => source.Key, Words, StringComparer.Ordinal);
        return new(words.Where(source => source.Value.Count > 0).ToDictionary(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    private static IReadOnlyList<UnusedWord> Words(IEnumerable<Listing> rows) =>
    [
        .. rows.SelectMany(row => row.Stated.Hints.Flat).Where(hint => hint.Text != "" && !Facts.Contains(hint.Name.Split('.')[0]))
            .CountBy(hint => $"{hint.Name}={hint.Text}", StringComparer.Ordinal)
            .OrderByDescending(word => word.Value).ThenBy(word => word.Key, StringComparer.Ordinal).Take(MostWords).Select(word => new UnusedWord(word.Key, word.Value)),
    ];
}
