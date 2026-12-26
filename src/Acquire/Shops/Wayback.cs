using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Web;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// Shops as they once were, from the Internet Archive. Its index names the pages it has copies of; one copy of each page is
/// read, and only once, because a copy never changes. A page that the archive lacks says nothing, so no product is ever missing.
/// </summary>
public static partial class Wayback
{
    private const int MostRequests = 5; // for one page, as long as the archive sends us on

    /// <summary>What a shop's pages are made with.</summary>
    public enum PageKind { ShopifyJsonld, GwLegacy, ZenCart }

    /// <param name="CdxUrlPattern">The addresses to ask the index for: <c>shop.com/products/*</c>.</param>
    public sealed record Options(string CdxUrlPattern, PageKind Extractor) : IJsonOnDeserialized
    {
        /// <summary>A pattern for something in the addresses that are read.</summary>
        public string? UrlInclude { get; init; }
        /// <summary>The parameter that tells pages apart, in a shop that has them all at one path.</summary>
        public string? PageParam { get; init; }
        /// <summary>The first and the last copies that count: a year, or as much of the time as is wanted.</summary>
        public string? SnapshotFrom { get; init; }
        public string? SnapshotTo { get; init; }
        /// <summary>The day, <c>20210731</c>, as of which the shop is read. Left out: as it was last.</summary>
        public string? AsOf { get; init; }
        /// <summary>Asks for every copy of a page. Without it the index names only the first, which may be years older than the last.</summary>
        public bool EveryCapture { get; init; }
        /// <summary>The addresses of the shop's pictures. Without it the rows have none.</summary>
        public string? Pictures { get; init; }
        /// <summary>Whose a product is when its page names no maker.</summary>
        public string? Manufacturer { get; init; }
        /// <summary>Of the prices, where the pages show only a sign. Without it the rows have none.</summary>
        public Currency? Currency { get; init; }
        public int ReEnumerateAfterDays { get; init; } = 30;

        void IJsonOnDeserialized.OnDeserialized() => DataPattern.Check(UrlInclude);
    }

    /// <summary>What the archive has of a shop, and what we have read of that.</summary>
    public sealed record Index
    {
        /// <summary>By the id of a page, the copy to read.</summary>
        [JsonPropertyName("url_index")]
        public IReadOnlyDictionary<string, Copy> Pages { get; init; } = ReadOnlyDictionary<string, Copy>.Empty;
        /// <summary>By the path of a picture, where its newest copy is.</summary>
        public IReadOnlyDictionary<string, string> Pictures { get; init; } = ReadOnlyDictionary<string, string>.Empty;
        [JsonPropertyName("last_enumerated")]
        public DateOnly? AskedOn { get; init; }
        /// <summary>In how many parts the pages came. Only people read it.</summary>
        [JsonPropertyName("cdx_num_pages")]
        public int? Parts { get; init; }
        [JsonPropertyName("cdx_pages_fetched")]
        public int? PartsRead { get; init; }

        /// <summary>By the id of a page, the time of the copy that was read.</summary>
        public IReadOnlyDictionary<string, string> Read { get; init; } = ReadOnlyDictionary<string, string>.Empty;
        /// <summary>What read them. Another reader may find what this one did not, so it begins anew.</summary>
        public string? Reader { get; init; }
    }

    /// <param name="Original">The address the shop had for it.</param>
    /// <param name="Timestamp">When it was taken, in 14 digits.</param>
    public sealed record Copy(string Original, string Timestamp)
    {
        /// <summary>Where the archive has it, just as the shop sent it: without <c>id_</c> it would put its own links in.</summary>
        [JsonIgnore]
        public string Address => $"/web/{Timestamp}id_/{Original}";
    }

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var known = run.Cursor<Index>();
        var isRecent = known.AskedOn is { } day && run.Today.DayNumber - day.DayNumber < options.ReEnumerateAfterDays;
        var index = isRecent ? known : await Ask(run, options, stop);

