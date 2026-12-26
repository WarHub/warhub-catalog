namespace WarHub.Catalog.Acquire.Tests;

public class PagesReadOnceTests
{
    public sealed record Facts : IPageFacts
    {
        public string? Name { get; init; }
        public int? DetailMisses { get; init; }
    }

    private static readonly PagesReadOnce<Facts> Known = new()
    {
        Details = new Map<Facts> { ["1"] = new() { Name = "known" }, ["2"] = new() { DetailMisses = 2 }, ["3"] = new() { DetailMisses = 3 }, ["4"] = new() { Name = "not sold any more" } },
    };

    [Fact]
    public void Pages_never_read_are_due_first_then_those_that_said_nothing_twice() =>
        Assert.Equal(["b10", "b9", "7", "10", "2"], Known.Due(["1", "2", "3", "10", "7", "b9", "b10"]));

    [Theory]
    [InlineData("a page", "a page", null)]
    [InlineData("", null, 3)] // it was read twice in vain before
    [InlineData("404", null, 3)]
    [InlineData("500", null, 2)]
    public async Task A_page_that_says_something_is_not_read_again(string page, string? name, int? misses)
    {
        using var folder = new TestFolder();
        var site = new Site(new Map<string> { ["/2"] = page });
        var source = Core.Yaml.Parse<Core.Source>("{id: shop, kind: manufacturer, strategy: s, scope: {}}", "f");
        var counts = new Tally();
        var pages = await Known.ReadDue(new(source, site.Client(), folder.Data, default), new Map<string> { ["1"] = "/1", ["2"] = "/2", ["3"] = "/3" }, counts,
            (_, text) => text.Length > 0 ? new() { Name = text } : null, TestContext.Current.CancellationToken);
        Assert.All(site.Asked, asked => Assert.Equal("/2", asked));
        Assert.Equal((name, misses), (pages.Details["2"].Name, pages.Details["2"].DetailMisses));
        Assert.Equal(("known", name), (pages.Of("1")?.Name, pages.Of("2")?.Name));
        Assert.False(pages.Details.ContainsKey("4"));
        Assert.Null(pages.Of("3"));
    }
}
