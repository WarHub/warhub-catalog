using System.Text.Json;
using WarHub.Catalog.Core;
using static WarHub.Catalog.Acquire.StorefrontPaints;

namespace WarHub.Catalog.Acquire.Tests;

public class StorefrontPaintsTests
{
    private const string Shop = "https://shop.test", Code = "99100000001", Nowhere = "/_next/data/0/en-GB/shop/_.json";

    private static readonly Source Source = Yaml.Parse<Source>(
        "{id: shop, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {manufacturer: acme}}", "f");

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static Hit Paint(string slug, string code = Code) => new() { Slug = slug, Sku = $"prod1-{code}", Name = slug };

    private static string Hints(Row row) => JsonSerializer.Serialize(row.Hints, Json.Strict);

    [Fact]
    public void A_paint_becomes_a_row()
    {
        var hit = JsonSerializer.Deserialize<Hit>($$"""
            {"objectID":"x","slug":"test-red","sku":"prod4210-{{Code}}","name":"Base:  Test Red","price":2.75,"isInStock":true,"version":7,
             "images":["/app/920x950/99100000002_56100000002_BASE_12ML_ALT.jpg","/b.jpg"],"description":"<strong>Red</strong></br>It is supplied in a&nbsp;12ml pot.",
             "paintType":["Technical","Base"],"paintColourRange":"Red","statusCode":"A","isLastChanceToBuy":false,"isAvailableWhileStocksLast":true}
            """, Json.Site)!;
        var detail = new Detail { VolumeMl = 12, LaunchDate = "2022-07-16", LastChanceToBuy = true, Listing = new(Code, "old.jpg", 1) };
        var row = ToRow(hit, detail, "gw", Shop);
        Assert.Equal((Code, "Base: Test Red", Code, "gw", new Prices(Gbp: 2.75m)), (row.Id, row.Name, row.Sku, row.Manufacturer, row.Prices));
        Assert.Equal(($"{Shop}/en-GB/shop/test-red", $"{Shop}/app/920x950/99100000002_56100000002_BASE_12ML_ALT.jpg", "in_stock"), (row.Url, row.ImageUrl, row.Availability));
        Assert.Equal("""{"availableWhileStocksLast":true,"category":"paint","colourFamily":"Red","imageCodes":{"juc":"56100000002","row":"99100000002"},"lastChanceToBuy":true"""
            + ""","launchDate":"2022-07-16","line":"Technical","lines":["Base","Technical"],"listingKey":"prod4210","statusCode":"A","volumeMl":12,"volumeSource":"features"}""", Hints(row));

        // What was read under another code may be about another pot.
        Assert.Equal(Hints(ToRow(hit, null, "gw", Shop)), Hints(ToRow(hit, detail with { Listing = new("99100000002") }, "gw", Shop)));
        var alone = ToRow(hit, null, "gw", Shop).Hints;
        Assert.Equal(("description", false), (alone["volumeSource"].Text, alone["lastChanceToBuy"].IsNone));
        Assert.Equal("""{"category":"paint","listingKey":"prod1"}""", Hints(ToRow(Paint("plain"), null, "gw", Shop)));
    }

    [Theory]
    [InlineData("Tone Pro: Blackstone Void 5", "Blackstone Void", 5)]
    [InlineData("Tone Pro: Shading Medium", null, null)]
    [InlineData("Tone Pro: Blackstone Void 12", null, null)]
    [InlineData("Base: Test Red 1", null, null)]
    public void A_name_of_Tone_Pro_ends_in_its_tone(string name, string? group, int? tone)
    {
        var hints = ToRow(Paint("a") with { Name = name }, null, "gw", Shop).Hints;
        Assert.Equal((group, tone), (hints["toneGroup"].Text, (int?)hints["tone"].Number));
    }