        var reader = ReaderOf(options.Extractor);
        var read = known.Read.Where(page => known.Reader == reader && index.Pages.ContainsKey(page.Key)).ToDictionary(StringComparer.Ordinal);
        var unread = index.Pages.Where(page => read.GetValueOrDefault(page.Key) != page.Value.Timestamp).OrderBy(page => page.Key, StringComparer.Ordinal).ToList();
        var counts = new Tally { ["urls_indexed"] = index.Pages.Count, ["unread"] = unread.Count };
        var rows = new List<Row>();
        var misread = new Dictionary<string, string>(StringComparer.Ordinal);
        await DetailQueue.Read(unread, run.Budget, counts, async page =>
        {
            var (id, copy) = page;
            var served = await Fetch(run.Site, copy, options.PageParam, stop);
            read[id] = copy.Timestamp;
            if (served is not var (html, timestamp))
            {
                counts["moved"]++;
            }
            else if (ProductOn(html, options, run.Source) is not { } product)
            {
                counts["extraction_failed"]++;
                misread[id] = timestamp;
            }
            else if (MakerOf(product, options, run) is not { } maker)
            {
                counts["skipped_unknown_manufacturer"]++;
            }
            else
            {
                product.Hints["archiveTimestamp"] = timestamp;
                rows.Add(new(id, product.Name)
                {
                    Url = copy.Original,
                    Manufacturer = maker,
                    Sku = product.Sku,
                    Ean = product.Ean,
                    Prices = product.Prices,
                    ImageUrl = product.Picture is { } picture ? index.Pictures.GetValueOrDefault(picture) : null,
                    Archived = true,
                    Hints = product.Hints,
                });
            }
        });
        return new(rows, Full: false) { Cursor = index with { Read = read, Reader = reader }, Misread = misread, Counts = counts };
    }

    /// <summary>With a number that is raised when the reader finds more than before: all pages are then read again.</summary>
    private static string ReaderOf(PageKind kind) => $"{Json.WordOf(kind)}@{(kind == PageKind.GwLegacy ? 3 : 1)}";

    private static ArchivedProduct? ProductOn(string html, Options options, Source source) => options.Extractor switch
    {
        PageKind.ShopifyJsonld => FromJsonLd(html),
        PageKind.GwLegacy => GwOldPage.Read(html),
        PageKind.ZenCart => ZenCartPage.Read(html, source, options.Currency),
        _ => throw new ArgumentOutOfRangeException(nameof(options)),
    };

    private static ArchivedProduct? FromJsonLd(string html) => JsonLd.Products(html).Where(node => JsonLd.Text(node, "name") is not null)
        .Select(node => new ArchivedProduct(JsonLd.Text(node, "name")!) { Maker = JsonLd.Text(node, "brand"), Sku = JsonLd.Text(node, "sku"), Ean = Barcode.Digits(JsonLd.Barcode(node)) })
        .FirstOrDefault();

    /// <summary>The maker the page names, or else the shop's own; and if we know nobody of that name, the one whose barcode it is.</summary>
    private static string? MakerOf(ArchivedProduct product, Options options, SourceRun run)
    {
        var name = product.Maker ?? options.Manufacturer ?? "";
        return run.Source.MakerByVendor.GetValueOrDefault(name) ?? run.Data.Taxonomy.MakerOfVendor(name)
            ?? (product.Ean is { } barcode ? run.Data.Taxonomy.MakerOfBarcode(barcode) : null);
    }

    private static async Task<Index> Ask(SourceRun run, Options options, CancellationToken stop)
    {
        var bounds = (options.SnapshotFrom is { } from ? $"&from={from}" : "") + (options.SnapshotTo is { } to ? $"&to={to}" : "");
        var (lines, parts) = await Lines(run.Site, options.CdxUrlPattern, bounds, (options.EveryCapture ? "" : "&collapse=urlkey") + "&fl=original,timestamp,statuscode", stop);
        var pictures = options.Pictures is null ? [] : (await Lines(run.Site, options.Pictures, "", "&fl=original,timestamp,statuscode,mimetype", stop)).Lines;
        return new()
        {
            AskedOn = run.Today,
            Parts = parts,
            PartsRead = parts,
            Pages = lines.Where(line => options.UrlInclude is not { } include || DataPattern.Find(include).IsMatch(line[0])).Select(line => new Copy(line[0], line[1]))
                .GroupBy(copy => IdOf(copy.Original, options.PageParam), StringComparer.Ordinal)
                .ToDictionary(page => page.Key, page => Best(page, options.AsOf), StringComparer.Ordinal),
            // What answers at a picture's address once the shop has gone may be a page.
            Pictures = pictures.Where(line => line[3].StartsWith("image/", StringComparison.Ordinal)).Select(line => new Copy(line[0], line[1]))
                .GroupBy(copy => IdOf(copy.Original), StringComparer.Ordinal)
                .ToDictionary(picture => picture.Key, picture => run.Source.BaseUrl + Best(picture).Address, StringComparer.Ordinal),
        };
    }

    /// <summary>
    /// The good copies the index has of some addresses: address, time, status and what else <paramref name="columns"/> names. We
    /// choose among them here, because the archive's own filters take longer than it waits.
    /// </summary>
    private static async Task<(IReadOnlyList<string[]> Lines, int Parts)> Lines(SiteClient site, string addresses, string bounds, string columns, CancellationToken stop)
    {
        var query = $"/cdx/search/cdx?url={Uri.EscapeDataString(addresses)}{bounds}";
        var parts = (int)await site.GetJson<uint>($"{query}&showNumPages=true", stop); // with any other parameter the question is ignored
        var lines = new List<string[]>();
        for (var part = 0; part < parts; part++) lines.AddRange(await site.GetJson<string[][]>($"{query}&output=json{columns}&page={part}", stop));
        return ([.. lines.Where(line => line[2] == "200")], parts); // the names of the columns go too
    }

    /// <summary>The newest copy up to the day, or else the first after it: at the address of a closed shop something else answers later.</summary>
    public static Copy Best(IEnumerable<Copy> copies, string? asOf = null) =>
        copies.Where(copy => asOf is null || string.CompareOrdinal(copy.Timestamp[..asOf.Length], asOf) <= 0).MaxBy(copy => copy.Timestamp, StringComparer.Ordinal)
        ?? copies.MinBy(copy => copy.Timestamp, StringComparer.Ordinal)!;

    /// <summary>
    /// The text of a copy, and when it was taken. The archive may send us on to another copy of the page, which is as good. Null when
    /// it has none, or only one that shows how the shop itself led to another page.
    /// </summary>
    private static async Task<(string Html, string Timestamp)?> Fetch(SiteClient site, Copy copy, string? pageParam, CancellationToken stop)
    {
        var page = IdOf(copy.Original, pageParam).ToLowerInvariant();
        var withoutCountry = "/" + page.Split('/')[^1]; // Games Workshop's shop led from /en-gb/x to /x and back
        var place = page;
        for (var request = 1; ; request++)
            try
            {
                var html = await site.GetText(copy.Address, stop);
                return place == page ? (html, copy.Timestamp) : null;
            }
            catch (FetchException error) when (error.Status == 404)
            {
                return null;
            }
            catch (FetchException error) when (AddressOfCopy().Match(error.Location ?? "") is { Success: true } link)
            {
                copy = new(link.Groups[2].Value, link.Groups[1].Value);
                place = IdOf(copy.Original, pageParam).ToLowerInvariant();
                if (place != page && place != withoutCountry) return null;
                if (request == MostRequests) throw;
            }
    }

    /// <summary>A page's path as the shop wrote it, without a visitor's session, and the parameter that tells it apart.</summary>
    public static string IdOf(string address, string? pageParam = null)
    {
        var parts = Address().Match(address).Groups;
        var path = parts[1].Value;
        return pageParam is not null && HttpUtility.ParseQueryString(parts[2].Value).GetValues(pageParam) is [{ Length: > 0 } value, ..] ? $"{path}?{pageParam}={value}" : path;
    }

    [GeneratedRegex(@"\A[a-z]+://[^/?#]*([^;?#]*)[^?#]*\??([^#]*)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Address();
    [GeneratedRegex(@"/web/([0-9]{14})id_/(https?://.+)\z", RegexOptions.CultureInvariant)] private static partial Regex AddressOfCopy();
}

/// <summary>What an archived page says of its own product.</summary>
public sealed record ArchivedProduct(string Name)
{
    /// <summary>As the page names it.</summary>
    public string? Maker { get; init; }
    public string? Sku { get; init; }
    public string? Ean { get; init; }
    public Prices Prices { get; init; }
    /// <summary>The path of the picture it shows.</summary>
    public string? Picture { get; init; }
    public Hints Hints { get; init; } = new();
}
