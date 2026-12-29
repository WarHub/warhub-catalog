using WarHub.Catalog.Cli.DataRules;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli.Tests;

/// <summary>Each test breaks one thing in a small catalog that is whole.</summary>
public sealed class CheckTests : IDisposable
{
    private const string Matches = "catalog/matches.yaml", Shop = "catalog/sources/shop.yaml", Rows = "evidence/products/shop/observations.jsonl";
    private const string Inventory = "evidence/products/mfr-gw-trade/inventory.yaml", PaintDecisions = "paints/overrides.yaml", Brand = "paints/brands/acme.yaml", Products = "catalog/products/iron.yaml", List = "paints/arcturus/Acme.md", Charts = "paints/swatch-sources.yaml";

    private readonly Repository repository = new();

    public CheckTests() => repository.Write(SmallCatalog.Files);

    public void Dispose() => repository.Dispose();

    [Fact]
    public void A_whole_catalog_passes_without_a_word_and_a_fault_or_a_lost_barcode_is_1()
    {
        repository.Commit("main");
        var (code, said) = repository.Warhub("check");
        Assert.Equal("0 errors, 0 notices, every barcode of HEAD is there\n", said.ReplaceLineEndings("\n"));
        Assert.Equal(0, code);

        foreach (var file in (string[])[Rows, "evidence/products/maker/observations.jsonl"]) repository.Change(file, $",\"ean\":\"{SmallCatalog.BookBarcode}\"", "");
        (code, said) = repository.Warhub("check");
        Assert.Contains("1 errors, 0 notices, every barcode of HEAD is there", said, StringComparison.Ordinal);
        Assert.Equal(1, code);
        Assert.Equal(0, repository.Warhub("products").Code);
        (code, said) = repository.Warhub("check");
        Assert.Contains($"- iron/1001 had {SmallCatalog.BookBarcode} and has none now", said, StringComparison.Ordinal);
        Assert.Contains("0 errors, 0 notices, barcodes of HEAD are gone", said, StringComparison.Ordinal);
        Assert.Equal(1, code);
    }

    [Fact]
    public void Without_a_repository_there_is_nothing_to_compare_with()
    {
        var (code, said) = repository.Warhub("check --base v1");
        Assert.Contains("git rev-parse --verify --quiet v1^{commit}: ", said, StringComparison.Ordinal);
        Assert.Equal(1, code);
    }

    [Theory]
    [InlineData(Shop, "strategy: none", "strategy: none, makes: [irom]", "data/catalog/sources/shop.yaml: there is no maker 'irom'")]
    [InlineData(Rows, "\"manufacturer\":\"iron\"", "\"manufacturer\":\"irom\"", "data/catalog/products/irom.yaml: there is no maker 'irom'")]
    [InlineData(Shop, "strategy: none", "strategy: teleport", "nothing reads a source with the strategy 'teleport'")]
    [InlineData(Shop, "strategy: none", "strategy: shopify, schedule: {group: A}, scope: {currency: gbp}", "give --budget, or a budget in its schedule")]
    [InlineData(Shop, "strategy: none", "strategy: shopify, scope: {curency: gbp}", "data/catalog/sources/shop.yaml (scope): curency: there is no such key")]
    [InlineData(Shop, "strategy: none", "strategy: woo-store-api, scope: {manufacturer: Irom, currency: gbp}", "scope.manufacturer: no maker is called 'Irom'")]
    [InlineData(Inventory, "header: [Shelf]", "header: [Shelf, New Barcode]", "Racks.xlsx: nothing reads the sheet 'One', which has the column 'New Barcode'")]
    [InlineData(Inventory, "status: unrecognised", "status: error, reason: 'unreadable workbook: no zip'", "Racks.xlsx: unreadable workbook: no zip")]
    [InlineData("catalog/taxonomy/categories.yaml", "{slug: tool,", "{slug: tools,", "the role 'tool' must stand here")]
    [InlineData("catalog/taxonomy/categories.yaml", "{slug: tool,", "{slug: tools,", "the role 'tools' must stand here")]
    [InlineData("catalog/overrides.yaml", "products: {}", "products: {iron/1001: {ean: '9900000000012'}}", "iron/1001: '9900000000012' is no barcode")]
    [InlineData(Rows, "Red Pot", "Test Product", "data/catalog/sources/shop.yaml: iron/1002 ('Test Product') looks like an article with which the shop tests itself")]
    [InlineData("paints/brands/warhammer-colour.yaml", "id: warhammer-colour/", "id: warhammer-colour/X", "an id is 'warhammer-colour/' and then a-z, 0-9 and hyphens")] // what only the release refuses
    [InlineData(Charts, "grid: {", "gird: {", "data/paints/swatch-sources.yaml")]
    [InlineData(Charts, "set: Base, ", "", "acme/chart: a chart that prints names needs a set")]
    public void An_error_names_the_file_to_mend(string file, string old, string text, string message)
    {
        repository.Change(file, old, text);
        repository.Warhub("products");
        Assert.Contains(message, string.Join('\n', Report().Problems), StringComparison.Ordinal);
    }

