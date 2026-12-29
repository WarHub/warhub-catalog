using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// A brand of Games Workshop. Its roster names every release that the maker's own files and shop attest, and is made anew
/// from all of them each time, so what it says of a release replaces what was published.
/// </summary>
internal static class RosterBrand
{
    public static IReadOnlyList<Draft> Drafts(Brand brand, RosterFile roster)
    {
        foreach (var addition in brand.Additions) brand.Note($"overrides.yaml adds '{addition.Name}|{addition.Set}', but only the roster adds paints to this brand");
        var fresh = roster.Releases.Select(release => new Draft(ToPaint(brand, release)) { IsSeen = true }).ToList();
        var pairs = Adoption.Pair(brand, fresh);
        var drafts = fresh.Zip(roster.Releases, (draft, release) => pairs.Of.TryGetValue(draft, out var published)
            ? draft with { Paint = Named(draft.Paint, release.NameSource, published).Onto(WithoutRosterFacts(published)) }
            : draft);
        var decided = WithDecisions(brand, [.. drafts, .. pairs.Unseen.Select(paint => new Draft(paint))]);
        return roster.Releases.Any(release => release.StatusBasis is StatusBasis.GwStorefront or StatusBasis.AbsentFromGwStorefront)
            ? [.. decided.Select(Suspected)]
            : decided;
    }

    private static Paint ToPaint(Brand brand, Release release)
    {
        var paint = Draft.Blank(release.Name, release.Set, release.ProductCode) with
        {
            Status = release.Status,
            StatusBasis = release.StatusBasis,
            StatusDate = release.StatusDate,
            Colourless = release.Colourless,
            Introduced = release.Introduced,
            ReleaseKey = release.ReleaseKey,
            Lineage = release.Lineage,
            FormerNames = release.FormerNames,
            Ean = release.Ean,
            AdditionalEans = release.AdditionalEans,
            Skus = [.. release.Skus.OrderBy(sku => sku.Code, StringComparer.Ordinal).Select(sku => sku with { Listed = null })],
            Url = release.Url,
            ImageUrl = release.ImageUrl,
            PriceGbp = release.PriceGbp,
            PriceDate = release.PriceDate,
        };
        var details = paint.Details with { ColourFamily = release.ColourFamily, ColourGroup = release.ColourGroup, Tone = release.Tone, VolumeMl = release.VolumeMl };
        paint = paint with { Details = details };
        return Swatches.Colour(brand.Swatches, paint with { Details = details with { Container = Kinds.RangeOf(brand.Maker, paint)?.Container } });
    }

    /// <summary>The trade files cut names short, so only the shop may rename a paint. What it was called before is kept.</summary>
    private static Paint Named(Paint fresh, NameSource source, Paint published)
    {
        var name = source == NameSource.Storefront ? fresh.Name : published.Name;
        return fresh with
        {
            Name = name,
            FormerNames =
            [
                .. published.FormerNames.Append(published.Name).Concat(fresh.FormerNames).DistinctBy(NameKey.Identity, StringComparer.Ordinal)
                    .Where(former => NameKey.Identity(former) != NameKey.Identity(name)).Order(StringComparer.Ordinal),
            ],
        };
    }

    private static Paint WithoutRosterFacts(Paint published) => published with
    {
        Status = Status.Current, Ean = null, AdditionalEans = [], Skus = [],
        Details = published.Details with { ColourFamily = null, VolumeMl = null, WeightG = null },
    };

    /// <summary>
    /// A decision names a paint as it is called in the files. Where none is called so, it means the one that had the name
    /// before, because the maker renames paints and the decision stays as it was written.
    /// </summary>
    private static List<Draft> WithDecisions(Brand brand, List<Draft> drafts)
    {
        var byName = drafts.ToLookup(draft => PaintKey.NameAndSetOf(draft.Paint));
        IEnumerable<PaintKey> AllNames(Paint paint) => paint.FormerNames.Prepend(paint.Name).Select(name => InRange(paint with { Name = name })).Distinct();
        var byAnyName = drafts.SelectMany(draft => AllNames(draft.Paint), (draft, name) => (draft, name)).ToLookup(entry => entry.name, entry => entry.draft);
        var keys = new Dictionary<Draft, List<PaintKey>>(ReferenceEqualityComparer.Instance);
        foreach (var key in brand.Overrides.Keys.OrderBy(key => key.Short, StringComparer.Ordinal))
        {
            var stated = key.WithoutCode;
            var named = byName.Contains(stated) ? byName[stated] : byAnyName[InRange(stated)];
            if (!named.Any()) brand.Note($"overrides.yaml: '{key.Short}' names no paint, by its name or one it had");
            foreach (var draft in named)
                if (!keys.TryAdd(draft, [key])) keys[draft].Add(key);
        }
        foreach (var (draft, several) in keys.Where(entry => entry.Value.Count > 1))
            brand.Fault($"overrides.yaml names '{PaintIndex.KeyOf(draft.Paint)}' by {several.Count} keys, {string.Join(" and ", several.Select(key => $"'{key.Short}'"))}: keep one");
        return [.. drafts.Select(draft => keys.TryGetValue(draft, out var key) ? draft with { Decision = Checked(brand, draft.Paint, key[0]) } : draft)];
    }

    private static PaintOverride Checked(Brand brand, Paint paint, PaintKey key)
    {
        var decided = brand.Overrides[key];
        if ((decided.Name ?? decided.Set ?? decided.ProductCode) is not null) brand.Fault($"overrides.yaml: '{key.Short}' cannot change a name, set or code, which are those of the roster");
        if (decided.IsDiscontinued is { } gone && paint.StatusBasis is { } basis && gone != (paint.Status is Status.Discontinued or Status.SuspectedDiscontinued))
            brand.Note($"overrides.yaml: '{key.Short}' says isDiscontinued: {(gone ? "true" : "false")} against {basis}, and wins");
        return decided;
    }

    /// <summary>A paint that no release is any more, though the maker's shop was read: it is most likely gone.</summary>
    private static Draft Suspected(Draft draft) =>
        draft.Paint is { ReleaseKey: null } paint && paint.Status != Status.Discontinued && draft.Decision?.IsDiscontinued is null
            ? draft with { Paint = paint with { Status = Status.SuspectedDiscontinued, StatusBasis = StatusBasis.AbsentFromGwStorefront, StatusDate = null } }
            : draft;

    /// <summary>Name and set, where it does not count that a set may say of its paints that they are gone.</summary>
    public static PaintKey InRange(Paint paint) => InRange(PaintKey.NameAndSetOf(paint));

    private static PaintKey InRange(PaintKey key) => key with { Set = Kinds.RangeName(key.Set) };
}
