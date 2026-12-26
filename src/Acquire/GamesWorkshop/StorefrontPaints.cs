using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// The paints in Games Workshop's shop. One question to its search gives them all; only the day of the launch and the size
/// of most spray cans stand in the record behind each paint's page, and those are read a few at a time.
/// </summary>
public static partial class StorefrontPaints
{
    private const string Paints = "query=&filters=productType%3Apaint&analytics=false&clickAnalytics=false";

    public sealed record Options(string Manufacturer);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var maker = run.Maker(run.Scope<Options>().Manufacturer);
        // The first query only counts: if the second one was cut short, the numbers differ.
        var answers = await run.Site.PostJson<Answers>($"{GwSearch.Index}*/queries", new
        {
            requests = new[]
            {
                $"{Paints}&hitsPerPage=0&facets=%5B%22paintType%22%2C%22paintColourRange%22%2C%22statusCode%22%2C%22isInStock%22%5D&maxValuesPerFacet=1000",
                $"{Paints}&hitsPerPage=1000&page=0&attributesToHighlight=%5B%5D",
            }.Select(query => new { indexName = GwSearch.Products, @params = query }),
            strategy = "none",
        }, stop, GwSearch.Headers);
        var hits = answers.Results[1].Hits;
        var paints = hits.Where(hit => hit.Code is not null).ToList();
        var isFull = hits.Count == answers.Results[0].NbHits && paints.Count == hits.Count;

