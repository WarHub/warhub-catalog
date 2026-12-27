using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class GwPaintGuidesTests
{
    private static readonly Dictionary<string, int> PotsMl = new(StringComparer.Ordinal) { ["Base"] = 12, ["Shade"] = 12 };

    private static string Paint(string code, string title, string range, string price = "£2.40", string? display = null) =>
        $$"""{"id":"{{code}}","title":"{{title}}","price":"{{price}}","productTitle":"{{range}}","displayName":"{{display ?? $"{range} - {title}"}}","productId":"prod1"}""";

    private static IReadOnlyList<ArchivedProduct>? Read(params string[] paints) =>
        GwPaintGuides.Read($$"""[{"bundles":[{"price":"£14.75","name":"Red Paint Bundle","paints":[{{string.Join(',', paints)}}]}]}]""", PotsMl);

    [Fact]
    public void A_guide_names_the_code_the_range_and_the_price_of_each_paint()
    {
        var paint = Read(Paint("99100000001", "Elf&#39;s Red", "Citadel Base"))!.Single();
        Assert.Equal(("99100000001", "99100000001", "Elf's Red", 2.40m), (paint.Id, paint.Sku, paint.Name, paint.Prices.Gbp));
        Assert.Equal(["Base"], paint.Hints["shelves"].Texts);
        Assert.Equal(12, paint.Hints["volumeMl"].Number);
    }

    [Fact]
    public void A_pot_is_as_large_as_its_own_name_says_or_else_as_those_of_its_range()
    {
        var paints = Read(Paint("99100000001", "Ink", "Citadel Shade", display: "Citadel Shade (2015) - Ink (24ML Shade)"), Paint("99100000002", "Mud", "Citadel Texture"));
        Assert.Equal([24, null], paints!.Select(paint => (int?)paint.Hints["volumeMl"].Number).ToList());
    }

    [Fact]
    public void A_brush_in_a_guide_is_no_paint() => Assert.Empty(Read(Paint("99100000003", "Large Brush", "Brushes"))!);

    [Fact]
    public void A_model_without_a_guide_has_an_empty_one()
    {
        Assert.Empty(GwPaintGuides.Read("""[{"bundles":[]}]""", PotsMl)!);
        Assert.Empty(GwPaintGuides.Read("[{}]", PotsMl)!);
        Assert.Null(GwPaintGuides.Read("<html>Not here</html>", PotsMl));
        Assert.Null(GwPaintGuides.Read("""{"error":1}""", PotsMl));
    }
}
