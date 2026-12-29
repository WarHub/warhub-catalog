using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products.Tests;

/// <summary>What becomes of a row of a register: "the code of this product replaced that one".</summary>
public class ProposalsTests
{
    private static readonly Dictionary<string, string> NoLinks = new(StringComparer.Ordinal);
    private readonly List<Product> products = [];
    private readonly List<Listing> rows = [];

    /// <summary>A product with this code, and a row about it with the codes that it replaced.</summary>
    private void Add(string code, string replaces = "", string? ssc = null) => Add(code, Row(code, replaces, ssc));

    private void Add(string code, params Listing[] members) => Add(code, "Box", null, members);

    private void Add(string code, string name, string? language, params Listing[] members)
    {
        products.Add(Bench.Found with { Id = $"iron/{code}", ProductCode = code, Name = name, Language = language, Evidence = [.. members.Select(row => row.Stated.Key)] });
        rows.AddRange(members);
    }

    /// <param name="replaces">Entries such as <c>{productCode: '1001', ssc: A}</c>.</param>
    private static Listing Row(string code, string replaces = "", string? ssc = null)
    {
        string[] hints = [.. ssc is null ? [] : (string[])[$"sscCode: {ssc}"], .. replaces == "" ? [] : (string[])[$"supersedes: [{replaces}]"]];
        var row = Bench.Row("maker", $"{{{string.Join(", ", hints)}}}", id: code);
        return row with { Stated = row.Stated with { Sku = code } };
    }

    private static string Old(string code, string? ssc = null) => $"{{productCode: '{code}', ean: null, ssc: {ssc ?? "null"}, changedOn: '2026-01-05'}}";

    private ProposalsFile Made(IReadOnlyDictionary<string, string>? links = null) => Proposals.Of(products, rows, Bench.NoMatches with { Supersessions = links ?? NoLinks }, new Bench().Taxonomy.Codes);

    /// <summary>For each proposal <c>retired code > surviving product: bucket</c>.</summary>
    private string[] Buckets(IReadOnlyDictionary<string, string>? links = null) => [.. Made(links).Proposals.Select(proposal => $"{proposal.RetiredCode} > {proposal.SurvivingEntity}: {proposal.Bucket}")];

    private static Dictionary<string, string> Link(string retired, string survivor) => new(StringComparer.Ordinal) { [$"iron/{retired}"] = $"iron/{survivor}" };

    [Fact]
    public void Two_products_that_exist_can_be_linked()
    {
        Add("1001");
        Add("1002", Old("1001"));
        var made = Made();
        Assert.Equal(Link("1001", "1002"), made.Taken);
        Assert.Equal(1, made.Summary["taken"]);
        Assert.Equal(0, made.Summary["conflicting"]);
        var proposal = Assert.Single(made.Proposals);
        rows.Add(rows[1]); // said twice, it is one proposal
        Assert.Single(Made().Proposals);
        Assert.Equal(("iron/1001", "1002", "Box", "2026-01-05", "maker:1002"), (proposal.RetiredEntity, proposal.SurvivingCode, proposal.SurvivingName, proposal.ChangedOn, proposal.AssertedBy));
    }

    [Theory]
    [InlineData("Magazine 7", "en", "Magazine 7 (English)", "en", "taken")]
    [InlineData("Magazine 7", "en", "Magazine 19", "en", "other-edition")] // the magazine of the same month a year later
    [InlineData("Magazine 7", "en", "Magazine 7", "de", "other-edition")]
    public void Another_language_or_number_is_no_successor(string name, string language, string newName, string newLanguage, string bucket)
    {
        Add("1001", name, language, Row("1001"));
        Add("1002", newName, newLanguage, Row("1002", Old("1001")));
        Assert.Equal([$"1001 > iron/1002: {bucket}"], Buckets());
        Assert.Equal(bucket == "taken" ? 1 : 0, Made().Taken.Count);
    }

    [Fact]
    public void A_link_that_exists_decides()
    {
        Add("1001");
        Add("1002", Old("1001"));
        Add("1003");
        Assert.Equal(["1001 > iron/1002: already-declared"], Buckets(Link("1001", "1002")));
        Assert.Equal(["1001 > iron/1002: retired-already-declared"], Buckets(Link("1001", "gone")));
        Assert.Equal(["1001 > iron/1002: contradicts-declared"], Buckets(Link("1002", "1001")));
        Assert.Empty(Made(Link("1002", "1001")).Taken);
        products[0] = products[0] with { SupersededBy = "iron/1003" }; // as a shop shows
        Assert.Equal(["1001 > iron/1002: retired-already-declared"], Buckets());
        Assert.Equal(["1001 > iron/1002: already-declared"], Buckets(Link("1001", "1002")));
    }

    [Fact]
    public void A_link_that_exists_decides_also_where_the_codes_are_one()
    {
        Add("1001");
        Add("1002", Row("1002", Old("1001")) is var row ? row with { Stated = row.Stated with { Sku = "1001" } } : row);
        Assert.Equal(["1001 > iron/1002: same-code"], Buckets());
        Assert.Equal(["1001 > iron/1002: already-declared"], Buckets(Link("1001", "1002")));
    }

    [Fact]
    public void A_product_with_two_old_codes_has_one_successor()
    {
        Add("1001", Row("1001"), Row("1005"));
        Add("1002", Old("1001"));
        Add("1003", Old("1005"));
        Assert.Equal(["1001 > iron/1002: taken", "1005 > iron/1003: taken"], Buckets());
        Assert.Equal(Link("1001", "1003"), Made().Taken);
    }

