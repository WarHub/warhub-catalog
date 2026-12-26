using WarHub.Catalog.Core;
using static WarHub.Catalog.Products.Tests.Bench;

namespace WarHub.Catalog.Products.Tests;

/// <summary>What a product is: category, packaging, role and size.</summary>
public class KindTests
{
    private const string Barcode = "4006381333931";

    /// <summary>Every shop has a table that takes the category, the packaging and the role from the hints of these names.</summary>
    private static readonly string[] Shops = [.. new[] { "maker", "shop", "shop2", "shop3" }.Select(source => $$"""
        source: {{source}}
        clauses:
          - {hintEquals: {shelf: new}, packaging: bundle}
          - {hintEquals: {shelf: tray}, packaging: set}
          - {hintEquals: {is: book}, category: book}
          - {hintEquals: {is: terrain}, category: terrain}
          - {hintEquals: {is: paint}, category: paint}
          - {hintEquals: {is: set}, category: paint-set}
          - {hintEquals: {for: painting}, role: colour}
          - {hintEquals: {for: brushing}, role: tool}
        """)];

    [Fact]
    public void The_category_comes_from_a_shelf_else_from_the_maker_else_from_a_paint_else_from_the_name()
    {
        var all = new Bench
        {
            Tables = [.. Shops, "manufacturer: iron\nclauses: [{codeMatches: ^7, category: terrain}, {nameMatches: ^ruin, category: terrain}]"],
            Lexicon = "[{nameMatches: brush, role: tool, measured: x}, {nameMatches: ^box, category: miniatures, measured: x}, {nameMatches: box, category: book, measured: x}]",
            Paints = [Paint(Barcode, Role.Colour)],
            Rows = [Row("shop", "{is: paint}")],
        };
        var found = Found with { ProductCode = "7", Ean = Barcode };
        void Is(string? category, Basis basis, Decided decided) => Assert.Equal((category, basis), (decided.Product.Category, decided.Product.CategoryBasis));

        Is("paint", Basis.Mapped, all.Decide(found));
        all.Rows.Clear();
        Is("terrain", Basis.Code, all.Decide(found));
        Is("terrain", Basis.Code, all.Decide(found with { ProductCode = null, Sku = "7" }));
        Is("terrain", Basis.Code, all.Decide(found with { ProductCode = null, Name = "Ruin" }));
        Is("paint", Basis.PaintBarcode, all.Decide(found with { ProductCode = null }));
        Is("paint", Basis.PaintBarcode, all.Decide(found with { ProductCode = null, Ean = null, AdditionalEans = [Barcode] }));
        Is("miniatures", Basis.Lexicon, all.Decide(Found));
        Is(null, Basis.Unknown, all.Decide(Found with { Name = "Brush" }));
        Is("event", Basis.Stated, all.Decide(found with { Category = "event", CategoryBasis = Basis.Stated }));
        Is("event", Basis.Override, all.Decide(found with { Category = "event", CategoryBasis = Basis.Override }));
    }

    [Fact]
    public void Each_source_of_the_best_rank_has_one_vote()
    {
        var bench = new Bench { Tables = [.. Shops, "manufacturer: iron\nclauses: [{codeMatches: ^7, category: miniatures}]"], Rows = [Row("shop", "{is: book}"), Row("shop", "{is: book}", id: "2"), Row("shop2", "{is: terrain}")] };
        var tie = bench.Decide();
        Assert.Null(tie.Product.Category);
        Assert.Equal(["category-disagreement: retailer: shop2=terrain; shop=book; shop=book -- a tie, left to the code and name rungs"], tie.Conflicts);
        Assert.Equal("miniatures", bench.Decide(Found with { ProductCode = "7" }).Product.Category);

        bench.Rows.Add(Row("shop3", "{is: terrain}"));
        var decided = bench.Decide();
        Assert.Equal("terrain", decided.Product.Category);
        Assert.Equal(["category-disagreement: retailer: shop2=terrain; shop3=terrain; shop=book; shop=book -- decided terrain"], decided.Conflicts);
        Assert.All([Basis.Stated, Basis.Override], basis => Assert.Empty(bench.Decide(Found with { Category = "book", CategoryBasis = basis }).Conflicts));

        bench.Rows.Add(Row("maker", "{is: paint}"));
        Assert.Equal("paint", bench.Decide().Product.Category);
        Assert.Empty(bench.Decide().Conflicts);
    }

