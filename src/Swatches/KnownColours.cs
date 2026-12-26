using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <param name="From"><c>archive</c>, or <c>relabel:</c> and the brand that sells the same paint under another label.</param>
public sealed record KnownColour(Rgb Colour, string From, HexBasis? Basis)
{
    /// <summary>An earlier run of ours read it from a tile. Judging tiles by it would only confirm ourselves.</summary>
    public bool IsOurs => Basis is HexBasis.GwTile or HexBasis.SvgFill;
}

/// <summary>What colour the catalog gives a release of <paramref name="brand"/>.</summary>
public sealed class KnownColours(IReadOnlyList<BrandFile> brands, string brand)
{
    private readonly Dictionary<(string Brand, string? Release), Paint> paints = brands
        .SelectMany(file => file.Paints.Where(paint => paint.ReleaseKey is not null), (file, paint) => ((file.BrandSlug, paint.ReleaseKey), paint))
        .ToDictionary(pair => pair.Item1, pair => pair.paint);

    /// <summary>Its own colour, else that of the same paint under another label. One that is not ours goes before one that is.</summary>
    public KnownColour? Of(Release release)
    {
        var partners = release.Supersedes.Concat(release.SupersededBy is { } next ? [next] : [])
            .Where(link => link.Reason == Succession.Relabel)
            .Select(link => (Key: (link.BrandSlug, link.ReleaseKey), From: $"relabel:{link.BrandSlug}"));
        var known = partners.Prepend((Key: (brand, release.ReleaseKey), From: "archive"))
            .Select(candidate => (paints.GetValueOrDefault(candidate.Key)?.Details, candidate.From))
            .Where(candidate => candidate.Details is { Hex: not "" })
            .Select(candidate => new KnownColour(Rgb.Parse(candidate.Details!.Hex), candidate.From, candidate.Details.HexBasis)).ToList();
        return known.Find(colour => !colour.IsOurs) ?? known.FirstOrDefault();
    }
}
