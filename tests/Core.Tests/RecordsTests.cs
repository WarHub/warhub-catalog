using System.Text.Json;

namespace WarHub.Catalog.Core.Tests;

public class RecordsTests
{
    private static string Json(Hints hints) => JsonSerializer.Serialize(hints, Core.Json.Strict);

    [Fact]
    public void A_hint_keeps_what_the_site_says_and_nothing_leaves_no_entry()
    {
        var hints = new Hints
        {
            ["tags"] = (string[])["b", "a"],
            ["empty"] = "",
            ["ml"] = 17.0m,
            ["litres"] = 0.5m,
            ["count"] = 3,
            ["boxed"] = false,
            ["rrp"] = Hint.Of(new Dictionary<string, decimal>(StringComparer.Ordinal) { ["GBP"] = 774m }),
            ["none"] = (string?)null,
            ["noTags"] = (string[])[],
            ["noSize"] = (decimal?)null,
        };
        Assert.Equal("""{"boxed":false,"count":3,"empty":"","litres":0.5,"ml":17,"rrp":{"GBP":774.0},"tags":["b","a"]}""", Json(hints));
        Assert.Equal(17, hints["ml"].Number);
        Assert.False(hints["boxed"].IsTrue);
        Assert.Equal(774m, hints["rrp.GBP"].Number);

        var copy = hints.Copy();
        copy["tags"] = (string?)null;
        Assert.True(copy["tags"].IsNone);
        Assert.Equal(["b", "a"], hints["tags"].Texts);
    }

    [Fact]
    public void A_stored_hint_is_written_as_it_was_read()
    {
        const string Stored = """{"a":12.50,"b":{"lvl0":["x"],"lvl1":["x > y","z"],"lvl2":null},"c":[{"n":1}],"d":true}""";
        var hints = JsonSerializer.Deserialize<Hints>(Stored, Core.Json.Strict)!;
        Assert.Equal(Stored, Json(hints));
        Assert.Equal(["x > y", "z"], hints["b.lvl1"].Texts);
        Assert.Equal(["x", "x > y", "z"], hints["b"].Texts);
        Assert.Null(hints["a"].Text);
        Assert.True(hints["b.lvl2"].IsNone);
    }

    [Fact]
    public void The_keys_of_a_map_among_the_hints_are_sorted()
    {
        var hints = new Hints { ["m"] = Hint.Of(new Dictionary<string, object>(StringComparer.Ordinal) { ["b"] = new Dictionary<string, int>(StringComparer.Ordinal) { ["d"] = 1, ["c"] = 2 }, ["a"] = 3m }) };
        Assert.Equal("""{"m":{"a":3.0,"b":{"c":2,"d":1}}}""", Json(hints));
        hints["m"] = Hint.Of<GradientStop[]>([new(1, "z")]);
        Assert.Equal("""{"m":[{"hex":"z","pos":1.0}]}""", Json(hints));
    }

    [Theory]
    [InlineData("website: acme.example", "website: 'acme.example' is no address")]
    [InlineData("madeFor: art, hobbies: [miniatures]", "a brand has madeFor or hobbies, not both")]
    public void What_a_brand_is_for_and_where_it_is_found_is_checked(string facts, string fault) =>
        Assert.Contains(fault, Assert.Throws<DataException>(() => Yaml.Parse<PaintMaker>($"{{name: Acme, maker: acme, {facts}}}", "acme.yaml")).Message, StringComparison.Ordinal);

    [Fact]
    public void Stored_hints_change_only_in_a_copy()
    {
        var stored = JsonSerializer.Deserialize<Hints>("""{"a":"b"}""", Core.Json.Strict)!;
        Assert.Throws<InvalidOperationException>(() => stored["a"] = "c");
        var copy = stored.Copy();
        copy["a"] = "c";
        Assert.Equal(("b", "c"), (stored["a"].Text, copy["a"].Text));
    }

    [Fact]
    public void Hints_can_be_read_one_by_one_as_text()
    {
        var hints = JsonSerializer.Deserialize<Hints>("""{"a":12.50,"b":{"lvl0":["x"],"lvl1":["y","z"],"lvl2":null},"c":[{"n":1}],"d":true,"e":["v","w"]}""", Core.Json.Strict)!;
        Assert.Equal([("a", "12.50"), ("b.lvl0", "x"), ("b.lvl1", "y"), ("b.lvl1", "z"), ("d", "True"), ("e", "v"), ("e", "w")], hints.Flat);
    }