    [Fact]
    public void A_table_that_calls_a_paint_something_else_is_reported_whatever_was_decided()
    {
        var bench = new Bench { Tables = Shops, Paints = [Paint(Barcode, Role.Colour)], Rows = [Row("shop", "{is: set}")] };
        string[] conflict = ["paint-barcode-vs-taxonomy: the paint catalog publishes this barcode, but shop is=set says paint-set"];
        Assert.Equal(conflict, bench.Decide(Found with { Ean = Barcode }).Conflicts);
        Assert.Equal(conflict, bench.Decide(Found with { Ean = Barcode, Category = "paint", CategoryBasis = Basis.Override }).Conflicts);
        Assert.Equal(["paint-barcode-vs-taxonomy: the paint catalog publishes this barcode, but iron code~^7 says terrain"],
            new Bench { Tables = ["manufacturer: iron\nclauses: [{codeMatches: ^7, category: terrain}]"], Paints = bench.Paints }.Decide(Found with { Ean = Barcode, ProductCode = "7" }).Conflicts);
    }

    [Fact]
    public void A_clause_and_a_veto_are_only_about_the_questions_they_name()
    {
        var bench = new Bench
        {
            Tables = [Shops[1] + "\nnoneOf: [{nameMatches: fake, blocks: [category]}]", Shops[2]],
            Rows = [Row("shop", "{shelf: new, is: book}")],
        };
        Assert.Equal(("book", "bundle"), (bench.Decide().Product.Category, bench.Decide().Product.Packaging));
        bench.Rows[0] = Row("shop", "{shelf: new, is: book}", name: "Fake box");
        Assert.Equal((null, "bundle"), (bench.Decide().Product.Category, bench.Decide().Product.Packaging));
        // It is a sign of one row, and the other rows are not silenced with it.
        bench.Rows.Add(Row("shop2", "{is: terrain}", name: "Fake box"));
        Assert.Equal("terrain", bench.Decide().Product.Category);
        bench.Rows[1] = Row("shop", "{is: terrain}", id: "2");
        Assert.Equal("terrain", bench.Decide().Product.Category);
    }

    [Fact]
    public void A_table_reads_the_name_as_it_is_published_and_the_makers_code_before_the_shops_number()
    {
        var bench = new Bench
        {
            Tables = ["source: shop\nclauses: [{nameMatches: ^rules$, category: book}]", "manufacturer: iron\nclauses: [{codeMatches: ^7, category: terrain}]"],
            Rows = [Row("shop", name: "Rules - 7001") with { Name = "Rules" }],
        };
        Assert.Equal("book", bench.Decide().Product.Category);
        bench.Rows.Clear();
        Assert.Null(bench.Decide(Found with { ProductCode = "1001", Sku = "7001" }).Product.Category);
    }

    [Theory]
    [InlineData(null, "{shelf: new}", "bundle")]
    [InlineData("blister", "{shelf: new}", "blister")] // it only fills
    [InlineData(null, "{is: set}", "set")]
    [InlineData("single", "{is: set}", "set")] // the old catalog's word for "not known"
    [InlineData("bundle", "{is: set}", "bundle")]
    public void The_packaging_is_filled_and_a_paint_set_is_a_set(string? found, string hints, string packaging) =>
        Assert.Equal(packaging, new Bench { Tables = Shops, Rows = [Row("shop", hints)] }.Decide(Found with { Packaging = found }).Product.Packaging);

    [Fact]
    public void Of_several_shelves_the_most_believed_says_the_packaging_and_without_one_the_maker()
    {
        var bench = new Bench { Tables = [.. Shops, "manufacturer: iron\nclauses: [{codeMatches: ^7, packaging: blister}]"], Rows = [Row("maker", "{shelf: tray}"), Row("shop", "{shelf: new}")] };
        Assert.Equal("set", bench.Decide(Found with { ProductCode = "7" }).Product.Packaging);
        bench.Rows.Clear();
        Assert.Equal("blister", bench.Decide(Found with { ProductCode = "7" }).Product.Packaging);
    }

