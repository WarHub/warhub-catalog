using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli.Tests;

public sealed class CarryOverTests : IDisposable
{
    private readonly Repository repository = new();

    public void Dispose() => repository.Dispose();

    [Theory]
    [InlineData("a", "a", "a", CarryOver.Copy.Main)]
    [InlineData("a", "a", "b", CarryOver.Copy.Main)] // the branch knows nothing of its own
    [InlineData("a", "b", "b", CarryOver.Copy.Main)] // and here main has it already
    [InlineData("a", "b", "c", CarryOver.Copy.MainOverBranch)]
    [InlineData("a", "b", null, CarryOver.Copy.MainOverBranch)] // main gave the evidence up
    [InlineData("a", "b", "a", CarryOver.Copy.Branch)]
    [InlineData(null, "b", null, CarryOver.Copy.Branch)] // new on the branch
    public void The_branch_counts_only_where_it_alone_has_changed(string? atBase, string onBranch, string? onMain, CarryOver.Copy expected) =>
        Assert.Equal(expected, CarryOver.Choose(atBase, onBranch, onMain));

    [Fact]
    public void What_the_run_has_not_brought_anew_is_taken_from_the_branch_whole()
    {
        foreach (var source in (string[])["weekly", "nightly", "both", "added"]) repository.Write($"catalog/sources/{source}.yaml", $"{{id: {source}, kind: retailer, strategy: none}}");
        foreach (var source in (string[])["weekly", "nightly", "both", "dropped"]) Rows(source, "old");
        repository.Write("evidence/products/weekly/gone.yaml", "old");
        repository.Commit("base");
        repository.Git("checkout", "--quiet", "-b", "bot");
        foreach (var source in (string[])["weekly", "nightly", "both", "added", "dropped"]) Rows(source, "branch");
        repository.Delete("evidence/products/weekly/gone.yaml");
        repository.Commit("last night");
        repository.Git("checkout", "--quiet", "main");
        Rows("both", "main");
        repository.Commit("on main");
        Rows("nightly", "tonight");

        var git = new Git(repository.Data);
        var result = CarryOver.Run(new DataFolder(repository.Data), git, "bot", CarryOver.BaseOf(git, "bot")!);

        Assert.Equal(["added", "weekly"], result.Carried);
        Assert.Equal(["both"], result.Kept);
        Assert.Equal("branch tonight main branch old", string.Join(' ', ((string[])["weekly", "nightly", "both", "added", "dropped"]).Select(source => repository.Read($"evidence/products/{source}/observations.jsonl"))));
        Assert.Null(repository.Read("evidence/products/weekly/gone.yaml"));

        void Rows(string source, string text) => repository.Write($"evidence/products/{source}/observations.jsonl", text);
    }
}
