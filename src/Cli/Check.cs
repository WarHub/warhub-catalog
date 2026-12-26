using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using WarHub.Catalog.Cli.DataRules;
using WarHub.Catalog.Core;
using WarHub.Catalog.Paints;
using WarHub.Catalog.Products;
using WarHub.Catalog.Publish;

namespace WarHub.Catalog.Cli;

using Rule = Func<DataFolder, IEnumerable<Problem>>;

/// <param name="Problems">What must not be merged.</param>
/// <param name="Notices">What a person may want to look at. Often nothing in the change at hand could mend it.</param>
public sealed record CheckReport(IReadOnlyList<Problem> Problems, IReadOnlyList<Problem> Notices)
{
    public void WriteTo(TextWriter console)
    {
        foreach (var notice in Notices) console.WriteLine($"notice: {notice}");
        foreach (var problem in Problems) console.WriteLine($"error: {problem}");
    }
}

/// <summary>
/// Whether the committed data obeys the rules, and is what the commands make of it. The two bots change the two catalogs in
/// pull requests of their own, so what only the other one could mend is a notice: both would wait for each other else.
/// </summary>
public static class Check
{
    /// <summary>Broken, they would mislead a reader of the catalog, or the next run.</summary>
    private static readonly Rule[] MustHold =
    [
        Words.AreKnown, SourceRules.CanBeRead, SourceRules.HaveAJob, SourceRules.HaveNoUnreadBarcodes, BarcodeRules.CanBeScanned, BarcodeRules.StandUnderTheirOwnCode, ProductRules.AreNoTestArticles,
        PaintRules.ShareNoBarcode, PaintRules.LeadOnFromRetiredIds, PaintRules.AreNotLeftBehindByARename,
    ];

    /// <summary>Broken, something that a person wrote does nothing.</summary>
    private static readonly Rule[] ShouldHold = [DecisionRules.AreAboutARow, DecisionRules.AreAskedFor, DecisionRules.AreAboutAProduct, DecisionRules.AreAboutABox];

    /// <summary>What the stages make of it, and whether readers can have it.</summary>
    private static readonly Comparison[] Comparisons =
    [
        CompareProducts, CompareRosters, CompareHarvest, CompareBrands, CompareEquivalences,
        (data, _, _) => Publisher.CheckedDocuments(PublishedCatalog.Of(PublishInputs.From(data)), new() { Version = "0", GeneratedAt = "0", Repo = "WarHub/warhub-catalog" }),
    ];

    /// <param name="today">What a paint gets that was not published yet.</param>
    public static CheckReport Run(DataFolder data, DateOnly today)
    {
        List<Findings> all =
        [
            .. MustHold.Select(rule => Ask(found => found.Problems.AddRange(rule(data)))),
            .. ShouldHold.Select(rule => Ask(found => found.Notices.AddRange(rule(data)))),
        ];
        // Side by side only now: the rules have read the products, the brands and the evidence, which take long. The rest may
        // be read by two at once.
        all.AddRange(Comparisons.AsParallel().AsOrdered().Select(compare => Ask(found => compare(data, today, found))));
        return new([.. all.SelectMany(found => found.Problems).Distinct()], [.. all.SelectMany(found => found.Notices).Distinct()]);
    }

    /// <summary>What cannot be read or built is one more finding, and hides none of the others.</summary>
    private static Findings Ask(Action<Findings> ask)
    {
        var found = new Findings([], []);
        try
        {
            ask(found);
        }
        catch (Exception error) when (DataException.In(error) is { } fault)
        {
            found.Problems.AddRange(fault.Problems);
        }
        return found;
    }

    private sealed record Findings(List<Problem> Problems, List<Problem> Notices);

    private delegate void Comparison(DataFolder data, DateOnly today, Findings found);

    private static void CompareRosters(DataFolder data, DateOnly today, Findings found) =>
        found.Problems.AddRange(Stale("products", files => files.AddRosters(GwRoster.Run(RosterInputs.From(data))), data));

