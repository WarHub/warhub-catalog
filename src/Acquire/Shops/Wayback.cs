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
    public enum PageKind { ShopifyJsonld, GwLegacy, GwPaintGuides, ReaperPaints, ZenCart, Shoper }

    public sealed record Options(PageKind Extractor) : IJsonOnDeserialized
    {
        /// <summary>The addresses to ask the index for: <c>shop.com/products/*</c>.</summary>
        public string? CdxUrlPattern { get; init; }
        /// <summary>
        /// In place of all that the index has, the copies to read, each as its time and its address. For pages that changed over
        /// the years, where each of several copies has something that the others lack.
        /// </summary>
        public IReadOnlyList<string> Copies { get; init; } = [];
        /// <summary>A pattern for something in the addresses that are read.</summary>
        public string? UrlInclude { get; init; }
        /// <summary>The parameter that tells pages apart, in a shop that has them all at one path.</summary>
        public string? PageParam { get; init; }
        /// <summary>A pattern whose group tells pages apart, in a shop that has one page at several paths: <c>/p/[^/]+/(\d+)</c>.</summary>
        public string? PageNumber { get; init; }
        /// <summary>The first and the last copies that count: a year, or as much of the time as is wanted.</summary>
        public string? SnapshotFrom { get; init; }
        public string? SnapshotTo { get; init; }
        /// <summary>The day, <c>20210731</c>, as of which the shop is read. Left out: as it was last.</summary>
        public string? AsOf { get; init; }
        /// <summary>Asks for every copy of a page. Without it the index names only the first, which may be years older than the last.</summary>
        public bool EveryCapture { get; init; }
        /// <summary>The addresses of the shop's pictures. Without it the rows have none.</summary>
        public string? Pictures { get; init; }
        /// <summary>The shop still serves its pictures: a row then links to one of those where the archive has none.</summary>
        public bool ServesPictures { get; init; }
        /// <summary>Whose a product is when its page names no maker.</summary>
        public string? Manufacturer { get; init; }
        /// <summary>Of the prices, where the pages show only a sign. Without it the rows have none.</summary>
        public Currency? Currency { get; init; }
        /// <summary>By range, what a pot holds in millilitres, for paint guides that do not say it.</summary>
        public IReadOnlyDictionary<string, int> PotsMl { get; init; } = ReadOnlyDictionary<string, int>.Empty;
        /// <summary>
        /// A pattern whose group is a product's number in its title, where a shop writes it there. It counts before the page's own
        /// field. With it, what has no page of its own in the archive is read from those that show it: a box its paints, a shelf all.
        /// </summary>
        public string? ShownCode { get; init; }
        /// <summary>The addresses of the shelves to ask the index for, and a pattern for something in those that are read.</summary>
        public IReadOnlyList<string> CdxShelves { get; init; } = [];
        public string? ShelfInclude { get; init; }
        public int ReEnumerateAfterDays { get; init; } = 30;

        void IJsonOnDeserialized.OnDeserialized()
        {
            DataPattern.Check(UrlInclude);
            DataPattern.Check(PageNumber);
            DataPattern.Check(ShownCode);
            DataPattern.Check(ShelfInclude);
            if (CdxUrlPattern is null == (Copies.Count == 0)) throw new JsonException("an archived site needs either cdxUrlPattern or copies");
            if (Copies.FirstOrDefault(copy => !ChosenCopy().IsMatch(copy)) is { } wrong) throw new JsonException($"copies: '{wrong}' is no time and address");
        }

        public bool IsShelf(string address) => ShelfInclude is { } shelf && DataPattern.Find(shelf).IsMatch(address);

        /// <summary>What a page is known by.</summary>
        public string PageOf(string address) =>
            PageNumber is { } number && DataPattern.Find(number).Match(IdOf(address)) is { Success: true } page ? page.Groups[1].Value : IdOf(address, PageParam);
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
        var index = options.Copies.Count > 0 ? Chosen(options) : isRecent ? known : await Ask(run, options.CdxUrlPattern!, options, stop);

        var reader = ReaderOf(options.Extractor);
        // The newest of several chosen copies counts, so one more among them means that all are read again.
        var isDone = known.Reader == reader && (options.Copies.Count == 0 || index.Pages.Keys.All(known.Read.ContainsKey));
        var read = known.Read.Where(page => isDone && index.Pages.ContainsKey(page.Key)).ToDictionary(StringComparer.Ordinal);
        var unread = index.Pages.Where(page => read.GetValueOrDefault(page.Key) != page.Value.Timestamp).OrderBy(page => page.Key, StringComparer.Ordinal).ToList();
        var counts = new Tally { ["urls_indexed"] = index.Pages.Count, ["unread"] = unread.Count };
        var rows = new Dictionary<string, Row>(StringComparer.Ordinal);
        var misread = new Dictionary<string, string>(StringComparer.Ordinal);
        var withoutPage = new HashSet<string>(StringComparer.Ordinal);
        var shown = new Dictionary<string, (string Path, string On, string Timestamp, ArchivedProduct Product)>(StringComparer.Ordinal);
        await DetailQueue.Read(unread, run.Budget, counts, async page =>
        {
            var (id, copy) = page;
            var served = await Fetch(run.Site, copy, options, stop);
            read[id] = copy.Timestamp;
            if (served is not var (html, timestamp))
            {
                counts["moved"]++;
                withoutPage.Add(id);
                return;
            }
            foreach (var (path, other) in ShownOn(html, options))
                if (!shown.TryGetValue(other.Sku!, out var before) || string.CompareOrdinal(before.Timestamp, timestamp) < 0) shown[other.Sku!] = (path, copy.Original, timestamp, other);
            if (options.IsShelf(copy.Original))
            {
                counts["shelves"]++;
            }
            else if (ProductsOn(html, options, run.Source) is not { } products)
            {
                counts["extraction_failed"]++;
                misread[id] = timestamp;
                withoutPage.Add(id);
            }
            else
            {
                foreach (var product in products) Add(product.Id ?? id, copy.Original, timestamp, product);
            }
        });

        // What has a page is known by its number, and where this run did not read that page, by its address.
        var seen = index.Pages.Where(page => !withoutPage.Contains(page.Key)).SelectMany(page => new[] { page.Key, NameIn(page.Value.Original) })
            .Concat(rows.Values.Select(row => row.Sku ?? "")).ToHashSet(StringComparer.Ordinal);
        foreach (var (code, (path, on, timestamp, product)) in shown.OrderBy(product => product.Key, StringComparer.Ordinal))
        {
            if (seen.Contains(code) || seen.Contains(NameIn(path)) || seen.Contains(options.PageOf(new Uri(new(on), path).ToString()))) continue;
            counts["without_page"]++;
            Add(code, on, timestamp, product);
        }
        return new([.. rows.Values], Full: false) { Cursor = index with { Read = read, Reader = reader }, Misread = misread, Counts = counts };

        void Add(string id, string address, string timestamp, ArchivedProduct product)
        {
            if (MakerOf(product, options, run) is not { } maker)
            {
                counts["skipped_unknown_manufacturer"]++;
                return;
            }
            product.Hints["archiveTimestamp"] = timestamp;
            var titled = options.ShownCode is { } code && DataPattern.Find(code).Match(product.Name) is { Success: true } title ? title.Groups[1].Value : null;
            rows[id] = new(id, product.Name)
            {
                Url = address,
                Manufacturer = maker,
                Sku = titled ?? product.Sku,
                Ean = product.Ean,
                Prices = product.Prices,
                ImageUrl = product.Picture is { } picture ? index.Pictures.GetValueOrDefault(picture) ?? (options.ServesPictures ? new Uri(new(address), picture).ToString() : null) : null,
                Archived = true,
                Hints = product.Hints,
            };
        }
    }

    /// <summary>With a number that is raised when the reader finds more than before: all pages are then read again.</summary>
    private static string ReaderOf(PageKind kind) => $"{Json.WordOf(kind)}@{(kind == PageKind.GwLegacy ? 3 : 1)}";

    private static IReadOnlyList<ArchivedProduct>? ProductsOn(string html, Options options, Source source) => options.Extractor switch
    {
        PageKind.ShopifyJsonld => OneOf(FromJsonLd(html)),
        PageKind.GwLegacy => OneOf(GwOldPage.Read(html, source)),
        PageKind.GwPaintGuides => GwPaintGuides.Read(html, options.PotsMl),
        PageKind.ReaperPaints => ReaperOldPage.Read(html),
        PageKind.ZenCart => OneOf(ZenCartPage.Read(html, source, options.Currency)),
        PageKind.Shoper => OneOf(ShoperPage.Read(html, source)),
        _ => throw new ArgumentOutOfRangeException(nameof(options)),
    };

    private static IReadOnlyList<ArchivedProduct>? OneOf(ArchivedProduct? product) => product is null ? null : [product];

    /// <summary>What an address calls its page: the last part of it that is no number.</summary>
    private static string NameIn(string address) => address.Split('/').LastOrDefault(part => part.Any(char.IsLetter)) ?? address;

    /// <summary>What a page shows besides its own product, each with its address.</summary>
    private static IEnumerable<(string Path, ArchivedProduct Product)> ShownOn(string html, Options options) =>
        options is { ShownCode: { } code, Extractor: PageKind.Shoper } ? ShoperPage.Shown(html, DataPattern.Find(code)) : [];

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

    /// <summary>Their ids begin with the time, so that the newest is read last and its word counts.</summary>
    private static Index Chosen(Options options) => new()
    {
        Pages = options.Copies.Select(copy => copy.Split(' ')).ToDictionary(copy => copy[0] + IdOf(copy[1]), copy => new Copy(copy[1], copy[0]), StringComparer.Ordinal),
    };

    private static async Task<Index> Ask(SourceRun run, string addresses, Options options, CancellationToken stop)
    {
        var bounds = (options.SnapshotFrom is { } from ? $"&from={from}" : "") + (options.SnapshotTo is { } to ? $"&to={to}" : "");
        var (lines, parts) = await Lines(run.Site, addresses, bounds, (options.EveryCapture ? "" : "&collapse=urlkey") + "&fl=original,timestamp,statuscode", stop);
        foreach (var shelves in options.CdxShelves)
            lines = [.. lines, .. (await Lines(run.Site, shelves, bounds, (options.EveryCapture ? "" : "&collapse=urlkey") + "&fl=original,timestamp,statuscode", stop)).Lines.Where(line => options.IsShelf(line[0]))];
        var pictures = options.Pictures is null ? [] : (await Lines(run.Site, options.Pictures, "", "&fl=original,timestamp,statuscode,mimetype", stop)).Lines;
        return new()
        {
            AskedOn = run.Today,
            Parts = parts,
            PartsRead = parts,
            Pages = lines.Where(line => options.IsShelf(line[0]) || options.UrlInclude is not { } include || DataPattern.Find(include).IsMatch(line[0])).Select(line => new Copy(line[0], line[1]))
                .GroupBy(copy => options.PageOf(copy.Original), StringComparer.Ordinal)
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
    private static async Task<(string Html, string Timestamp)?> Fetch(SiteClient site, Copy copy, Options options, CancellationToken stop)
    {
        var page = options.PageOf(copy.Original).ToLowerInvariant();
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
                place = options.PageOf(copy.Original).ToLowerInvariant();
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
    [GeneratedRegex(@"\A[0-9]{14} https?://\S+\z", RegexOptions.CultureInvariant)] private static partial Regex ChosenCopy();
    [GeneratedRegex(@"/web/([0-9]{14})id_/(https?://.+)\z", RegexOptions.CultureInvariant)] private static partial Regex AddressOfCopy();
}

/// <summary>What an archived page says of its own product.</summary>
public sealed record ArchivedProduct(string Name)
{
    /// <summary>The id of its row, on a page that shows several. Left out: that of the page.</summary>
    public string? Id { get; init; }
    /// <summary>As the page names it.</summary>
    public string? Maker { get; init; }
    public string? Sku { get; init; }
    public string? Ean { get; init; }
    public Prices Prices { get; init; }
    /// <summary>The path of the picture it shows.</summary>
    public string? Picture { get; init; }
    public Hints Hints { get; init; } = new();
}
