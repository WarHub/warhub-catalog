using WarHub.Catalog.Core;
using WarHub.Catalog.Paints;
using WarHub.Catalog.Publish;

namespace WarHub.Catalog.Cli;

/// <summary>What a release is made from: the committed files, and what follows from them alone. That is made here and never stored.</summary>
internal static class ReleaseInputs
{
    public static PublishInputs Of(DataFolder data, Review review)
    {
        var pages = PageShop.ByPaint(data.PaintPages);
        return new(data.Products, data.Brands, data.BrandOrder, data.PaintMakers, BoxedSets.Run(data.Products, data.Brands, data.PaintMakers, data.SetRefs, review), Equivalences.Run(data.Brands, data.PaintMakers),
            CalculatedBarcodes.Run(data.Brands, data.PaintMakers, data.Products, data.Harvests.Values, data.MakerLists.Values, data.Stores.Values, data.ConfirmedBarcodes,
                pages.SelectMany(page => page), data.PaintOverrides), ShopPages.Run(data.Products, data.Stores, data.StoreSources), pages, data.Taxonomy);
    }
}