    [Theory]
    [InlineData(null, "99100000001_56100000002_A.jpg", null)] // two pots
    [InlineData(null, "99100000001_A.jpg", null)]
    [InlineData("In a 24ml pot", "a-12ml-v2.jpg", """{"description":24,"image":12}""")]
    [InlineData("In a 400ml can", "/app-12ml/a_18MLa.jpg", "description 400")]
    [InlineData("In an 18ml pot", "a.jpg", "description 18")]
    [InlineData("Holds 12ml", "a_12ML.jpg", "image 12")]
    [InlineData("In a 2.5ml pot", "a_2.5ML.jpg", null)] // no part of a number
    public void The_size_is_what_the_shop_says_without_contradiction(string? description, string image, string? size)
    {
        var hints = ToRow(Paint("a") with { Description = description, Images = [$"/{image}"] }, null, "gw", Shop).Hints;
        Assert.True(hints["imageCodes"].IsNone);
        var claims = hints["volumeClaims"].As<Dictionary<string, int>>();
        Assert.Equal(size, hints["volumeMl"].Number is { } ml ? $"{hints["volumeSource"].Text} {ml}" : claims is null ? null : JsonSerializer.Serialize(claims));
    }

    private static string Record(string attributes) => "{\"pageProps\":{\"context\":{\"productInformation\":{\"inStore\":{\"product\":{\"masterData\":{\"current\":{\"masterVariant\":"
        + $$"""{"attributesRaw":[{{attributes}}]}""" + "}}}}}}}}";

    [Fact]
    public void A_record_has_the_launch_and_the_size()
    {
        var record = JsonElement.Parse(Record("""
            {"name":"features","value":[{"en-GB":"In a tub"},{"en-GB":"<b>Can</b> size:400 ml"},{"en-GB":"Pot size: 12ml"}]},{"name":"kind","value":{"key":"a"}},
            {"name":"productLaunchDate","value":{"en-GB":"2022-07-16 00:00:00"}},{"name":"lastChanceToBuy","value":{"en-GB":"false"}},{"name":"pimKey","value":"99100000001"}
            """));
        Assert.Equal(new Detail { VolumeMl = 400, LaunchDate = "2022-07-16", LastChanceToBuy = false, PimKey = Code }, ToDetail(record));
        Assert.Equal(12, ToDetail(JsonElement.Parse(Record("""{"name":"features","value":[{"en-GB":"For fine work in a 12ml pot"}]}""")))!.VolumeMl);
        Assert.Null(ToDetail(JsonElement.Parse(Record("""{"name":"kind","value":"a"}"""))));
        Assert.Null(ToDetail(JsonElement.Parse("""{"pageProps":{"context":null}}""")));
    }

    private static readonly string Launch = Record("""{"name":"productLaunchDate","value":{"en-GB":"2022-07-16"}}""");

    private static async Task<(Site Site, Sweep Sweep, Records Cursor)> Read(Map<string> answers, string cursor, string hits, int? budget = null, int? total = null)
    {
        using var folder = new TestFolder();
        folder.Write("evidence/products/shop/cursor.yaml", cursor);
        var listed = hits.Split(' ').Select((hit, index) =>
            JsonSerializer.Serialize(new { slug = hit, sku = hit == "x" ? "p-991000000012" : $"p-9910000000{index}", name = hit }));
        answers["productType%3Apaint"] = $$"""{"results":[{"nbHits":{{total ?? hits.Split(' ').Length}},"hits":[]},{"nbHits":9,"hits":[{{string.Join(',', listed)}}]}]}""";
        var site = new Site(answers);
        var sweep = await StorefrontPaints.Read(new(Source, site.Client(), folder.Data, default) { Budget = budget }, Stop);
        return (site, sweep, (Records)sweep.Cursor!);
    }

    /// <summary>What followed the search: "?" is the question for the build, "b1:a" the record of a in the build b1.</summary>
    private static string AskedFor(Site site) => string.Join(' ', site.Asked.Skip(1).Select(path => path == Nowhere ? "?" : ShortName(path)));

    private static string ShortName(string path) => $"{path.Split('/')[3]}:{path.Split('/')[^1].Split('.')[0]}";

    private static Map<string> Answers(params string[] records)
    {
        var answers = new Map<string> { [Nowhere] = "404\n{\"buildId\":\"b1\"}" };
        foreach (var record in records) answers[$"/_next/data/b1/en-GB/shop/{record}.json"] = Launch;
        return answers;
    }

