using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>What the rows of a product say about it, field by field: the first of them that says something, the most believed first.</summary>
internal sealed class Statements(IReadOnlyList<Listing> members)
{
    /// <summary>So many full readings in a row have to miss a page before it counts as gone.</summary>
    public const int MissesUntilGone = 3;

    // A copy repeats what its listing says. A page that was taken down loses to any other of its kind.
    private readonly IReadOnlyList<Listing> rows =
        [.. members.OrderBy(row => row.Speaker).ThenBy(row => row.GiftCopy).ThenBy(IsTakenDown).ThenBy(row => row.Stated.Key, StringComparer.Ordinal)];

    /// <summary>
    /// The rows in the order in which they may fill <paramref name="field"/>. A source that copied the field long ago comes
    /// after all others. A link should open, and show the product before a catalogue that has it; its stock should be today's,
    /// whoever says so; and what the maker called a product on an old page is its name, and not what a shop calls it.
    /// </summary>
    public IEnumerable<Listing> For(string field) => rows.OrderBy(row => row.Source.StaleFields.Contains(field, StringComparer.Ordinal))
        .ThenBy(row => field switch { "url" or "availability" => IsGone(row), "name" => row.Speaker >= SourceKind.Retailer && !row.IsAtMaker, _ => false })
        .ThenBy(row => field == "url" && row.Stated.Url?.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) == true);

    public T? First<T>(string field, Func<Listing, T?> value) => For(field).Select(value).FirstOrDefault(said => said is not null);

    public Hint Hint(string name) => For(name).Select(row => HintOf(row, name)).FirstOrDefault(hint => !hint.IsNone);

    /// <summary>What the reader fills in where the shop says nothing is no statement.</summary>
    public static Hint HintOf(Listing row, string name) =>
        row.Stated.Hints[name] is var hint && hint.Text is { } text && row.Source.DefaultHints.GetValueOrDefault(name) == text ? default : hint;

    /// <summary>The shop lists it no longer, or has taken its page down.</summary>
    public static bool IsGone(Listing row) => row.Stated.MissStreak >= MissesUntilGone || IsTakenDown(row);

    private static bool IsTakenDown(Listing row) => !row.Stated.Hints["pageGone"].IsNone;
}
