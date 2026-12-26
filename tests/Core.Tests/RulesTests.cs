namespace WarHub.Catalog.Core.Tests;

public class RulesTests
{
    private static T Read<T>(string yaml) => Yaml.Parse<T>(yaml, "f");

    private static readonly Taxonomy Taxonomy = new(Read<MakersFile>("""
        manufacturers:
          - slug: iron
            name: Iron Works
            codePattern: '(?P<code>[A-Z]{2}-\d{3})(-[a-z])?|\d{5}|W(?P<number>\d{4})'
            codeStrip: [ZZ, x-]
            codeRewrite:
              - {match: '([A-Z]{2})(\d{3})', replace: '\1-\2', reason: a shop forgets the hyphen}
            packCode: 'P(.+)x6'
            shortCode: '\d\d-\d\d'
            gs1Prefixes: ['40063']
            vendorNames: [Ironworks]
          - {slug: plain, name: Plain, gs1Prefixes: ['4006'], vendorNames: []}
        """).Manufacturers.ToDictionary(maker => maker.Slug, StringComparer.Ordinal));

    [Theory]
    [InlineData("AB-123", "AB-123")]
    [InlineData(" ab 123 ", "AB-123")]
    [InlineData("ZZ X-AB123-EN", "AB-123")]
    [InlineData("AB-123-C", "AB-123")]
    [InlineData("AB-123-DING-EN", "AB-123")] // a dented copy of the English edition
    [InlineData("12345", "12345")]
    [InlineData("W1234", "1234")] // each way to write a code names its own part
    [InlineData("123456", null)]
    [InlineData("ZZZZAB-123", null)] // a prefix is taken off once
    [InlineData("AB123-C", null)] // and only a whole code is written anew
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_printed_number_becomes_the_makers_code(string? printed, string? code) => Assert.Equal(code, Taxonomy.Codes.Normalize("iron", printed));

    [Fact]
    public void A_pack_and_a_short_number_lead_to_the_same_product()
    {
        Assert.Equal("AB-123", Taxonomy.Codes.PackCode("iron", "p AB123 X 6"));
        Assert.Null(Taxonomy.Codes.PackCode("iron", "AB123"));
        Assert.Null(Taxonomy.Codes.PackCode("iron", "PAB123x60"));
        Assert.Equal("12-34", Taxonomy.Codes.ShortCode("iron", "ZZ 12-34", ""));
        Assert.Equal("12-34", Taxonomy.Codes.ShortCode("iron", "other", "Red 12-34 (12-34)"));
        Assert.Null(Taxonomy.Codes.ShortCode("iron", "12-345", ""));
        Assert.All(["Red 12-34, 12-35", "Red 112-34", "Red A-12-34", "Red 12-345", "Red 12-34-5"], title => Assert.Null(Taxonomy.Codes.ShortCode("iron", "other", title)));
        Assert.Null(Taxonomy.Codes.Normalize("plain", "AB-123"));
        Assert.Null(Taxonomy.Codes.Normalize("nobody", "AB-123"));
    }

    [Fact]
    public void A_maker_is_known_by_any_of_its_names_and_by_its_barcodes()
    {
        Assert.Equal("iron", Taxonomy.MakerOfVendor("IRON WORKS"));
        Assert.Equal("iron", Taxonomy.MakerOfVendor("ironworks"));
        Assert.Null(Taxonomy.MakerOfVendor("Iron"));
        Assert.Equal("iron", Taxonomy.MakerOfBarcode("4006381333931"));
        Assert.Equal("plain", Taxonomy.MakerOfBarcode("4006981333931"));
        Assert.Null(Taxonomy.MakerOfBarcode("5"));
    }

