using WarHub.Catalog.Core;

namespace WarHub.Catalog.Publish;

/// <summary>
/// What each boxed set holds, with the paints by their ids. A paint that cannot be named for certain is told as unresolved
/// with the reason, so that nobody takes a box for a smaller one. A box that is no product is left out.
/// </summary>
public sealed class BoxedSets
{
    private readonly int refused;

    public BoxedSets(PublishInputs inputs)
    {
        var products = inputs.Products.Select(product => product.Id).ToHashSet(StringComparer.Ordinal);
        var paints = inputs.Brands.SelectMany(brand => brand.Paints.Select(paint => (Key: (brand.BrandSlug, PaintIndex.KeyOf(paint), paint.ProductCode ?? ""), paint.Id)))
            .ToLookup(paint => paint.Key, paint => paint.Id);
        var sets = new Dictionary<string, PublishedSet>(StringComparer.Ordinal);
        foreach (var (product, box) in inputs.SetContents.Values.SelectMany(file => file.Sets).Where(set => products.Contains(set.Key)).OrderBy(set => set.Key, StringComparer.Ordinal))
        {
            var members = new List<PublishedMember>();
            var unresolved = new List<UnresolvedMember>();
            foreach (var member in box.Members)
            {
                var found = paints[(member.Brand, member.Paint, member.ProductCode)].ToList();
                if (found is [var paint]) members.Add(new(paint, member.Ref, member.Quantity, member.ResolvedBy, member.StatedName));
                else unresolved.Add(new(member.Ref, found is [] ? Unknown(member) : Ambiguous(member)));
            }
            refused += unresolved.Count;
            sets.Add(product, new() { Name = box.Name, ContentSkusFrom = box.From, Members = members, Unresolved = [.. unresolved, .. box.Unresolved] });
        }
        Sets = sets;
    }

    /// <summary>By the id of the product, in that order.</summary>
    public IReadOnlyDictionary<string, PublishedSet> Sets { get; }

    public int Members => Sets.Values.Sum(set => set.Members.Count);

    public IReadOnlyDictionary<string, int> Counts
    {
        get
        {
            var unresolved = Sets.Values.Sum(set => set.Unresolved.Count);
            return new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["sets"] = Sets.Count,
                ["refs"] = Members + unresolved,
                ["members"] = Members,
                ["paints"] = Sets.Values.SelectMany(set => set.Members).DistinctBy(member => member.PaintId, StringComparer.Ordinal).Count(),
                ["unresolved"] = unresolved,
                ["unresolvedAtPublish"] = refused,
            };
        }
    }

    private static string Unknown(SetMember member) =>
        $"upstream resolved this ref to '{member.Paint}' (productCode '{member.ProductCode}') in brand '{member.Brand}', but this release publishes no paint with that " +
        "identity -- the paint catalog and the set-contents relation were built from different data";

    private static string Ambiguous(SetMember member) =>
        $"'{member.Paint}' (productCode '{member.ProductCode}') names more than one published paint in brand '{member.Brand}' -- they differ only by hex, which this " +
        "relation does not carry, so the ref is refused rather than resolved to an arbitrary one of them";
}
