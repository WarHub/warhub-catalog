using System.Xml.Linq;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>The list of its pages that a site keeps for search engines.</summary>
public static class Sitemap
{
    /// <summary>The addresses in a sitemap, each once. One that lists other sitemaps stands for all the addresses in those.</summary>
    public static async Task<IReadOnlyList<string>> Addresses(SiteClient site, string url, CancellationToken stop)
    {
        var (isIndex, addresses) = Parse(await site.GetText(url, stop));
        if (!isIndex) return addresses;
        var all = new List<string>();
        foreach (var part in addresses) all.AddRange(Parse(await site.GetText(part, stop)).Addresses);
        return [.. all.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>Only a page's own address counts: its pictures have addresses too, one level further down.</summary>
    public static (bool IsIndex, IReadOnlyList<string> Addresses) Parse(string xml)
    {
        var root = XDocument.Parse(xml).Root!;
        var addresses = root.Elements().Elements().Where(element => element.Name.LocalName == "loc").Select(element => element.Value.Trim()).Where(address => address.Length > 0);
        return (root.Name.LocalName == "sitemapindex", [.. addresses.Distinct(StringComparer.Ordinal)]);
    }
}
