using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// A shop that lists its products nowhere but in the sitemap, so their pages are read one by one, some in each run. That the
/// sitemap lacks a product says nothing about its maker, so none is ever missing.
/// </summary>
public static partial class SitemapPages
{
    /// <param name="Sitemaps">Complete addresses.</param>
    public sealed record Options(IReadOnlyList<string> Sitemaps) : IJsonOnDeserialized
    {
        /// <summary>A pattern for something in the addresses that are read.</summary>
        public string? UrlInclude { get; init; }

        void IJsonOnDeserialized.OnDeserialized() => DataPattern.Check(UrlInclude);
    }

    /// <summary>By the path of a page, when it was last read.</summary>
    public sealed record Pages
    {
        public IReadOnlyDictionary<string, DateOnly> Fetched { get; init; } = ReadOnlyDictionary<string, DateOnly>.Empty;
    }

    /// <summary>What a product's page states.</summary>
    /// <param name="Sku">The shop's word for the maker's number.</param>
    public sealed record Facts(string Name, string? Sku, string? Ean, string? Brand);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var wanted = DataPattern.Find(options.UrlInclude ?? "", often: true);
        var addresses = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var sitemap in options.Sitemaps)
            foreach (var address in await Sitemap.Addresses(run.Site, sitemap, stop))
                if (wanted.IsMatch(address)) addresses.TryAdd(PathOf(address), address);

        var counts = new Tally { ["sitemap_urls_filtered"] = addresses.Count };
        var fetched = run.Cursor<Pages>().Fetched.Where(page => addresses.ContainsKey(page.Key)).ToDictionary(StringComparer.Ordinal);
        var rows = new List<Row>();
        await DetailQueue.Read(Due(addresses.Keys, fetched), run.Budget, counts, async path =>
        {
            var html = await run.Site.GetText(addresses[path], stop);
            fetched[path] = run.Today; // also when it is no product's
            if (FactsOf(html) is not { } facts) counts["extraction_failed"]++;
            else if (MakerOf(facts, run.Data.Taxonomy) is not { } maker) counts["skipped_unknown_manufacturer"]++;
            else rows.Add(new(path, facts.Name) { Url = addresses[path], Manufacturer = maker, Sku = facts.Sku, Ean = facts.Ean, Hints = new() { ["breadcrumbs"] = JsonLd.Breadcrumbs(html).ToArray() } });
        });
        return new(rows, Full: false) { Cursor = new Pages { Fetched = fetched }, Counts = counts };
    }

    /// <summary>First the pages never read, then the ones read longest ago.</summary>
    public static IReadOnlyList<string> Due(IEnumerable<string> paths, IReadOnlyDictionary<string, DateOnly> fetched) =>
        [.. paths.OrderBy(path => fetched.GetValueOrDefault(path)).ThenBy(path => path, StringComparer.Ordinal)];

    /// <summary>
    /// Null when the page is no product's. Of each fact the first that states it: the data for search engines, or else what
    /// BigCommerce gives the scripts of its pages.
    /// </summary>
    public static Facts? FactsOf(string html)
    {
        var product = JsonLd.Products(html).Cast<JsonElement?>().FirstOrDefault(node => JsonLd.Text(node!.Value, "name") is not null);
        var script = ScriptData(html);
        string? Stated(string field) => product is { } node ? JsonLd.Text(node, field) : null;
        var sku = Stated("sku") ?? (script is { } data ? JsonLd.Text(data, "sku") : null);
        var ean = (product is { } one ? Barcode.Digits(JsonLd.Barcode(one)) : null) ?? (script is { } other ? Barcode.Digits(JsonLd.Text(other, "upc")) : null);
        if ((Stated("name") ?? (sku is null && ean is null ? null : Headline(html))) is not { } name) return null;
        // "Product | Name of the shop". A hyphen is not cut at: it stands in real names.
        return new(name.Split('|')[0].Trim() is { Length: > 0 } cut ? cut : name, sku, ean, Stated("brand"));
    }

    private static string? Headline(string html) =>
        new[] { Html.Heading(html), Html.Title(html) }.Select(text => Html.Collapsed(text, "")).FirstOrDefault(text => text.Length > 0);

    private static string? MakerOf(Facts facts, Taxonomy taxonomy) =>
        (facts.Brand is { } brand ? taxonomy.MakerOfVendor(brand) : null) ?? (facts.Ean is { } ean ? taxonomy.MakerOfBarcode(ean) : null);

    /// <summary>The path as the site writes it, which is the id of the row. <see cref="Uri"/> would escape it in another way.</summary>
    private static string PathOf(string address) => Path().Match(address).Groups[1].Value;

    /// <summary>The attributes of the product in <c>var BCData = {...};</c>.</summary>
    private static JsonElement? ScriptData(string html)
    {
        if (BcData().Match(html) is not { Success: true } start) return null;
        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(html[(start.Index + start.Length)..])); // it stops after the one value
            var data = JsonElement.ParseValue(ref reader);
            return data.ValueKind == JsonValueKind.Object && data.TryGetProperty("product_attributes", out var product) && product.ValueKind == JsonValueKind.Object ? product : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"\A[a-z]+://[^/?#]*([^?#]*)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Path();
    [GeneratedRegex(@"var\s+BCData\s*=\s*", RegexOptions.CultureInvariant)] private static partial Regex BcData();
}
