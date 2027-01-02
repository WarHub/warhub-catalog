using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// A brand whose paints come from the list of miniature-paints, from what the harvest found, and from people. Each step
/// sees what the one before it made, and the archive comes last.
/// </summary>
internal static class ListedBrand
{
    public static IReadOnlyList<Draft> Drafts(Brand brand)
    {
        if (brand.Archive.Any(paint => paint.ReleaseKey is not null)) brand.Fault("its paints have release keys, so it needs a roster");
        var listed = Upstream(brand);
        FillCodes(brand, listed);
        Add(brand, listed, brand.Harvest.Additions.Select(ToPaint));
        var facts = new StatedFacts(brand, listed);
        var fresh = listed.Select(draft => (Draft: draft, Paint: Complete(brand, draft, facts.EntryOf(draft.Paint))))
            .Select(made => made.Draft with { IsSeen = true, IsShown = made.Paint.Details.Hex.Length > 0, Paint = made.Paint }).ToList();

        var pairs = Pairing.Pair(fresh, brand.Decisions.Named(brand.Archive), Ways);
        NoteLikelyDoubles(brand, [.. fresh.Where(draft => !pairs.Of.ContainsKey(draft)).Select(draft => draft.Paint)]);
        List<Draft> drafts =
        [
            .. fresh.Select(draft => pairs.Of.TryGetValue(draft, out var published) ? draft with { Paint = draft.Paint.Onto(published) } : draft),
            .. pairs.Unseen.Select(brand.Decisions.OnArchived),
        ];
        var used = drafts.Select(draft => draft.Decision).OfType<PaintOverride>().ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var (key, _) in brand.Overrides.Where(decision => !used.Contains(decision.Value))) brand.Note($"overrides.yaml: '{key.Short}' names no paint");
        var called = drafts.Select(draft => PaintKey.Of(draft.Paint)).ToHashSet();
        foreach (var (now, _) in brand.Aliases.All.Where(renamed => !called.Contains(renamed.Now.Key))) brand.Note($"overrides.yaml: aliases: '{now}' names no paint");
        return drafts;
    }

    private static List<Draft> Upstream(Brand brand)
    {
        if (brand.UpstreamList is null && brand.Maker.Arcturus is { } name) brand.Fault($"its maker's file names the list '{name}', and data/{DataFolder.ArcturusFolder} has no {name}.md");
        var (sets, rows) = (brand.Maker.ArcturusSets, UpstreamList.Read(brand.UpstreamList ?? "", brand.Note).ToList());
        foreach (var set in sets.Keys.Except(rows.Select(row => row.Details.Set), StringComparer.Ordinal)) brand.Note($"data/paints/makers/{brand.Slug}.yaml: arcturusSets: the list has no set '{set}'");
        rows = WithoutRepeats(brand, rows);
        // One that people took back is written as the list has it, or as it was published.
        var drafts = rows.Where(row => !brand.IsRetracted(row)).Select(row => row with { Details = row.Details with { Set = sets.GetValueOrDefault(row.Details.Set, row.Details.Set) } })
            .Select(brand.Decisions.OnListed).Where(draft => !brand.IsRetracted(draft.Paint));

        var published = brand.Decisions.Named(brand.Archive).Select(PaintKey.NameAndSetOf).ToHashSet();
        var isForeign = drafts.ToLookup(draft => Kinds.RangeOf(brand.Maker, draft.Paint)?.IsClosed == true && !published.Contains(PaintKey.NameAndSetOf(draft.Paint)));
        foreach (var set in isForeign[true].Select(draft => draft.Paint).GroupBy(paint => paint.Details.Set, StringComparer.Ordinal))
            brand.Note($"'{set.Key}' is closed. The list has {set.Count()} there that we do not, left out: {Names(set)}");
        return [.. isForeign[false]];
    }

    /// <summary>Without the sets that only list paints again. One that stands nowhere else stays, and is told.</summary>
    private static List<Paint> WithoutRepeats(Brand brand, List<Paint> rows)
    {
        foreach (var set in brand.Maker.ArcturusRepeats.Except(rows.Select(row => row.Details.Set), StringComparer.Ordinal)) brand.Note($"data/paints/makers/{brand.Slug}.yaml: arcturusRepeats: the list has no set '{set}'");
        var isRepeat = rows.ToLookup(row => brand.Maker.ArcturusRepeats.Contains(row.Details.Set, StringComparer.Ordinal));
        var known = isRepeat[false].Select(MarkOf).ToHashSet(StringComparer.Ordinal);
        var onlyThere = isRepeat[true].Where(row => !known.Contains(MarkOf(row))).ToList();
        foreach (var set in onlyThere.GroupBy(row => row.Details.Set, StringComparer.Ordinal))
            brand.Note($"data/paints/makers/{brand.Slug}.yaml: arcturusRepeats: '{set.Key}' has {set.Count()} that stand in no other set: {Names(set)}");
        return [.. isRepeat[false], .. onlyThere];

        // By its code, or by its name where the list gives none.
        static string MarkOf(Paint paint) => paint.ProductCode is { } code ? $"code {NameKey.Letters(code)}" : $"name {NameKey.Letters(paint.Name)}";
    }

    /// <summary>
    /// A list may call an old set by a new name, and then each paint in it would get a second id. Two ranges may as well have
    /// a paint of one name. Only a person can tell, so the run says where to look.
    /// </summary>
    private static void NoteLikelyDoubles(Brand brand, IReadOnlyList<Paint> added)
    {
        var byName = brand.Archive.ToLookup(paint => NameKey.Letters(paint.Name), StringComparer.Ordinal);
        var byCode = brand.Archive.Where(paint => paint.ProductCode is not null).ToLookup(paint => NameKey.Letters(paint.ProductCode!), StringComparer.Ordinal);
        foreach (var set in added.GroupBy(paint => paint.Details.Set, StringComparer.Ordinal))
        {
            var alike = set.Select(paint => (Paint: paint, Published: byCode[NameKey.Letters(paint.ProductCode ?? "")].Concat(byName[NameKey.Letters(paint.Name)]).FirstOrDefault()))
                .Where(pair => pair.Published is not null).ToList();
            if (alike.Count > 0)
                brand.Note($"{alike.Count} of the {set.Count()} new paints in '{set.Key}' have the name or code of a published one (the first: {alike[0].Published!.Id}), and may be the same: {Names(alike.Select(pair => pair.Paint))}");
        }
    }

    private static string Names(IEnumerable<Paint> paints)
    {
        const int Enough = 5;
        var names = paints.Select(paint => paint.Name).ToList();
        return string.Join(", ", names.Take(Enough)) + (names.Count > Enough ? ", …" : "");
    }

    /// <summary>A paint without a code gets the one its maker states, unless another paint has it or would get it too.</summary>
    private static void FillCodes(Brand brand, List<Draft> drafts)
    {
        var facts = new StatedFacts(brand, drafts);
        var codes = drafts.ConvertAll(draft => draft.Paint.ProductCode
            // The number a shop lists it under is no code of the maker.
            ?? (facts.EntryOf(draft.Paint) is { } entry && IsMakers(entry.Source) ? entry.Sku : null));
        var claims = codes.OfType<string>().CountBy(code => code, StringComparer.OrdinalIgnoreCase).ToDictionary(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < drafts.Count; i++)
            if (drafts[i].Paint is { ProductCode: null } paint && codes[i] is { } code && claims[code] == 1)
                drafts[i] = drafts[i] with { Paint = paint with { ProductCode = code } };
    }

    /// <summary>
    /// Adds the paints that are not there yet. One that is there gets what the addition says of it. It is the same without a
    /// code on one side too, as long as no other has its name and set.
    /// </summary>
    private static void Add(Brand brand, List<Draft> drafts, IEnumerable<Paint> additions)
    {
        var added = additions.Select(brand.Decisions.OnListed).ToList();
        var perName = added.CountBy(draft => PaintKey.NameAndSetOf(draft.Paint)).ToDictionary();
        var places = new Dictionary<PaintKey, List<int>>();
        for (var i = 0; i < drafts.Count; i++) PlacesOf(drafts[i]).Add(i);
        foreach (var draft in added)
        {
            var (key, named) = (PaintKey.Of(draft.Paint), PlacesOf(draft));
            var same = named.FindAll(i => PaintKey.Of(drafts[i].Paint) == key);
            if (same.Count == 0 && named is [var only] && perName[key.WithoutCode] == 1 && (key.Code is null || drafts[only].Paint.ProductCode is null)) same = [only];
            if (same.Count == 0)
            {
                named.Add(drafts.Count);
                drafts.Add(draft);
            }
            // Of two that only their colours tell apart, nobody knows which is meant.
            else if (same is [var place]) drafts[place] = drafts[place] with { Paint = drafts[place].Paint.And(draft.Paint), Decision = drafts[place].Decision ?? draft.Decision };
        }

        List<int> PlacesOf(Draft draft)
        {
            var name = PaintKey.NameAndSetOf(draft.Paint);
            return places.TryGetValue(name, out var found) ? found : places[name] = [];
        }
    }

    /// <summary>What the harvest, the charts and the range say of a paint, where the paint itself says nothing yet.</summary>
    private static Paint Complete(Brand brand, Draft draft, Enrichment? entry)
    {
        var paint = draft.Paint;
        var range = Kinds.RangeOf(brand.Maker, paint);
        // A paint that is only sold in a box has no barcode, and one that got another label left its number to that.
        var soldSeparately = paint.SoldSeparately ?? (range?.OnlyInBoxes == true ? false : null);
        var hasOwn = soldSeparately != false && draft.Decision?.SupersededBy is null;
        IReadOnlyList<Sku> skus = paint.Skus.Count > 0 ? paint.Skus : Skus(entry?.ItemNumber);
        // An item number is often that of one bottle of several, so what somebody states of the paint counts before it.
        var ean = (hasOwn ? brand.Maker.UnstatedBarcodeOf(paint.ProductCode) : null) ?? paint.Ean ?? entry?.Ean
            ?? (hasOwn ? skus.Select(sku => brand.Maker.UnstatedBarcodeOf(sku.Code)).FirstOrDefault(barcode => barcode is not null) : null);
        // One date is true of all prices, so they come from one place.
        var priced = paint.PriceDate is null ? entry : null;
        // The maker's page says what is in the pot, then the list, then the range.
        var contents = new NetContents(entry?.VolumeMl, entry?.WeightG, entry?.Container)
            .Over(NetContents.Of(paint.Details).Over(new(range?.VolumeMl, null, range?.Container)));
        return Swatches.Colour(brand.Swatches, paint with
        {
            // The word of the maker counts more than the heading of a list.
            Status = entry?.Status ?? paint.Status,
            Ean = ean,
            AdditionalEans = Merge.Others(ean, [.. paint.AdditionalEans, .. entry?.AdditionalEans ?? []]),
            Skus = skus,
            Url = paint.Url ?? MakersPage(entry?.Source, entry?.SourceUrl),
            ImageUrl = paint.ImageUrl ?? entry?.ImageUrl,
            PriceGbp = paint.PriceGbp ?? priced?.PriceGbp,
            PriceUsd = paint.PriceUsd ?? priced?.PriceUsd,
            PriceEur = paint.PriceEur ?? priced?.PriceEur,
            PriceDate = paint.PriceDate ?? priced?.PriceDate,
            SoldSeparately = soldSeparately,
            SupersededBy = paint.SupersededBy ?? entry?.SupersededBy,
            Details = paint.Details.Holding(contents),
        });
    }

    /// <summary>From the surest to the least: each is only asked about paints that none before it could place.</summary>
    private static readonly IReadOnlyList<Pairing.Way> Ways =
    [
        // Two paints of one name, set and code differ in their colour.
        new(draft => [WithColour(draft.Paint)], paint => [WithColour(paint)]),
        new(draft => [PaintKey.Of(draft.Paint).Identity], paint => [PaintKey.Of(paint).Identity]),
        // One that was published without its code: of several with its name, the one with its colour.
        new(draft => [WithColour(draft.Paint with { ProductCode = null })], paint => paint.ProductCode is null ? [WithColour(paint)] : []),
        new(draft => [PaintKey.Of(draft.Paint).WithoutCode.Identity], paint => paint.ProductCode is null ? [PaintKey.Of(paint).Identity] : []),
    ];

    private static string WithColour(Paint paint) => PaintKey.Of(paint).WithColour(paint.Details.Hex);

    private static Paint ToPaint(Addition addition) => Draft.Blank(addition.Name, addition.Set, addition.ProductCode, new(addition.VolumeMl, addition.WeightG, addition.Container)) with
    {
        Status = addition.Status ?? Status.Current,
        SoldSeparately = addition.SoldSeparately,
        Ean = addition.Ean,
        AdditionalEans = addition.AdditionalEans,
        Skus = Skus(addition.ItemNumber, addition.AdditionalItemNumbers),
        Url = MakersPage(addition.Source, addition.SourceUrl),
        ImageUrl = addition.ImageUrl,
        PriceGbp = addition.PriceGbp,
        PriceUsd = addition.PriceUsd,
        PriceEur = addition.PriceEur,
        PriceDate = addition.PriceDate,
        SupersededBy = addition.SupersededBy,
        StatedBy = addition.StatedBy,
    };

    /// <summary>A printed list is a document and no page of the paint, and what a shop says of a barcode is not the maker's word.</summary>
    private static string? MakersPage(string? source, string? url) => IsMakers(source) && !string.IsNullOrEmpty(url) ? url : null;

    private static bool IsMakers(string? source) => source?.StartsWith("mfr-", StringComparison.Ordinal) == true;

    private static IReadOnlyList<Sku> Skus(string? first, params IEnumerable<string> more) =>
        first is null ? [] : [.. more.Prepend(first).Select(code => new Sku { Code = code })];
}
