using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>A product's page in a shop made with Zen Cart, where each fact stands in an element of its own.</summary>
public static partial class ZenCartPage
{
    /// <summary>Null when the page shows no product.</summary>
    public static ArchivedProduct? Read(string html, Source source, Currency? currency)
    {
        if (TextIn(Name(), html) is not { } name) return null;
        var maker = TextIn(Maker(), html);
        var hints = new Hints
        {
            ["vendor"] = maker,
            ["shelves"] = Link().Matches(Breadcrumbs().Match(html).Value).Skip(1).Select(link => Html.Collapsed(link.Groups[1].Value, "")).ToArray(), // the first leads to the front page
            ["listedDate"] = TextIn(Added(), html) is { } day ? $"{DateOnly.ParseExact(day, "d MMMM, yyyy", CultureInfo.InvariantCulture):yyyy-MM-dd}" : null,
        };
        BoxContents.AddTo(hints, source, name, null, Description().Match(html).Groups[1].Value);
        var amount = Amount().Match(TextIn(Prices(), html) ?? ""); // in a sale the regular price stands first
        return new(name)
        {
            Maker = maker,
            Sku = TextIn(Model(), html),
            Prices = amount.Success && currency is { } known ? Acquire.Prices.Of(known, decimal.Parse(amount.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture)) : default,
            Picture = TextIn(Picture(), html) is { } picture ? "/" + picture : null,
            Hints = hints,
        };
    }

    private static string? TextIn(Regex element, string html) => Html.Collapsed(element.Match(html).Groups[1].Value, "") is { Length: > 0 } text ? text : null;

    [GeneratedRegex("""<h1 id="productName"[^>]*>(.*?)</h1>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Name();
    [GeneratedRegex("""<ul id="productDetailsList".*?<li>Model: (.*?)</li>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Model();
    [GeneratedRegex("""<ul id="productDetailsList".*?<li>Manufactured by: (.*?)</li>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Maker();
    [GeneratedRegex("""<h2 id="productPrices"[^>]*>(.*?)</h2>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Prices();
    [GeneratedRegex(@"[$£€]\s*([0-9,]+(?:\.[0-9]{2})?)", RegexOptions.CultureInvariant)] private static partial Regex Amount();
    [GeneratedRegex("""<div id="navBreadCrumb">.*?</div>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Breadcrumbs();
    [GeneratedRegex(@"<a\b[^>]*>(.*?)</a>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Link();
    [GeneratedRegex(@"added to our catalog on \w+ ([0-9]{1,2} \w+, [0-9]{4})", RegexOptions.CultureInvariant)] private static partial Regex Added();
    [GeneratedRegex("""<div id="productDescription"[^>]*>(.*?)<!--eof Product description""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Description();
    [GeneratedRegex("<div id=\"productMainImage\".*?<img src=\"([^\"]+)\"", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Picture();
}