    [Fact]
    public void The_role_comes_from_a_table_else_from_the_paint_else_from_the_name()
    {
        var bench = new Bench
        {
            Tables = [.. Shops, "manufacturer: iron\nclauses: [{codeMatches: ^7, role: primer}]"],
            Lexicon = "[{nameMatches: box, role: medium, measured: x}]",
            Paints = [Paint(Barcode, Role.Varnish)],
            Rows = [Row("shop", "{for: painting}")],
        };
        var paint = Found with { ProductCode = "7", Ean = Barcode, Category = "paint", CategoryBasis = Basis.Stated };
        void Is(Role? role, Basis? basis, Product found) => Assert.Equal((role, basis), (bench.Decide(found).Product.Role, bench.Decide(found).Product.RoleBasis));

        Is(Role.Colour, Basis.Mapped, paint);
        Assert.Equal(["role-disagreement: the paint archive says varnish, but shop for=painting says colour"], bench.Decide(paint).Conflicts);
        Assert.Empty(bench.Decide(paint with { Category = null, CategoryBasis = Basis.Unknown }).Conflicts); // only for what came as a paint
        foreach (var basis in (Basis[])[Basis.Stated, Basis.Override])
        {
            Is(Role.Texture, basis, paint with { Role = Role.Texture, RoleBasis = basis });
            Assert.Empty(bench.Decide(paint with { Role = Role.Texture, RoleBasis = basis }).Conflicts);
        }
        bench.Rows[0] = Row("shop", "{shelf: tray}"); // the packaging is decided first, and a set has no role
        Is(null, null, paint);
        bench.Rows.Clear();
        Is(Role.Primer, Basis.Code, paint);
        Is(Role.Varnish, Basis.PaintArchive, paint with { ProductCode = null });
        Is(Role.Medium, Basis.Lexicon, paint with { ProductCode = null, Ean = null });
        Is(null, Basis.Unknown, paint with { ProductCode = null, Ean = null, Name = "Red" });
        Is(null, null, paint with { Packaging = "set" });
        Is(null, null, paint with { Packaging = "old-box" }); // an old word for a set
        Is(null, null, paint with { Category = "book" });
    }

    [Theory]
    [InlineData("paint", "applicator tool")]
    [InlineData("hobby-auxiliary", "colour primer varnish medium cleaner texture pigment")]
    public void A_role_of_the_other_category_is_written_and_reported(string category, string roles)
    {
        var found = Found with { Category = category, CategoryBasis = Basis.Stated };
        var said = Enum.GetValues<Role>().SelectMany(role => new Bench().Decide(found with { Role = role, RoleBasis = Basis.Stated }).Conflicts);
        Assert.Equal(string.Join('\n', roles.Split(' ').Select(role => $"role-category-mismatch: {category} with role {role} (stated)")), string.Join('\n', said));
        var decided = new Bench { Tables = Shops, Rows = [Row("shop", category == "paint" ? "{for: brushing}" : "{for: painting}")] }.Decide(found);
        Assert.Equal(Basis.Mapped, decided.Product.RoleBasis);
        Assert.Single(decided.Conflicts);
    }

    [Fact]
    public void The_paint_on_the_barcode_knows_the_size_better_than_the_shops()
    {
        var bench = new Bench { Paints = [Paint(Barcode, Role.Colour, volume: 18), Paint("96385074", Role.Colour)], Rows = [Row("shop", name: "Red 17ml")] };
        var paint = Found with { Category = "paint", CategoryBasis = Basis.Stated };
        Assert.Equal(18, bench.Decide(paint with { Ean = Barcode }).Product.VolumeMl);
        Assert.Equal(17, bench.Decide(paint with { Ean = "96385074" }).Product.VolumeMl);
        Assert.All(["single", "multipack"], packaging => Assert.Equal(17, bench.Decide(paint with { Packaging = packaging }).Product.VolumeMl));
        Assert.Equal(17, bench.Decide(paint with { Category = "hobby-auxiliary" }).Product.VolumeMl);
        Assert.Equal(5, bench.Decide(paint with { Ean = Barcode, VolumeMl = 5 }).Product.VolumeMl);
        Assert.Null(bench.Decide(paint with { Packaging = "set" }).Product.VolumeMl);
        Assert.Null(bench.Decide(paint with { Category = "miniatures" }).Product.VolumeMl);
        Assert.Null(bench.Decide(paint with { WeightG = 40 }).Product.VolumeMl);
        bench.Paints[0] = bench.Paints[0] with { Details = bench.Paints[0].Details with { VolumeMl = null, WeightG = 35 } };
        Assert.Equal((null, 35), (bench.Decide(paint with { Ean = Barcode }).Product.VolumeMl, bench.Decide(paint with { Ean = Barcode }).Product.WeightG));
    }

