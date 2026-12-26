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
        Add(brand, listed, brand.Additions.Select(ToPaint));
        var facts = new StatedFacts(brand, listed);
        var fresh = listed.Select(draft => draft with { IsSeen = true, Paint = Complete(brand, draft, facts.EntryOf(draft.Paint)) }).ToList();

        var pairs = Pairing.Pair(fresh, brand.Decisions.Named(brand.Archive), Ways);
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
        // One that people took back is written as the list has it, or as it was published.
        return [.. UpstreamList.Read(brand.UpstreamList ?? "", brand.Note).Where(paint => !brand.IsRetracted(paint)).Select(brand.Decisions.OnListed).Where(draft => !brand.IsRetracted(draft.Paint))];
    }

    /// <summary>A paint without a code gets the one its maker states, unless another paint has it or would get it too.</summary>
    private static void FillCodes(Brand brand, List<Draft> drafts)
    {
        var facts = new StatedFacts(brand, drafts);
        var codes = drafts.ConvertAll(draft => draft.Paint.ProductCode
            // The number a shop lists it under is no code of the maker.
            ?? (facts.EntryOf(draft.Paint) is { } entry && entry.Source?.StartsWith("mfr-", StringComparison.Ordinal) == true ? entry.Sku : null));
        var claims = codes.OfType<string>().CountBy(code => code, StringComparer.OrdinalIgnoreCase).ToDictionary(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < drafts.Count; i++)
            if (drafts[i].Paint is { ProductCode: null } paint && codes[i] is { } code && claims[code] == 1)
                drafts[i] = drafts[i] with { Paint = paint with { ProductCode = code } };
    }

    private static void Add(Brand brand, List<Draft> drafts, IEnumerable<Paint> additions)
    {
        var known = drafts.Select(draft => PaintKey.Of(draft.Paint)).ToHashSet();
        drafts.AddRange(additions.Select(brand.Decisions.OnListed).Where(draft => known.Add(PaintKey.Of(draft.Paint))));
    }

    /// <summary>What the harvest, the charts and the range say of a paint, where the paint itself says nothing yet.</summary>
    private static Paint Complete(Brand brand, Draft draft, Enrichment? entry)
    {
        var paint = draft.Paint;
        var range = Kinds.RangeOf(brand.Maker, paint);
        // A paint that is only sold in a box has no barcode, and one that got another label left its number to that.
        var hasOwn = paint.SoldSeparately != false && draft.Decision?.SupersededBy is null;
        var ean = (hasOwn ? brand.Maker.BarcodeOf(paint.ProductCode) : null) ?? paint.Ean ?? entry?.Ean;
        // The maker's page says what is in the pot, then the list, then the range.
        var contents = new NetContents(entry?.VolumeMl, entry?.WeightG, entry?.Container)
            .Over(NetContents.Of(paint.Details).Over(new(range?.VolumeMl, null, range?.Container)));
        return Swatches.Colour(brand.Swatches, paint with
        {
            // The word of the maker counts more than the heading of a list.
            Status = entry?.Status ?? paint.Status,
            Ean = ean,
            AdditionalEans = Merge.Others(ean, [.. paint.AdditionalEans, .. entry?.AdditionalEans ?? []]),
            Skus = paint.Skus.Count > 0 ? paint.Skus : Skus(entry?.ItemNumber),
            ImageUrl = paint.ImageUrl ?? entry?.ImageUrl,
            PriceGbp = paint.PriceGbp ?? entry?.PriceGbp,
            PriceUsd = paint.PriceUsd ?? entry?.PriceUsd,
            PriceEur = paint.PriceEur ?? entry?.PriceEur,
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
        ImageUrl = addition.ImageUrl,
        PriceGbp = addition.PriceGbp,
        PriceUsd = addition.PriceUsd,
        PriceEur = addition.PriceEur,
        SupersededBy = addition.SupersededBy,
    };

    private static Paint ToPaint(PaintAddition addition) => Draft.Blank(addition.Name, addition.Set, addition.ProductCode, new(addition.VolumeMl, null, addition.Packaging)) with
    {
        Status = addition.Status ?? Status.Current,
        SoldSeparately = addition.SoldSeparately,
        Ean = addition.Ean,
    };

    private static IReadOnlyList<Sku> Skus(string? first, params IEnumerable<string> more) =>
        first is null ? [] : [.. more.Prepend(first).Select(code => new Sku { Code = code })];
}
