using System.IO.Compression;
using System.Xml.Linq;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>The list of its pages that a site keeps for search engines.</summary>
public static class Sitemap
{
    /// <summary>The addresses in a sitemap, each once. One that lists other sitemaps stands for all the addresses in those.</summary>
    public static async Task<IReadOnlyList<string>> Addresses(SiteClient site, string url, CancellationToken stop)
    {
        var (isIndex, addresses) = Parse(await Text(site, url, stop));
        if (!isIndex) return addresses;
        var all = new List<string>();
        foreach (var part in addresses) all.AddRange(Parse(await Text(site, part, stop)).Addresses);
        return [.. all.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>Some sites keep them packed. Where the server says so too, the client has unpacked it already.</summary>
    private static async Task<string> Text(SiteClient site, string url, CancellationToken stop)
    {
        if (!url.EndsWith(".gz", StringComparison.Ordinal)) return await site.GetText(url, stop);
        var bytes = await site.GetBytes(url, stop);
        await using Stream stream = bytes is [0x1F, 0x8B, ..] ? new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress) : new MemoryStream(bytes);
        using var text = new StreamReader(stream);
        return await text.ReadToEndAsync(stop);
    }

    /// <summary>Only a page's own address counts: its pictures have addresses too, one level further down.</summary>
    public static (bool IsIndex, IReadOnlyList<string> Addresses) Parse(string xml)
    {
        var root = XDocument.Parse(xml).Root!;
        var addresses = root.Elements().Elements().Where(element => element.Name.LocalName == "loc").Select(element => element.Value.Trim()).Where(address => address.Length > 0);
        return (root.Name.LocalName == "sitemapindex", [.. addresses.Distinct(StringComparer.Ordinal)]);
    }
}