    [Fact]
    public void Proposals_stand_by_what_can_be_done_then_by_maker_old_code_and_new_product()
    {
        rows.Add(Row("9000", Old("1000")) with { Maker = "oak" });
        rows.Add(Row("9001", Old("1009")));
        Add("1004", Old("1001"));
        Add("1003", Old("1001"));
        Assert.Equal(["1001 > iron/1003: conflicting", "1001 > iron/1004: conflicting", "1009 > : surviving-entity-unresolved", "1000 > : surviving-entity-unresolved"], Buckets());

        // The links stand by the ids of the old products, as in the file that it goes to.
        Add("1008", Row("1008"), Row("1005"));
        Add("1006");
        Add("1007", Old("1005") + ", " + Old("1006"));
        Assert.Equal(["iron/1006", "iron/1008"], Made().Taken.Keys.ToList());
    }

    [Fact]
    public void The_old_code_may_have_no_product_of_its_own()
    {
        Add("1002", Old("10 01") + ", " + Old("1002")); // read as any number of the maker's
        Assert.Equal(["1001 > iron/1002: unobserved-retired-code", "1002 > iron/1002: same-code"], Buckets());

        // A row under the old code stands in the new product.
        products.Clear();
        rows.Clear();
        Add("1002", Row("1002", Old("1001")), Row("1001"));
        Assert.Equal(["1001 > iron/1002: merged-with-survivor"], Buckets());
        Assert.Null(Made().Proposals[0].RetiredEntity);

        // And here in a third one.
        Add("1003", Row("1003"), Bench.Row("shop", id: "x") is var row ? row with { Stated = row.Stated with { Sku = "1001" } } : row);
        Assert.Equal(["1001 > iron/1002: taken"], Buckets());
        Assert.Equal("iron/1003", Made().Proposals[0].RetiredEntity);
        Add("1000", Bench.Row("shop", id: "y") is var other ? other with { Stated = other.Stated with { Sku = "1001" } } : other);
        Assert.Equal("iron/1000", Made().Proposals[0].RetiredEntity); // of several the first by id

        // The new product goes by the old code.
        products[0] = products[0] with { ProductCode = "1001" };
        Assert.Equal(["1001 > iron/1002: merged-with-survivor"], Buckets());
        Assert.Null(Made().Proposals[0].RetiredEntity);
    }

    [Fact]
    public void A_row_that_no_product_has_still_tells_of_the_change()
    {
        Add("1001");
        rows.Add(Row("1002", Old("1001")));
        Assert.Equal(["1001 > : surviving-entity-unresolved"], Buckets());
    }

    [Theory]
    [InlineData("A", "B", "A", "1001 > iron/9902: taken", "1001 > iron/6002: regional-variant")] // it kept the short code
    [InlineData("X", "B", "C", "1001 > iron/6002: stale-register-row", "1001 > iron/9902: stale-register-row")]
    [InlineData("A", "A", "A", "1001 > iron/6002: conflicting", "1001 > iron/9902: conflicting")]
    [InlineData(null, "B", "C", "1001 > iron/6002: conflicting", "1001 > iron/9902: conflicting")]
    [InlineData("X", null, null, "1001 > iron/6002: conflicting", "1001 > iron/9902: conflicting")] // nobody knows what they have now
    public void Of_the_codes_for_several_regions_the_one_with_the_old_short_code_is_the_successor(string? old, string? ofFirst, string? ofSecond, params string[] buckets)
    {
        Add("1001");
        Add("6002", Old("1001", old), ofFirst);
        Add("9902", Old("1001", old), ofSecond);
        Assert.Equal(buckets, Buckets());
    }

    [Fact]
    public void Else_it_is_the_one_of_the_old_codes_own_region()
    {
        Add("6001");
        Add("6002", Old("6001"));
        Add("9902", Old("6001"));
        Assert.Equal(["6001 > iron/6002: taken", "6001 > iron/9902: regional-variant"], Buckets());
        Assert.Equal(["6001 > iron/9902: regional-variant", "6001 > iron/6002: already-declared"], Buckets(Link("6001", "6002")));
        Add("9903", Old("6001")); // it differs in more than the region
        Assert.All(Buckets(), bucket => Assert.EndsWith("conflicting", bucket, StringComparison.Ordinal));
    }

    [Fact]
    public void An_old_code_too_short_for_a_region_has_none()
    {
        Add("6002", Old("6"));
        Add("9902", Old("6"));
        Assert.Equal(["6 > iron/6002: conflicting", "6 > iron/9902: conflicting"], Buckets());
    }

    [Fact]
    public void Links_that_would_lead_back_are_not_ready()
    {
        Add("1001", Old("1003"));
        Add("1002", Old("1001"));
        Add("1003", Old("1002"));
        Add("1004", Old("1005")); // a line beside the circle
        Add("1005");
        Add("1006", Old("1004"));
        Assert.Equal(["1004 > iron/1006: taken", "1005 > iron/1004: taken", "1001 > iron/1002: conflicting", "1002 > iron/1003: conflicting", "1003 > iron/1001: conflicting"], Buckets());
        // One of its links may be declared already.
        Assert.Equal(["1004 > iron/1006: taken", "1005 > iron/1004: taken", "1002 > iron/1003: conflicting", "1003 > iron/1001: conflicting", "1001 > iron/1002: already-declared"], Buckets(Link("1001", "1002")));
    }

    [Fact]
    public void Of_two_links_of_one_product_the_one_that_is_taken_must_not_lead_back()
    {
        Add("1001", Row("1001", Old("1003")), Row("1005"));
        Add("1002", Old("1001"));
        Add("1003", Old("1005"));
        Assert.Equal(["1001 > iron/1002: conflicting", "1003 > iron/1001: conflicting", "1005 > iron/1003: conflicting"], Buckets());
        Assert.Empty(Made().Taken);
    }
}