        var counts = new Tally { ["without_code"] = hits.Count - paints.Count };
        var known = await ReadDue(run, run.Cursor<Records>(), paints, counts, stop);
        if (isFull)
        {
            var slugs = paints.Select(paint => paint.Slug).ToHashSet(StringComparer.Ordinal);
            known = known with { Details = known.Details.Where(entry => slugs.Contains(entry.Key)).ToDictionary(StringComparer.Ordinal) };
        }
        return new([.. paints.Select(paint => ToRow(paint, known.Details.GetValueOrDefault(paint.Slug), maker, run.Source.BaseUrl!))], isFull)
        {
            Cursor = known with { Waiting = [.. paints.Where(paint => known.ReasonToRead(paint) is Reason.New or Reason.Waiting).Select(paint => paint.Slug).Order(StringComparer.Ordinal)] },
            Counts = counts,
        };
    }

    public static Row ToRow(Hit hit, Detail? detail, string maker, string shop)
    {
        // A record read when the paint had another code may be about another pot.
        if (detail?.Listing.PimKey != hit.Code) detail = null;
        var sizes = new (string By, int? Ml)[]
        {
            ("features", detail?.VolumeMl),
            ("description", Size(InAPot().Match(Html.Collapsed(hit.Description ?? "", " ")))),
            ("image", Size(InName().Match(hit.ImageFile ?? ""))),
        }.Where(size => size.Ml is not null).ToList();
        var isOneSize = sizes.DistinctBy(size => size.Ml).Count() == 1;
        var codes = PairOfCodes().Match(hit.ImageFile ?? "");
        var name = Html.Spaced(hit.Name);
        var tone = TonePro().Match(name);
        return new(hit.Code!, name)
        {
            Url = $"{shop}/en-GB/shop/{hit.Slug}",
            Manufacturer = maker,
            Sku = hit.Code,
            Prices = new(Gbp: hit.Price),
            ImageUrl = hit.Images is [var image, ..] ? shop + image : null,
            Availability = Row.Stock(hit.IsInStock),
            Hints = new()
            {
                ["category"] = "paint",
                ["line"] = hit.PaintType is [var line, ..] ? line : null,
                ["lines"] = hit.PaintType?.Order(StringComparer.Ordinal).ToArray(),
                ["colourFamily"] = hit.PaintColourRange,
                ["toneGroup"] = tone.Success ? tone.Groups["group"].Value : null,
                ["tone"] = tone.Success ? int.Parse(tone.Groups["tone"].ValueSpan, CultureInfo.InvariantCulture) : (int?)null,
                // Where the shop contradicts itself nobody can say which size is right.
                ["volumeMl"] = isOneSize ? sizes[0].Ml : null,
                ["volumeSource"] = isOneSize ? sizes[0].By : null,
                ["volumeClaims"] = sizes.Count > 0 && !isOneSize
                    ? Hint.Of(sizes.ToDictionary(size => size.By, size => size.Ml!.Value, StringComparer.Ordinal)) : default,
                // The listing keeps its code when the paint gets a new one. The picture names both codes of the pot sold now: juc is for Japan.
                ["imageCodes"] = codes.Success ? Hint.Of(new { row = codes.Groups["row"].Value, juc = codes.Groups["juc"].Value }) : default,
                ["listingKey"] = hit.Sku[..^12],
                ["launchDate"] = detail?.LaunchDate,
                ["lastChanceToBuy"] = (detail?.LastChanceToBuy ?? hit.IsLastChanceToBuy) is { } isLast ? isLast : default(Hint),
                ["availableWhileStocksLast"] = hit.IsAvailableWhileStocksLast is { } isWhile ? isWhile : default(Hint),
                ["statusCode"] = hit.StatusCode,
            },
        };
    }

    /// <summary>Reads the records that are due. Without any of them the paints are still all there.</summary>
    private static async Task<Records> ReadDue(SourceRun run, Records known, IReadOnlyList<Hit> paints, Tally counts, CancellationToken stop)
    {
        var due = paints.Where(paint => known.ReasonToRead(paint) is not null).OrderBy(known.ReasonToRead).ThenBy(paint => paint.Slug, StringComparer.Ordinal).ToList();
        if (due.Count == 0) return known;
        string build;
        try
        {
            build = await Build(run, stop);
        }
        catch (FetchException)
        {
            counts["no_build_id"]++;
            return known;
        }

        var details = known.Details.ToDictionary(StringComparer.Ordinal);
        var isBuildSure = false;
        await DetailQueue.Read(due, run.Budget, counts, async paint =>
        {
            if (await Record(paint) is { } read) details[paint.Slug] = read with { Listing = paint.Listing };
            else Miss(paint, isGone: false);
        }, (paint, error) =>
        {
            if (error.Status != 404) return false;
            counts["records_missing"]++;
            Miss(paint, isGone: true);
            return true;
        });
        return known with { BuildId = build, Details = details };

        void Miss(Hit paint, bool isGone) => details[paint.Slug] = Records.Missed(details.GetValueOrDefault(paint.Slug), paint.Listing, isGone);

        async Task<Detail?> Record(Hit paint)
        {
            while (true)
                try
                {
                    return ToDetail(await run.Site.GetJson<JsonElement>($"/_next/data/{build}/en-GB/shop/{paint.Slug}.json", stop));
                }
                catch (FetchException error) when (error.Status == 404 && !isBuildSure)
                {
                    // Either this paint has no record, or the shop was built anew and every address has changed.
                    var now = await Build(run, stop);
                    isBuildSure = true;
                    if (now == build) throw;
                    build = now;
                }
        }
    }

    /// <summary>The id of the shop's present build is part of every record's address, and only a page that is missing shows it to us.</summary>
    private static async Task<string> Build(SourceRun run, CancellationToken stop)
    {
        const string Nowhere = "/_next/data/0/en-GB/shop/_.json";
        var page = await run.Site.GetText(Nowhere, stop, alsoAccept: System.Net.HttpStatusCode.NotFound);
        return BuildId().Match(page) is { Success: true } id ? id.Groups[1].Value : throw new FetchException(FetchKind.Failed, null, Nowhere);
    }

    /// <summary>What we take of a paint's record, or null when it says nothing of that.</summary>
    public static Detail? ToDetail(JsonElement page)
    {
        string[] way = ["pageProps", "context", "productInformation", "inStore", "product", "masterData", "current", "masterVariant", "attributesRaw"];
        foreach (var step in way)
            if (page.ValueKind != JsonValueKind.Object || !page.TryGetProperty(step, out page)) return null;
        var attributes = page.EnumerateArray()
            .ToDictionary(entry => entry.GetProperty("name").GetString()!, entry => InEnglish(entry.GetProperty("value")), StringComparer.Ordinal);
        var detail = new Detail
        {
            VolumeMl = attributes.TryGetValue("features", out var lines)
                ? lines.EnumerateArray().Select(line => Size(InFeature().Match(Html.Collapsed(InEnglish(line).ToString(), " ")))).FirstOrDefault(size => size is not null)
                : null,
            LaunchDate = attributes.GetValueOrDefault("productLaunchDate").ToString().Split(' ')[0] is { Length: > 0 } day ? day : null,
            LastChanceToBuy = bool.TryParse(attributes.GetValueOrDefault("lastChanceToBuy").ToString(), out var isLast) ? isLast : null,
            PimKey = attributes.GetValueOrDefault("pimKey").ToString() is { Length: > 0 } code ? code : null,
        };
        return detail == new Detail() ? null : detail;
    }

    private static JsonElement InEnglish(JsonElement value) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty("en-GB", out var text) ? text : value;

    private static int? Size(Match text) => text.Success ? int.Parse(text.Groups["ml"].ValueSpan, CultureInfo.InvariantCulture) : null;

    /// <summary>Why a paint's record is read, in the order in which they are.</summary>
    public enum Reason { New, Waiting, Changed }

    /// <summary>The source's cursor: the records that were read, by the last part of the paint's address.</summary>
    public sealed record Records
    {
        /// <summary>The build of which they were read. For people who look into the file.</summary>
        public string? BuildId { get; init; }
        public IReadOnlyDictionary<string, Detail> Details { get; init; } = new Dictionary<string, Detail>(StringComparer.Ordinal);
        /// <summary>What still has no record, although it was in the shop last time.</summary>
        [JsonPropertyName("pending_details")]
        public IReadOnlyList<string> Waiting { get; init; } = [];

        /// <summary>Null when the record was read, or often enough in vain, and the listing is still what it was then.</summary>
        public Reason? ReasonToRead(Hit paint) => Details.GetValueOrDefault(paint.Slug) switch
        {
            null when !Waiting.Contains(paint.Slug, StringComparer.Ordinal) => Reason.New,
            null or { DetailMisses: < DetailQueue.MostMisses } => Reason.Waiting,
            var known when paint.Listing.IsSame(known.Listing) => null,
            { RefreshMisses: >= DetailQueue.MostMisses } known when paint.Listing.IsSame(known.RefreshListing) => null,
            _ => Reason.Changed,
        };

        /// <summary>A reading brought nothing. A record that we have stays, because no other place has what it says.</summary>
        public static Detail Missed(Detail? known, ListingState listing, bool isGone)
        {
            int AndThis(int? misses, ListingState? before) => listing.IsSame(before) ? (misses ?? 0) + 1 : 1;
            return known is { DetailMisses: null }
                ? known with { RefreshMisses = AndThis(known.RefreshMisses, known.RefreshListing), RefreshListing = listing }
                : new() { DetailMisses = isGone ? DetailQueue.MostMisses : AndThis(known?.DetailMisses, known?.Listing), Listing = listing };
        }
    }

    public sealed record Detail
    {
        public int? VolumeMl { get; init; }
        public string? LaunchDate { get; init; }
        public bool? LastChanceToBuy { get; init; }
        /// <summary>The paint's code as the record has it.</summary>
        public string? PimKey { get; init; }
        /// <summary>What the search said of the paint when the record was read.</summary>
        public ListingState Listing { get; init; } = new("");
        /// <summary>In place of a record: how often it was read in vain.</summary>
        public int? DetailMisses { get; init; }
        /// <summary>Besides a record: how often it was read again in vain, and what the search said then.</summary>
        public int? RefreshMisses { get; init; }
        public ListingState? RefreshListing { get; init; }
    }

    /// <param name="Version">Counts every change of the listing. It changes daily, so it is no reason to read the record again.</param>
    public sealed record ListingState(string PimKey, string? ImageFile = null, int? Version = null)
    {
        public bool IsSame(ListingState? other) => (PimKey, ImageFile) == (other?.PimKey, other?.ImageFile);
    }

    private sealed record Answers
    {
        public required IReadOnlyList<Answer> Results { get; init; }
    }

    private sealed record Answer
    {
        public required int NbHits { get; init; }
        public IReadOnlyList<Hit> Hits { get; init; } = [];
    }

    /// <summary>A paint as the search shows it.</summary>
    public sealed record Hit
    {
        public required string Slug { get; init; }
        public required string Sku { get; init; }
        public required string Name { get; init; }
        public decimal? Price { get; init; }
        public bool? IsInStock { get; init; }
        public IReadOnlyList<string>? Images { get; init; }
        public string? Description { get; init; }
        public IReadOnlyList<string>? PaintType { get; init; }
        public string? PaintColourRange { get; init; }
        public string? StatusCode { get; init; }
        public bool? IsLastChanceToBuy { get; init; }
        public bool? IsAvailableWhileStocksLast { get; init; }
        public int? Version { get; init; }

        /// <summary>The maker's code, which follows the shop's own number: prod4210-99100000001.</summary>
        [JsonIgnore]
        public string? Code => CodeInSku().Match(Sku) is { Success: true } code ? code.Groups[1].Value : null;
        /// <summary>The name alone, because the folders are called after the size of the picture.</summary>
        [JsonIgnore]
        public string? ImageFile => Images is [var image, ..] ? image.Split('/')[^1] : null;
        [JsonIgnore]
        public ListingState Listing => new(Code!, ImageFile, Version);
    }

    [GeneratedRegex(@"-([0-9]{11})\z", RegexOptions.CultureInvariant)] private static partial Regex CodeInSku();
    [GeneratedRegex(@"""buildId""\s*:\s*""([A-Za-z0-9_-]+)""", RegexOptions.CultureInvariant)] private static partial Regex BuildId();
    [GeneratedRegex(@"^Tone Pro: (?<group>.+) (?<tone>[0-9])\z", RegexOptions.CultureInvariant)] private static partial Regex TonePro();
    /// <summary>99100000001_56100000001_BASE_...: a name with a single code shows an old one.</summary>
    [GeneratedRegex(@"(?<row>99(?<same>[0-9]{9}))_(?<juc>56\k<same>)_", RegexOptions.CultureInvariant)] private static partial Regex PairOfCodes();
    [GeneratedRegex(@"\bin an? (?<ml>[0-9]+)ml (pot|can)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex InAPot();
    [GeneratedRegex(@"\b(pot|can) size: ?(?<ml>[0-9]+) ?ml\b|\bin an? (?<ml>[0-9]+) ?ml (pot|can)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex InFeature();
    [GeneratedRegex(@"[_-](?<ml>[0-9]+)ml(?![a-z0-9])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex InName();
}
