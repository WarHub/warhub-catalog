using WarHub.Catalog.Core;
using static WarHub.Catalog.Products.Tests.Bench;

namespace WarHub.Catalog.Products.Tests;

/// <summary>What people read about the catalog: the report beside the products, the coverage, and the measuring of the tables.</summary>
public class ReportTests
{
    private const string Barcode = "4006381333931";

    [Fact]
    public void A_clause_that_never_answers_first_is_dead()
    {
        var bench = new Bench
        {
            Tables =
            [
                """
                source: shop
                noneOf: [{hintEquals: {is: terrain}, blocks: [category]}]
                clauses:
                  - {hintEquals: {is: book}, category: book}
                  - {nameMatches: ^box, category: miniatures}
                  - {nameMatches: box$, category: book}
                  - {hintEquals: {also: book}, category: book}
                  - {hintEquals: {also: book}, packaging: blister, category: book}
                  - {hintEquals: {is: dice}, generic: true}
                  - {hintEquals: {is: cards}, generic: true}
                  - {hintEquals: {is: cards}, packaging: blister}
                """,
                "manufacturer: iron\nclauses: [{codeMatches: ^7, category: terrain}, {codeMatches: ^8, category: terrain}, {nameMatches: ^box, generic: true}]",
            ],
            Rows = [Row("shop", "{is: terrain, also: book}"), Row("shop", "{is: dice}", name: "Dice", id: "2")],
        };
        // A silenced clause was the first all the same, and one behind another never is. The last of a maker's clauses is listed
        // though it decides. Two with one sign live together and are listed each.
        string[] dead = ["iron code~^8", "iron name~^box", "shop is=book", "shop is=cards", "shop is=cards", "shop name~box$"];
        Assert.Equal(dead, bench.Run(Found with { ProductCode = "7" }).Report.DeadClauses);
        // The rows of a product that people struck out are asked as well.
        var struckOut = Categorize.Apply([], [new(Found.Id, bench.Rows)], bench.Taxonomy, new([]), Read<ProductOverrides>("{retract: [iron/1], products: {}}"));
        Assert.Equal(["iron code~^7", .. dead], struckOut.Report.DeadClauses);
    }

    [Fact]
    public void Words_of_a_source_are_listed_while_a_product_has_no_category()
    {
        var many = string.Join(", ", Enumerable.Range(10, 50).Reverse().Select(number => $"t{number}"));
        var bench = new Bench
        {
            Rows =
            [
                Row("shop", $"{{tags: [{many}], new: true, status: current, shelf: {{lvl1: [b, a]}}, size: 3, note: ''}}"),
                Row("shop", "{tags: [t59], shelf: {lvl1: [b]}}", id: "2"), Row("maker", "{status: current}"),
            ],
        };
        var words = Assert.Single(bench.Run(Found).Report.Unmapped); // a status is no shelf, so the maker has none
        Assert.Equal(("shop", 40), (words.Key, words.Value.Count));
        Assert.Equal([new("shelf.lvl1=b", 2), new("tags=t59", 2), new("new=True", 1), new("shelf.lvl1=a", 1), new("size=3", 1), new("tags=t10", 1)], words.Value.Take(6));
        Assert.Empty(bench.Run(Found with { Category = "book", CategoryBasis = Basis.Stated }).Report.Unmapped);
    }

    [Fact]
    public void The_summary_counts_by_what_the_values_rest_on()
    {
        var summary = new Bench { Lexicon = "[{nameMatches: box, category: paint, measured: x}]" }.Run(Found).Report.Summary;
        Assert.Equal((1, 0, 1), (summary.Products, summary.Undecided, summary.DecidedThisRun));
        Assert.Equal(("lexicon", 1), (summary.ByBasis.Single().Key, summary.ByBasis.Single().Value));
        Assert.Equal(("not-applicable", "unknown"), (summary.GameSystemsByBasis.Single().Key, summary.RolesByBasis.Single().Key));
        var stated = new Bench().Run(Found with { Category = "book", CategoryBasis = Basis.Stated, GameSystems = ["arena"], GameSystemsBasis = Basis.Stated }).Report.Summary;
        Assert.Equal((0, 0, "none"), (stated.Undecided, stated.DecidedThisRun, stated.RolesByBasis.Single().Key));
        Assert.Equal(("stated", "derived"), (stated.GameSystemsByBasis.Single().Key, stated.SettingsByBasis.Single().Key));
        Assert.Equal(1, new Bench().Run(Found).Report.Summary.Undecided);
    }

