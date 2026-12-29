namespace WarHub.Catalog.Acquire;

/// <summary>
/// To add one, write a file with its <c>Options</c>, <c>Read</c> and <c>ToRow</c>, and a line here. Copy
/// <see cref="OpenCartPaints"/> when the list says all, <see cref="MrHobby"/> when each product's page adds something. The
/// other readers of pages keep the form of the cursors that are stored for them.
/// </summary>
public static class Readers
{
    /// <summary>Every way we can read a source, by the name its descriptor uses.</summary>
    private static readonly IReadOnlyList<Reader> All =
    [
        new("shopify", "shopify@1", typeof(Shopify.Options), Shopify.Read, Queue: _ => true),
        new("woo-store-api", "woo@1", typeof(Woo.Options), Woo.Read, Queue: scope => ((Woo.Options)scope).GtinFromJsonLd),
        new("prestashop", "prestashop@1", typeof(PrestaShop.Options), PrestaShop.Read),
        new("lightspeed", "lightspeed@1", typeof(Lightspeed.Options), Lightspeed.Read),
        new("sitemap-structured-data", "sitemap-structured-data@1", typeof(SitemapPages.Options), SitemapPages.Read, Queue: _ => true),
        new("algolia", "algolia@2", typeof(GwSearch.Options), GwSearch.Read),
        new("appsync", "appsync@2", typeof(CorvusBelli.Options), CorvusBelli.Read),
        new("atomic-mass", "atomic-mass@1", typeof(AtomicMass.Options), AtomicMass.Read),
        new("italeri", "italeri@1", typeof(Italeri.Options), Italeri.Read),
        new("north-star", "north-star@1", typeof(NorthStar.Options), NorthStar.Read),
        new("osprey", "osprey@1", typeof(Osprey.Options), Osprey.Read),
        new("cdx-archive", "cdx-archive@1", typeof(Wayback.Options), Wayback.Read, Queue: _ => true),
        new("barcode-db", "barcode-db@1", typeof(BarcodeDatabases.Options), BarcodeDatabases.Read, Queue: _ => true),
        new("sitemap-barcodes", "sitemap-barcodes@1", typeof(SitemapBarcodes.Options), SitemapBarcodes.Read, Queue: scope => ((SitemapBarcodes.Options)scope).ReadsPages),
        new("playwright-wp", "playwright-wp@1", typeof(Cmon.Options), Cmon.Read, Browser: true),
        new("gw-trade-sheets", "gw-trade-sheets", typeof(TradeSite.Options), TradeSite.Read),
        new("gw-webstore-paints", "gw-webstore-paints@1", typeof(StorefrontPaints.Options), StorefrontPaints.Read, Queue: _ => true),
        new("shopify-paints", "shopify-paints@1", typeof(ShopifyPaints.Options), ShopifyPaints.Read, Queue: scope => !((ShopifyPaints.Options)scope).SkipDetails),
        new("woo-paints", "woo-paints@1", typeof(WooPaints.Options), WooPaints.Read),
        new("sitemap-sd-paints", "sitemap-sd-paints@2", typeof(SitemapPaints.Options), SitemapPaints.Read, Queue: _ => true),
        new("opencart-paints", "opencart-paints@1", typeof(OpenCartPaints.Options), OpenCartPaints.Read),
        new("reaper", "reaper@1", typeof(Reaper.Options), Reaper.Read),
        new("tamiya", "tamiya@1", typeof(Tamiya.Options), Tamiya.Read),
        new("mr-hobby", "mr-hobby@1", typeof(MrHobby.Options), MrHobby.Read, Queue: _ => true),
        new("italeri-colours", "italeri-colours@1", typeof(ItaleriColours.Options), ItaleriColours.Read),
        new("gaianotes", "gaianotes@1", typeof(Gaianotes.Options), Gaianotes.Read),
        new("trans-atlantis", "trans-atlantis@1", typeof(TransAtlantis.Options), TransAtlantis.Read),
        new("set-pages", "set-pages@1", typeof(SetPages.Options), SetPages.Read),
        new("icm", "icm@1", typeof(Icm.Options), Icm.Read, Queue: _ => true),
        new("warcolours", "warcolours@1", typeof(Warcolours.Options), Warcolours.Read),
    ];

    public static Reader? Named(string strategy) => All.FirstOrDefault(reader => reader.Strategy == strategy);
}