    [Fact]
    public void Two_makers_cannot_share_a_name()
    {
        var one = new Maker { Slug = "one", Name = "Same", VendorNames = [] };
        var makers = new Dictionary<string, Maker>(StringComparer.Ordinal) { ["one"] = one, ["two"] = new() { Slug = "two", Name = "Two", VendorNames = ["SAME"] } };
        Assert.Contains("'SAME' is a name of one and of two", Assert.Throws<DataException>(() => new Taxonomy(makers)).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nameMatches: ^paint", true)] // case does not count
    [InlineData("nameMatches: ^red", false)]
    [InlineData("codeMatches: '^a-'", true)]
    [InlineData("hintEquals: {type: Paint}", true)]
    [InlineData("hintEquals: {type: paint}", false)]
    [InlineData("hintEquals: {type: Paint, shelf: B}", false)] // every hint named must fit
    [InlineData("hintContainsAny: {tags: [x, Set]}", true)]
    [InlineData("hintContainsAny: {tags: [x, set]}", false)]
    [InlineData("hintContainsAny: {tags: [Se]}", false)] // a part of a word is another word
    [InlineData("hintContainsAny: {tags: [Set], shelf: [B]}", false)]
    [InlineData("hintContainsAny: {type: [Paint], tags: [Box]}", true)]
    [InlineData("hintContainsAny: {'hierarchy.lvl1': [Paints > Sets]}", true)]
    public void A_clause_looks_for_one_kind_of_sign(string sign, bool fits)
    {
        var hints = Read<Hints>("{type: Paint, tags: [Box, Set], hierarchy: {lvl1: [Paints > Sets]}}");
        Assert.Equal(fits, Read<Clause>($"{{{sign}, category: paint}}").Matches("Paint set", "A-7", hints));
    }

    [Theory]
    [InlineData("nameMatches")]
    [InlineData("codeMatches")]
    public void A_missing_name_or_code_is_empty_text(string sign) => Assert.True(Read<Clause>($"{{{sign}: ^$, category: paint}}").Matches(null, null, new()));

    [Theory]
    [InlineData("codeMatches: ^A", "code~^A")]
    [InlineData("hintEquals: {type: Paint, shelf: B}", "shelf=B type=Paint")]
    [InlineData("hintContainsAny: {type: [Paint], tags: [Set, Box]}", "tags~Set,Box type~Paint")]
    public void Reports_call_a_clause_by_its_sign(string sign, string name) => Assert.Equal(name, Read<Clause>($"{{{sign}, category: paint}}").ToString());

    [Theory]
    [InlineData("source: a\nreason: r\nclauses: []", "a table without clauses")]
    [InlineData("reason: r\nclauses: [{nameMatches: x, category: c}]", "about a source or a manufacturer")]
    [InlineData("source: a\nmanufacturer: b\nreason: r\nclauses: [{nameMatches: x, category: c}]", "about a source or a manufacturer")]
    [InlineData("source: a\nreason: r\nclauses:\n  - {nameMatches: x}", "name~x: a clause gives an answer")]
    [InlineData("source: a\nreason: r\nclauses:\n  - {nameMatches: x, category: c, blocks: [role]}", "name~x: a clause gives an answer and blocks nothing")]
    [InlineData("source: a\nreason: r\nclauses:\n  - {codeMatches: x, category: c}", "code~x: a code is read by the maker's table")]
    [InlineData("source: a\nreason: r\nclauses: [{nameMatches: x, category: c}]\nnoneOf: [{codeMatches: y, blocks: [role]}]", "code~y: a code is read by the maker's table")]
    [InlineData("source: a\nreason: r\nclauses:\n  - {nameMatches: x, codeMatches: x, category: c}", "exactly one of")]
    [InlineData("source: a\nreason: r\nclauses:\n  - {category: c}", "exactly one of")]
    [InlineData("source: a\nreason: r\nclauses:\n  - {nameMatches: '', category: c}", "exactly one of")]
    [InlineData("source: a\nreason: r\nclauses:\n  - {nameMatches: '(', category: c}", "Not enough )")]
    [InlineData("source: a\nreason: r\nclauses: [{nameMatches: x, role: colour}]\nnoneOf: [{nameMatches: y, generic: true}]", "name~y: a veto gives no answer")]
    [InlineData("source: a\nreason: r\nclauses: [{nameMatches: x, role: colour}]\nnoneOf: [{nameMatches: y}]", "name~y: a veto names the questions it silences")]
    [InlineData("source: a\nreason: r\nclauses: [{nameMatches: x, role: paint}]", "role")]
    public void A_rule_table_that_cannot_work_is_refused(string yaml, string fault) =>
        Assert.Contains(fault, Assert.Throws<DataException>(() => Read<RuleTable>(yaml)).Message, StringComparison.Ordinal);

    private static readonly Source Shop = Read<Source>("""
        id: shop
        kind: retailer
        strategy: s
        catalog: paints
        crossoverToProducts:
          reason: r
          category: paint-set
          noneOf: [{nameMatches: colour set}]
          anyOf:
            - {nameMatches: brush, category: hobby-supply, role: applicator}
            - {nameMatches: set}
        """);

    [Theory]
    [InlineData("Brush set", "hobby-supply", Role.Applicator)]
    [InlineData("Red set", "paint-set", null)]
    [InlineData("Red (Colour Set 3)", null, null)]
    [InlineData("Red", null, null)]
    public void The_first_clause_says_what_a_row_of_a_paint_shop_is(string name, string? category, Role? role) =>
        Assert.Equal(category is null ? null : new Placement(category, role), Crossover.Of(Shop, name, null, new()));

    [Fact]
    public void A_paint_is_found_by_what_a_box_says_of_it()
    {
        var red = Some.Paint("Red-Brown", "Base", "70.1") with { Ean = "1", AdditionalEans = ["2"], Skus = [new() { Code = "s0" }, new() { Code = "s1" }, new() { Code = "s1" }] };
        var layer = Some.Paint("Red brown", "Layer", "70.2");
        var twin = Some.Paint("Red-Brown", "Base", "a3");
        var index = new PaintIndex([red, layer, twin]);
        Assert.Equal([red, layer, twin], index.WithName("red brown"));
        Assert.Empty(index.WithName("?"));
        Assert.Equal([red], index.WithBarcode("2"));
        Assert.Equal([red], index.WithSku("s1"));
        Assert.Equal([layer], index.WithCode("70.2"));
        Assert.Empty(index.WithCode("A3"));
        Assert.Empty(index.WithCode(null));
        Assert.Equal(layer, index.Named("RED BROWN", "Layer"));
        Assert.Null(index.Named("Red-Brown", "Base"));
        Assert.Equal(twin, index.Meant(PaintKey.Parse("red-brown|Base|A3")));
        Assert.Null(index.Meant(PaintKey.Parse("Red-Brown|Base")));
        Assert.Equal(layer, index.Meant(PaintKey.Parse("Red brown|Layer|another")));
        Assert.Null(new PaintIndex([red, Some.Paint("Red-Brown")]).Meant(PaintKey.Parse("Red-Brown|Base|")));
    }
}
