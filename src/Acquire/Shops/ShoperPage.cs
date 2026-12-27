using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// A product's page in a shop made with Shoper, which marks each fact with a word of schema.org. The products that it is shown
/// with are read as the lines of its text: a maker of paints links a box to the paints in it.
/// </summary>
public static partial class ShoperPage
{
    /// <summary>Null when the page shows no product.</summary>
    public static ArchivedProduct? Read(string html, Source source)
    {
        if (TextIn(Name(), html) is not { } name) return null;
        var sku = TextIn(Sku(), html);
        var hints = new Hints
        {
            ["vendor"] = TextIn(Brand(), html), // of a set it is the series
            ["shelves"] = Shelf().Matches(html).Skip(1).Select(shelf => Html.Collapsed(shelf.Groups[1].Value, "")).ToArray(), // the first leads to the front page
        };
        BoxContents.AddTo(hints, source, name, sku, string.Join("<br>", Related().Matches(html).Select(product => product.Groups[1].Value)));
        return new(name)
        {
            Sku = sku,
            Prices = Acquire.Prices.Parse(TextIn(Currency(), html)) is { } currency ? Acquire.Prices.Of(currency, Acquire.Prices.Printed(TextIn(Price(), html))) : default,
            Picture = TextIn(Picture(), html),
            Hints = hints,
        };
    }

    /// <summary>
    /// The products that a page shows besides its own, or that a shelf holds: each a tile with its address, title, shelf and picture.
    /// <paramref name="code"/> finds the number in the title; a tile whose title has none is left out.
    /// </summary>
    public static IEnumerable<(string Path, ArchivedProduct Product)> Shown(string html, Regex code)
    {
        foreach (Match tile in Tile().Matches(html))
        {
            var link = Titled().Match(tile.Value);
            var title = Html.Collapsed(link.Groups[2].Value, "");
            if (code.Match(title) is not { Success: true } number) continue;
            yield return (Html.Collapsed(link.Groups[1].Value, ""), new(title)
            {
                Sku = number.Groups[1].Value,
                Picture = TextIn(Thumbnail(), tile.Value),
                Hints = new() { ["shelves"] = new[] { Html.Collapsed(tile.Groups[1].Value, "") } },
            });
        }
    }

    private static string? TextIn(Regex element, string html) => Html.Collapsed(element.Match(html).Groups[1].Value, "") is { Length: > 0 } text ? text : null;

    [GeneratedRegex("""<h1\b[^>]*itemprop="name"[^>]*>(.*?)</h1>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Name();
    [GeneratedRegex("""<meta\s+itemprop="sku"\s+content="([^"]*)""", RegexOptions.CultureInvariant)] private static partial Regex Sku();
    [GeneratedRegex("""<meta\s+itemprop="brand"\s+content="([^"]*)""", RegexOptions.CultureInvariant)] private static partial Regex Brand();
    [GeneratedRegex("""<li class="bred-[0-9]+[ "].*?<span itemprop="name">(.*?)</span>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Shelf();
    [GeneratedRegex("""itemprop="isRelatedTo">(.*?)</span>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Related();
    [GeneratedRegex("""itemprop="price">(.*?)</""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Price();
    [GeneratedRegex("""<meta\s+itemprop="priceCurrency"\s+content="([^"]*)""", RegexOptions.CultureInvariant)] private static partial Regex Currency();
    [GeneratedRegex("""<div data-product-id="[0-9]+" data-category="([^"]*)".*?(?=<div data-product-id="|\z)""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Tile();
    [GeneratedRegex("""<a\b[^>]*?href="([^"]+)"\s+title="([^"]+)""", RegexOptions.CultureInvariant)] private static partial Regex Titled();
    [GeneratedRegex("""src="(/[^"]*productGfx[^"]*)""", RegexOptions.CultureInvariant)] private static partial Regex Thumbnail();
    [GeneratedRegex("""<link\s+itemprop="image"\s+href="([^"]*)""", RegexOptions.CultureInvariant)] private static partial Regex Picture();
}
