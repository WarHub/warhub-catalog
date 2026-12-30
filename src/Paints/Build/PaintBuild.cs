using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>Makes the paint catalog from what the sources say, what people decided and what was published before.</summary>
public static class PaintBuild
{
    private static readonly WithdrawnEans NoneWithdrawn = new() { Withdrawn = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) };

    public static PaintCatalog Run(PaintInputs inputs, DateOnly today, Review review)
    {
        DataException.ThrowIfAny([.. StrayBrands(inputs)]);
        var liveness = inputs.Liveness is { } ledger ? new Liveness(ledger, today) : null;
        var built = inputs.BrandOrder.AsParallel().AsOrdered().Select(slug => new Brand(slug, inputs)).Select(brand => (Brand: brand, File: Build(brand, liveness, today))).ToList();
        var problems = built.SelectMany(made => made.Brand.Problems).ToList();
        review.Notices.AddRange(built.SelectMany(made => made.Brand.Notices));
        var brands = built.Select(made => made.File).OfType<BrandFile>().ToList();
        brands = [.. brands.Select(brand => WithSuccessor(inputs.Makers[brand.BrandSlug].Former, brand, brands))];
        // From here on one brand needs the others.
        var linked = Links.Set(SharedColours.Share(brands), inputs.Rosters, (brand, message) => problems.Add(new(Brand.FileOf(brand), null, message)));
        problems.AddRange(LostBarcodes(inputs, linked));
        return new([.. linked.Select(InOrder)], liveness?.File, problems);
    }

    /// <summary>The brands that not all of the files know, by a slip or because one was forgotten. Nothing would ask for what is said of them.</summary>
    private static IEnumerable<Problem> StrayBrands(PaintInputs inputs)
    {
        var (makers, o) = (inputs.Makers.Keys, inputs.Overrides);
        var decided = o.Brands.Keys.Concat(o.Aliases.Keys).Concat(o.Retract.Keys).Concat(o.FormerIds.Keys).Concat(o.Adopt.Keys);
        var paged = inputs.Pages.Keys.Except(makers, StringComparer.Ordinal).Select(slug => new Problem($"data/{DataFolder.PagesFolder}/{slug}.yaml", null, $"'{slug}' has no file in data/paints/makers"));
        return makers.Except(inputs.BrandOrder, StringComparer.Ordinal).Select(slug => new Problem("data/paints/brand-order.yaml", null, $"the brand {slug} has no place in it"))
            .Concat(inputs.BrandOrder.Except(makers, StringComparer.Ordinal).Select(slug => new Problem("data/paints/brand-order.yaml", null, $"'{slug}' has no file in data/paints/makers")))
            .Concat(decided.Except(makers, StringComparer.Ordinal).Select(slug => new Problem("data/paints/overrides.yaml", null, $"'{slug}' has no file in data/paints/makers"))).Concat(paged);
    }

    /// <summary>Null for a brand that no source names and that was never published.</summary>
    private static BrandFile? Build(Brand brand, Liveness? liveness, DateOnly today)
    {
        var drafts = brand.Roster is { } roster ? RosterBrand.Drafts(brand, roster) : ListedBrand.Drafts(brand);
        if (drafts.Count == 0) return null;
        drafts = [.. drafts.Select(draft => draft with { Paint = Decisions.Apply(draft) })];
        drafts = WithKinds(brand, drafts.WithoutBarcodesOfOthers());
        if (brand.Roster is null) drafts = SharedColours.BetweenSizes(brand.Archive, drafts);
        if (brand.Roster is null && liveness is not null) drafts = liveness.Count(brand, drafts);
        var (paints, retired) = Ids.Assign(brand, [.. drafts.Select(draft => draft.Paint)], today);
        paints = FoundBarcodes.Add(brand, paints);
        foreach (var fault in paints.Select(Kinds.Fault).OfType<string>()) brand.Fault(fault);
        var (source, license) = brand switch
        {
            { Roster: not null } => ("Games Workshop trade and storefront evidence (data/paints/rosters)", "Scraped"),
            { Maker.Arcturus: not null } => ("Arcturus5404/miniature-paints", "MIT"),
            _ => ("The maker's shop and printed list (data/paints/harvest, data/paints/lists)", "Scraped"),
        };
        return new()
        {
            Brand = brand.Maker.Name, BrandSlug = brand.Slug, Source = source, License = license, RetiredIds = retired,
            Paints = paints,
        };
    }

    private static IReadOnlyList<Draft> WithKinds(Brand brand, IReadOnlyList<Draft> drafts)
    {
        var facts = new StatedFacts(brand, drafts);
        var withoutRange = drafts.Where(draft => Kinds.RangeOf(brand.Maker, draft.Paint) is null).Select(draft => draft.Paint.Details.Set);
        foreach (var set in withoutRange.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            brand.Note($"data/paints/makers/{brand.Slug}.yaml has no range '{set}', so its paints count as Standard and have no size");
        foreach (var chart in brand.Maker.ChartsBeforeList.Except(brand.Swatches.Values.Select(swatch => swatch.Chart), StringComparer.Ordinal))
            brand.Note($"data/paints/makers/{brand.Slug}.yaml: chartsBeforeList: no colour was read off the chart '{chart}'");
        List<Draft> decided = [.. drafts.Select(draft => draft with { Paint = Swatches.ColourCovering(brand, Kinds.Decide(brand.Maker, draft.Paint, facts.KindOf(draft.Paint), draft.Decision?.Role)) })];
        NoteLostColours(brand, drafts.Zip(decided, (before, after) => (before.Paint, after.Paint)));
        return decided;
    }

    /// <summary>A tinted paint with "varnish" or "medium" in its name would lose its colour, so each is told once: before it is published so.</summary>
    private static void NoteLostColours(Brand brand, IEnumerable<(Paint Before, Paint After)> paints)
    {
        var known = brand.Archive.Where(paint => paint.Colourless == true).Select(paint => paint.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var (before, after) in paints.Where(pair => pair is { Before: { Colourless: null, Details.Hex.Length: > 0 }, After.Colourless: true } && !known.Contains(pair.Before.Id)))
            brand.Note($"'{after.Name}' is a {after.Role.ToString().ToLowerInvariant()}, so the colour {before.Details.Hex} that a source shows is left out. If it leaves that colour, give it the role colour in overrides.yaml, and the colour as `hex` if no source shows it any more");
    }

    private static BrandFile WithSuccessor(FormerBrand? former, BrandFile brand, IReadOnlyList<BrandFile> all) =>
        former is null || all.All(other => other.BrandSlug != former.SucceededBy) ? brand
            : brand with { Status = "former", RenamedOn = former.RenamedOn, SucceededBy = former.SucceededBy };

    /// <summary>A roster is made anew each time, so a barcode it once had could go with it. It may move to another paint, and must not leave.</summary>
    private static IEnumerable<Problem> LostBarcodes(PaintInputs inputs, IReadOnlyList<BrandFile> brands) =>
        BarcodeGuard.Compare(new([], [.. inputs.Archive.Where(brand => inputs.Rosters.ContainsKey(brand.BrandSlug))]), new([], brands), NoneWithdrawn).Findings
            .Where(finding => finding.Fate == GuardFate.PaintLost).Select(finding => new Problem(Brand.FileOf(finding.Entity.Split('/')[0]), null, finding.ToString()));

    private static BrandFile InOrder(BrandFile brand) => brand with
    {
        Paints =
        [
            .. brand.Paints.OrderBy(paint => PaintKey.Of(paint with { ReleaseKey = null }).WithColour(paint.Details.Hex), StringComparer.Ordinal)
                .ThenBy(paint => paint.ReleaseKey, StringComparer.Ordinal).ThenBy(paint => paint.Id, StringComparer.Ordinal),
        ],
    };
}
