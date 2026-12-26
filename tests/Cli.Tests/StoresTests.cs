namespace WarHub.Catalog.Cli.Tests;

public sealed class StoresTests : IDisposable
{
    private readonly Repository repository = new();

    public StoresTests()
    {
        repository.Write("paints/store-sources.yaml", """
            red: {stores: [{id: one, platform: pages, baseUrl: 'https://shop.test', rps: 1, listings: [/red]}]}
            blue: {stores: [{id: one, platform: pages, baseUrl: 'https://shop.test', rps: 1, listings: [/blue]}, {id: two, platform: pages, baseUrl: 'https://shop.test', rps: 1, listings: [/blue]}]}
            """);
        Directory.CreateDirectory(Path.Combine(repository.Data, "paints/stores"));
        Record("red/one", "red", 200);
        Record("blue/one", "blue", 200);
        Record("blue/two", "blue", 200);
    }

    public void Dispose() => repository.Dispose();

    /// <summary>A shop with one shelf that links to one paint.</summary>
    private void Record(string store, string shelf, int status)
    {
        string Line(string path, int answer, string body) => $$"""{"method":"GET","url":"https://shop.test{{path}}","status":{{answer}},"headers":[],"body":"{{body}}"}""" + "\n";
        repository.Write($"../tape/{store}/exchanges.jsonl", Line("/robots.txt", 404, "shelf") + string.Concat(Enumerable.Repeat(Line($"/{shelf}", status, "shelf"), 5)) + Line("/paint", 200, "paint"));
        repository.Write($"../tape/{store}/bodies/shelf", """<a href="/paint">x</a>""");
        repository.Write($"../tape/{store}/bodies/paint", $"""<i itemprop="sku" content="{store}"></i><i itemprop="gtin13" content="501"></i>""");
    }

    private int Stores(string options) => repository.Warhub($"stores {options}").Code;

    private string? Written(string brand) => repository.Read($"paints/stores/{brand}.yaml");

    [Fact]
    public void Every_brand_is_read_from_a_recording()
    {
        Assert.Equal(0, Stores("--replay @tape --record @asked"));
        Assert.Contains("sku: red/one", Written("red"), StringComparison.Ordinal);
        Assert.Contains("sku: blue/two", Written("blue"), StringComparison.Ordinal);
        Assert.NotNull(repository.Read("../asked/blue/two/exchanges.jsonl"));
    }

    [Fact]
    public void One_shop_of_a_brand_is_read_and_the_rest_stays()
    {
        Assert.Equal(0, Stores("blue --replay @tape"));
        Record("blue/one", "blue", 200);
        repository.Write("../tape/blue/one/bodies/paint", "<h1>no paint any more</h1>");
        repository.Delete("../tape/blue/two/exchanges.jsonl");
        Assert.Equal(0, Stores("blue/one --replay @tape"));
        Assert.Null(Written("red"));
        Assert.Contains("sku: blue/two", Written("blue"), StringComparison.Ordinal);
        Assert.DoesNotContain("sku: blue/one", Written("blue"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(429, 3)]
    [InlineData(404, 1)]
    public void What_a_shop_refuses_leaves_the_brand_as_it_was(int status, int exit)
    {
        repository.Write("paints/stores/blue.yaml", "blue: {stores: {}, items: []}\n");
        Record("blue/two", "blue", status);
        Assert.Equal(exit, Stores("--replay @tape"));
        Assert.NotNull(Written("red")); // it was complete before
        Assert.Equal("blue: {stores: {}, items: []}\n", Written("blue"));
    }

    [Fact]
    public void A_brand_without_a_barcode_keeps_its_file()
    {
        repository.Write("paints/stores/red.yaml", "red: {stores: {}, items: []}\n");
        repository.Write("../tape/red/one/bodies/paint", "<html>");
        Assert.Equal(0, Stores("red --replay @tape"));
        Assert.Equal("red: {stores: {}, items: []}\n", Written("red"));
    }

    [Theory]
    [InlineData("green")]
    [InlineData("red/two")]
    [InlineData("red nobody")]
    public void An_unknown_name_is_1_and_reads_nothing(string names)
    {
        Assert.Equal(1, Stores($"{names} --replay @tape"));
        Assert.Null(Written("red"));
    }
}
