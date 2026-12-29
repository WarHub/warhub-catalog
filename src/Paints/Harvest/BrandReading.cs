using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>What a row of a shop turned out to be: a paint, or why it is none.</summary>
internal readonly record struct Reading(Addition? Paint, string? Refusal)
{
    public static implicit operator Reading(Addition paint) => new(paint, null);

    public static implicit operator Reading(string refusal) => new(null, refusal);
}

/// <summary>A paint on its way into the harvest. Later steps add to it.</summary>
internal sealed class Entry(Addition paint)
{
    public Addition Paint { get; set; } = paint;
}

/// <summary>
/// One brand while its shops and lists are read. A row that names a paint of the archive says something about it; any other
/// paint is an addition; and what is no paint becomes a candidate that says why. No row is passed over in silence.
/// </summary>
internal sealed class BrandReading
{
    private readonly HarvestInputs inputs;
    private readonly Decisions decisions;
    private readonly HarvestFile last;
    private readonly ILookup<string?, Addition> earlier;
    private readonly ILookup<PaintKey, PaintKey> upstream;
    private readonly List<(Paint Paint, Addition Reading)> claims = [];
    private readonly List<Candidate> candidates = [];
    private readonly HashSet<string> onSale = new(StringComparer.Ordinal);
    private readonly HashSet<(string? Url, string? Number)> dropped = [];
    private readonly HashSet<string?> droppedPages = new(StringComparer.Ordinal);

    public BrandReading(string slug, HarvestInputs inputs)
    {
        this.inputs = inputs;
        Slug = slug;
        Maker = inputs.Makers[slug];
        decisions = new(inputs.Overrides, slug);
        Archive = new(decisions.Named(inputs.Brands.FirstOrDefault(brand => brand.BrandSlug == slug)?.Paints ?? []));
        List = inputs.MakerLists.GetValueOrDefault(slug);
        Listed = PrintedPaints.Of(this);
        last = inputs.Harvests.GetValueOrDefault(slug) ?? new();
        earlier = last.Additions.Concat(Listed).Select(AsPublished).DistinctBy(paint => (paint.ProductCode, paint.Set, paint.Name)).ToLookup(paint => paint.ProductCode, StringComparer.Ordinal);
        upstream = UpstreamList.Of(Maker, inputs.Arcturus).Select(paint => PaintKey.Of(decisions.OnListed(paint).Paint)).ToLookup(paint => paint.WithoutCode);
        Find = paint => Archive.Numbered(paint.ProductCode, paint.Name);
    }

    public string Slug { get; }
    public PaintMaker Maker { get; }
    public PaintMakerHarvest Rules => Maker.Harvest;
    public PaintIndex Archive { get; }
    public MakerList? List { get; }
    public IReadOnlyList<Addition> Listed { get; }

    /// <summary>Rows that belong to the product catalog. They are refused, but a box can say what is in it.</summary>
    public List<Observation> Boxes { get; } = [];

    /// <summary>What shops say of the brand's barcodes, the most trusted shop first. One may print a barcode without its first zero.</summary>
    public IEnumerable<StoreItem> StoreItems
    {
        get
        {
            var file = Rules.Barcodes?.StoresOf ?? Slug;
            return ShopPages.InOrder(inputs.Stores.GetValueOrDefault(file)?.Items ?? [], inputs.StoreSources.GetValueOrDefault(file)).Select(item => item with { Ean = Barcode.Canonical(item.Ean) ?? item.Ean });
        }
    }

    public IEnumerable<Product> MakerProducts => inputs.Products.Where(product => product.Manufacturer == Maker.Maker);

    // --- For the reader of a maker's shop ---

    /// <summary>
    /// The number of a shop, in the spelling that we have for the maker's codes. A small letter stays, because in a paint's
    /// number it counts: in all of the code, or from its first digit on where the shop spells what stands before in another way.
    /// </summary>
    public string AsWeWrite(string number)
    {
        if (inputs.Codes.Normalize(Maker.Maker, number) is not { } code) return number;
        var printed = number.Replace(" ", "", StringComparison.Ordinal);
        foreach (var from in (int[])[0, code.IndexOfAnyInRange('0', '9')])
            if (from >= 0 && printed.LastIndexOf(code[from..], StringComparison.OrdinalIgnoreCase) is >= 0 and var at) return code[..from] + printed.Substring(at, code.Length - from);
        return code;
    }