    [Fact]
    public void A_map_among_the_hints_becomes_its_record_again()
    {
        var hints = new Hints { ["stops"] = Hint.Of<GradientStop[]>([new(1, "z")]), ["text"] = "z" };
        Assert.Equal(new GradientStop(1, "z"), Assert.Single(hints["stops"].As<GradientStop[]>()!));
        Assert.Null(hints["text"].As<GradientStop[]>());
        Assert.Null(hints["none"].As<GradientStop[]>());
    }

    [Fact]
    public void A_word_of_ours_is_spelled_as_in_the_files()
    {
        Assert.Equal("paint-barcode", Core.Json.WordOf(Basis.PaintBarcode));
        Assert.Equal(Basis.PaintBarcode, Core.Json.ReadWord<Basis>("paint-barcode"));
    }

    private sealed record Written(Status Status, Question? Question = null);

    [Fact]
    public void A_word_of_ours_is_one_of_a_closed_set()
    {
        Assert.Equal(new Written(Status.SuspectedDiscontinued, Question.GameSystems), Yaml.Parse<Written>("status: suspected-discontinued\nquestion: gameSystems", "f"));
        Assert.Equal("status: suspected-discontinued\nquestion: gameSystems\n", Yaml.Write(new Written(Status.SuspectedDiscontinued, Question.GameSystems)));
        foreach (var word in (string[])["Current", "CURRENT", "' current'", "SuspectedDiscontinued", "current, discontinued", "0", "true", "''"])
        {
            var fault = Assert.Throws<DataException>(() => Yaml.Parse<Written>($"status: {word}", "f")).Message;
            Assert.Equal($"f:1: status: '{word.Trim('\'')}' is none of current, discontinued, suspected-discontinued, upcoming", fault);
        }
    }

    [Theory]
    [InlineData("retract: []\nproducts: {a/b: oops}", "f:2: products.a/b: is no map")]
    [InlineData("retract: []\nproducts:\n  a/b:\n    name: x\n    name: y", "f:5: products.a/b: 'name' stands twice")]
    public void A_decision_is_a_map_with_each_key_once(string yaml, string fault) =>
        Assert.Equal(fault, Assert.Throws<DataException>(() => Yaml.Parse<ProductOverrides>(yaml, "f")).Message);

    [Fact]
    public void In_the_decisions_about_paints_every_key_that_is_no_section_is_a_brand()
    {
        var paints = Yaml.Parse<PaintOverrides>("""
            formerIds:
              b: {old: new, wrong: ~}
            b:
              Red|Base|: {colourless: true, hex: '#a1b2c3'}
            retract:
              b: [Base|Red||]
            """, "f");
        Assert.Equal("b", Assert.Single(paints.Brands).Key);
        var decided = paints.Brands["b"][new("Red", "Base", null)];
        Assert.Equal((true, "#a1b2c3"), (decided.Colourless, decided.Hex));
        Assert.Equal(("new", null), (paints.FormerIds["b"]["old"], paints.FormerIds["b"]["wrong"]));
        Assert.Equal([RecordKey.Parse("Base|Red||")], paints.Retract["b"]);
        Assert.Empty(paints.Aliases);
    }

