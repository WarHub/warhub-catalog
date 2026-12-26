using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli;

/// <summary>What a product has from the paint catalog. A pull request that changes a paint cannot write it, because products are not its business.</summary>
internal static class PaintFacts
{
    /// <summary>
    /// The products made just now, with these values as the committed ones have them, so that whatever still differs has
    /// another cause. Also gives the ids of those that were changed by it.
    /// </summary>
    public static (IReadOnlyList<Product> Products, IReadOnlyList<string> Changed) TakeOver(IReadOnlyList<Product> made, IReadOnlyList<Product> committed)
    {
        var known = committed.ToDictionary(product => product.Id, StringComparer.Ordinal);
        var changed = new List<string>();
        var alike = new List<Product>(made.Count);
        foreach (var product in made)
        {
            alike.Add(known.TryGetValue(product.Id, out var old) ? TakeOver(product, old) : product);
            if (alike[^1] != product) changed.Add(product.Id);
        }
        return (alike, changed);
    }

    /// <summary>A paint may have got the barcode since, or lost it. The basis says so, on one side or the other; only of the size nothing says where it is from.</summary>
    private static Product TakeOver(Product made, Product old)
    {
        if (IsSoldByMeasure(made) || IsSoldByMeasure(old)) made = made with { VolumeMl = old.VolumeMl, WeightG = old.WeightG };
        var isCategory = made.CategoryBasis is Basis.PaintBarcode || old.CategoryBasis is Basis.PaintBarcode;
        // Whether a product has a role, and why it has no game, follows from its category.
        if (isCategory) made = made with { Category = old.Category, CategoryBasis = old.CategoryBasis, GameSystemsBasis = old.GameSystemsBasis, SettingsBasis = old.SettingsBasis };
        return isCategory || made.RoleBasis is Basis.PaintArchive || old.RoleBasis is Basis.PaintArchive ? made with { Role = old.Role, RoleBasis = old.RoleBasis } : made;
    }

    private static bool IsSoldByMeasure(Product product) => product.Category is "paint" or "hobby-auxiliary";
}