    [Fact]
    public async Task New_paints_are_read_first_then_the_waiting_then_the_changed()
    {
        const string Cursor = """
            pending_details: [a, d]
            details:
              b: {launchDate: '2020-01-01', listing: {pimKey: '99100000009'}}
              c: {launchDate: '2020-01-01', listing: {pimKey: '99100000002', version: 4}}
              gone: {launchDate: '2020-01-01', listing: {pimKey: '99100000009'}}
            """;
        var (site, sweep, cursor) = await Read(Answers("a", "b", "d", "e"), Cursor, "d b c a e");
        Assert.Equal("? b1:e b1:a b1:d b1:b", AskedFor(site));
        Assert.Equal((true, 5, "a b c d e", 0), (sweep.Full, sweep.Rows.Count, string.Join(' ', cursor.Details.Keys.Order(StringComparer.Ordinal)), cursor.Waiting.Count));
        Assert.Equal(("b1", new ListingState("99100000001"), "2022-07-16"), (cursor.BuildId, cursor.Details["b"].Listing, sweep.Rows[1].Hints["launchDate"].Text));

        (site, _, cursor) = await Read(Answers("a", "b", "d", "e"), Cursor, "d b c a e", budget: 1);
        Assert.Equal(("? b1:e", "a d"), (AskedFor(site), string.Join(' ', cursor.Waiting)));
    }