    [Theory]
    [InlineData("oops", "f:1: is no map")]
    [InlineData("aliases: {b: {}}\naliases: {}", "f:2: 'aliases' stands twice")]
    [InlineData("b: {}\nb: {}", "f:2: 'b' stands twice")]
    [InlineData("b:\n  Red|Base:\n    hue: 1", "f:3: b.Red|Base.hue: there is no such key")]
    [InlineData("b:\n  Red|Base:\n    hex: FF0000", "f:3: b.Red|Base: hex: 'FF0000' is not written like #1A2B3C")]
    [InlineData("b:\n  Red|Base:\n    hex: '#F00'", "f:3: b.Red|Base: hex: '#F00' is not written like #1A2B3C")]
    [InlineData("b:\n  Red|Base:\n    wrongHex: '#F00'", "f:3: b.Red|Base: wrongHex: '#F00' is not written like #1A2B3C")]
    [InlineData("b:\n  Red|Base: {}\n  Red: {}\n  Blue|Base: {}", "f:3: b: 'Red' is no Name|Set|Code")]
    [InlineData("b:\n  Red|Base|A1|x: {}", "f:2: b: 'Red|Base|A1|x' is no Name|Set|Code")]
    [InlineData("b:\n  Red|Base: {}\n  red  |Base|: {}\n  Blue|Base: {}", "f:3: b: 'red  |Base|' stands twice")]
    [InlineData("b:\n  Red|Base: {supersededBy: Blue|Base|A1}", "f:2: b.Red|Base.supersededBy: 'Blue|Base|A1' is no Name|Set and no id")]
    [InlineData("aliases:\n  b:\n    Base|Red||: ~", "f:3: aliases.b.Base|Red||: has no value")]
    [InlineData("aliases:\n  b:\n    Base|Red||: [x]", "f:3: aliases.b.Base|Red||: is no text")]
    [InlineData("aliases:\n  b:\n    Base|Red: Base|Rot||", "f:3: aliases.b: 'Base|Red' is no Set|Name|Code|Hex")]
    [InlineData("aliases:\n  b:\n    Base|Red||: Base|Rot", "f:3: aliases.b.Base|Red||: 'Base|Rot' is no Set|Name|Code|Hex")]
    [InlineData("aliases:\n  b:\n    Base|Red||: Base|Rot||\n    Base|red||#FF0000: Base|Rood||\n    Base|Blue||: Base|Blau||", "f:4: aliases.b: 'Base|red||#FF0000: Base|Rood||' names a paint that another line renames")]
    [InlineData("aliases:\n  b:\n    Base|Red||: Base|Rot||\n    Base|Crimson||: base|Rot||#FF0000", "f:4: aliases.b: 'Base|Crimson||: base|Rot||#FF0000' names a paint that another line renames")]
    [InlineData("retract:\n  b:\n    - Base|Red||\n    - Red\n    - Base|Blue||", "f:4: retract.b: 'Red' is no Set|Name|Code|Hex")]
    [InlineData("retract:\n  b:\n    - Base|Red||#ff0000\n    - Base|red||#FF0000\n    - Base|Blue||", "f:4: retract.b: 'Base|red||#FF0000' stands twice")]
    [InlineData("adopt:\n  b:\n    b/red: r1\n    Red|Base|A1: r2", "f:4: adopt.b: 'Red|Base|A1' is no Name|Set and no id")]
    [InlineData("adopt:\n  b:\n    Red|Base: r1\n    red|Base: r2", "f:4: adopt.b: 'red|Base' stands twice")]
    public void Decisions_about_paints_are_checked_like_any_file(string yaml, string fault) =>
        Assert.Equal(fault, Assert.Throws<DataException>(() => Yaml.Parse<PaintOverrides>(yaml, "f")).Message);

    [Fact]
    public void A_printed_list_has_short_forms_for_what_nothing_followed_and_for_paints_without_a_code()
    {
        var list = Yaml.Parse<MakerList>("""
            source: chart
            lists: []
            ranges:
              - set: A
                paints:
                  A1: {name: Red}
              - set: B
                paints:
                  - {name: Blue}
            withdrawn: {C: D, E: ~}
            absent: [F]
            """, "f");
        Assert.Equal([("A", "A1", "Red"), ("B", null, "Blue")], list.Ranges.SelectMany(range => range.Paints.Select(paint => (range.Set, paint.Code, paint.Name))));
        Assert.Equal([new("C", "D"), new("E", null)], list.Withdrawn);
        Assert.Equal([new("F", null)], list.Absent);
        Assert.Equal("f:3: absent: 'F' stands twice", Assert.Throws<DataException>(() => Yaml.Parse<MakerList>("source: chart\nlists: []\nabsent: [F, F]", "f")).Message);
    }

    [Fact]
    public void A_shelf_with_one_army_as_text_is_that_armys_and_with_a_list_only_leads_there()
    {
        var shelves = Yaml.Parse<ArmyShelves>("hint: h\nseparator: '>'\nunder: {a: x, b: [x], c: [x, y]}", "f").Under;
        Assert.Equal([("x", true), ("x", false), ("x y", false)], shelves.Values.Select(shelf => (string.Join(' ', shelf.Armies), shelf.IsTheArmys)));
    }

