using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// The barcodes that shops state for a brand whose maker states none, beside an article number that holds the maker's own.
/// Both are kept as the shop writes them: what they say about a paint is judged later, without the shop.
/// </summary>
public static partial class StoreBarcodes
{
    private const int MostPages = 500; // no shelf is longer, so one that goes on is one whose end we do not see

    /// <summary>What shops answer in place of a page they do not have: they send us on, or say that it is gone.</summary>
    private static readonly int?[] NotThere = [301, 302, 303, 307, 308, 404, 410];

    /// <param name="Scanned">How many products were found, also those that state no barcode or are no paint.</param>
    private sealed record Scan(IReadOnlyList<StoreItem> Items, int Scanned);

    /// <summary>
    /// The file of a brand. The first shop that states a barcode for an article is its source; another barcode for the same
    /// article is an item too, because makers give an article a new barcode now and then, and both are on sale.
    /// </summary>
    /// <param name="stores">In the order of our trust in them.</param>
    /// <param name="asked">The stores to read. The others keep what <paramref name="held"/> has of them.</param>
    public static async Task<StoreFile> Read(IReadOnlyList<Store> stores, IReadOnlySet<string> asked, StoreFile? held, DateOnly today, Func<Store, SiteClient> connect, CancellationToken stop)
    {
        var snapshots = new Dictionary<string, StoreSnapshot>(StringComparer.Ordinal);
        var items = new Dictionary<(string Sku, string Ean), StoreItem>();
        foreach (var store in stores)
            if (asked.Contains(store.Id))
            {
                using var site = connect(store);
                await site.ObeyRobots(stop);
                var (found, scanned) = store.Platform == StorePlatform.Shopify ? await ScanShopify(store, site, stop) : await ScanPages(store, site, stop);
                snapshots.Add(store.Id, new(store.BaseUrl, today, scanned, found.Count, Contributed: found.Count(item => items.TryAdd((item.Sku, item.Ean), item))));
            }
            else if (held?.Stores.GetValueOrDefault(store.Id) is { } snapshot)
            {
                snapshots.Add(store.Id, snapshot);
                foreach (var item in held.Items.Where(item => item.Store == store.Id)) items.TryAdd((item.Sku, item.Ean), item);
            }
        return new() { Stores = snapshots, Items = [.. items.Values.OrderBy(item => item.Sku, StringComparer.Ordinal).ThenBy(item => item.Ean, StringComparer.Ordinal)] };
    }

    /// <summary>The lists say which products are paints, and only the page of each says its barcodes.</summary>
    private static async Task<Scan> ScanShopify(Store store, SiteClient site, CancellationToken stop)
    {
        var listed = new List<ShopifyProduct>();
        foreach (var path in store.Collections.Count == 0 ? ["/products.json"] : store.Collections.Select(name => $"/collections/{name}/products.json"))
            listed.AddRange((await ShopifyShop.List(site, path, stop)).Products);
        var items = new List<StoreItem>();
        foreach (var product in listed.Where(product => Takes(store, product)).DistinctBy(product => product.Handle, StringComparer.Ordinal))
        {
            var page = await ShopifyShop.Page(site, product.Handle, stop);
            foreach (var variant in page.Variants ?? [])
                if (Html.Trimmed(variant.Sku) is { } sku && Html.Trimmed(variant.Barcode) is { } barcode)
                    items.Add(new(sku, barcode, page.Title ?? product.Title, $"{store.BaseUrl}/products/{product.Handle}", store.Id));
        }
        return new(items, listed.Count);
    }

    private static bool Takes(Store store, ShopifyProduct product) =>
        (store.Vendors.Count == 0 || store.Vendors.Contains(product.Vendor, StringComparer.OrdinalIgnoreCase))
        && (store.IncludeTypes.Count == 0 || store.IncludeTypes.Contains(product.ProductType, StringComparer.Ordinal))
        && DataPattern.Find(store.TitleMatches ?? "").IsMatch(product.Title);

    /// <summary>A shop that gives no list as data: its shelves or its sitemap link to the products, and the page of each says the rest.</summary>
    private static async Task<Scan> ScanPages(Store store, SiteClient site, CancellationToken stop)
    {
        var products = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var listing in store.Listings)
            for (var page = 1; page == 1 || store.NextPage is not null; page++)
            {
                if (page > MostPages) throw new DataException("data/paints/store-sources.yaml", null, $"{store.Id}: {listing} still has something new on page {MostPages}, so we do not see where it ends");
                var address = page == 1 ? listing : listing + store.NextPage!.Replace("{n}", $"{page}", StringComparison.Ordinal);
                var html = page == 1 ? await site.GetText(address, stop) : await PageIfThere(site, address, stop);
                seen.Add(address);
                var links = LinksIn(html ?? "", store).Where(seen.Add).ToList();
                if (links.Count == 0) break; // some shops repeat their last page, or show an empty one that links to itself
                products.AddRange(links.Where(link => DataPattern.Find(store.UrlMatches ?? "").IsMatch(link)));
            }
        var items = new List<StoreItem>();
        foreach (var product in products)
            if (await PageIfThere(site, product, stop) is { } html && ItemOn(html, product, store) is { } item) items.Add(item);
        return new(items, products.Count);
    }

    private static async Task<string?> PageIfThere(SiteClient site, string address, CancellationToken stop)
    {
        try
        {
            return await site.GetText(address, stop);
        }
        catch (FetchException error) when (NotThere.Contains(error.Status))
        {
            return null;
        }
    }

    /// <summary>The addresses on a shelf, without the shop's own.</summary>
    private static IEnumerable<string> LinksIn(string html, Store store) =>
        (store.ProductLink is { } pattern ? DataPattern.Find(pattern) : Link()).Matches(html)
            .Select(link => Html.Decode(link.Groups[1].Value)).Select(link => link.StartsWith(store.BaseUrl, StringComparison.Ordinal) ? link[store.BaseUrl.Length..] : link);

    /// <summary>What a product's page states for search engines, as JSON or else as attributes. Null when it lacks the number or the barcode.</summary>
    public static StoreItem? ItemOn(string html, string address, Store store)
    {
        var stated = JsonLd.Products(html).Select(product => (Sku: JsonLd.Text(product, "mpn") ?? JsonLd.Text(product, "sku"), Ean: JsonLd.Barcode(product), Name: JsonLd.Text(product, "name"))).FirstOrDefault();
        if (stated.Ean is null) stated = (Html.Trimmed(Sku().Match(html).Groups[1].Value), Html.Trimmed(Gtin().Match(html).Groups[1].Value), Html.Collapsed(Html.Heading(html), " "));
        return stated is { Sku: { } sku, Ean: { } barcode } ? new(sku, barcode, stated.Name ?? "", store.BaseUrl + address, store.Id) : null;
    }

    [GeneratedRegex(@"(?:href=""|<loc>)([^""<]+)", RegexOptions.CultureInvariant)] private static partial Regex Link();
    [GeneratedRegex(@"itemprop=""sku"" content=""([^""]*)""", RegexOptions.CultureInvariant)] private static partial Regex Sku();
    [GeneratedRegex(@"itemprop=""gtin13"" content=""([^""]*)""", RegexOptions.CultureInvariant)] private static partial Regex Gtin();
}
