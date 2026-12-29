using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>One place we read: <c>catalog/sources/&lt;id&gt;.yaml</c>.</summary>
public sealed record Source : IJsonOnDeserialized
{
    public required string Id { get; init; }
    public required SourceKind Kind { get; init; }
    /// <summary>The name of the reader. <c>none</c>: nothing reads it, its rows are from before.</summary>
    public required string Strategy { get; init; }
    public Catalog Catalog { get; init; }
    public string? BaseUrl { get; init; }
    /// <summary>The settings of the reader, which has a record of its own for them. See <see cref="ScopeAs"/>.</summary>
    public JsonObject Scope { get; init; } = [];
    public Politeness Politeness { get; init; } = new();
    public Contract? Contract { get; init; }
    public Schedule Schedule { get; init; } = new();

    /// <summary>The site's ids of items that are never products.</summary>
    public IReadOnlyList<string> ExcludeKeys { get; init; } = [];
    public CrossoverRule? CrossoverToProducts { get; init; }
    /// <summary>What every row says that states nothing else.</summary>
    public IReadOnlyDictionary<string, string> DefaultHints { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    /// <summary>Fields that other sources know better: this one fills them only where nobody else does.</summary>
    public IReadOnlyList<string> StaleFields { get; init; } = [];
    /// <summary>The number in <c>sku</c> names the shop's page, not the maker's product.</summary>
    public bool SkuIsListingId { get; init; }
    /// <summary>A page keeps its id when the maker gives the product a new code.</summary>
    public bool IdOutlivesCode { get; init; }
    /// <summary>The shop's "manufacturer" is a shelf: rows whose code is another maker's go to that maker.</summary>
    public bool ManufacturerIsShelf { get; init; }
    /// <summary>The shop takes away what is sold out until it has it again, so a page that is missing says nothing of the product.</summary>
    public bool HidesSoldOut { get; init; }
    /// <summary>The makers this shop speaks for. For what others make it is one more retailer. Empty: all it lists is its own.</summary>
    public IReadOnlyList<string> Makes { get; init; } = [];
    /// <summary>Where the maker's shop says which of its ranges a product is in.</summary>
    public RangeRule? Range { get; init; }
    /// <summary>Patterns of what the shop adds to a product's name, at the end, or at the start with <c>^</c>.</summary>
    public IReadOnlyList<string> TitleAdds { get; init; } = [];
    /// <summary>What the shop abbreviates, and the words for it, in the order in which they are put in.</summary>
    public IReadOnlyList<NameRewrite> NameRewrite { get; init; } = [];
    /// <summary>The day of the week on which the maker's products come out. A launch on another one is only the day of the page.</summary>
    public DayOfWeek? LaunchesOn { get; init; }
    /// <summary>Days that the shop's software wrote as the launch where nobody had put one.</summary>
    public IReadOnlyList<DateOnly> NoLaunchDays { get; init; } = [];
    public bool NamesInCapitals { get; init; }
    /// <summary>The length at which the shop cuts its names off.</summary>
    public int? NamesCutAt { get; init; }
    public IReadOnlyDictionary<string, string> MakerBySku { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    public IReadOnlyDictionary<string, string> MakerByVendor { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    /// <summary>The hint that holds the maker's code, where <c>sku</c> does not.</summary>
    public string? CodeFromHint { get; init; }
    /// <summary>A pattern whose first group is the maker's code, where the shop prints it in the title and leaves <c>sku</c> empty.</summary>
    public string? CodeFromTitle { get; init; }
    public bool CodeFromImageName { get; init; }

    /// <summary>How its pages list what a box holds, if they do. These settings of the scope are the same for every reader.</summary>
    [JsonIgnore]
    public ContentsRule? Contents { get; private set; }

    /// <summary>Who is speaking in a row about a product of <paramref name="maker"/>. A maker's shop is just a shop for what others make.</summary>
    public SourceKind SpeaksAs(string? maker) =>
        Makes.Count > 0 && !Makes.Contains(maker, StringComparer.Ordinal) ? SourceKind.Retailer : Kind;

    /// <summary>Whether the row is from a shop of the product's own maker, open or archived. Whose shop an archive was only <see cref="Makes"/> says.</summary>
    public bool IsMakersOwn(string? maker) =>
        SpeaksAs(maker) == SourceKind.Manufacturer || (SpeaksAs(maker) == SourceKind.Archive && Makes.Count > 0);

    /// <summary>The scope as the reader's own record. A key that the record does not know is an error.</summary>
    public object ScopeAs(Type type)
    {
        var own = Scope.DeepClone().AsObject();
        foreach (var name in Scope.Select(entry => entry.Key).Where(IsAboutContents)) own.Remove(name);
        return Json.As(own, type, $"data/{DataFolder.SourceFile(Id)} (scope)", Json.Strict);
    }

    void IJsonOnDeserialized.OnDeserialized()
    {
        // A shop's page id says nothing about a release, and only paints need a way across.
        if (IdOutlivesCode && Kind != SourceKind.Manufacturer) throw new JsonException("idOutlivesCode needs kind: manufacturer");
        if (CrossoverToProducts is not null && Catalog != Catalog.Paints) throw new JsonException("crossoverToProducts needs catalog: paints");
        var fields = Json.Strict.GetTypeInfo(typeof(Product)).Properties.Select(property => property.Name);
        if (StaleFields.Except(fields, StringComparer.Ordinal).FirstOrDefault() is { } unknown) throw new JsonException($"staleFields: a product has no {unknown}");
        var contents = new JsonObject(Scope.Where(entry => IsAboutContents(entry.Key)).Select(entry => KeyValuePair.Create(entry.Key, entry.Value?.DeepClone())));
        if (contents.Count > 0) Contents = contents.Deserialize<ContentsRule>(Json.Strict);
        foreach (var pattern in (string?[])[Contents?.ContentsCode, Contents?.ContentsAfter, Contents?.ContentsNot, Contents?.ContentsOf, .. TitleAdds, .. MakerBySku.Keys, CodeFromTitle]) DataPattern.Check(pattern);
        foreach (var rewrite in NameRewrite) DataPattern.Check(rewrite.Match, rewrite.Replace);
    }

    private static bool IsAboutContents(string name) => name.StartsWith("contents", StringComparison.Ordinal);
}

/// <summary>A pattern in the names of a shop, in any case, and what is meant.</summary>
public sealed record NameRewrite(string Match, string Replace);

/// <summary>Which shelves of a maker's shop are its ranges.</summary>
public sealed record RangeRule
{
    /// <summary>The hint that holds the shelves.</summary>
    public required string Hint { get; init; }
    /// <summary>Shelves that say what a thing is, or that it is new or cheap.</summary>
    public IReadOnlyList<string> Not { get; init; } = [];
    /// <summary>The name of the range, where the shelf has another.</summary>
    public IReadOnlyDictionary<string, string> Names { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    /// <summary>Only the shelves in <see cref="Names"/> are ranges. Of several, the one that stands there first counts.</summary>
    public bool OnlyNamed { get; init; }

    public string? Of(Observation row)
    {
        var shelves = row.Hints[Hint].Texts;
        return OnlyNamed ? Names.Where(name => shelves.Contains(name.Key, StringComparer.Ordinal)).Select(name => name.Value).FirstOrDefault()
            : shelves.Where(shelf => shelf.Length > 0 && !Not.Contains(shelf, StringComparer.Ordinal)).Select(shelf => Names.GetValueOrDefault(shelf, shelf)).FirstOrDefault();
    }
}

public sealed record Politeness
{
    public UserAgent UaProfile { get; init; }
    /// <summary>Requests a second.</summary>
    public decimal Rps { get; init; } = 0.5m;
    public int TimeoutSeconds { get; init; } = 30;
    /// <summary>For an address that is not the shop's own and whose robots.txt is about something else. Whoever opens the site minds it.</summary>
    public bool IgnoreRobots { get; init; }
}

/// <summary>When the automation reads a source, and how many pages of its queue one run may read.</summary>
public sealed record Schedule
{
    /// <summary>The sources that one job reads. Left out: only a person has it read, by name.</summary>
    public string? Group { get; init; }
    public int? Budget { get; init; }
    /// <summary>On the weekly run, where it is another.</summary>
    public int? WeeklyBudget { get; init; }
    /// <summary>In place of a budget, where the site should not be asked for more. A person can ask for less by hand, never for more.</summary>
    public int? MaxBudget { get; init; }
    public bool WeeklyOnly { get; init; }
}

/// <summary>What a reading must bring before anything of it is stored.</summary>
public sealed record Contract
{
    public int MinCount { get; init; }
    public decimal MaxDropPct { get; init; } = 100;
    /// <summary>By the name of a field, the share of rows that must have it.</summary>
    public IReadOnlyDictionary<string, decimal> RequiredFieldRates { get; init; } = ReadOnlyDictionary<string, decimal>.Empty;
}

/// <summary>Which rows of a paint source are products: boxed sets, brushes, books.</summary>
public sealed record CrossoverRule : IJsonOnDeserialized
{
    public required string Reason { get; init; }
    /// <summary>Where the clause that matched names none.</summary>
    public required string Category { get; init; }
    public required IReadOnlyList<Clause> AnyOf { get; init; }
    public IReadOnlyList<Clause> NoneOf { get; init; } = [];
    /// <summary>
    /// The maker's own shop gives some of its boxes no number, and their names are its own. In any other shop a name alone
    /// founds no product, because each writes it differently.
    /// </summary>
    public bool WithoutCode { get; init; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Reason.Length == 0 || Category.Length == 0 || AnyOf.Count == 0) throw new JsonException("a rule needs a reason, a category and a clause");
        if (AnyOf.Concat(NoneOf).FirstOrDefault(clause => clause.DecidesMoreThanPlace) is { } clause) throw new JsonException($"{clause}: only a category and a role can be given here");
    }
}

/// <summary>How a source's pages list what a box holds. The names are those of the scope.</summary>
public sealed record ContentsRule
{
    [JsonPropertyName("contents")]
    public required ContentsStyle Style { get; init; }
    /// <summary>The pattern of a code, for <see cref="ContentsStyle.Codes"/>. For names, that of a name, where a line holds several or says more.</summary>
    public string? ContentsCode { get; init; }
    /// <summary>The line after which the list begins, on pages with other lists of short lines.</summary>
    public string? ContentsAfter { get; init; }
    /// <summary>Short lines that are no item.</summary>
    public string? ContentsNot { get; init; }
    /// <summary>The names of boxes, in a shop whose every row is a product.</summary>
    public string? ContentsOf { get; init; }
}
