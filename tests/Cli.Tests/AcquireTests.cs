namespace WarHub.Catalog.Cli.Tests;

public sealed class AcquireTests : IDisposable
{
    private const string Rows = "evidence/products/net/observations.jsonl", Cursor = "evidence/products/net/cursor.yaml", Health = "state/source-health.yaml";

    private readonly Repository repository = new();

    public AcquireTests()
    {
        repository.Write(SmallCatalog.Files);
        repository.Write("catalog/sources/net.yaml", "{id: net, kind: retailer, strategy: shopify, baseUrl: 'https://shop.test', scope: {currency: gbp}, schedule: {group: R, budget: 0}}");
        repository.Write("catalog/sources/mfr-gw-trade.yaml", "{id: mfr-gw-trade, kind: manufacturer, strategy: gw-trade-sheets, baseUrl: 'https://trade.test', scope: {manufacturer: Iron, resourcesPath: /, countries: [1]}, politeness: {ignoreRobots: true}}");
        repository.Write("catalog/sources/once-a-week.yaml", "{id: once-a-week, kind: retailer, strategy: shopify, baseUrl: 'https://shop.test', scope: {currency: gbp}, schedule: {group: R, budget: 0, weeklyOnly: true}}");
        repository.Write("snapshots/mfr-gw-trade/sheets.jsonl", """{"row":{"Product Code":"99100000001","Description":"TANK","Date":"2026-01-01"},"sheet":"Insertions","workbook":"a.xlsx"}""" + "\n");
        repository.Write("../tape/mfr-gw-trade/exchanges.jsonl", "");
        repository.Write("../tape/net/exchanges.jsonl", """
            {"method":"GET","url":"https://shop.test/robots.txt","status":404,"headers":[],"body":"none"}
            {"method":"GET","url":"https://shop.test/products.json?limit=250&page=1","status":200,"headers":[],"body":"list"}
            {"method":"GET","url":"https://shop.test/products.json?limit=250&page=2","status":200,"headers":[],"body":"end"}
            """);
        repository.Write("../tape/net/bodies/none", "");
        repository.Write("../tape/net/bodies/list", """{"products":[{"handle":"tank","title":"Tank","vendor":"Iron"}]}""");
        repository.Write("../tape/net/bodies/end", """{"products":[]}""");
    }

    public void Dispose() => repository.Dispose();

    [Fact]
    public void A_group_is_read_from_a_recording_and_handed_on()
    {
        Assert.Equal(0, repository.Warhub("acquire --group R --replay @tape --record @asked --artifact @part").Code);
        Assert.StartsWith($$"""{"source":"net","lastRead":"{{SmallCatalog.Day}}",""", repository.Read(Rows), StringComparison.Ordinal);
        Assert.Contains("\n{\"id\":\"tank\"", repository.Read(Rows), StringComparison.Ordinal);
        Assert.Equal(3, File.ReadLines(repository.Beside("asked/net/exchanges.jsonl")).Count());
        foreach (var file in (string[])[Rows, Cursor, Health]) Assert.Equal(repository.Read(file), File.ReadAllText(repository.Beside($"part/{file}")));
        Assert.False(Path.Exists(repository.Beside("part/catalog")));
    }

    [Theory]
    [InlineData("--budget 1", "name the sources with --source, or a group with --group")]
    [InlineData("--source net --group R", "name the sources with --source, or a group with --group")]
    [InlineData("--source net --only net", "--only chooses from a --group")]
    [InlineData("--group R --mode monthly", "'monthly'")]
    [InlineData("--source nobody", "nobody")]
    [InlineData("--source mfr-gw-trade --budget 1 --record @data", "may not lie in a repository")] // made one below
    public void What_cannot_be_meant_is_1_and_reads_nothing(string options, string message)
    {
        Directory.CreateDirectory(repository.Beside(".git"));
        var (code, said) = repository.Warhub($"acquire {options} --replay @tape");
        Assert.Equal(1, code);
        Assert.Contains(message, said, StringComparison.Ordinal);
        Assert.Null(repository.Read(Rows));
    }

    [Fact]
    public void A_recording_of_the_trade_files_does_not_reach_GitHub()
    {
        const string OnGitHub = "GITHUB_ACTIONS";
        var before = Environment.GetEnvironmentVariable(OnGitHub);
        try
        {
            Environment.SetEnvironmentVariable(OnGitHub, "true");
            Assert.Contains("may not lie in a repository or on GitHub", repository.Warhub("acquire --source mfr-gw-trade --budget 1 --replay @tape --record @asked").Said, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(OnGitHub, before);
        }
    }

    /// <summary>Each of these runs asks for what the recording does not have, or is out of time before it asks.</summary>
    [Theory]
    [InlineData("--group R", 0)]
    [InlineData("--group R --mode weekly", 1)]
    [InlineData("--group R --mode weekly --only net", 0)]
    [InlineData("--group R --budget 1", 1)]
    [InlineData("--source net --time-limit 0", 3)]
    [InlineData("--source mfr-gw-trade", 1)]
    [InlineData("--source mfr-gw-trade --from-snapshot", 0)]
    public void What_a_run_is_told_reaches_the_reader(string options, int exit) => Assert.Equal(exit, repository.Warhub($"acquire {options} --replay @tape").Code);

    /// <summary>What a broken source had before is handed on with the news that it broke.</summary>
    [Fact]
    public void A_failed_source_is_handed_on_too()
    {
        repository.Write(Cursor, "last_run_date: '2026-01-01'\n");
        repository.Delete("../tape/net/bodies/end");
        Assert.Equal(1, repository.Warhub("acquire --source net --budget 0 --replay @tape --artifact @part").Code);
        Assert.Equal("last_run_date: '2026-01-01'\n", repository.Read($"../part/{Cursor}"));
        Assert.Contains("error", repository.Read($"../part/{Health}"), StringComparison.Ordinal);
    }
}
