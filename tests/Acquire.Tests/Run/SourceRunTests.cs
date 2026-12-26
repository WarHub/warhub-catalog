using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class SourceRunTests
{
    private sealed record Shelves(IReadOnlyList<string> Paths);

    private sealed record Page
    {
        public int? Next { get; init; }
    }

    [Fact]
    public void A_reader_gets_its_settings_and_its_last_notes_as_records()
    {
        var source = Yaml.Parse<Source>("{id: shop, kind: retailer, strategy: s, scope: {paths: [a, b]}}", "f");
        var run = new SourceRun(source, site: null!, new DataFolder("no such folder"), new(2026, 1, 1));
        Assert.Equal(["a", "b"], run.Scope<Shelves>().Paths);
        Assert.Equal(new Page(), run.Cursor<Page>());
    }

    [Fact]
    public void A_maker_that_a_descriptor_names_must_be_known()
    {
        using var folder = new TestFolder();
        var run = new SourceRun(Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s}", "f"), site: null!, folder.Data, new(2026, 1, 1));
        Assert.Equal("acme", run.Maker("ACME games"));
        Assert.Equal("data/catalog/sources/shop.yaml: scope.manufacturer: no maker is called 'Acne'", Assert.Throws<DataException>(() => run.Maker("Acne")).Message);
    }
}
