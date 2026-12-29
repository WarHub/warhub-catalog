using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>By barcode, where shops sell what carries it. A barcode is on the bottle, so the page shows that paint whatever the shop calls it.</summary>
public static class ShopPages
{
    /// <summary>The pages of the products first, which are read every night, then those of the paint shops, the most trusted first.</summary>
    /// <param name="stores">By brand, as <paramref name="trusted"/> is.</param>
    public static ILookup<string, string> Run(IReadOnlyList<Product> products, IReadOnlyDictionary<string, StoreFile> stores, IReadOnlyDictionary<string, BrandStores> trusted)
    {
        var ofProducts = products.Where(product => product.Url is not null).OrderBy(product => product.Id, StringComparer.Ordinal)
            .SelectMany(product => product.Barcodes, (product, barcode) => (Barcode: barcode, Page: product.Url!));
        var ofStores = stores.OrderBy(brand => brand.Key, StringComparer.Ordinal).SelectMany(brand => InOrder(brand.Value.Items, trusted.GetValueOrDefault(brand.Key)))
            .Select(item => (Barcode: Barcode.Canonical(item.Ean) ?? item.Ean, Page: item.Url));
        return ofProducts.Concat(ofStores).ToLookup(entry => entry.Barcode, entry => entry.Page, StringComparer.Ordinal);
    }

    /// <summary>One that is not named any more comes last.</summary>
    internal static IEnumerable<StoreItem> InOrder(IReadOnlyList<StoreItem> items, BrandStores? trusted)
    {
        var shops = (trusted?.Stores ?? []).Select(shop => shop.Id).ToList();
        return items.OrderBy(item => shops.Contains(item.Store) ? shops.IndexOf(item.Store) : shops.Count);
    }
}