    /// <summary>How a paint is found in the archive: by its code, unless the reader of a brand says otherwise.</summary>
    public Func<Addition, Paint?> Find { private get; set; }

    /// <summary>The rows of a source that can be paints, of those that <paramref name="among"/> says are the brand's.</summary>
    public IReadOnlyList<Observation> Rows(string source, Func<Observation, bool>? among = null)
    {
        if (!inputs.Sources.TryGetValue(source, out var descriptor)) throw new DataException(DataFolder.SourceFile(source), null, "the harvest reads this source, and it has no descriptor");
        var rows = inputs.Evidence(source).Where(among ?? (_ => true)).ToList();
        var isNumbered = !descriptor.SkuIsListingId;
        var listed = rows.Where(row => isNumbered && row.MissStreak == 0).Select(row => row.Sku).OfType<string>().Select(AsWeWrite).ToHashSet(StringComparer.Ordinal);
        var paints = new List<Observation>();
        foreach (var row in rows)
        {
            if (row.MissStreak > 0 && row.Sku is not null && listed.Contains(AsWeWrite(row.Sku))) Refuse(row, "old page of a product the shop lists at another address");
            // A coloured paint is one here as well, though its maker sells it beside the pots: a marker.
            else if (Crossover.Of(descriptor, row.Name, row.Sku, row.Hints) is { } product && product.Role != Role.Colour)
            {
                Boxes.Add(row);
                Refuse(row, WhyProduct(product.Category));
            }
            else paints.Add(isNumbered ? row : row with { Sku = null });
        }
        var gone = paints.Where(row => row.MissStreak > 0 && !descriptor.HidesSoldOut).ToList();
        // The paint may have the number as the shop writes it, or as we do.
        if (isNumbered) dropped.UnionWith(gone.SelectMany(row => new[] { row.Sku, row.Sku is null ? null : AsWeWrite(row.Sku) }, (row, number) => (row.Url, number?.TrimStart('0'))));
        else droppedPages.UnionWith(gone.Select(row => row.Url));
        // The first page of a paint counts most: one that is there, or else the one that was there last.
        return [.. paints.OrderBy(row => row.MissStreak)];
    }

    /// <summary>
    /// Reads rows of the maker's shop. <paramref name="read"/> gets a row and what its page says, and gives the paint back
    /// with its name, code, set and facts; it is not asked for a paint whose name and set are known.
    /// </summary>
    /// <param name="code">How the shop's number becomes the maker's code, where that needs no title.</param>
    /// <param name="unplaced">Why a row is refused that names no known paint and stands in no range.</param>
    /// <param name="facts">What the page says of every paint, also of one that <paramref name="read"/> is not asked for.</param>
    public void Read(IEnumerable<Observation> rows, Func<Observation, Addition, Reading> read, Func<string, string>? code = null, Func<Observation, string>? unplaced = null, Func<Observation, Addition, Addition>? facts = null)
    {
        foreach (var row in rows)
        {
            var page = row.Page();
            if (page.ProductCode is { } number)
            {
                number = Rules.Codes.GetValueOrDefault(number, number);
                page = WithoutFaults(page with { ProductCode = code is null ? number : code(number) });
            }
            var (paint, refusal) = ByCode(page) is { } known ? known : read(row, page);
            if (paint is null)
            {
                Refuse(row, refusal!);
                continue;
            }
            if (facts is not null) paint = facts(row, paint);
            if (row.MissStreak == 0)
            {
                // The list only suspects that the paint is gone, and here is its page.
                if (paint.Status == Status.SuspectedDiscontinued) paint = paint with { Status = null };
                if (InArchive(paint) is { } held) onSale.Add(held.Id);
            }
            File(row, paint, unplaced);
        }
    }