    private static void CompareProducts(DataFolder data, DateOnly today, Findings found)
    {
        var made = ProductBuild.Run(ProductInputs.Of(data));
        found.Notices.AddRange(made.Review.Notices);

        var (alike, others) = PaintFacts.TakeOver(made.Products, data.Products);
        found.Problems.AddRange(Stale("products", files => files.AddProducts(made with { Products = alike }), data));
        if (others.Count > 0)
            found.Notices.Add(new($"data/{DataFolder.ProductsFolder}", null, $"{others.Count} products would get another category, role or size from the paint catalog of now, such as {others[0]}. The next `warhub products` writes them"));
        found.Notices.AddRange(Stale("products", files => files.AddCategorizeReport(made), data));
        // Both bots write them, each from the other's catalog of the day before.
        var boxes = new Review();
        found.Notices.AddRange(Behind("products", files => files.AddSetContents(Paints.BoxedSets.Run(data.Products, data.Brands, data.PaintMakers, data.SetRefs, boxes)), data));
        found.Notices.AddRange(boxes.Notices);
    }

    /// <summary>It reads shops whose evidence comes with the products, so it is a run behind after each of them.</summary>
    private static void CompareHarvest(DataFolder data, DateOnly today, Findings found) =>
        found.Notices.AddRange(Behind("paints", files => files.AddHarvest(PaintHarvest.Run(HarvestInputs.Of(data))), data));

    /// <summary>A brand that has a roster is a run behind it, like the harvest. While it is, its decisions may name what only the other one has.</summary>
    private static void CompareBrands(DataFolder data, DateOnly today, Findings found)
    {
        var review = new Review();
        var made = PaintBuild.Run(PaintInputs.Of(data), today, review);
        found.Notices.AddRange(review.Notices);

        var ofRosters = made.Brands.ToLookup(brand => data.Rosters.ContainsKey(brand.BrandSlug));
        var behind = Stale("paints", files => files.AddBrands(ofRosters[true]), data).ToList();
        found.Notices.AddRange(behind);
        found.Problems.AddRange(Stale("paints", files => files.AddBrands(ofRosters[false]), data));
        foreach (var fault in made.Problems) (behind.Exists(file => file.File == fault.File) ? found.Notices : found.Problems).Add(fault);
    }

    /// <summary>They follow from the committed brands: made from others, they would be as late as those.</summary>
    private static void CompareEquivalences(DataFolder data, DateOnly today, Findings found) =>
        found.Problems.AddRange(Stale("paints", files => files.AddEquivalences(Equivalences.Run(data.Brands, data.PaintMakers), data.Brands), data));

    private static IEnumerable<Problem> Stale(string command, Action<OutputFiles> add, DataFolder data)
    {
        var files = new OutputFiles(data.Root);
        add(files);
        return files.Compare().Select(problem => problem with { Message = $"{problem.Message}. Run `warhub {command}`" });
    }

    /// <summary>One notice for all files that the other bot will write anew. After a night there may be many, and each would say the same.</summary>
    private static IEnumerable<Problem> Behind(string command, Action<OutputFiles> add, DataFolder data)
    {
        var stale = Stale(command, add, data).ToList();
        return stale.Take(1).Select(first => stale.Count == 1 ? first : first with { Message = $"{first.Message}. {stale.Count - 1} more files of its folder are behind too" });
    }

    /// <summary>For the files of a revision: a change of their format must be able to pass, so a key may be one that we no longer have, or lack.</summary>
    private static readonly JsonSerializerOptions AnyFormat = new(Core.Json.Notes)
    {
        RespectRequiredConstructorParameters = false,
        TypeInfoResolver = Core.Json.Notes.TypeInfoResolver!.WithAddedModifier(type =>
        {
            foreach (var property in type.Properties) property.IsRequired = false;
        }),
    };

    /// <summary>Which barcodes a revision published and nothing holds any more. Only the files that differ from it are read a second time.</summary>
    public static GuardReport Guard(DataFolder data, string since)
    {
        var git = new Git(data.Root);
        if (git.Commit(since) is null) throw new DataException(since, null, "there is no such commit here");
        var before = new Holdings([.. Before<ProductFile>(DataFolder.ProductsFolder).SelectMany(file => file.Products)], Before<BrandFile>(DataFolder.BrandsFolder));
        return BarcodeGuard.Compare(before, new(data.Products, data.Brands), data.WithdrawnEans);

        List<T> Before<T>(string folder) => [.. git.Before(since, folder).AsParallel().AsOrdered().Select(file => Parsed<T>($"{since}:data/{file.Path}", file.Text))];
        static T Parsed<T>(string name, string text) => Core.Json.As<T>(Yaml.Parse<JsonObject>(text, name), name, AnyFormat);
    }
}