    [Fact]
    public void A_column_of_barcodes_is_known_in_two_languages()
    {
        repository.Change(Inventory, "One: {kind: unrecognised, state: visible, header: [Shelf]}",
            string.Join(", ", new[] { "Unit EANs", "GTIN", "条码", "箱条形码", "Barcoded" }.Select(column => $"{column}: {{kind: unrecognised, state: visible, header: [Shelf, {column}]}}")));
        Assert.Equal(["Unit EANs", "GTIN", "条码", "箱条形码"], SourceRules.HaveNoUnreadBarcodes(new DataFolder(repository.Data)).Select(problem => problem.Message.Split('\'')[1]).ToList());
    }

    [Fact]
    public void A_word_that_no_list_has_is_told_wherever_it_stands()
    {
        repository.Change(Shop, "strategy: none", "strategy: none, makes: [maker1], makerBySku: {x: maker2}, makerByVendor: {x: maker3}");
        repository.Write("catalog/sources/pots.yaml", "{id: pots, kind: retailer, strategy: none, catalog: paints, crossoverToProducts: {reason: x, category: kind1, anyOf: [{nameMatches: x, category: kind2}]}}\n");
        repository.Write("catalog/taxonomy/category-rules/maker4.yaml", "{manufacturer: maker4, reason: x, clauses: [{nameMatches: x, category: kind3, packaging: pack1, faction: army1, settings: [place1]}]}\n");
        repository.Write("catalog/taxonomy/category-rules/source1.yaml", "{source: source1, reason: x, clauses: [{nameMatches: x, category: book}]}\n");
        repository.Write("catalog/taxonomy/armies/maker5.yaml", "{manufacturer: maker5, tree: {orks: }, sources: {source2: {hint: x, separator: '>'}}, codes: {range: x, games: [{of: [game1], armies: {}}]}}\n");
        repository.Write("catalog/mappings/source3.yaml", "{gameSystem: {x: game2}, faction: {x: army2}, category: {x: kind4}}\n");
        repository.Change("catalog/taxonomy/category-lexicon.yaml", "category: book", "category: kind5");
        repository.Change("catalog/taxonomy/categories.yaml", "packaging: []", "packaging: [{slug: tin, label: Tin, status: frozen, mapsTo: pack2, definition: x}]");
        repository.Change("catalog/taxonomy/categories.yaml", "{slug: book,", "{slug: book, mapsTo: kind6,");
        repository.Write("catalog/classifications/products.yaml", "iron/1: {gameSystem: game3}\n");
        repository.Change(Matches, "reassignManufacturer: {}", "reassignManufacturer: {'shop:1': maker6}");
        repository.Change(Matches, "rejectEansByCode: {}", "rejectEansByCode: {source4: {}}");
        repository.Change("catalog/set-refs.yaml", "ranges: {}", "ranges: {maker7: []}");
        repository.Change("paints/makers/acme.yaml", "boxesOf: [iron]", "boxesOf: [maker8]");
        Assert.Equal("army1 army2 game1 game2 game3 kind1 kind2 kind3 kind4 kind5 kind6 maker1 maker2 maker3 maker4 maker5 maker6 maker7 maker8 pack1 pack2 place1 source1 source2 source3 source4",
            string.Join(' ', Words.AreKnown(new DataFolder(repository.Data)).Select(problem => problem.Message.Split('\'')[1]).Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void A_table_is_not_asked_what_a_row_of_a_paint_shop_is()
    {
        repository.Write("catalog/sources/pots.yaml", "{id: pots, kind: retailer, strategy: none, catalog: paints}\n");
        repository.Write("catalog/taxonomy/category-rules/pots.yaml", "{source: pots, reason: x, clauses: [{nameMatches: brush, category: book}, {nameMatches: orks, faction: orks}]}\n");
        var report = Report();
        Assert.StartsWith("name~brush: ", Assert.Single(report.Notices, notice => notice.File == "data/catalog/taxonomy/category-rules/pots.yaml").Message, StringComparison.Ordinal);
        Assert.Empty(report.Problems);
    }

    [Theory]
    [InlineData(Matches, "rejectCodes: []", "rejectCodes: ['shop:9']", "rejectCodes: no row has the key 'shop:9'")]
    [InlineData(Matches, "rejectSupersessions: []", "rejectSupersessions: [iron/1009]", "rejectSupersessions: there is no product iron/1009")]
    [InlineData(Matches, "joins: {}", "joins: {'shop:9': iron/1001}", "joins: no row has the key 'shop:9'")]
    [InlineData(Matches, "preferEans: {}", "preferEans: {iron/1001: '9900000000035'}", "preferEans: 9900000000035 is not the first barcode of iron/1001")]
    [InlineData("catalog/retained-eans.yaml", "retained: {}", "retained: {iron/9: ['9900000000035']}", "there is no product iron/9 to keep a barcode")]
    [InlineData(Matches, "preferEans: {}", "preferEans: {iron/9: '9900000000011'}", "is not the first barcode of iron/9")] // the old id of iron/1001
    [InlineData("catalog/withdrawn-eans.yaml", "withdrawn: {}", "withdrawn: {iron/1001: ['9900000000011']}", "iron/1001 has 9900000000011 again")]
    [InlineData("catalog/set-refs.yaml", "setRefs: {}", "setRefs: {iron/1001: {A7: A1}}", "the contents of iron/1001 do not list 'A7'")]
    [InlineData("catalog/set-refs.yaml", "ranges: {}", "ranges: {iron: [{order: [Bass]}]}", "no paint is in the range 'Bass'")]
    public void A_decision_that_decides_nothing_is_told_but_stops_nobody(string file, string old, string text, string message)
    {
        repository.Change(file, old, text);
        var report = Report();
        Assert.Contains(message, string.Join('\n', report.Notices), StringComparison.Ordinal);
        Assert.Empty(report.Problems);
    }

    [Fact]
    public void A_barcode_under_the_wrong_code_makes_one_product_of_two()
    {
        // The maker has both, each with a barcode of its own, and the shop gives the first one that of the second.
        repository.Write("evidence/products/maker/observations.jsonl", SmallCatalog.Head("maker") + SmallCatalog.Row("1", "Void Rules", "1001", SmallCatalog.BookBarcode) + SmallCatalog.Row("2", "Dark Tome", "1006", SmallCatalog.OtherBarcode));
        repository.Change(Rows, SmallCatalog.BookBarcode, SmallCatalog.OtherBarcode);
        Assert.Contains("shop:1 has the code of iron/1001 and the barcode 9900000000035, which the maker gives to iron/1006, and iron/1006 has no record because of it. Write the key under rejectEans", Errors(), StringComparison.Ordinal);
        // As one product after another they are kept apart, and both have their record.
        repository.Change(Matches, "supersessions: {}", "supersessions: {iron/1001: iron/1006}");
        Assert.Equal("", Errors());
        repository.Change(Matches, "supersessions: {iron/1001: iron/1006}", "supersessions: {}");

        repository.Change(Matches, "rejectEans: {}", "rejectEans: {'shop:1': ['9900000000035']}");
        Assert.Equal("", Errors());
        // The row stays decided when the other one has no record for another reason.
        repository.Change(Matches, "rejectCodes: []", "rejectCodes: ['maker:2']");
        Assert.Equal("", Errors());

        string Errors()
        {
            Assert.Equal(0, repository.Warhub("products").Code);
            return string.Join('\n', Report().Problems);
        }
    }

    [Fact]
    public void A_page_confirms_only_a_barcode_that_a_paint_has()
    {
        repository.Write(PaintDecisions, $"acme: {{Red|Base: {{ean: '{SmallCatalog.OtherBarcode}'}}}}\n");
        Assert.Equal(0, repository.Warhub("paints").Code);
        repository.Write("paints/confirmed-barcodes.yaml", $"- {{title: A page, url: https://a, read: 2026-12-29, barcodes: ['{SmallCatalog.OtherBarcode}', '9900000000042']}}\n");
        Assert.Equal("data/paints/confirmed-barcodes.yaml: no paint has the barcode 9900000000042", Assert.Single(Report().Problems).ToString());
    }

    [Fact]
    public void Two_paints_share_a_barcode_only_under_one_code()
    {
        repository.Write(List, repository.Read(List) + "|Blue|A2|Base|0|0|255|`#0000FF`|\n");
        repository.Write(PaintDecisions, $"acme: {{Red|Base: {{ean: '{SmallCatalog.OtherBarcode}'}}, Blue|Base: {{ean: '{SmallCatalog.OtherBarcode}'}}}}\n");
        Assert.Equal(0, repository.Warhub("paints").Code);
        Assert.Equal("data/paints/brands/acme.yaml: the barcode 9900000000035 is that of acme/blue and of acme/red", Assert.Single(Report().Problems).ToString());
        // One pot, whose colour the maker changed.
        repository.Change(Brand, "productCode: A2", "productCode: A1");
        Assert.DoesNotContain("the barcode", string.Join('\n', Report().Problems), StringComparison.Ordinal);
        repository.Write(Brand, repository.Read(Brand)!.Replace("    productCode: A1\n", "", StringComparison.Ordinal));
        Assert.Contains("the barcode", string.Join('\n', Report().Problems), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("acme: {Red|Base: {name: Rot}}\n")]
    [InlineData("acme: {Red|Base|A1: {name: Rot}}\n")]
    [InlineData("aliases: {acme: {'Base|Rot|A1|#FF0000': 'Base|Red|A1|#FF0000'}}\n")]
    public void A_renamed_paint_that_was_published_under_both_names_must_be_taken_back_under_the_old_one(string decision)
    {
        repository.Write(List, repository.Read(List) + "|Rot|A1|Base|255|0|0|`#FF0000`|\n");
        Assert.Equal(0, repository.Warhub("paints").Code);
        repository.Write(PaintDecisions, decision);
        Assert.Contains("data/paints/brands/acme.yaml: acme/red and acme/rot are one paint", string.Join('\n', Report().Problems), StringComparison.Ordinal);

        repository.Write(PaintDecisions, decision + "retract: {acme: ['Base|Red|A1|#FF0000']}\nformerIds: {acme: {acme/red: acme/rot}}\n");
        Assert.Equal(0, repository.Warhub("paints").Code);
        Assert.Empty(Report().Problems);
    }

    [Fact]
    public void A_retired_id_must_say_which_paint_it_was_or_that_it_was_none()
    {
        repository.Change(Brand, "\npaints:", "\nretiredIds: [acme/crimson, acme/scarlet]\npaints:");
        repository.Change(PaintDecisions, "acme: {}", "acme: {}\nformerIds: {acme: {acme/scarlet: ~}}");
        Assert.StartsWith("data/paints/overrides.yaml: formerIds: acme: 'acme/crimson' is retired", Assert.Single(Report().Problems).ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_file_that_cannot_be_read_is_told_at_once()
    {
        repository.Change(Matches, "joins: {}", "join: {}");
        repository.Change("catalog/set-refs.yaml", "ranges: {}", "range: {}");
        repository.Change(Shop, "strategy: none", "stratgy: none");
        var files = Report().Problems.Select(problem => problem.File).ToList();
        Assert.Contains("data/catalog/matches.yaml", files, StringComparer.Ordinal);
        Assert.Contains("data/catalog/set-refs.yaml", files, StringComparer.Ordinal);
        Assert.Contains("data/catalog/sources/shop.yaml", files, StringComparer.Ordinal);
    }

    [Fact]
    public void Evidence_without_its_products_is_stale()
    {
        repository.Change(Rows, "Red Pot", "Blue Pot");
        Assert.Contains("name: Red Pot', this run makes '    name: Blue Pot'. Run `warhub products`", string.Join('\n', Report().Problems), StringComparison.Ordinal);
        Assert.Equal(0, repository.Warhub("products").Code);
        Assert.Empty(Report().Problems);
    }

    [Fact]
    public void A_paint_that_gains_the_barcode_of_a_product_leaves_the_product_to_the_other_bot()
    {
        repository.Change(PaintDecisions, "acme: {}", $"acme: {{Red|Base: {{ean: '{SmallCatalog.PaintBarcode}'}}}}");
        Assert.Equal(0, repository.Warhub("paints").Code);
        var report = Report();
        Assert.Contains("1 products would get another category, role or size from the paint catalog of now, such as iron/1002", string.Join('\n', report.Notices), StringComparison.Ordinal);
        Assert.Empty(report.Problems);
    }

    [Fact]
    public void A_paint_that_loses_the_barcode_of_a_product_leaves_the_product_to_the_other_bot()
    {
        repository.Write("catalog/taxonomy/category-rules/shop.yaml", "{source: shop, reason: x, clauses: [{nameMatches: Pot, role: primer}]}\n"); // a role that goes with the category
        repository.Change("paints/makers/acme.yaml", "type: Standard", "type: Standard, volumeMl: 17");
        repository.Change(PaintDecisions, "acme: {}", $"acme: {{Red|Base: {{ean: '{SmallCatalog.PaintBarcode}'}}}}");
        foreach (var command in (string[])["paints", "products"]) Assert.Equal(0, repository.Warhub(command).Code);
        Assert.Contains("category: paint-barcode", repository.Read(Products), StringComparison.Ordinal);
        Assert.Contains("volumeMl: 17", repository.Read(Products), StringComparison.Ordinal);

        // As a pull request of the paints leaves it: the paint without the barcode, the product as it was.
        repository.Change(Brand, $"    ean: '{SmallCatalog.PaintBarcode}'\n", "");
        var report = Report();
        Assert.Contains("1 products would get another category, role or size", string.Join('\n', report.Notices), StringComparison.Ordinal);
        Assert.DoesNotContain(report.Problems, problem => problem.File.StartsWith("data/catalog", StringComparison.Ordinal));
    }

    [Fact]
    public void What_a_table_says_of_a_product_is_compared_also_when_a_paint_has_its_barcode()
    {
        repository.Write("catalog/taxonomy/category-rules/shop.yaml", "{source: shop, reason: x, clauses: [{nameMatches: Pot, category: paint}]}\n");
        repository.Change(PaintDecisions, "acme: {}", $"acme: {{Red|Base: {{ean: '{SmallCatalog.PaintBarcode}'}}}}");
        foreach (var command in (string[])["paints", "products"]) Assert.Equal(0, repository.Warhub(command).Code);
        Assert.Contains("category: mapped", repository.Read(Products), StringComparison.Ordinal);
        Assert.Contains("role: paint-archive", repository.Read(Products), StringComparison.Ordinal);
        Assert.Empty(Report().Problems);
        repository.Change(Products, "category: paint\n", "category: hobby-auxiliary\n");
        Assert.Contains($"data/{Products}", Report().Problems.Select(found => found.File), StringComparer.Ordinal);

        // Its role came from the paint, and that alone may be behind.
        repository.Change(Products, "category: hobby-auxiliary\n", "category: paint\n");
        repository.Change(Brand, $"    ean: '{SmallCatalog.PaintBarcode}'\n", "");
        Assert.DoesNotContain(Report().Problems, problem => problem.File.StartsWith("data/catalog", StringComparison.Ordinal));
    }

    [Fact]
    public void A_release_that_changes_its_key_leaves_the_paint_to_the_other_bot()
    {
        repository.Write("evidence/products/mfr-gw-trade/observations.jsonl", SmallCatalog.Head("mfr-gw-trade") + SmallCatalog.Row("1", "B: AMBER 12ML ROW X6", "99100000002", null, """{"sscCode":"21-02","volumeMl":12}""", "games-workshop"));
        Assert.Equal(0, repository.Warhub("products").Code);
        var report = Report();
        Assert.Contains("data/paints/brands/warhammer-colour.yaml: warhammer-colour/orange is release 'gw:21-01/base/12ml'", string.Join('\n', report.Notices), StringComparison.Ordinal);
        Assert.Empty(report.Problems);
        Assert.Equal(1, repository.Warhub("paints").Code);
    }

    [Fact]
    public void One_brand_behind_its_roster_does_not_excuse_another()
    {
        foreach (var folder in (string[])["paints/makers", "paints/rosters"])
            repository.Write($"{folder}/newer.yaml", SmallCatalog.Files[$"{folder}/warhammer-colour.yaml"].Replace("warhammer-colour", "newer", StringComparison.Ordinal));
        repository.Write("paints/brand-order.yaml", "[acme, warhammer-colour, newer]\n");
        repository.Write(PaintDecisions, "{warhammer-colour: {Orange|Base: {name: Amber}}, newer: {Orange|Base: {name: Amber}}}\n");
        var report = Report();
        Assert.Contains("data/paints/brands/warhammer-colour.yaml: overrides.yaml: 'Orange|Base' cannot change a name", string.Join('\n', report.Problems), StringComparison.Ordinal);
        Assert.Contains("data/paints/brands/newer.yaml: overrides.yaml: 'Orange|Base' cannot change a name", string.Join('\n', report.Notices), StringComparison.Ordinal);
    }

    [Fact]
    public void A_harvest_that_is_behind_stops_nobody()
    {
        repository.Change("paints/makers/acme.yaml", "ranges:", "harvest: {barcodes: {ofProducts: true}}, ranges:");
        repository.Write("catalog/products/iron.yaml", "{manufacturer: iron, products: [{id: iron/a1, name: Red, productCode: A1, ean: '9900000000028', status: current, evidence: ['shop:1']}]}\n");
        var report = Report();
        Assert.Contains("data/paints/harvest/acme.yaml", report.Notices.Select(found => found.File), StringComparer.Ordinal);
        Assert.DoesNotContain("data/paints/harvest/acme.yaml", report.Problems.Select(found => found.File), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(Brand, "name: Red", "name: Rot", true)]
    [InlineData("paints/rosters/warhammer-colour.yaml", "name: Orange", "name: Amber", true)]
    [InlineData("paints/brands/warhammer-colour.yaml", "volumeMl: 12", "volumeMl: 13", false)]
    public void A_file_that_was_changed_by_hand_is_told_and_stops_only_whom_can_mend_it(string file, string old, string text, bool stops)
    {
        repository.Change(file, old, text);
        var report = Report();
        Assert.Contains($"data/{file}", (stops ? report.Problems : report.Notices).Select(found => found.File), StringComparer.Ordinal);
        if (!stops) Assert.Empty(report.Problems);
    }

    [Fact]
    public void A_group_without_a_job_is_never_read()
    {
        repository.Change(Shop, "strategy: none", "strategy: none, schedule: {group: B}");
        repository.Write("../.github/workflows/catalog-acquire.yml", "jobs: {acquire: {strategy: {matrix: {group: [A, manual]}}}}\n");
        var problems = string.Join('\n', Report().Problems);
        Assert.Contains("data/catalog/sources/shop.yaml: its group 'B' is no job of .github/workflows/catalog-acquire.yml", problems, StringComparison.Ordinal);
        Assert.Contains(".github/workflows/catalog-acquire.yml: no source is in the group 'A'", problems, StringComparison.Ordinal);
    }

    [Fact]
    public void A_published_barcode_must_stay_somewhere()
    {
        repository.Change(Brand, "    details:", $"    ean: '{SmallCatalog.OtherBarcode}'\n    details:");
        repository.Change(Products, "name: Void Rules", "title: Void Rules");
        repository.Commit("a paint with a barcode, and a product file of another format");

        repository.Write(Products, SmallCatalog.Files[Products]);
        repository.Change(Products, $"ean: '{SmallCatalog.BookBarcode}'", "ean: '9900000000042'");
        repository.Write(Brand, SmallCatalog.Files[Brand]);
        var lost = Check.Guard(new DataFolder(repository.Data), "HEAD");
        Assert.Equal("Lost iron/1001, PaintLost acme/Red|Base", Said(lost));

        // Declared, and moved to a product; a file that is gone counts like one that has changed.
        repository.Write("catalog/withdrawn-eans.yaml", $"withdrawn: {{iron/1001: ['{SmallCatalog.BookBarcode}']}}\n");
        repository.Change(Products, "ean: '9900000000042'", $"ean: '{SmallCatalog.OtherBarcode}'");
        repository.Delete(Brand);
        var kept = Check.Guard(new DataFolder(repository.Data), "HEAD");
        Assert.Equal("Withdrawn iron/1001, PaintMoved acme/Red|Base", Said(kept));
        Assert.False(kept.IsLoss);

        Assert.Throws<DataException>(() => Check.Guard(new DataFolder(repository.Data), "nobody"));

        static string Said(GuardReport report) => string.Join(", ", report.Findings.Select(finding => $"{finding.Fate} {finding.Entity}"));
    }

    private CheckReport Report() => Check.Run(new DataFolder(repository.Data), new(2026, 1, 5));
}