    [Theory]
    [InlineData("a b", 3)] // the list was cut
    [InlineData("a x", 2)] // a paint without a code
    public async Task What_was_not_seen_whole_shows_nobody_as_gone(string hits, int total)
    {
        var (_, sweep, cursor) = await Read(Answers("a", "b"), "details: {gone: {launchDate: '2020-01-01', listing: {pimKey: '1'}}}", hits, total: total);
        Assert.False(sweep.Full);
        Assert.Contains("gone", cursor.Details.Keys, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("""{"results":[{"nbHits":2}]}""")]
    [InlineData("""{"results":[{"nbHits":2},{"message":"no"}]}""")]
    [InlineData("{}")]
    public async Task An_answer_without_the_list_is_a_fault(string answer)
    {
        using var folder = new TestFolder();
        var site = new Site(new Map<string> { ["productType%3Apaint"] = answer });
        await Assert.ThrowsAnyAsync<Exception>(() => StorefrontPaints.Read(new(Source, site.Client(), folder.Data, default), Stop));
    }

    [Fact]
    public async Task A_missing_record_can_mean_that_the_shop_was_built_anew()
    {
        var answers = Answers("a");
        var site = new Rebuilt(answers);
        using var folder = new TestFolder();
        var hits = string.Join(',', new[] { "a", "b", "c" }.Select((slug, index) => $$"""{"slug":"{{slug}}","sku":"p-9910000000{{index}}","name":"n"}"""));
        answers["/1/indexes/*/queries"] = $$"""{"results":[{"nbHits":3},{"nbHits":3,"hits":[{{hits}}]}]}""";
        answers["/_next/data/b2/en-GB/shop/b.json"] = Launch;
        var sweep = await StorefrontPaints.Read(new(Source, new(site, TimeProvider.System, Shop) { Waits = false }, folder.Data, default), Stop);
        var cursor = (Records)sweep.Cursor!;
        // Asked for once more, not after each; and c has no record in the new shop either.
        Assert.Equal("b1:a b1:b b2:b b2:c", string.Join(' ', site.Records));
        Assert.Equal(("b2", null, null, 3), (cursor.BuildId, cursor.Details["a"].DetailMisses, cursor.Details["b"].DetailMisses, cursor.Details["c"].DetailMisses));
        Assert.Empty(cursor.Waiting);
    }

    /// <summary>A shop whose build changes after the first time that it was asked for.</summary>
    private sealed class Rebuilt(Map<string> answers) : HttpMessageHandler
    {
        private int builds;
        public List<string> Records { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == Nowhere) return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) { Content = new StringContent($$"""{"buildId":"b{{++builds}}"}""") });
            if (path.StartsWith("/_next/", StringComparison.Ordinal)) Records.Add(ShortName(path));
            return Task.FromResult(answers.TryGetValue(path, out var answer) ? new HttpResponseMessage { Content = new StringContent(answer) } : new(System.Net.HttpStatusCode.NotFound));
        }
    }

    [Theory]
    // Never read: a missing record counts at once, an empty one or a refusal does not.
    [InlineData("404", "{}", """{"DetailMisses":3}""")]
    [InlineData("{}", "{}", """{"DetailMisses":1}""")]
    [InlineData("{}", "{a: {detailMisses: 1, listing: {pimKey: '99100000000'}}}", """{"DetailMisses":2}""")]
    [InlineData("{}", "{a: {detailMisses: 2, listing: {pimKey: '1'}}}", """{"DetailMisses":1}""")]
    [InlineData("500", "{}", null)]
    // Read before, under another code: it stays.
    [InlineData("404", "{a: {launchDate: '2020-01-01', listing: {pimKey: '1'}}}", """{"LaunchDate":"2020-01-01","RefreshMisses":1}""")]
    [InlineData("{}", "{a: {launchDate: '2020-01-01', listing: {pimKey: '1'}, refreshMisses: 1, refreshListing: {pimKey: '99100000000'}}}", """{"LaunchDate":"2020-01-01","RefreshMisses":2}""")]
    [InlineData("{}", "{a: {launchDate: '2020-01-01', listing: {pimKey: '1'}, refreshMisses: 3, refreshListing: {pimKey: '2'}}}", """{"LaunchDate":"2020-01-01","RefreshMisses":1}""")]
    public async Task What_brought_nothing_is_counted(string answer, string details, string? known)
    {
        var (site, sweep, cursor) = await Read(new() { [Nowhere] = "404\n{\"buildId\":\"b1\"}", ["/_next/data/b1/en-GB/shop/a.json"] = answer }, $"details: {details}", "a");
        Assert.Single(sweep.Rows);
        // After a missing record the build is asked for once more. It is still the same, so the record is not.
        if (answer == "404") Assert.Equal("? b1:a ?", AskedFor(site));
        var detail = cursor.Details.GetValueOrDefault("a");
        Assert.Equal(known, detail is null ? null : JsonSerializer.Serialize(new { detail.LaunchDate, detail.DetailMisses, detail.RefreshMisses },
            new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }));
        Assert.Equal(known is null || detail!.DetailMisses is 1 or 2, cursor.Waiting.Contains("a", StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("{a: {detailMisses: 3, listing: {pimKey: '99100000000'}}}", false)]
    [InlineData("{a: {detailMisses: 3, listing: {pimKey: '99100000000', imageFile: b.jpg}}}", true)] // it has another picture now
    [InlineData("{a: {launchDate: '2020-01-01', listing: {pimKey: '1'}, refreshMisses: 3, refreshListing: {pimKey: '99100000000', version: 8}}}", false)]
    public async Task What_was_read_in_vain_three_times_rests_until_the_listing_changes(string details, bool isRead)
    {
        var (site, _, _) = await Read(Answers("a"), $"details: {details}", "a");
        Assert.Equal(isRead ? "? b1:a" : "", AskedFor(site));
    }

    [Theory]
    [InlineData(Nowhere, "403+cf-ray=1\n", "?")] // no address can be made
    [InlineData(Nowhere, "404\nnothing here", "?")]
    [InlineData("/_next/data/b1/en-GB/shop/b.json", "403+cf-ray=1\n", "? b1:b")] // the next one would fare no better
    public async Task When_the_shop_refuses_all_paints_are_still_there(string refused, string answer, string asked)
    {
        var answers = Answers("a", "b");
        answers[refused] = answer;
        var (site, sweep, cursor) = await Read(answers, "pending_details: [a]", "b a");
        Assert.Equal((2, true, asked, "a b"), (sweep.Rows.Count, sweep.Full, AskedFor(site), string.Join(' ', cursor.Waiting)));
    }
}
