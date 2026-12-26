namespace WarHub.Catalog.Cli.Tests;

/// <summary>Over a repository with a small catalog on main.</summary>
public sealed class IntegrateTests : IDisposable
{
    private const string Health = "schemaVersion: 1\nsources:\n  {0}:\n    status: ok\n    lastRun: '{1}'\n    history:\n    - date: '{1}'\n      status: ok\n";
    private const string Rows = "evidence/products/{0}/observations.jsonl";

    private readonly Repository repository = new();
    private string log = "";

    public IntegrateTests()
    {
        repository.Write(SmallCatalog.Files);
        repository.Commit("main");
    }

    /// <summary>The branch <c>bot</c>: one more night of the source <c>weekly</c>, unmerged.</summary>
    private void LastNight()
    {
        repository.Git("checkout", "--quiet", "-b", "bot");
        repository.Write(string.Format(null, Rows, "weekly"), SmallCatalog.Row("weekly:1", "Void Rules", "1001", null) + SmallCatalog.Row("weekly:2", "Dark Book", "1003", null));
        repository.Write("state/source-health.yaml", string.Format(null, Health, "weekly", "2026-01-02"));
        repository.Commit("last night");
        repository.Git("checkout", "--quiet", "main");
    }

    public void Dispose() => repository.Dispose();

    [Fact]
    public void Tonights_evidence_and_the_unmerged_one_become_products()
    {
        LastNight();
        string[] made = ["paints/rosters/warhammer-colour.yaml", "catalog/set-contents/iron.yaml", "review/categorize.yaml"];
        foreach (var file in made) repository.Delete(file);
        Job("cut-off", "maker", "");
        repository.Delete("../artifacts/cut-off/state/source-health.yaml");
        Environment.SetEnvironmentVariable("READING", "cancelled");
        Job("A", "shop", repository.Read(string.Format(null, Rows, "shop")) + SmallCatalog.Row("shop:4", "Light Book", "1004", null));
        var night = Integrate("bot");

        Assert.True(night.Code == 0, night.Body);
        Assert.Equal("push=true\n", night.SaidToWorkflow);
        Assert.Contains($"**Run:** {Repository.RunUrl}", night.Body, StringComparison.Ordinal);
        Assert.Contains(":warning: A group of sources failed or was cut off", night.Body, StringComparison.Ordinal);
        Assert.Contains("- `weekly`", night.Body, StringComparison.Ordinal);
        Assert.Contains("cut-off was cut off: nothing of it is taken\ncarried over from bot: weekly; kept from main: nothing", log.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("### Data checks: passed", night.Body, StringComparison.Ordinal);
        Assert.Contains("| iron | 5 |", night.Body, StringComparison.Ordinal);
        Assert.All(made, file => Assert.NotNull(repository.Read(file)));
        var products = repository.Read("catalog/products/iron.yaml");
        Assert.Contains("name: Dark Book", products, StringComparison.Ordinal);
        Assert.Contains("name: Light Book", products, StringComparison.Ordinal);
        var health = repository.Read("state/source-health.yaml");
        Assert.Contains("weekly:", health, StringComparison.Ordinal);
        Assert.Contains("shop:", health, StringComparison.Ordinal);
    }

    [Fact]
    public void After_a_merge_there_is_no_branch_and_an_only_job_has_no_folder_of_its_own()
    {
        repository.Write("evidence/products/shop/cursor.yaml", "last_run_date: '2026-01-01'\n");
        Job(".", "shop", "");
        var night = Integrate("origin/bot");
        Assert.Contains("### Sources carried over: none", night.Body, StringComparison.Ordinal);
        Assert.Equal("", repository.Read(string.Format(null, Rows, "shop")));
        Assert.Null(repository.Read("evidence/products/shop/cursor.yaml")); // the job did not have it any more
    }

    [Fact]
    public void A_later_stage_that_fails_does_not_cost_the_evidence()
    {
        Job("A", "shop", SmallCatalog.Row("shop:4", "Light Book", "1004", null));
        repository.Write("catalog/matches.yaml", "{}\n");
        var before = repository.Read("catalog/products/iron.yaml");
        var night = Integrate("origin/bot");

        Assert.Equal(2, night.Code);
        Assert.Equal("push=true\n", night.SaidToWorkflow);
        Assert.Contains("Failed: rosters, products", night.Body, StringComparison.Ordinal);
        Assert.Contains("data/catalog/matches.yaml", night.Body, StringComparison.Ordinal);
        Assert.Contains("Light Book", repository.Read(string.Format(null, Rows, "shop")), StringComparison.Ordinal);
        Assert.Equal(before, repository.Read("catalog/products/iron.yaml"));
    }

    [Fact]
    public void A_published_barcode_that_is_gone_needs_a_person()
    {
        foreach (var source in (string[])["shop", "maker"])
            Job(source, source, repository.Read(string.Format(null, Rows, source))!.Replace($",\"ean\":\"{SmallCatalog.BookBarcode}\"", "", StringComparison.Ordinal));
        var night = Integrate("origin/bot");
        Assert.Equal(2, night.Code);
        Assert.Contains($"#### Lost barcodes of products\n\n- iron/1001 had {SmallCatalog.BookBarcode} and has none now", night.Body, StringComparison.Ordinal);
        Assert.Contains("### Data checks: passed", night.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_is_pushed_when_the_branch_or_a_job_cannot_be_read()
    {
        Job("A", "shop", "");
        repository.Write("../artifacts/A/state/source-health.yaml", "schemaVersion: 1\n");
        Assert.Equal((1, "", null), Integrate("origin/bot"));

        Job("A", "shop", "");
        repository.Git("checkout", "--quiet", "--orphan", "other");
        repository.Commit("no parent");
        repository.Git("checkout", "--quiet", "main");
        Assert.Equal((1, "", null), Integrate("other"));
        Assert.Equal(SmallCatalog.Files[string.Format(null, Rows, "shop")], repository.Read(string.Format(null, Rows, "shop")));
    }

    /// <summary>What one job left: the rows of a source, and how the reading ended.</summary>
    private void Job(string name, string source, string rows)
    {
        repository.Write($"../artifacts/{name}/{string.Format(null, Rows, source)}", rows);
        repository.Write($"../artifacts/{name}/state/source-health.yaml", string.Format(null, Health, source, "2026-01-03"));
    }

    private (int Code, string SaidToWorkflow, string? Body) Integrate(string branch)
    {
        (var code, log) = repository.Warhub($"integrate --artifacts @artifacts --branch {branch} --body @body.md");
        return (code, repository.SaidToWorkflow, repository.Read("../body.md"));
    }
}
