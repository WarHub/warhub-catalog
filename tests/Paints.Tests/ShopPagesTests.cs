using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints.Tests;

public class ShopPagesTests
{
    private const string Red = "9900000000011", RedBefore = "9900000000028";

    [Fact]
    public void A_barcode_has_the_page_of_its_product_and_then_those_of_the_shops_as_they_are_trusted()
    {
        IReadOnlyList<Product> products = [Sold("acme/2", null, Red), Sold("acme/1", "https://daily/red", RedBefore, Red)];
        var stores = new Dictionary<string, StoreFile>(StringComparer.Ordinal) { ["acme"] = new() { Stores = new Dictionary<string, StoreSnapshot>(StringComparer.Ordinal), Items = [Item("gone"), Item("second"), Item("first")] } };
        var trusted = Yaml.Parse<Dictionary<string, BrandStores>>("acme: {stores: [{id: first, platform: shopify, baseUrl: https://first, rps: 1}, {id: second, platform: shopify, baseUrl: https://second, rps: 1}]}", "stores");
        var pages = ShopPages.Run(products, stores, trusted);
        Assert.Equal("https://daily/red https://first/red https://second/red https://gone/red", string.Join(' ', pages[Red]));
        Assert.Equal("https://daily/red", Assert.Single(pages[RedBefore]));
    }

    private static StoreItem Item(string shop) => new("A1", Red, "Red", $"https://{shop}/red", shop);

    private static Product Sold(string id, string? page, string ean, params string[] others) =>
        new() { Id = id, Name = "Red", Status = Status.Current, Evidence = [], Url = page, Ean = ean, AdditionalEans = others };
}
