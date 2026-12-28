using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// For each paint, the nearest of other brands by colour. A person takes one when the other is not to be had, so what is not
/// made for models stands in only for its like.
/// </summary>
public static class Equivalences
{
    private const double Close = 5, Substitute = 10;
    private const int MostBrands = 5;
    /// <summary>The formula divides a difference in lightness by this at most, so where that is too far the colour is.</summary>
    private const double MostForLightness = 1.75;

    private enum Kind { Opaque, SeeThrough, Metallic }

    /// <param name="Place">Among the paints of its brand by name. Of two that are equally near the first one counts.</param>
    private sealed record Candidate(BrandFile Brand, Paint Paint, Kind Kind, Lab Colour, int Place);

    /// <param name="brands">In the order that decides between paints that are equally near.</param>
    public static EquivalencesFile Run(IReadOnlyList<BrandFile> brands, IReadOnlyDictionary<string, PaintMaker> makers)
    {
        var candidates = brands.Select(brand => brand.Paints.Where(paint => paint is { Details.Hex.Length: > 0, Colourless: not true } && Kinds.HasEquivalents(paint)).OrderBy(paint => PaintKey.Of(paint).WithColour(paint.Details.Hex), StringComparer.Ordinal)
            .Select((paint, place) => new Candidate(brand, paint, KindOf(makers[brand.BrandSlug], paint), Colour.ToLab(paint.Details.Hex), place)).ToArray()).ToArray();
        // A wash is no substitute for a paint that covers, so each kind of a brand is a list of its own, from dark to light.
        var lists = candidates.SelectMany(brand => brand.GroupBy(paint => (paint.Kind, paint.Paint.MadeFor))).Select(alike => alike.OrderBy(paint => paint.Colour.L).ToArray()).ToArray();
        var all = candidates.SelectMany(brand => brand).ToArray();
        var found = new Equivalence?[all.Length];
        Parallel.For(0, all.Length, index => found[index] = Nearest(all[index], lists));
        var entries = found.OfType<Equivalence>().ToList();
        return new() { Thresholds = new(Close, Substitute), TotalEntries = entries.Count, Equivalences = entries };
    }

    private static Equivalence? Nearest(Candidate source, Candidate[][] lists)
    {
        var matches = lists.Where(list => list[0].Kind == source.Kind && list[0].Brand != source.Brand && (list[0].Paint.MadeFor is null || list[0].Paint.MadeFor == source.Paint.MadeFor)).Select(list => NearestOf(list, source)).OfType<(Candidate Paint, double Distance)>()
            .OrderBy(match => match.Distance).DistinctBy(match => match.Paint.Brand).Take(MostBrands)
            .Select(match => new ColourMatch(RefTo(match.Paint), Math.Round(match.Distance, 2), match.Distance <= Close ? Tier.Close : Tier.Substitute)).ToList();
        return matches.Count == 0 ? null : new(RefTo(source), matches);
    }

    private static (Candidate Paint, double Distance)? NearestOf(Candidate[] byLightness, Candidate source)
    {
        Candidate? nearest = null;
        var limit = Substitute;
        foreach (var other in Outwards(byLightness, source.Colour.L))
        {
            if (Math.Abs(other.Colour.L - source.Colour.L) > MostForLightness * limit) break;
            // A paint under a new label is the same paint.
            if (other.Paint.Lineage is { } lineage && lineage == source.Paint.Lineage) continue;
            // The last digits come from the system's own sine and power, and are not the same on Windows and Linux. No order may hang on them.
            var distance = Math.Round(Colour.DeltaE2000(source.Colour, other.Colour), 9);
            if (distance > limit || (distance == limit && nearest?.Place < other.Place)) continue;
            (nearest, limit) = (other, distance);
        }
        return nearest is null ? null : (nearest, limit);
    }

    /// <summary>The paints from the given lightness outwards, lighter and darker ones, the nearer first.</summary>
    private static IEnumerable<Candidate> Outwards(Candidate[] byLightness, double lightness)
    {
        var lighter = byLightness.TakeWhile(paint => paint.Colour.L < lightness).Count();
        var darker = lighter - 1;
        while (darker >= 0 || lighter < byLightness.Length)
            yield return lighter == byLightness.Length || (darker >= 0 && lightness - byLightness[darker].Colour.L < byLightness[lighter].Colour.L - lightness)
                ? byLightness[darker--] : byLightness[lighter++];
    }

    private static Kind KindOf(PaintMaker maker, Paint paint) =>
        paint.Details.Finish == Kinds.Metallic ? Kind.Metallic : Kinds.IsSeeThrough(maker, paint) ? Kind.SeeThrough : Kind.Opaque;

    private static PaintRef RefTo(Candidate candidate) => new()
    {
        Brand = candidate.Brand.Brand, BrandSlug = candidate.Brand.BrandSlug, Name = candidate.Paint.Name,
        ProductCode = candidate.Paint.ProductCode, Set = candidate.Paint.Details.Set, Hex = candidate.Paint.Details.Hex,
    };
}
