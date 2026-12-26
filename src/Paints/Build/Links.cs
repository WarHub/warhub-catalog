using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>Which paint took the place of which. The older one names its successor, and the way back is made from that.</summary>
internal static class Links
{
    public static IReadOnlyList<BrandFile> Set(IReadOnlyList<BrandFile> brands, IReadOnlyDictionary<string, RosterFile> rosters, Action<string, string> fault)
    {
        var releases = brands
            .SelectMany(brand => brand.Paints.Where(paint => paint.ReleaseKey is not null), (brand, paint) => (Key: (brand.BrandSlug, paint.ReleaseKey!), paint.Id))
            .DistinctBy(release => release.Key).ToDictionary(release => release.Key, release => release.Id);
        var successors = OfRosters(rosters, releases, fault);
        var held = brands.SelectMany(brand => brand.Paints).Select(paint => paint.Id).ToHashSet(StringComparer.Ordinal);
        var linked = brands.Select(brand =>
        {
            var byName = brand.Paints.ToLookup(PaintKey.NameAndSetOf, paint => paint.Id);
            return brand with { Paints = [.. brand.Paints.Select(paint => paint with { SupersededBy = Successor(brand.BrandSlug, paint, byName) })] };
        }).ToList();
        var older = linked.SelectMany(brand => brand.Paints).Where(paint => paint.SupersededBy is not null)
            .ToLookup(paint => paint.SupersededBy!, paint => paint.Id, StringComparer.Ordinal);
        return [.. linked.Select(brand => brand with { Paints = [.. brand.Paints.Select(paint => paint with { Supersedes = [.. older[paint.Id].Order(StringComparer.Ordinal)] })] })];

        // What people or a source say is an id or Name|Set.
        string? Successor(string brand, Paint paint, ILookup<PaintKey, string> byName)
        {
            var named = paint.SupersededBy ?? successors.GetValueOrDefault(paint.Id);
            if (named is null) return null;
            var ids = named.Contains('|', StringComparison.Ordinal) ? byName[PaintKey.Parse(named)].ToList() : [named];
            if (ids is [var id] && held.Contains(id) && id != paint.Id) return id;
            var meant = ids.Count > 1 ? "several paints: write the id" : ids.Contains(paint.Id, StringComparer.Ordinal) ? "the paint itself" : "no paint";
            fault(brand, $"{paint.Id}: supersededBy '{named}' names {meant}");
            return null;
        }
    }

    /// <summary>The successors that rosters state, from either side, by the id of the older paint.</summary>
    private static Dictionary<string, string> OfRosters(
        IReadOnlyDictionary<string, RosterFile> rosters, Dictionary<(string Brand, string Release), string> releases, Action<string, string> fault)
    {
        var stated = rosters.SelectMany(roster => roster.Value.Releases.SelectMany(release =>
        {
            var own = (Brand: roster.Key, Release: release.ReleaseKey);
            var older = release.Supersedes.Select(link => (Old: (Brand: link.BrandSlug, Release: link.ReleaseKey), New: own));
            return release.SupersededBy is { } newer ? older.Append((Old: own, New: (Brand: newer.BrandSlug, Release: newer.ReleaseKey))) : older;
        })).Distinct().ToLookup(link => link.Old, link => link.New);
        var successors = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var link in stated)
        {
            var (brand, release) = link.Key;
            if (link.ToList() is not [var newer]) fault(brand, $"the rosters name several successors of release '{release}': {string.Join(", ", link.Select(one => one.Release))}");
            else if (!releases.TryGetValue(link.Key, out var old)) fault(brand, $"the rosters say what took the place of release '{release}', which no paint is");
            else if (!releases.TryGetValue(newer, out var id)) fault(brand, $"release '{newer.Release}' of {newer.Brand}, the successor of '{release}', is no paint");
            else successors.Add(old, id);
        }
        return successors;
    }
}
