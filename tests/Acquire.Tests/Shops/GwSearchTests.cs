using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class GwSearchTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static readonly Source Shop = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, scope: {manufacturer: acme}}", "f");

    [Fact]
    public void A_hit_becomes_a_row()
    {
        var hit = JsonSerializer.Deserialize<GwHit>("""
            {"objectID":"P-1-99100000001","name":"Big  Box","sku":"P-1-99100000002","slug":"big-box","price":29,"isInStock":false,"images":["/a.jpg","/b.jpg"],
             "description":"<p>A story.</p><p>This kit builds one box.</p>","material":["Plastic","15+ Resin"],
             "GameSystemsRoot":{"lvl0":["40k","AoS"],"lvl1":["40k > b","40k > a"],"lvl2":[],"lvl9":["x"]}}
            """, Json.Site)!;
        var row = GwSearch.ToRow(hit, "acme", new() { GameSystem = new Map<string> { ["40k"] = "warhammer", ["AoS"] = "sigmar" } }, Shop);
        Assert.Equal(("P-1-99100000001", "Big  Box", "https://www.warhammer.com/en-GB/shop/big-box", "acme", "99100000002"), (row.Id, row.Name, row.Url, row.Manufacturer, row.Sku));
        Assert.Equal(("https://www.warhammer.com/a.jpg", "out_of_stock", new Prices(Gbp: 29)), (row.ImageUrl, row.Availability, row.Prices));
        Assert.Equal("""{"boxText":["This kit builds one box."],"gameSystem":"warhammer","hierarchy":{"lvl0":["40k","AoS"],"lvl1":["40k \u003E a","40k \u003E b"]},"material":["Plastic","15\u002B Resin"]}""".Replace("\\u003E", ">", StringComparison.Ordinal).Replace("\\u002B", "+", StringComparison.Ordinal), JsonSerializer.Serialize(row.Hints, Json.Strict));
    }

    [Theory]
    [InlineData("prod5100348-99100000001", "99100000001")]
    [InlineData("99100000001", null)]
    [InlineData("P-1-", null)]
    [InlineData("-1", null)]
    public void Without_a_code_of_its_own_a_hit_has_the_end_of_its_id(string id, string? sku)
    {
        var row = GwSearch.ToRow(new() { ObjectId = id, Name = "a" }, "acme", new(), Shop);
        Assert.Equal((sku, null, null, null, 0), (row.Sku, row.Url, row.ImageUrl, row.Availability, row.Hints.Names.Count()));
    }

    [Fact]
    public async Task The_shop_is_read_game_by_game()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {manufacturer: acme}}", "f");
        static string Question(int page, string game) => $$"""{"query":"","hitsPerPage":100,"page":{{page}},"filters":"productType:miniatureKit","facetFilters":[["GameSystemsRoot.lvl0:{{game}}"]]}""";
        var answers = new Map<string>
        {
            ["\"filters\":\"productType:miniatureKit\",\"facets\":[\"GameSystemsRoot.lvl0\"]"] = """{"nbHits":4,"nbPages":0,"hits":[],"facets":{"GameSystemsRoot.lvl0":{"B":1,"A":3}}}""",
            [Question(0, "A")] = """{"nbPages":2,"hits":[{"objectID":"1","name":"a"},{"objectID":"2","name":" "}]}""",
            [Question(1, "A")] = """{"nbPages":2,"hits":[{"objectID":"3","name":"a"}]}""",
            [Question(0, "B")] = """{"nbPages":2,"hits":[{"objectID":"4","name":"a"}]}""",
            [Question(1, "B")] = """{"nbPages":9,"hits":[]}""",
        };
        var site = new Site(answers);
        var sweep = await GwSearch.Read(new(source, site.Client(), folder.Data, default), Stop);
        Assert.Equal(("1 3 4", 5, true), (string.Join(' ', sweep.Rows.Select(row => row.Id)), site.Asked.Count, sweep.Full));
        Assert.All(site.Headers, headers => Assert.True(headers.Contains("x-algolia-api-key")));

        // The search shows only 1,000 of a game, so what is not among them may still be on sale.
        answers[Question(1, "A")] = """{"nbHits":1001,"nbPages":2,"hits":[]}""";
        Assert.False((await GwSearch.Read(new(source, new Site(answers).Client(), folder.Data, default), Stop)).Full);

        // Without games nothing is read, and the source's contract tells of it.
        answers[answers.Keys.First()] = """{"nbHits":4,"hits":[]}""";
        Assert.Empty((await GwSearch.Read(new(source, new Site(answers).Client(), folder.Data, default), Stop)).Rows);
    }
}
