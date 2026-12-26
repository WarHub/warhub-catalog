namespace WarHub.Catalog.Cli.Tests;

public sealed class ProductsCommandTests : IDisposable
{
    private readonly Repository repository = new();

    public ProductsCommandTests() => repository.Write(SmallCatalog.Files);

    public void Dispose() => repository.Dispose();

    [Fact]
    public void All_that_follows_from_the_evidence_is_written_and_a_file_nobody_makes_goes()
    {
        string[] made = ["catalog/products/iron.yaml", "catalog/set-contents/iron.yaml", "paints/rosters/warhammer-colour.yaml", "review/categorize.yaml", "review/rehomed.yaml", "review/supersession-proposals.yaml"];
        string[] gone = ["catalog/products/gone.yaml", "catalog/set-contents/gone.yaml", "paints/rosters/gone.yaml"];
        foreach (var file in made) repository.Delete(file);
        foreach (var file in gone) repository.Write(file, "{}\n");
        repository.Change("catalog/overrides.yaml", "products: {}", "products: {iron/9: {name: Nobody}}");
        const string Rows = "evidence/products/weekly/observations.jsonl";
        repository.Write(Rows, repository.Read(Rows) + SmallCatalog.Row("weekly:9", "Unknown", "9", null).Replace("\"iron\"", "null", StringComparison.Ordinal));

        var (code, said) = repository.Warhub("products");
        Assert.Equal(0, code); // also with a row that nobody can place
        Assert.Contains("there is no product iron/9", said, StringComparison.Ordinal);
        Assert.Contains(" products of 2 makers, ", said, StringComparison.Ordinal);
        Assert.Contains("for people: 1 conflicts, ", said, StringComparison.Ordinal);
        Assert.Contains("type: unattributed", repository.Read("review/conflicts.yaml"), StringComparison.Ordinal);
        foreach (var file in made) Assert.Equal(SmallCatalog.Files[file], repository.Read(file));
        foreach (var file in gone) Assert.Null(repository.Read(file));
    }

    [Fact]
    public void Where_nothing_is_new_no_file_changes_and_what_people_decide_never_does()
    {
        Assert.Equal(0, repository.Warhub("products").Code);
        Assert.Equal(SmallCatalog.Files, repository.Files);
    }

    [Fact]
    public void Measuring_writes_nothing()
    {
        var (code, said) = repository.Warhub("measure --axis category");
        Assert.Equal(0, code);
        Assert.Contains("shelf=Books -> book", said, StringComparison.Ordinal);
        Assert.Equal(SmallCatalog.Files, repository.Files);
        Assert.Equal(1, repository.Warhub("measure --axis colour").Code);
    }
}