    [Fact]
    public void Disagreements_stand_in_the_order_of_their_letters()
    {
        var bench = new Bench
        {
            Tables = [.. new[] { "shop", "shop2" }.Select(shop => $"source: {shop}\nclauses: [{{nameMatches: box, category: book, gameSystems: [arena]}}]"), "source: shop3\nclauses: [{nameMatches: box, category: terrain}]"],
            Rows = [Row("shop"), Row("shop2"), Row("shop3")],
            Paints = [Paint(Barcode, Role.Colour)],
        };
        Product[] products = [.. new[] { "iron/2", "iron/1" }.Select(id => Found with { Id = id, Ean = Barcode, GameSystems = ["duel"], GameSystemsBasis = Basis.Stated })];
        var report = Categorize.Apply(products, [.. products.Select(product => new Entity(product.Id, bench.Rows))], bench.Taxonomy, new(bench.Paints), Read<ProductOverrides>("{retract: [], products: {}}")).Report;
        string[] types = ["category-disagreement", "gameSystem-disagreement", "paint-barcode-vs-taxonomy"];
        Assert.Equal([.. types.Select(type => $"iron/1 {type}"), .. types.Select(type => $"iron/2 {type}")], report.Conflicts.Select(conflict => $"{conflict.Entity} {conflict.Type}").ToList());
    }

    [Fact]
    public void The_coverage_counts_barcodes()
    {
        Product[] products =
        [
            Found with { Ean = Barcode, EanConfidence = EanConfidence.Confirmed, Category = "book", CategoryBasis = Basis.Mapped },
            Found with { Id = "iron/2", Ean = "96385074", EanConfidence = EanConfidence.Provisional, SupersededBy = "iron/1" }, Found with { Id = "iron/3" },
            Found with { Id = "clay/1", Category = "book", CategoryBasis = Basis.Stated }, Found with { Id = "clay/2", Category = "accessory", CategoryBasis = Basis.Stated },
        ];
        var shared = Paint(Barcode, Role.Colour);
        BrandFile[] brands = [Brand("red", shared, Paint("96385074", Role.Colour) with { AdditionalEans = ["40170725"] }), Brand("blue", shared)];
        var report = Coverage.Report(products, brands, new Dictionary<string, IReadOnlyList<Observation>>(StringComparer.Ordinal) { ["shop"] = [Row("shop").Stated], ["digits"] = [] });
        Assert.Contains("| clay | 2 | 2 | 0 | 0.0% | 0.0% |\n| iron | 3 | 2 | 2 | 66.7% | 33.3% |\n", report, StringComparison.Ordinal);
        Assert.Contains("| blue | 1 | 1 |\n| red | 2 | 3 |\n| **total** | 3 | **3** |\n", report, StringComparison.Ordinal);
        Assert.Contains("**2 of 5 (40.0%) rest on no evidence**", report, StringComparison.Ordinal);
        Assert.Contains("| (none) | unknown | 2 |\n| accessory | stated | 1 |\n| book | mapped | 1 |\n| book | stated | 1 |\n", report, StringComparison.Ordinal);
        Assert.EndsWith("\n- digits: 0 observations\n- shop: 1 observations\n", report, StringComparison.Ordinal);

        static BrandFile Brand(string slug, params Paint[] paints) => new() { Brand = slug, BrandSlug = slug, Source = "x", License = "x", Paints = paints };
    }

