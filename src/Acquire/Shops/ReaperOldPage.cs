using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// A page of paints on Reaper's own site as it once was: until 2018 a table with the number and the name under each
/// picture, and from then on the data that <see cref="Reaper"/> reads today.
/// </summary>
public static partial class ReaperOldPage
{
    /// <summary>All paints and sets of the page, or null when it lists none.</summary>
    public static IReadOnlyList<ArchivedProduct>? Read(string html)
    {
        IReadOnlyList<ArchivedProduct> products = Reaper.HasProducts(html)
            ? [.. Reaper.Products(html).Select(FromData)]
            : [.. Cell().Matches(html).Select(cell => Named(cell.Groups["code"].Value.PadLeft(5, '0'), Html.Collapsed(Html.Decode(cell.Groups["name"].Value), "")))];
        return products.Count > 0 ? products : null;
    }

    private static ArchivedProduct FromData(Reaper.Product product) => Named(product.Sku, product.Name) with
    {
        Prices = new(Usd: product.Price / 100m),
        Hints = new() { ["contentSkus"] = Contents(product) },
    };

    /// <summary>Sets whose paints are sold nowhere else have them in the text only, a line for each.</summary>
    private static string[] Contents(Reaper.Product product)
    {
        string[] linked = [.. product.Paints.Select(paint => paint.Sku).Order(StringComparer.Ordinal)];
        return linked.Length > 0 ? linked : [.. Listed().Matches(product.Description ?? "").Select(paint => paint.Groups[1].Value.PadLeft(5, '0')).Order(StringComparer.Ordinal)];
    }

    private static ArchivedProduct Named(string code, string name) => new(name) { Id = code, Sku = code };

    // The figures of a box stand in such lines too, but no figure has a number like these.
    [GeneratedRegex(@"^\s*(0?9[0-6][0-9]{2}|29[0-9]{3})[ \t]+\p{L}", RegexOptions.CultureInvariant | RegexOptions.Multiline)] private static partial Regex Listed();
    // Until 2006 the numbers had four digits: 9001 is 09001.
    [GeneratedRegex("alt=\"(?<code>[0-9]{4,5}): (?<name>[^\"]+)\"", RegexOptions.CultureInvariant)] private static partial Regex Cell();
}
