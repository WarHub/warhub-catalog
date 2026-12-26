using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class ErrandsTests
{
    private static readonly IReadOnlyDictionary<string, Source> Sources = new[]
    {
        "{id: a, schedule: {group: N, budget: 10, weeklyBudget: 20}",
        "{id: b, schedule: {group: N, budget: 10}",
        "{id: w, schedule: {group: N, maxBudget: 10, weeklyOnly: true}",
        "{id: hand",
    }.Select(source => Yaml.Parse<Source>($"{source}, kind: retailer, strategy: shopify, scope: {{currency: gbp}}}}", "f")).ToDictionary(source => source.Id, StringComparer.Ordinal);

    [Theory]
    [InlineData("N", false, "", "a b")]
    [InlineData("N", true, "", "a b w")]
    [InlineData("N", false, "b hand", "b")] // the same choice is given to every group
    [InlineData("N", false, "w", "w")]
    [InlineData("manual", true, "", "")]
    [InlineData("manual", false, "b hand", "hand")]
    public void A_group_reads_its_sources_and_what_is_in_no_group_waits_for_a_person(string group, bool weekly, string only, string read) =>
        Assert.Equal(read, string.Join(' ', Errands.InGroup(Sources, group, weekly, only.Split(' ', StringSplitOptions.RemoveEmptyEntries))));

    [Theory]
    [InlineData("a", false, null, 10)]
    [InlineData("a", true, null, 20)]
    [InlineData("a", true, 5, 5)]
    [InlineData("b", true, null, 10)]
    [InlineData("hand", false, 5, 5)]
    [InlineData("w", true, null, 10)]
    [InlineData("w", true, 5, 5)]
    [InlineData("w", true, 50, 10)]
    public void The_budget_is_the_command_lines_or_else_the_weekly_or_else_the_scheduled_one_within_what_the_site_allows(string id, bool weekly, int? given, int budget) =>
        Assert.Equal(budget, Assert.Single(Errands.For(Sources, [id, id], weekly, given)).Budget);

    [Fact]
    public void Sources_are_read_in_the_order_of_their_ids() =>
        Assert.Equal("a b hand", string.Join(' ', Errands.For(Sources, ["hand", "b", "a"], weekly: false, budget: 1).Select(errand => errand.Source.Id)));

    [Theory]
    [InlineData("hand", "more pages than one run can read")]
    [InlineData("nobody", "there is no such source")]
    public void What_cannot_be_read_is_told_before_anything_is(string id, string fault) =>
        Assert.Contains(fault, Assert.Throws<DataException>(() => Errands.For(Sources, ["a", id], weekly: false, budget: null)).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData("woo-store-api", "manufacturer: acme", false)]
    [InlineData("woo-store-api", "manufacturer: acme, gtinFromJsonLd: true", true)]
    [InlineData("shopify-paints", "vendors: [acme]", true)]
    [InlineData("shopify-paints", "skipDetails: true", false)]
    public void Only_a_source_whose_pages_are_read_needs_a_budget(string strategy, string scope, bool needed)
    {
        var source = Yaml.Parse<Source>($"{{id: x, kind: retailer, strategy: {strategy}, scope: {{currency: gbp, {scope}}}}}", "f");
        Assert.Equal(needed, Record.Exception(() => Errands.For(new Map<Source> { ["x"] = source }, ["x"], false, null)) is DataException);
    }

    [Theory]
    [InlineData("strategy: none, scope: {}", "nothing reads a source")]
    [InlineData("strategy: shopify, scope: {currency: gbp, vendor: x}", "vendor")]
    [InlineData("strategy: shopify, scope: {currency: gbp}, contract: {requiredFieldRates: {nmae: 1}}", "'nmae' cannot be asked for")]
    [InlineData("strategy: sitemap-sd-paints, scope: {manufacturer: a, page: {name: a, mpn: a, ml: a, price: a, imageUrl: a, description: a}}", "no currency")]
    public void A_descriptor_without_a_reader_or_with_a_misspelt_setting_is_a_fault(string descriptor, string fault)
    {
        var source = Yaml.Parse<Source>($"{{id: x, kind: retailer, {descriptor}}}", "f");
        Assert.Contains(fault, Assert.Throws<DataException>(() => Errands.For(new Map<Source> { ["x"] = source }, ["x"], false, 1)).Message, StringComparison.Ordinal);
    }
}