    /// <summary>The page's paint in the range that its row stands in. <paramref name="label"/> is one that the title names, which counts as a shelf.</summary>
    public Addition Placed(Observation row, Addition page, string? label = null)
    {
        var shelves = row.Shelves().Append(label).ToHashSet(StringComparer.Ordinal);
        return page.In(Rules.Ranges.FirstOrDefault(range => (range.Shelves.Count == 0 || range.Shelves.Any(shelves.Contains)) && range.Tags.All(row.HasTag) && Fits(range, page.ProductCode)
            && (range.Titles is null || DataPattern.Find(range.Titles, ignoreCase: true).IsMatch(row.Name))));
    }

    /// <summary>The page's paint in a range that we know by its name.</summary>
    public Addition Placed(Addition page, string set) => page.In(Rules.Ranges.FirstOrDefault(range => range.Set == set && range.Titles is null && Fits(range, page.ProductCode))) with { Set = set };

    /// <summary>The page's paint when its code alone gives its name and set: the maker's list prints them, or people wrote them down.</summary>
    public Addition? ByCode(Addition page)
    {
        if (FromList(page) is { } listed) return page.Or(listed) with { Name = listed.Name, Set = listed.Set, ProductCode = listed.ProductCode };
        return Rules.Paints.GetValueOrDefault(page.ProductCode ?? "") is { Name: not null, Set: { } set } ? Placed(page, set) : null;
    }

    /// <summary>
    /// The paint of the archive that a reading tells about. None when the archive has it only from this harvest or from the
    /// maker's list: then this run must name it again.
    /// </summary>
    public Paint? HeldAs(Addition paint) => FromList(paint) is null && InArchive(paint) is { } held && IsUpstream(PaintKey.Of(held))
        && Earlier(paint.ProductCode, held.Details.Set, paint.Name) is null ? held : null;

    /// <summary>Whether miniature-paints has the paint. Its lists leave out many codes.</summary>
    private bool IsUpstream(PaintKey paint) => upstream[paint.WithoutCode].Any(listed => listed.Code is null || paint.Code is null || listed == paint);

    /// <summary>Puts a paint where it belongs: with the paint of the archive that it is, or with the new ones.</summary>
    public void File(Observation row, Addition paint, Func<Observation, string>? unplaced = null)
    {
        paint = Corrected(paint);

        if (HeldAs(paint) is { } held) claims.Add((held, paint));
        else if (paint.Set.Length > 0) Add(paint);
        else Refuse(row, unplaced?.Invoke(row) ?? "it fits no range of the brand");
    }

    public void Refuse(Observation row, string reason) => Refuse(row.Name, row.Sku, row.Url, row.SourceId, reason);

    public void Refuse(string? name, string? code, string? url, string source, string reason) =>
        candidates.Add(new() { Name = name, Sku = string.IsNullOrEmpty(code) ? null : code, Url = url, Source = source, Reason = reason });

    // --- For the steps after the shops: what the harvest says so far ---

    public List<Entry> Added { get; } = [];
    /// <summary>What is said of the paints of the archive, each by <see cref="KeyOf"/>.</summary>
    public SortedDictionary<string, Entry> Known { get; } = new(StringComparer.Ordinal);

    public bool IsOnSale(Paint held) => onSale.Contains(held.Id);

    /// <summary>Adds the paints that we know from a page which no list of the shop has.</summary>
    public void AddUnlisted()
    {
        foreach (var (number, known) in Rules.Paints.Where(paint => paint.Value.Url is not null))
            if (!Added.Any(entry => number == (entry.Paint.ItemNumber ?? entry.Paint.ProductCode)))
                Add(Corrected(new() { Name = "", Set = "", ProductCode = number, SourceUrl = known.Url!, Source = known.Source! }));
    }

    /// <summary>A shop that rewords a title does not rename the paint, and neither does a list.</summary>
    public void Add(Addition paint) => Added.Add(new(paint with { Name = Earlier(paint.ProductCode, paint.Set, paint.Name)?.Name ?? paint.Name }));