    [Fact]
    public void A_decision_is_laid_over_the_product_and_null_empties()
    {
        var decision = Yaml.Parse<ProductOverrides>("""
            retract: []
            products:
              m/1:
                name: New
                ean:
                category: paint
                gameSystems: []
                role: ~
                settings: [space]
                quantity: 3
            """, "f").Products["m/1"];
        var product = decision.Apply(Some.Product("m/1") with
        {
            Ean = "1", Url = "u", GameSystems = ["g"], GameSystemsBasis = Basis.Stated, CategoryBasis = Basis.Unknown, Role = Role.Tool, RoleBasis = Basis.Lexicon,
        });
        Assert.Equal(("New", null, "u", 3), (product.Name, product.Ean, product.Url, product.Quantity));
        Assert.Equal(("paint", Basis.Override), (product.Category, product.CategoryBasis));
        Assert.Equal((0, Basis.Override), (product.GameSystems.Count, product.GameSystemsBasis));
        Assert.Equal((null, Basis.Lexicon, Basis.Override), (product.Role, product.RoleBasis, product.SettingsBasis));
        Assert.True(decision.Decides("ean"));
        Assert.False(decision.Decides("faction"));
    }

    [Theory]
    [InlineData("colour: red", 4, "a product has no 'colour'")]
    [InlineData("contents: []", 4, "what is in a box stands in data/catalog/set-contents.yaml")]
    [InlineData("quantity: many", 4, "products.m/1.quantity: is no whole number")]
    [InlineData("additionalEans: [a, [b]]", 4, "products.m/1.additionalEans[1]: is no text")]
    public void A_decision_about_no_field_is_refused(string line, int at, string fault)
    {
        var problem = Assert.Single(Assert.Throws<DataException>(() => Yaml.Parse<ProductOverrides>($"retract: []\nproducts:\n  m/1:\n    {line}\n", "f")).Problems);
        Assert.Equal(at, problem.Line);
        Assert.Contains(fault, problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_makers_shop_is_a_retailer_of_what_others_make()
    {
        static Source Of(string yaml) => Yaml.Parse<Source>($"{{id: a, strategy: s, {yaml}}}", "f");
        Assert.Equal(SourceKind.Manufacturer, Of("kind: manufacturer").SpeaksAs("any"));
        var shop = Of("kind: manufacturer, makes: [m]");
        Assert.Equal((SourceKind.Manufacturer, SourceKind.Retailer, SourceKind.Retailer), (shop.SpeaksAs("m"), shop.SpeaksAs("other"), shop.SpeaksAs(null)));
        Assert.Equal((true, false), (shop.IsMakersOwn("m"), shop.IsMakersOwn("other")));
        Assert.Equal((true, false), (Of("kind: archive, makes: [m]").IsMakersOwn("m"), Of("kind: archive").IsMakersOwn("m")));
    }

    [Theory]
    [InlineData("manufacturer: a")]
    [InlineData("categoryBasis: stated")] // it stands in `basis`
    public void What_follows_from_another_key_is_no_key(string line) =>
        Assert.Contains("there is no such key", Assert.Throws<DataException>(() => Yaml.Parse<Product>($"{{id: a/1, name: x, status: current, evidence: [], {line}}}", "f")).Message, StringComparison.Ordinal);

    private sealed record Scope(string Collection, int Pages = 1);

    [Fact]
    public void A_scope_is_the_readers_own_record()
    {
        var source = Yaml.Parse<Source>("{id: a, kind: retailer, strategy: s, scope: {collection: all, pages: 2, contents: lines}}", "f");
        Assert.Equal(new Scope("all", 2), source.ScopeAs(typeof(Scope)));
        Assert.Equal(ContentsStyle.Lines, source.Contents!.Style);
        var wrong = Yaml.Parse<Source>("{id: a, kind: retailer, strategy: s, scope: {collection: all, page: 2}}", "f");
        Assert.StartsWith("data/catalog/sources/a.yaml (scope): page: ", Assert.Throws<DataException>(() => wrong.ScopeAs(typeof(Scope))).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("kind: retailer, idOutlivesCode: true", "idOutlivesCode needs")]
    [InlineData("kind: retailer, crossoverToProducts: {reason: r, category: c, anyOf: [{nameMatches: x}]}", "needs catalog: paints")]
    [InlineData("kind: retailer, catalog: paints, crossoverToProducts: {reason: r, category: c, anyOf: [{nameMatches: x, faction: y}]}", "only a category and a role")]
    [InlineData("kind: retailer, catalog: paints, crossoverToProducts: {reason: '', category: c, anyOf: [{nameMatches: x}]}", "a rule needs")]
    [InlineData("kind: retailer, catalog: paints, crossoverToProducts: {reason: r, category: '', anyOf: [{nameMatches: x}]}", "a rule needs")]
    [InlineData("kind: retailer, catalog: paints, crossoverToProducts: {reason: r, category: c, anyOf: []}", "a rule needs")]
    [InlineData("kind: retailer, staleFields: [url, prize]", "staleFields: a product has no prize")]
    [InlineData("kind: shop", "kind")]
    [InlineData("kind: retailer, titleAdds: ['(']", "Not enough )")]
    public void A_descriptor_that_contradicts_itself_is_refused(string yaml, string fault) =>
        Assert.Contains(fault, Assert.Throws<DataException>(() => Yaml.Parse<Source>($"{{id: a, strategy: s, {yaml}}}", "f")).Message, StringComparison.Ordinal);

    private sealed record Sent(string Id, string? Price, JsonElement Variants, string? Type);

    [Fact]
    public void What_a_site_sends_is_read_with_patience()
    {
        var sent = JsonSerializer.Deserialize<Sent>("""{"id":7,"price":"old","price":12.50,"variants":false,"type":false,"new":1}""", Core.Json.Site)!;
        Assert.Equal(("7", "12.50", JsonValueKind.False, null), (sent.Id, sent.Price, sent.Variants.ValueKind, sent.Type));
    }

    [Fact]
    public void An_army_may_have_parts_a_list_or_nothing()
    {
        var tree = Yaml.Parse<ArmyTree>("a:\n  b: [c, d]\n  e:\nf:\n", "f");
        static string Text(ArmyTree tree) => string.Join(' ', tree.Armies.Select(army => army.Parts.Armies.Count == 0 ? army.Slug : $"{army.Slug}({Text(army.Parts)})"));
        Assert.Equal("a(b(c d) e) f", Text(tree));
    }

    [Theory]
    [InlineData("a:\na: [b]", "f:2: 'a' stands twice")]
    [InlineData("a: {b: [c, c]}", "f:1: a.b: 'c' stands twice")]
    [InlineData("a: b", "f:1: a: is no map, no list and not empty")]
    public void An_army_stands_once_among_the_parts_of_another(string yaml, string fault) =>
        Assert.Equal(fault, Assert.Throws<DataException>(() => Yaml.Parse<ArmyTree>(yaml, "f")).Message);

    [Theory]
    [InlineData("source: s\nclauses: [{nameMatches: a, category: b, goneBy: 2020-01-01}]", "when a product was sold is known to the maker's table")]
    [InlineData("manufacturer: m\nclauses: [{nameMatches: a, category: b, goneBy: 2020-01-01, soldThrough: 2020-01-01}]", "a clause has one of goneBy and soldThrough")]
    public void Only_a_makers_table_asks_for_a_day_and_only_for_one(string table, string fault) =>
        Assert.Contains(fault, Assert.Throws<DataException>(() => Yaml.Parse<RuleTable>($"reason: r\n{table}", "f")).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData("under: {Now: [orks, elves]}", "{}", "elves")]
    [InlineData("as: {Now: elves}", "{}", "elves")]
    [InlineData("as: {Now: boyz}", "{'0001': elves}", "elves")]
    public void A_shelf_or_a_code_stands_for_an_army_of_the_tree(string shelves, string codes, string unknown)
    {
        var file = $"{{manufacturer: m, tree: {{orks: [boyz]}}, sources: {{shop: {{hint: h, separator: '>', {shelves}}}}}, codes: {{range: x, games: [{{of: [g], armies: {codes}}}]}}}}";
        Assert.Contains($"the tree has no '{unknown}'", Assert.Throws<DataException>(() => Yaml.Parse<ArmiesFile>(file, "f")).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{id: a, platform: pages, baseUrl: u, rps: 1, productLink: '('}")]
    [InlineData("{id: a, platform: pages, baseUrl: u, rps: 1, urlMatches: 'a{,3}'}")]
    public void A_pattern_is_checked_where_it_is_read(string yaml) => Assert.Throws<DataException>(() => Yaml.Parse<Store>(yaml, "f"));

    [Theory]
    [InlineData("")]
    [InlineData(", setting: s, settingless: true")]
    [InlineData(", settingless: true, catchAll: true")]
    public void A_game_has_a_setting_or_says_why_it_has_none(string says) =>
        Assert.Contains("g needs exactly one of", Assert.Throws<DataException>(() => Yaml.Parse<Game>($"{{slug: g, label: G{says}}}", "f")).Message, StringComparison.Ordinal);

    [Fact]
    public void A_pattern_about_makers_names_and_codes_is_checked_too()
    {
        static void Refused<T>(string yaml) => Assert.Throws<DataException>(() => Yaml.Parse<T>(yaml, "f"));
        foreach (var key in (string[])["codePattern: '('", "packCode: '('", "shortCode: '('", "barcodesRise: '('", "codeRewrite: [{match: '(', replace: x, reason: r}]", "codeRewrite: [{match: x, replace: '\\g<1>', reason: r}]"])
            Refused<Maker>($"{{slug: m, name: M, vendorNames: [], {key}}}");
        Refused<LexiconEntry>("{nameMatches: '(', category: c, measured: x}");
        Refused<LexiconEntry>("{nameMatches: x, measured: x}"); // it decides nothing
        Refused<ArmyCodes>("{range: '(', games: {}, armies: {}}");
    }

    [Fact]
    public void Each_type_of_chart_is_a_record_of_its_own()
    {
        var charts = Yaml.Parse<IReadOnlyList<Chart>>("- {id: a, url: u, sample: {dx: 1, dy: 2, width: 3, height: 4}}\n- {id: b, type: stated, source: s}\n", "f");
        Assert.Equal(0.2, Assert.IsType<PdfChart>(charts[0]).Sample.Inset);
        Assert.Equal("s", Assert.IsType<StatedColours>(charts[1]).Source);
        Assert.Contains("'x' is no type of chart", Assert.Throws<DataException>(() => Yaml.Parse<Chart>("{id: a, type: x}", "f")).Message, StringComparison.Ordinal);
        Assert.Throws<DataException>(() => Yaml.Parse<Chart>("{id: a, url: u, codePattern: '(', sample: {dx: 1, dy: 2, width: 3, height: 4}}", "f"));
    }

    [Fact]
    public void What_a_chart_leaves_out_is_as_with_most()
    {
        var brand = Yaml.Parse<BrandCharts>("""
            uaProfile: compatible
            charts:
            - {id: page, url: u, sample: {dx: 1, dy: 2, width: 3, height: 4}}
            - {id: cells, type: grid-image, url: u, grid: {cellWidth: 1, cellHeight: 1, cols: 1, rows: 1}, codes: {prefix: A}, sample: {}}
            - {id: pictures, type: item-image}
            """, "f");
        Assert.Equal((UserAgent.Compatible, 0.2m, 120), (brand.Politeness.UaProfile, brand.Politeness.Rps, brand.Politeness.TimeoutSeconds));
        Assert.Equal(0, Assert.Single(Assert.IsType<PdfChart>(brand.Charts[0]).Pages));
        var cells = Assert.IsType<GridImage>(brand.Charts[1]);
        Assert.Equal((0, 0, 0, 0), (cells.Grid.OriginX, cells.Grid.OriginY, cells.Codes!.Start, cells.Codes.Pad));
        Assert.Equal(new Region(0.1, 0.1, 0.9, 0.9), cells.Sample);
        Assert.True(Assert.IsType<ItemImage>(brand.Charts[2]).RejectBackdrop);
    }

    [Fact]
    public void Our_records_are_written_in_their_order_with_words_in_small_letters()
    {
        var product = Some.Product("m/1") with { Ean = "07", EanConfidence = EanConfidence.Confirmed, PriceGbp = 12m, Status = Status.SuspectedDiscontinued, CategoryBasis = Basis.PaintBarcode };
        Assert.Equal("""
            id: m/1
            name: m/1
            ean: '07'
            eanConfidence: confirmed
            status: suspected-discontinued
            basis: {category: paint-barcode}
            priceGbp: 12.0
            evidence: [s:1]

            """.ReplaceLineEndings("\n"), Yaml.Write(product));
    }
}
