using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>A paint on its way through the build: first as the sources have it, then together with what the archive knows.</summary>
internal sealed record Draft(Paint Paint)
{
    /// <summary>What people decided about it.</summary>
    public PaintOverride? Decision { get; init; }
    /// <summary>A source names it in this run.</summary>
    public bool IsSeen { get; init; }
    /// <summary>A source shows its colour in this run.</summary>
    public bool IsShown { get; init; }

    /// <summary>A paint of which nothing else is known. Its role and type, its id and first day come at the end.</summary>
    public static Paint Blank(string name, string set, string? code, NetContents contents = default) => new()
    {
        Name = name, Id = "", Status = Status.Current, Role = Role.Colour, FirstSeen = default,
        ProductCode = code, Details = new PaintDetails { Set = set, Hex = "", Type = "" }.Holding(contents),
    };
}

/// <param name="Of">The published paint of each paint of this run that has one.</param>
/// <param name="Unseen">The published paints that no source names any more.</param>
internal sealed record Pairs(IReadOnlyDictionary<Draft, Paint> Of, IReadOnlyList<Paint> Unseen);

/// <summary>
/// Finds the published paint that each paint of this run is. A wrong answer costs a published id, so two that could be the
/// same are only paired when neither could be a third. Two paints with equal fields are still two: every table goes by the object.
/// </summary>
internal static class Pairing
{
    /// <summary>One way to recognise a paint: any key that both sides give. No key, no pair.</summary>
    public sealed record Way(Func<Draft, IEnumerable<string>> Fresh, Func<Paint, IEnumerable<string>> Published);

    /// <summary>The ways are tried in their order, the surest first, each on what the ones before it left over.</summary>
    public static Pairs Pair(IReadOnlyList<Draft> fresh, IReadOnlyList<Paint> published, IEnumerable<Way> ways)
    {
        var pairs = new Dictionary<Draft, Paint>(ReferenceEqualityComparer.Instance);
        var taken = new HashSet<Paint>(ReferenceEqualityComparer.Instance);
        foreach (var way in ways)
        {
            var byKey = published.Where(paint => !taken.Contains(paint)).SelectMany(paint => way.Published(paint).Select(key => (key, paint)))
                .ToLookup(entry => entry.key, entry => entry.paint, StringComparer.Ordinal);
            var links = (from draft in fresh
                         where !pairs.ContainsKey(draft)
                         from paint in way.Fresh(draft).SelectMany(key => byKey[key]).Distinct<Paint>(ReferenceEqualityComparer.Instance)
                         select (Draft: draft, Paint: paint)).ToList();
            var (perDraft, perPaint) = (Count(links.Select(link => link.Draft)), Count(links.Select(link => link.Paint)));
            foreach (var (draft, paint) in links.Where(link => perDraft[link.Draft] == 1 && perPaint[link.Paint] == 1))
            {
                pairs.Add(draft, paint);
                taken.Add(paint);
            }
        }
        return new(pairs, [.. published.Where(paint => !taken.Contains(paint))]);

        static Dictionary<object, int> Count(IEnumerable<object> ends) => ends.CountBy(end => end, ReferenceEqualityComparer.Instance).ToDictionary(ReferenceEqualityComparer.Instance);
    }
}
