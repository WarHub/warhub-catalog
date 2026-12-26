using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// The ids of paints. Other projects keep them, so an id once given is stored, never made again from the name, and never
/// given to another paint. Only a new paint gets one here.
/// </summary>
internal static partial class Ids
{
    /// <summary>The paints with their ids and former ids, and every id of the brand that no paint has any more.</summary>
    public static (IReadOnlyList<Paint> Paints, IReadOnlyList<string> Retired) Assign(Brand brand, IReadOnlyList<Paint> paints, DateOnly today)
    {
        var kept = paints.Select(paint => paint.Id).ToHashSet(StringComparer.Ordinal);
        var published = (brand.Published?.Paints ?? []).Select(paint => paint.Id);
        var retired = (brand.Published?.RetiredIds ?? []).Concat(published.Where(id => !kept.Contains(id)))
            .Order(StringComparer.Ordinal).ToList();
        var former = FormerIds(brand, retired);
        var minted = Mint(brand, paints, kept.Concat(retired).ToHashSet(StringComparer.Ordinal));
        var result = paints.Select(paint => minted.TryGetValue(paint, out var id) ? paint with { Id = id, FirstSeen = today } : paint)
            .Select(paint => paint with { FormerIds = [.. former[paint.Id].Order(StringComparer.Ordinal)] }).ToList();

        foreach (var same in result.CountBy(paint => paint.Id, StringComparer.Ordinal).Where(same => same.Value > 1)) brand.Fault($"{same.Value} paints have the id {same.Key}");
        foreach (var paint in result.Where(paint => !Form().IsMatch(paint.Id) || !paint.Id.StartsWith($"{brand.Slug}/", StringComparison.Ordinal)))
            brand.Fault($"'{paint.Id}' is no id of this brand");
        foreach (var id in retired.Where(id => kept.Contains(id))) brand.Fault($"{id} is retired and must not name a paint again");
        foreach (var gone in former.Where(gone => result.All(paint => paint.Id != gone.Key)))
            brand.Fault($"overrides.yaml: formerIds leads '{gone.First()}' to '{gone.Key}', which no paint has");
        return (result, retired);
    }

    /// <summary>
    /// A new paint is called by its name alone when no other paint of the brand is or was called so. Otherwise its set follows,
    /// then its code, its colour and its release, each only while two still share an id.
    /// </summary>
    private static Dictionary<Paint, string> Mint(Brand brand, IReadOnlyList<Paint> paints, HashSet<string> taken)
    {
        var minted = new Dictionary<Paint, string>(ReferenceEqualityComparer.Instance);
        foreach (var namesakes in paints.GroupBy(paint => $"{brand.Slug}/{Slug.Paint(paint.Name)}", StringComparer.Ordinal).OrderBy(name => name.Key, StringComparer.Ordinal))
        {
            var newcomers = namesakes.Where(paint => paint.Id.Length == 0).ToList();
            var ids = newcomers.ConvertAll(_ => namesakes.Key);
            var isShared = namesakes.Count() > 1;
            foreach (var part in (Func<Paint, string>[])[SetOf, CodeOf, HexOf, ReleaseOf])
            {
                var uses = ids.CountBy(id => id, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
                ids = [.. ids.Zip(newcomers, (id, paint) => (isShared || uses[id] > 1 || taken.Contains(id)) && part(paint) is { Length: > 0 } more ? $"{id}-{more}" : id)];
                isShared = false;
            }
            foreach (var (paint, id) in newcomers.Zip(ids))
            {
                minted.Add(paint, id);
                if (!taken.Add(id)) brand.Fault($"'{PaintIndex.KeyOf(paint)}' cannot be told from another paint: {id} is taken");
            }
        }
        return minted;

        static string SetOf(Paint paint) => Slug.Paint(paint.Details.Set);
        static string CodeOf(Paint paint) => Slug.Paint(paint.ProductCode ?? "");
        static string HexOf(Paint paint) => paint.Details.Hex.TrimStart('#').ToLowerInvariant();
        static string ReleaseOf(Paint paint) => paint.ReleaseKey is { } release ? Slug.Paint(release) : "";
    }

    /// <summary>By the id a paint has, those it had before, as people wrote them down.</summary>
    private static ILookup<string, string> FormerIds(Brand brand, List<string> retired)
    {
        foreach (var id in brand.FormerIds.Keys.Where(id => !retired.Contains(id, StringComparer.Ordinal)))
            brand.Fault($"overrides.yaml: formerIds has '{id}', which is no retired id of the brand");
        return brand.FormerIds.Where(id => id.Value is not null).ToLookup(id => id.Value!, id => id.Key, StringComparer.Ordinal);
    }

    [GeneratedRegex(@"^[a-z0-9-]+/[a-z0-9-]+\z", RegexOptions.CultureInvariant)] private static partial Regex Form();
}
