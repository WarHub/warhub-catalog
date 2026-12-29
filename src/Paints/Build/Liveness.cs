using System.Runtime.CompilerServices;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// Counts for how many runs each paint of a listed brand has been missing from its sources. A roster says itself what became
/// of a paint, so its brands are not counted.
/// </summary>
internal sealed class Liveness(LivenessFile before, DateOnly today)
{
    private const int MissesOfASuspect = 3;

    private readonly SortedDictionary<string, BrandLiveness> brands = new(before.Sources.ToDictionary(StringComparer.Ordinal), StringComparer.Ordinal);
    private readonly SortedDictionary<string, PaintLiveness> paints = new(before.Records.ToDictionary(StringComparer.Ordinal), StringComparer.Ordinal);

    public LivenessFile File => before with { Sources = brands, Records = paints };

    /// <summary>The same paints, with those under suspicion that have now been missing often enough. The brands are built side by side and count in turn.</summary>
    [MethodImpl(MethodImplOptions.Synchronized)]
    public IReadOnlyList<Draft> Count(Brand brand, IReadOnlyList<Draft> drafts)
    {
        var old = brands.GetValueOrDefault(brand.Slug);
        var seen = drafts.Count(draft => draft.IsSeen);
        // Less than half of the last time is a source that broke and not a brand that shrank.
        if (seen == 0 || seen < (old?.ProductCount ?? 0) / 2.0)
        {
            if (old is not null) brands[brand.Slug] = old with { LastRun = today, LastRunSucceeded = false };
            return drafts;
        }
        brands[brand.Slug] = new(today, today, LastRunSucceeded: true, seen);
        var counted = drafts.Select(draft => (Draft: draft, Key: $"{brand.Slug}/{PaintKey.Of(draft.Paint).WithColour(draft.Paint.Details.Hex)}")).ToList();
        foreach (var gone in paints.Keys.Where(key => key.StartsWith($"{brand.Slug}/", StringComparison.Ordinal)).Except(counted.Select(paint => paint.Key), StringComparer.Ordinal).ToList())
            paints.Remove(gone);
        return [.. counted.Select(paint => Count(paint.Draft, paint.Key, old?.LastGoodRun ?? today))];
    }

    private Draft Count(Draft draft, string key, DateOnly lastGoodRun)
    {
        if (draft.IsSeen)
        {
            paints.Remove(key);
            return draft;
        }
        var missed = paints.GetValueOrDefault(key) ?? new(lastGoodRun, 0);
        paints[key] = missed = missed with { MissStreak = missed.MissStreak + 1 };
        return missed.MissStreak == MissesOfASuspect && draft.Paint.Status == Status.Current
            ? draft with { Paint = draft.Paint with { Status = Status.SuspectedDiscontinued } }
            : draft;
    }
}
