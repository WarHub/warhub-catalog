using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>One answer about a product: the clause that gives it, and whose table it stands in.</summary>
internal sealed record Answer(string Who, SourceKind Rank, Basis Basis, Clause Clause)
{
    public override string ToString() => $"{Who} {Clause}";
}

/// <summary>What one rule table says of one row, or a maker's table of one product.</summary>
internal sealed class TableReading
{
    private readonly SourceKind rank;
    private readonly HashSet<Question> silenced;

    /// <param name="product">Null: the table is a source's, and is asked about a row.</param>
    private TableReading(RuleTable table, SourceKind rank, string name, string? code, Hints hints, Product? product)
    {
        (Table, this.rank) = (table, rank);
        Fitting = [.. table.Clauses.Where(Fits)];
        silenced = [.. table.NoneOf.Where(Fits).SelectMany(clause => clause.Blocks)];

        bool Fits(Clause clause) => clause.Matches(name, code, hints) && (product is null || clause.IsInTime(product));
    }

    /// <summary>What the sources say in their own words, for each row whose source has a table.</summary>
    public static IReadOnlyList<TableReading> Of(IReadOnlyList<Listing> rows, Taxonomy taxonomy) =>
    [
        .. rows.Select(row => taxonomy.TableOf(row.Source.Id) is { } table ? new TableReading(table, row.Speaker, row.Name, code: null, row.Stated.Hints, product: null) : null).OfType<TableReading>(),
    ];

    /// <summary>What the maker says by the code and the name, if it has a table.</summary>
    public static TableReading? Of(Product product, Taxonomy taxonomy) =>
        taxonomy.TableOf(product.Manufacturer) is { } table ? new(table, SourceKind.Manufacturer, product.Name, product.ProductCode ?? product.Sku, new(), product) : null;

    public RuleTable Table { get; }

    /// <summary>The clauses whose sign was found, in the order of the file.</summary>
    public IReadOnlyList<Clause> Fitting { get; }

    /// <summary>It is for no game and no setting, whatever else the shelf is called: dice stand under the names of all games.</summary>
    public bool IsGeneric => Fitting.Any(clause => clause.Generic);

    public bool IsSilenced(Question question) => silenced.Contains(question);

    /// <summary>Of several, the first counts. A clause about something else before it takes nothing away.</summary>
    public Answer? First(Question question) => All(question).FirstOrDefault();

    public IEnumerable<Answer> All(Question question) => IsSilenced(question) ? [] : Fitting.Where(clause => Settles(clause, question)).Select(Given);

    public static bool Settles(Clause clause, Question question) => question switch
    {
        Question.Category => clause.Category is not null,
        Question.Packaging => clause.Packaging is not null,
        Question.Role => clause.Role is not null,
        Question.Faction => clause.Faction is not null,
        Question.GameSystems => clause.GameSystems.Count > 0,
        Question.Settings => clause.Settings.Count > 0,
        _ => throw new ArgumentOutOfRangeException(nameof(question)),
    };

    private Answer Given(Clause clause) => new(Table.About, rank, Table.Source is null ? Basis.Code : Basis.Mapped, clause);
}

/// <summary>A product, the rows about it, and what the tables say of them.</summary>
internal sealed class Subject(Product found, IReadOnlyList<Listing> rows, IReadOnlyList<TableReading> sourceTables, TableReading? makersTable)
{
    /// <summary>As it was before anything was decided here.</summary>
    public Product Found { get; } = found;
    /// <summary>The most believed first.</summary>
    public IReadOnlyList<Listing> Rows { get; } = rows;
    /// <summary>One for each row whose source has a table, in the order of the rows.</summary>
    public IReadOnlyList<TableReading> SourceTables { get; } = sourceTables;
    public TableReading? MakersTable { get; } = makersTable;
    /// <summary>What people should look at.</summary>
    public List<Disagreement> Disagreements { get; } = [];

    /// <summary>One answer for each row that has one.</summary>
    public IEnumerable<Answer> OfSources(Question question) => SourceTables.Select(table => table.First(question)).OfType<Answer>();

    public Answer? First(Question question) => OfSources(question).FirstOrDefault() ?? MakersTable?.First(question);

    public void Report(string type, string detail) => Disagreements.Add(new(Found.Id, type, detail));
}
