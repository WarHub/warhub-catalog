using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>
/// How often each clause agrees with somebody who does not need it: about a category with the other sources that state one,
/// about a role with the paint catalog. Hardly anybody states that a box holds miniatures, so there the figure says nothing.
/// </summary>
public static class Measure
{
    private const int MostExamples = 4;

    private sealed record Statement(string Who, string Value);

    /// <summary>One clause: what others say of the products it answers for, and how many of these have no value yet.</summary>
    private sealed class Score
    {
        public int Open { get; set; }
        public List<(string Product, string Value)> Others { get; } = [];
    }

    /// <param name="question">The category or the role.</param>
    /// <param name="products">As they were published last, so that a new clause shows what it would fill.</param>
    public static string Report(Question question, IReadOnlyList<Product> products, IReadOnlyList<Entity> entities, Taxonomy taxonomy, PaintIndex paints)
    {
        var scores = new Dictionary<(string Who, string Clause, string Says), Score>();
        var control = new List<Statement>();
        foreach (var (product, rows) in products.Join(entities, product => product.Id, entity => entity.Id, (product, entity) => (product, entity.Members), StringComparer.Ordinal))
        {
            var stated = question == Question.Category ? StatedCategories(rows) : RoleOfPaint(product, paints);
            control.AddRange(stated);
            var isOpen = (question == Question.Category ? product.CategoryBasis : product.RoleBasis) == Basis.Unknown;
            foreach (var clause in Given(question, product, rows, taxonomy))
            {
                if (!scores.TryGetValue(clause, out var score)) scores.Add(clause, score = new());
                if (isOpen) score.Open++;
                score.Others.AddRange(stated.Where(other => other.Who != clause.Who).Select(other => (product.Id, other.Value)));
            }
        }

        List<string> lines =
        [
            $"{control.Count} statements to compare with: {Counts(control.Select(statement => statement.Value))}", "",
            $"{"who",-20} {"open",5} {"others",6} {"agree",6}  clause -> says; what others say instead",
        ];
        var sorted = scores.OrderByDescending(row => row.Value.Others.Count).ThenByDescending(row => row.Value.Open)
            .ThenBy(row => row.Key.Who, StringComparer.Ordinal).ThenBy(row => row.Key.Clause, StringComparer.Ordinal).ThenBy(row => row.Key.Says, StringComparer.Ordinal);
        foreach (var ((who, clause, says), score) in sorted)
        {
            var against = score.Others.Where(other => other.Value != says).ToList();
            var agree = score.Others.Count == 0 ? "-" : $"{100 * (score.Others.Count - against.Count) / score.Others.Count}%";
            lines.Add($"{who,-20} {score.Open,5} {score.Others.Count,6} {agree,6}  {clause} -> {says}{(against.Count == 0 ? "" : $"; {Counts(against.Select(other => other.Value))}")}");
            foreach (var (product, value) in against.Take(MostExamples)) lines.Add($"{"",42}{product}: {value}");
        }
        return string.Join('\n', lines) + "\n";
    }

    /// <summary>
    /// The clauses that answer for the product, by the rules of <see cref="Categorize"/>: the first of each table, unless it is
    /// silenced. The words of the name are asked of every product, because where only they decide, hardly anybody else states anything.
    /// </summary>
    private static IEnumerable<(string Who, string Clause, string Says)> Given(Question question, Product product, IReadOnlyList<Listing> rows, Taxonomy taxonomy)
    {
        var answers = TableReading.Of(rows, taxonomy).Append(TableReading.Of(product, taxonomy)).Select(table => table?.First(question)).OfType<Answer>()
            .Select(answer => (answer.Who, answer.Clause.ToString(), Value(answer.Clause.Category, answer.Clause.Role)));
        if (Kinds.InName(product, question, taxonomy.Lexicon) is { } word) answers = answers.Append(("lexicon", $"name~{word.NameMatches}", Value(word.Category, word.Role)));
        return answers.Distinct();

        string Value(string? category, Role? role) => question == Question.Category ? category! : Json.WordOf(role!.Value);
    }

    private static List<Statement> StatedCategories(IReadOnlyList<Listing> rows) =>
    [
        .. rows.Select(row => (row.Source.Id, Category: Statements.HintOf(row, "category").Text)).Where(row => row.Category is not null)
            .Select(row => new Statement(row.Id, row.Category!)).Distinct(),
    ];

    private static List<Statement> RoleOfPaint(Product product, PaintIndex paints) =>
        Kinds.PaintsOn(product, paints).LastOrDefault() is { } paint ? [new("paint catalog", Json.WordOf(paint.Role))] : [];

    private static string Counts(IEnumerable<string> values) => string.Join(", ",
        values.CountBy(value => value, StringComparer.Ordinal).OrderByDescending(value => value.Value).ThenBy(value => value.Key, StringComparer.Ordinal).Select(value => $"{value.Key} {value.Value}"));
}