    [Fact]
    public void A_clause_is_compared_with_those_who_do_not_need_it()
    {
        // For each product: a clause about the packaging fits first, and the shop's own statement is no witness.
        var bench = new Bench
        {
            Tables =
            [
                """
                source: shop
                noneOf: [{hintEquals: {fake: yes}, blocks: [category]}]
                clauses:
                  - {hintEquals: {is: book}, packaging: blister}
                  - {hintEquals: {is: book}, category: book}
                """,
            ],
        };
        var entities = new List<Entity>();
        void Is(string category, string shop = "{is: book, category: terrain}", string? defaults = null) =>
            entities.Add(new($"iron/{entities.Count}", [Row("maker", $"{{category: {category}}}", defaults: defaults), Row("shop", shop)]));
        Is("book");
        Is("book");
        Is("miniatures");
        Is("miniatures", "{is: book, fake: yes}"); // silenced
        Is("miniatures", defaults: "{category: miniatures}"); // what a source says of all is no statement
        List<Product> products = [.. entities.Select(entity => Found with { Id = entity.Id }), Found with { Id = "iron/gone" }];

        var report = Measure.Report(Question.Category, products, entities, bench.Taxonomy, new PaintIndex([])).Split('\n');
        Assert.StartsWith("8 statements to compare with: terrain 4, book 2, miniatures 2", report[0], StringComparison.Ordinal);
        Assert.Equal("shop                     4      3    66%  is=book -> book; miniatures 1", report[3]);
        Assert.Equal("iron/2: miniatures", report[4].Trim());
        Assert.Equal(6, report.Length);
    }

    [Fact]
    public void Clauses_stand_by_how_often_they_were_compared_then_by_what_they_would_fill_then_by_their_letters()
    {
        var bench = new Bench { Tables = [.. new[] { "maker", "Shop", "Blog", "store" }.Select(source => $"source: {source}\nclauses: [{{hintEquals: {{is: book}}, category: book}}]")] };
        var filed = Found with { Category = "book", CategoryBasis = Basis.Stated };
        var report = Measure.Report(
            Question.Category, [Found, filed with { Id = "iron/2" }, filed with { Id = "iron/3" }],
            [new(Found.Id, [Row("maker", "{is: book}"), Row("Shop", "{is: book}")]), new("iron/2", [Row("Blog", "{is: book}")]), new("iron/3", [Row("maker", "{category: book}"), Row("store", "{is: book}")])],
            bench.Taxonomy, new([])).Split('\n');
        Assert.Equal(["store", "Shop", "maker", "Blog"], report[3..7].Select(line => line.Split(' ')[0]).ToList());
    }

    [Fact]
    public void A_role_is_compared_with_the_paint_on_the_barcode()
    {
        var bench = new Bench { Lexicon = "[{nameMatches: brush, category: book, measured: x}, {nameMatches: box, role: primer, measured: x}]" };
        var product = Found with { Ean = Barcode, Category = "paint", Role = Role.Primer, RoleBasis = Basis.Stated };
        // Of two paints on it the last, as where the role is decided.
        var report = Measure.Report(Question.Role, [product], [new(product.Id, [Row("shop")])], bench.Taxonomy, new([Paint(Barcode, Role.Colour), Paint(Barcode, Role.Primer)])).Split('\n');
        Assert.Equal("1 statements to compare with: primer 1", report[0]);
        Assert.Equal("lexicon                  0      1   100%  name~box -> primer", report[3]);
    }

    [Fact]
    public void All_stages_together_make_a_product_from_its_rows_the_most_believed_first()
    {
        var bench = new Bench { Tables = ["source: old\nclauses: [{hintEquals: {is: book}, category: terrain}]", "source: shop\nclauses: [{hintEquals: {is: book}, category: book}]"] };
        var made = Made(bench, "aliases: {}, supersessions: {}, rejectSupersessions: []", ("1001", Row("old", "{is: book}")), ("1001", Row("shop", "{is: book}")));
        var product = Assert.Single(made.Products);
        Assert.Equal(("iron/1001", Barcode, "book", Basis.Mapped), (product.Id, product.Ean, product.Category, product.CategoryBasis));
        Assert.Equal(1, made.Categories.Summary.Products);
        Assert.Empty(made.Proposals.Proposals);
    }

