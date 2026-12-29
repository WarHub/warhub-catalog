using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>All that the product catalog is made from.</summary>
public sealed record ProductInputs
{
    /// <summary>By source, its rows.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<Observation>> Evidence { get; init; }
    public required IReadOnlyDictionary<string, Source> Sources { get; init; }
    public required Decisions Decisions { get; init; }
    /// <summary>The paint catalog as it was last written: a product with a paint's barcode is that paint.</summary>
    public required PaintIndex Paints { get; init; }

    public static ProductInputs Of(DataFolder data)
    {
        // The two that take longest are read beside the rest.
        var (evidence, paints) = (Task.Run(() => data.AllEvidence), Task.Run(() => new PaintIndex([.. data.Brands.SelectMany(brand => brand.Paints)])));
        return new()
        {
            Sources = data.Sources,
            Decisions = new(data.Matches, data.ProductOverrides, data.SetContents, data.RetainedEans, data.Classifications, data.Taxonomy),
            Evidence = evidence.GetAwaiter().GetResult(),
            Paints = paints.GetAwaiter().GetResult(),
        };
    }
}

/// <param name="Products">By id.</param>
/// <param name="Review">What the join and the records left to people.</param>
/// <param name="Categories">What is known of categories and games, and what is not.</param>
/// <param name="Proposals">Who took whose place, by the registers of changed codes.</param>
public sealed record ProductResult(IReadOnlyList<Product> Products, Review Review, CategorizeReport Categories, ProposalsFile Proposals);

/// <summary>Makes the product catalog from everything the sources said and people decided.</summary>
public static class ProductBuild
{
    public static ProductResult Run(ProductInputs inputs)
    {
        // The registers speak of codes, and which products have them is known only when the products are made.
        var made = Make(inputs);
        if (made.Proposals.Taken.Count == 0) return made;
        var matches = inputs.Decisions.Matches;
        var links = matches.Supersessions.Concat(made.Proposals.Taken).ToDictionary(StringComparer.Ordinal);
        return Make(inputs with { Decisions = inputs.Decisions with { Matches = matches with { Supersessions = links } } }) with { Proposals = made.Proposals };
    }

    private static ProductResult Make(ProductInputs inputs)
    {
        var decisions = inputs.Decisions;
        var review = new Review();
        var (listings, joined) = JoinRows(inputs, review);
        var records = ProductRecords.Fill(joined, decisions, review);
        var (products, categories) = Categorize.Apply(records, joined.Entities, decisions.Taxonomy, inputs.Paints, decisions.Overrides);
        products = BoxFacts.AddTo(products, joined.Entities, decisions.Taxonomy, decisions.Overrides);
        var proposals = Proposals.Of(products, listings, decisions.Matches.Current(decisions.Matches.Supersessions), decisions.Taxonomy.Codes);
        return new([.. products.Select(product => WithoutWhatFollows(product, decisions.Taxonomy))], review, categories, proposals);
    }

    /// <summary>A file says nothing twice: the settings of a game are in the taxonomy, and what is no set or pack is a single thing.</summary>
    private static Product WithoutWhatFollows(Product product, Taxonomy taxonomy)
    {
        if (product.SettingsBasis is Basis.Derived or Basis.NotApplicable or Basis.Unknown && product.Settings.SequenceEqual(taxonomy.SettingsOf(product.GameSystems), StringComparer.Ordinal))
            product = product with { Settings = [], SettingsBasis = null };
        return product.Packaging == "single" ? product with { Packaging = null } : product;
    }

    /// <summary>Which rows are about which product, without its record.</summary>
    public static (IReadOnlyList<Listing> Listings, JoinResult Joined) JoinRows(ProductInputs inputs, Review review)
    {
        var (matches, taxonomy) = (inputs.Decisions.Matches, inputs.Decisions.Taxonomy);
        var listings = Listings.Of(inputs.Evidence, inputs.Sources, matches, taxonomy, review);
        return (listings, Join.Run(listings, matches, taxonomy, review));
    }
}
