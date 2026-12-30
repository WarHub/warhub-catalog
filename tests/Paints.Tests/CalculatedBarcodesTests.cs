using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints.Tests;

public class CalculatedBarcodesTests
{
    private const string First = "9900000010010", Second = "9900000010027";

    private static readonly Dictionary<string, PaintMaker> Makers = new(StringComparer.Ordinal)
    {
        ["ruled"] = new() { Name = "Ruled", Maker = "ruled", BarcodeBlock = "9900000" },
        ["plain"] = new() { Name = "Plain", Maker = "plain" },
    };

    [Fact]
    public void A_barcode_that_nobody_states_is_calculated_be_it_the_first_of_its_paint_or_another() =>
        Assert.Equal($"{First} {Second}", Run([Brand("ruled", First, Second)]));

    [Fact]
    public void A_maker_who_does_not_number_its_barcodes_so_has_none() =>
        Assert.Empty(Run([Brand("plain", First)]));

    [Fact]
    public void A_barcode_of_another_block_was_not_made_of_the_number() =>
        Assert.Empty(Run([Brand("ruled", "9900001010019")]));

    [Fact]
    public void A_product_a_harvest_a_list_a_shop_or_a_page_that_states_it_is_a_witness()
    {
        IReadOnlyList<BrandFile> brands = [Brand("ruled", First, Second)];
        Assert.Equal(Second, Run(brands, products: [new() { Id = "ruled/1", Name = "Red", Status = Status.Current, Evidence = [], Ean = First }]));
        Assert.Equal(Second, Run(brands, harvest: $"enrich: {{Red|Base: {{ean: '{First}'}}}}"));
        Assert.Equal(First, Run(brands, harvest: $"enrich: {{Red|Base: {{additionalEans: ['{Second}']}}}}"));
        Assert.Equal(First, Run(brands, harvest: $"additions: [{{name: Blue, set: Base, source: s, sourceUrl: https://a, ean: '{Second}'}}]"));
        Assert.Equal(Second, Run(brands, list: $"barcode: '{First}'"));
        Assert.Equal(First, Run(brands, list: $"otherBarcodes: ['{Second}']"));
        Assert.Equal($"{First} {Second}", Run(brands, list: "barcode: '9900000010011'")); // a wrong check digit
        Assert.Equal(Second, Run(brands, shop: new("1001", First, "Red", "https://a", "shop")));
        Assert.Equal(First, Run(brands, page: Second));
        Assert.Equal(First, Run(brands, found: Second));
        Assert.Equal(Second, Run(brands, decided: $"ruled: {{Red|Base: {{ean: '{First}'}}}}"));
        Assert.Equal($"{First} {Second}", Run(brands, decided: $"ruled: {{Red|Base: {{additionalEans: ['{Second}']}}}}")); // kept, not read
    }

    private static string Run(IReadOnlyList<BrandFile> brands, IReadOnlyList<Product>? products = null, string? harvest = null, string? list = null, StoreItem? shop = null, string? page = null, string? found = null, string decided = "{}") =>
        string.Join(' ', CalculatedBarcodes.Run(brands, Makers, products ?? [], harvest is null ? [] : [Yaml.Parse<HarvestFile>(harvest, "harvest")],
            list is null ? [] : [Yaml.Parse<MakerList>($"{{source: s, lists: [], ranges: [{{set: Base, paints: {{'1001': {{name: Red, {list}}}}}}}]}}", "list")],
            shop is null ? [] : [new() { Stores = new Dictionary<string, StoreSnapshot>(StringComparer.Ordinal), Items = [shop] }],
            page is null ? [] : [new() { Title = "A page", Url = "https://a", Read = Small.Today, Barcodes = [page] }],
            found is null ? [] : [new() { Url = "https://a", OtherEans = [found] }], Yaml.Parse<PaintOverrides>(decided, "overrides.yaml")).Order(StringComparer.Ordinal));

    private static BrandFile Brand(string slug, string first, params string[] others) => new()
    {
        Brand = slug, BrandSlug = slug, Source = "", License = "", Paints = [Small.Was($"{slug}/red", "Red", code: "1001", ean: first) with { AdditionalEans = others }],
    };
}