    [Fact]
    public void A_product_does_not_say_what_follows_from_its_other_fields()
    {
        var bench = new Bench { Tables = ["source: shop\nclauses: [{hintEquals: {is: war}, gameSystems: [arena]}, {hintEquals: {is: space}, settings: [future]}]"] };
        Product Made(string hints) => Assert.Single(ReportTests.Made(bench, "aliases: {}, supersessions: {}, rejectSupersessions: []", ("1001", Row("shop", hints))).Products);
        Assert.Equal((null, "arena", 0, null), (Made("{is: war, packaging: single}").Packaging, Made("{is: war}").GameSystems[0], Made("{is: war}").Settings.Count, Made("{is: war}").SettingsBasis));
        Assert.Equal(("box", "future", Basis.Mapped), (Made("{is: space, packaging: box}").Packaging, Made("{is: space}").Settings[0], Made("{is: space}").SettingsBasis));
        Assert.Null(Made("{}").SettingsBasis);
    }

    private const string Register = "{supersedes: [{productCode: '1001', ean: null, ssc: null, changedOn: null}]}";

    [Fact]
    public void What_a_register_says_of_two_products_links_them_unless_people_say_otherwise()
    {
        string[] Links(string supersessions, out string bucket, string rejected = "")
        {
            var made = Made(new Bench(), $"aliases: {{}}, supersessions: {supersessions}, rejectSupersessions: [{rejected}]", ("1001", Row("shop")), ("1002", Row("maker", Register)));
            bucket = Assert.Single(made.Proposals.Proposals).Bucket;
            return [.. made.Products.Select(product => $"{product.ProductCode} > {product.SupersededBy ?? "none"} < {string.Join(' ', product.Supersedes)}")];
        }
        Assert.Equal(["1001 > iron/1002 < ", "1002 > none < iron/1001"], Links("{}", out var bucket));
        Assert.Equal("taken", bucket);
        Assert.Equal(["1001 > none < iron/1002", "1002 > iron/1001 < "], Links("{iron/1002: iron/1001}", out bucket)); // the register has it the wrong way round
        Assert.Equal("contradicts-declared", bucket);
        Assert.Equal(["1001 > none < ", "1002 > none < "], Links("{}", out bucket, "iron/1001")); // the two do not hold the same
        Assert.Equal("rejected", bucket);
    }

    [Fact]
    public void A_link_that_people_declared_under_an_old_id_counts()
    {
        var made = Made(new Bench(), "aliases: {iron/1000: iron/1001}, supersessions: {iron/1000: iron/gone}, rejectSupersessions: []", ("1001", Row("shop")), ("1002", Row("maker", Register)));
        Assert.Equal("retired-already-declared", Assert.Single(made.Proposals.Proposals).Bucket);
    }

    /// <summary>What becomes of a row of each source, sold under this number. The first number has the barcode.</summary>
    private static ProductResult Made(Bench bench, string decisions, params (string Sku, Listing Row)[] rows) => ProductBuild.Run(new()
    {
        Evidence = rows.ToDictionary(row => row.Row.Source.Id, IReadOnlyList<Observation> (row) => [row.Row.Stated with { Sku = row.Sku, Ean = row.Sku == rows[0].Sku ? Barcode : null, Manufacturer = "iron" }], StringComparer.Ordinal),
        Sources = rows.ToDictionary(row => row.Row.Source.Id, row => row.Row.Source, StringComparer.Ordinal),
        Decisions = new(
            Read<Matches>($"{{{decisions}, joins: {{}}, bundles: {{}}, reassignCodes: {{}}, reassignManufacturer: {{}}, rejectEans: {{}}, rejectEansByCode: {{}}, preferEans: {{}}, rejectCodes: [], codeAliases: {{}}}}"),
            Read<ProductOverrides>("{retract: [], products: {}}"), new Dictionary<string, IReadOnlyList<BoxItem>>(StringComparer.Ordinal), Read<RetainedEans>("{retained: {}}"), new Dictionary<string, Classification>(StringComparer.Ordinal), bench.Taxonomy),
        Paints = new([]),
    });
}