    /// <summary>
    /// Ends the reading of the shops. Several rows may mean one paint. When they are one product, a page fills in what an
    /// earlier one leaves out. When they are two, nobody can tell which is the paint, and each would put its barcode and
    /// picture on the other's bottle.
    /// </summary>
    public void Settle()
    {
        foreach (var same in claims.GroupBy(claim => KeyOf(claim.Paint), StringComparer.Ordinal))
        {
            var readings = same.Select(claim => claim.Reading).ToList();
            var codes = readings.Select(reading => reading.ProductCode ?? "(none)").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var isTwins = Archive.Meant(PaintKey.Of(same.First().Paint)) is null;
            if (codes.Count == 1 && !isTwins)
            {
                Known.Add(same.Key, new(readings.Aggregate((first, next) => first.Or(next))));
                continue;
            }
            var why = isTwins ? "several paints share it and this code singles out none of them" : $"{codes.Count} store products claim it: {string.Join(", ", codes)}";
            foreach (var reading in readings) Refuse(same.First().Paint.Name, reading.ProductCode, reading.SourceUrl, reading.Source, $"contested identity ({same.Key}) -- {why}");
        }
        claims.Clear();
    }

    /// <summary>What the harvest says of a paint so far: its addition, or else its entry, a new one if need be.</summary>
    public Entry EntryOf(Paint paint) => (paint.Skus.Count > 0 ? Added.Find(entry => IsSold(entry.Paint, paint)) : Added.Find(entry => IsNumbered(entry, paint.ProductCode) && !AreTwo(paint.ProductCode, entry.Paint.Name, paint.Name))) ?? HeldEntryOf(paint);

    /// <summary>Several ranges may share a code, so the item number tells more, where both have one.</summary>
    private static bool IsSold(Addition added, Paint paint) => added.ItemNumber is null ? added.ProductCode is not null && added.ProductCode == paint.ProductCode
        : paint.Skus.Any(sku => sku.Code == added.ItemNumber || added.AdditionalItemNumbers.Contains(sku.Code, StringComparer.Ordinal));

    /// <summary>The entry of a paint of the archive, a new one if need be.</summary>
    public Entry HeldEntryOf(Paint paint)
    {
        var key = KeyOf(paint);
        if (!Known.TryGetValue(key, out var entry)) Known.Add(key, entry = new(new() { Name = paint.Name, Set = paint.Details.Set, SourceUrl = "", Source = "" }));
        return entry;
    }

    public Entry? AddedWith(string? code) => Added.Find(entry => IsNumbered(entry, code));

    private static bool IsNumbered(Entry entry, string? code) => code is not null && entry.Paint.ProductCode == code;

    /// <summary>
    /// A paint whose page the shop lists no more may be gone. Seen only where the shop's number is the maker's code: it is
    /// the page and the number together that tell which paint of a page with many it is. A number of the shop alone tells
    /// nothing, and there each page has one paint.
    /// </summary>
    public void SuspectDropped()
    {
        foreach (var entry in Added.Concat(Known.Values))
            if (dropped.Contains((entry.Paint.SourceUrl, entry.Paint.ProductCode?.TrimStart('0'))) || droppedPages.Contains(entry.Paint.SourceUrl)) entry.Paint = entry.Paint with { Status = entry.Paint.Status ?? Status.SuspectedDiscontinued };
    }

    /// <summary>What the last run made: its file, with the paints that the file leaves to the maker's list.</summary>
    public HarvestFile Last()
    {
        Added.AddRange(last.Additions.Select(paint => new Entry(paint)));
        PrintedPaints.Add(this);
        return last with { Additions = Additions() };
    }

    private IReadOnlyList<Addition> Additions()
    {
        var listed = Listed.ToHashSet();
        return [.. Added.Select(entry => entry.Paint with { IsAsListed = listed.Contains(entry.Paint) })
            .OrderBy(paint => paint.Set, StringComparer.Ordinal).ThenBy(paint => paint.Name, StringComparer.Ordinal).ThenBy(paint => paint.ProductCode, StringComparer.Ordinal)];
    }

    public HarvestFile ToFile() => new()
    {
        Enrich = new SortedDictionary<string, Enrichment>(Known.ToDictionary(entry => entry.Key, entry => entry.Value.Paint.ToEnrichment(), StringComparer.Ordinal), StringComparer.Ordinal),
        Additions = Additions(),
        Candidates = [.. candidates.OrderBy(candidate => candidate.Reason, StringComparer.Ordinal).ThenBy(candidate => candidate.Name, StringComparer.Ordinal)],
    };

