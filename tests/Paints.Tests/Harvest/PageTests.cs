using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints.Tests;

/// <summary>What the page of a paint says, and how its title becomes a name.</summary>
public class PageTests
{
    private static Addition Read(string brand, string source, string row, string rules = "") =>
        Assert.Single(SmallHarvest.Read(brand, $$"""
            harvest: {ranges: [{set: Colors}]{{rules}}}
            rows: { {{source}}: [{sku: A1, {{row}}}]}
            """).Additions);

    [Theory]
    [InlineData("name: Black, ml: 40, hints: {sizes: [17 ml], description: 20 ml}", 40, null)]
    [InlineData("name: Black, hints: {sizes: [17 ml], description: 20 ml}", 17, null)]
    [InlineData("name: Black, hints: {sizes: [15 g]}", null, 15)]
    [InlineData("name: 'Black, 60ml', hints: {sizes: [17 ml], description: 20 ml}", 60, null)]
    [InlineData("name: Black, hints: {sizes: [17 ml, 60 ml], description: 20 ml}", 20, null)]
    [InlineData("name: Black, hints: {description: '20&nbsp;<b>ml</b>'}", 20, null)]
    [InlineData("name: Black, hints: {description: 20 ml and once more 20ML}", 20, null)]
    [InlineData("name: Black, hints: {description: 'No. 5<br>20 ml, article 12018ml'}", 20, null)]
    [InlineData("name: Black, hints: {description: 20 ml or 60 ml}", null, null)]
    [InlineData("name: Black 17 ml and 60 ml, hints: {description: 20 ml}", null, null)]
    [InlineData("name: Black, hints: {description: a case of 0 ml}", null, null)]
    [InlineData("name: Black, hints: {sizes: [8 x 18 ml]}", null, null)]
    public void The_size_is_that_of_the_first_that_speaks(string row, int? millilitres, int? grams)
    {
        var paint = Read("andrea-color", "mfr-andrea", row);
        Assert.Equal((millilitres, grams), (paint.VolumeMl, paint.WeightG));
    }

    [Fact]
    public void What_is_weighed_has_not_the_volume_of_its_range()
    {
        var harvest = SmallHarvest.Read("andrea-color", "{harvest: {ranges: [{set: Colors, volumeMl: 17}]}, rows: {mfr-andrea: [{name: Pigment, sku: A1, hints: {sizes: [15 g]}}]}}");
        Assert.Equal((null, 15), (Assert.Single(harvest.Additions).VolumeMl, harvest.Additions[0].WeightG));
    }

    [Theory]
    [InlineData(59, null)]
    [InlineData(60, Container.Bottle)]
    public void From_60_ml_up_a_paint_comes_in_a_bottle(int size, Container? container) =>
        Assert.Equal(container, Read("andrea-color", "mfr-andrea", $"name: Black, ml: {size}").Container);

    [Fact]
    public void A_page_can_state_nonsense()
    {
        var harvest = SmallHarvest.Read("andrea-color", "{harvest: {ranges: [{set: Colors}]}, rows: {mfr-andrea: [{name: ' Black &amp; White ', sku: '', priceEur: 0, priceUsd: 3, ean: '5060843100101'}]}}");
        var paint = Assert.Single(harvest.Additions);
        Assert.Equal(("Black & White", null, null, 3m, null), (paint.Name, paint.ProductCode, paint.PriceEur, paint.PriceUsd, paint.Ean));
    }

    [Theory]
    [InlineData("LIGHT EARTH", "Light Earth")]
    [InlineData("light Earth", "Light Earth")]
    [InlineData("McCallum GREEN", "McCallum Green")]
    [InlineData("OLIVE FS36176", "Olive FS36176")]
    [InlineData("U.S. ARMY A", "U.S. Army A")]
    [InlineData("INTERIOR", "Interior")]
    [InlineData("DRAGON'S ÉCLAIR", "Dragon's Éclair")]
    [InlineData("NATO BLACK", "NATO Black")]
    [InlineData("OLVIE-GREEN", "Olive-Green")]
    [InlineData("STEEL 30ML", "Steel 30ml")]
    public void A_title_in_capitals_becomes_a_name(string title, string name) =>
        Assert.Equal(name, Read("scale75", "mfr-scale75", $"name: \"{title}\"", ", words: [NATO], misspelt: {OLVIE: Olive, 30ML: 30ml}").Name);
}