    [Fact]
    public void Of_the_paints_on_the_first_barcode_that_has_any_the_last_one_speaks()
    {
        var bench = new Bench { Paints = [Paint(Barcode, Role.Colour, volume: 17), Paint(Barcode, Role.Varnish, volume: 18), Paint(Barcode, Role.Primer), Paint("96385074", Role.Texture, volume: 40)] };
        var product = bench.Decide(Found with { Ean = "12345670", AdditionalEans = [Barcode, "96385074"] }).Product;
        Assert.Equal((Role.Primer, 18), (product.Role, product.VolumeMl)); // the last that has a size
    }

    [Theory]
    [InlineData("Rust Basecoat 150 ml", 150, null)]
    [InlineData("Matt Black (500ML)", 500, null)]
    [InlineData("Medium 60ml, 60 ml", 60, null)]
    [InlineData("Large Pot 30ml-40ml", null, null)] // two figures are a range
    [InlineData("Gloss Varnish 0ml", null, null)]
    [InlineData("Thinner 1.500 ml", null, null)]
    [InlineData("Thinner 1,500 ml", null, null)]
    [InlineData("Marker F20ml", null, null)]
    [InlineData("Panzer 1ml1", null, null)]
    [InlineData("Fine Grit – 400g", null, 400)]
    [InlineData("Glue (30 GR)", null, 30)]
    [InlineData("Glue [30 grams]", null, 30)]
    [InlineData("Glue 0g", null, null)]
    [InlineData("Glue F30g", null, null)]
    [InlineData("Bf 109G", null, null)] // an aeroplane
    [InlineData("Bf 109g Ace", null, null)]
    [InlineData("RAL 6007 Grün", null, null)]
    [InlineData("Paper (60gr)", null, null)] // how heavy it is
    [InlineData("30 sheets (60gr)", null, null)]
    [InlineData("Static Grass – Moss Mix 275ml", 275, null)] // no count, though a word ends in x
    [InlineData("Mark 3 Xtreme 17ml", 17, null)]
    [InlineData("Decalfix 28ml Bottle", 28, null)] // one bottle is what is sold
    public void A_title_gives_the_size_of_one_pot(string title, int? volume, int? weight)
    {
        var product = Sold(title, "Box").Product;
        Assert.Equal((volume, weight), (product.VolumeMl, product.WeightG));
    }

    [Theory]
    [InlineData("Colours {0} 9ml", "6 x", "6x of", "x6", "18 colors", "3 paints", "2 tubes", "1 bottle", "2 units", "6 pieces", "6 pcs", "set", "pack")] // how many pots there are
    [InlineData("Paint {0} 18ml", "Rack", "Organizer", "Pipettes", "Dispenser", "Empty", "Bottles", "Jars", "Pots", "Cup", "Syringe", "Holder", "Stand", "Case", "Display", "Capacity")] // what fits in it
    public void A_title_that_counts_pots_or_holds_them_gives_no_size(string title, params string[] words) =>
        Assert.All(words, word => Assert.Null(Sold(title.Replace("{0}", word, StringComparison.Ordinal)).Product.VolumeMl));

    [Fact]
    public void Titles_that_disagree_give_no_size_and_one_that_counts_or_holds_silences_the_others()
    {
        Assert.Equal(["size-disagreement: Glue 150ml | Spray 200 ml"], Sold("Spray 200 ml", "Glue 150ml", "Spray 200 ml").Conflicts);
        Assert.Null(Sold("Spray 200 ml", "Glue 150ml").Product.VolumeMl);
        Assert.Single(Sold("Glue 30g", "Glue 40g").Conflicts);
        Assert.Null(Sold("Wall display for 60 ml", "Wall mount 60 ml").Product.VolumeMl);
        Assert.Null(Sold("Colours 6 x 9ml", "Colours 9ml").Product.VolumeMl);
        Assert.Equal((40, 30), (Sold("Glue 40ml", "Glue 30g").Product.VolumeMl, Sold("Glue 40ml", "Glue 30g").Product.WeightG));
    }

    /// <summary>A paint that a shop sells under these titles.</summary>
    private static Decided Sold(params string[] titles) =>
        new Bench { Rows = [.. titles.Select((title, number) => Row("shop", name: title, id: $"{number}"))] }.Decide(Found with { Category = "paint", CategoryBasis = Basis.Stated });
}
