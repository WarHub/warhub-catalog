using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// Which published paint each release of a roster is. A release keeps its key, so on most days nothing is to be found; it is
/// when better evidence changes a key that the paint must not get a second id.
/// </summary>
internal static class Adoption
{
    public static Pairs Pair(Brand brand, IReadOnlyList<Draft> releases)
    {
        var pairs = Pairing.Pair(releases, brand.Archive, Ways(brand.Adoptions));
        foreach (var (release, published) in pairs.Of)
            if (published.ReleaseKey is { } old && old != release.Paint.ReleaseKey) brand.Note($"{published.Id} was release '{old}' and is '{release.Paint.ReleaseKey}' now");
        CheckAdoptions(brand, pairs.Of);
        CheckLeftOvers(brand, [.. releases.Where(release => !pairs.Of.ContainsKey(release)).Select(release => release.Paint)], pairs.Unseen);
        return pairs;
    }

    private static IEnumerable<Pairing.Way> Ways(IReadOnlyDictionary<PaintName, string> adoptions)
    {
        IEnumerable<string> Barcodes(Draft release) => release.Paint.Barcodes.Concat(release.Paint.Skus.Select(sku => sku.Ean).OfType<string>());
        IEnumerable<string> Adopted(Paint paint) => adoptions.Where(entry => entry.Key.Means(paint)).Select(entry => entry.Value);

        yield return new(release => [release.Paint.ReleaseKey!], paint => paint.ReleaseKey is { } key ? [key] : []);
        yield return new(release => [release.Paint.ReleaseKey!], Adopted);
        yield return new(Barcodes, paint => paint.Ean is { } ean ? [ean] : []);
        yield return new(Barcodes, paint => paint.AdditionalEans);
        yield return new(release => [.. release.Paint.Skus.Select(sku => sku.Code).Prepend(release.Paint.ProductCode).OfType<string>()], paint => paint.ProductCode is { } code ? [code] : []);
        yield return new(release => [RosterBrand.InRange(release.Paint).Identity], paint => [RosterBrand.InRange(paint).Identity]);
    }

    /// <summary>A decision of <c>adopt:</c> stays in its file when its work is done, but it may never be wrong.</summary>
    private static void CheckAdoptions(Brand brand, IReadOnlyDictionary<Draft, Paint> pairs)
    {
        var holders = pairs.ToDictionary(pair => pair.Key.Paint.ReleaseKey!, pair => pair.Value, StringComparer.Ordinal);
        foreach (var (named, release) in brand.Adoptions)
        {
            var holder = holders.GetValueOrDefault(release);
            if (holder is not null && (named.Means(holder) || holder.FormerNames.Prepend(holder.Name).Any(name => NameKey.Identity(name) == NameKey.Identity(named.Key?.Name ?? "")))) continue;
            brand.Fault($"overrides.yaml: adopt '{named}' does not make one paint the release '{release}', which {(holder is null ? "no paint is" : $"{holder.Id} is")}: "
                + "write the paint's id, or correct the release");
        }
    }

    /// <summary>What the evidence does not settle is a question for a person, because the answer "a new paint" would give a second id.</summary>
    private static void CheckLeftOvers(Brand brand, IReadOnlyList<Paint> releases, IReadOnlyList<Paint> published)
    {
        foreach (var paint in published.Where(paint => paint.ReleaseKey is not null))
            brand.Fault($"{paint.Id} is release '{paint.ReleaseKey}', which another paint is too or the roster no longer has, and nothing ties it to a free one: "
                + "name its release in `adopt:` of overrides.yaml, or take it back in `retract:`");
        foreach (var release in releases)
            foreach (var paint in published.Where(paint => IsAlike(release, paint)))
                brand.Fault($"release '{release.ReleaseKey}', '{PaintIndex.KeyOf(release)}', is no published paint, but {paint.Id}, '{PaintIndex.KeyOf(paint)}', could be it: "
                    + "say so in `adopt:` of overrides.yaml, or correct the evidence");
    }

    /// <summary>The trade files cut names short, so one name may begin the other.</summary>
    private static bool IsAlike(Paint release, Paint paint)
    {
        var (one, two) = (NameKey.Identity(release.Name), NameKey.Identity(paint.Name));
        return Kinds.RangeName(release.Details.Set) == Kinds.RangeName(paint.Details.Set) && (one.StartsWith(two, StringComparison.Ordinal) || two.StartsWith(one, StringComparison.Ordinal));
    }
}