    /// <summary><c>Name|Set</c>, with the code where several paints share both and it tells them apart.</summary>
    private string KeyOf(Paint paint)
    {
        var key = PaintKey.Of(paint);
        return Archive.WithNameAndSet(key).Skip(1).Any() && Archive.Meant(key) is not null ? key.ToString() : PaintIndex.KeyOf(paint);
    }

    private Paint? InArchive(Addition paint)
    {
        // A page has the name that the maker gives, and the archive the one that people decided on.
        var decided = decisions.NameOf(new(paint.Name, paint.Set, paint.ProductCode));
        return Find(paint with { Name = decided.Name, Set = decided.Set, ProductCode = decided.Code }) is { } held && !AreTwo(held.ProductCode, held.Name, decided.Name) ? held : null;
    }

    /// <summary>Whether one of these names is the paint that had the number first, and the other the one to which the maker gave it since.</summary>
    private bool AreTwo(string? number, string name, string other) =>
        Listed.Any(listed => listed.IsNumberReused && listed.ProductCode == number && PrintedPaints.IsNamed(name, listed) != PrintedPaints.IsNamed(other, listed));

    /// <summary>
    /// Under the name that the archive has for its code and set. The files do not remember a name that was corrected in the
    /// list since, and one pot must not become two paints.
    /// </summary>
    public Addition AsPublished(Addition paint)
    {
        var decided = decisions.NameOf(new(paint.Name, paint.Set, paint.ProductCode));
        return Archive.WithCode(decided.Code).Where(held => held.Details.Set == decided.Set).Take(2).ToList() is [var only] && only.Name != decided.Name && !AreTwo(only.ProductCode, only.Name, decided.Name) ? paint with { Name = only.Name } : paint;
    }

    /// <summary>What the last harvest has of this code in this set, and of this name where it has several.</summary>
    private Addition? Earlier(string? code, string set, string name)
    {
        var same = earlier[code].Where(paint => paint.Set == set && !AreTwo(code, paint.Name, name)).ToList();
        return code is not null && same is [var only] ? only : same.Find(paint => NameKey.Identity(paint.Name) == NameKey.Identity(name));
    }

    private Addition? FromList(Addition page) => page.ProductCode is not { } code ? null
        : Listed.FirstOrDefault(paint => (paint.ItemNumber ?? paint.ProductCode) == code && PrintedPaints.MayBe(page.Name, paint));

    /// <summary>Without the picture or barcode of another paint.</summary>
    private Addition WithoutFaults(Addition page) => Rules.Paints.TryGetValue(page.ProductCode!, out var known)
        ? page with { ImageUrl = known.Picture ? page.ImageUrl : null, Ean = known.Barcode ? page.Ean : null } : page;

    /// <summary>With what we know better than its page.</summary>
    private Addition Corrected(Addition paint)
    {
        if (paint.ProductCode is not { } code) return paint;
        if (Rules.Metallics.Contains(code, StringComparer.Ordinal)) paint = paint with { Metallic = true };
        return Rules.Paints.TryGetValue(code, out var known)
            ? paint with
            {
                Name = known.Name ?? paint.Name,
                Set = known.Set ?? paint.Set,
                ProductCode = known.Code ?? code,
                ItemNumber = known.Code is null ? paint.ItemNumber : code,
                VolumeMl = known.VolumeMl ?? paint.VolumeMl,
                Container = known.Container ?? paint.Container,
                Finish = known.Finish ?? paint.Finish,
            }
            : paint;
    }

    private static bool Fits(ShopRange range, string? code) => range.Codes is null || DataPattern.Whole(range.Codes).IsMatch(code ?? "");

    private static string WhyProduct(string category) => category switch
    {
        "paint-set" => "boxed set -- crosses to the product catalog",
        "paint" => "sold beside the pots (a thinner, a cleaner) -- a product with a role, claimed by the product catalog",
        "hobby-auxiliary" => "a brush, a tool or glue -- crosses to the product catalog",
        "miniatures" => "a figure -- crosses to the product catalog",
        "terrain" => "scenery -- crosses to the product catalog",
        "book" => "a book -- crosses to the product catalog",
        "merch" => "merchandise -- crosses to the product catalog",
        _ => $"{category} -- crosses to the product catalog",
    };
}
