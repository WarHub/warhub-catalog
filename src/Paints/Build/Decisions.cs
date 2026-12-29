using System.Collections.ObjectModel;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>What people decided about the paints of a brand. A decision names a paint as its source does, and it stays when it is done.</summary>
internal sealed class Decisions
{
    private readonly IReadOnlyDictionary<PaintKey, PaintOverride> bySource;
    private readonly ILookup<PaintKey, PaintOverride> byGivenName;
    private readonly Dictionary<PaintKey, PaintKey> aliases;

    public Decisions(PaintOverrides overrides, string brand)
    {
        bySource = overrides.Brands.GetValueOrDefault(brand) ?? ReadOnlyDictionary<PaintKey, PaintOverride>.Empty;
        byGivenName = bySource.ToLookup(entry => NameOf(entry.Key), entry => entry.Value);
        aliases = (overrides.Aliases.GetValueOrDefault(brand)?.All ?? []).ToDictionary(renamed => renamed.Was.Key, renamed => renamed.Now.Key);
    }

    /// <summary>The name, set and code that people want for what its source calls so.</summary>
    public PaintKey NameOf(PaintKey source) =>
        On(source) is { } decided ? source with { Name = decided.Name ?? source.Name, Set = decided.Set ?? source.Set, Code = decided.ProductCode ?? source.Code } : source;

    /// <summary>
    /// A paint of a source, under the name, set and code that people decided on, and without a colour that they call wrong, so that
    /// a chart can give it the right one. The rest of the decision comes at the end.
    /// </summary>
    public Draft OnListed(Paint paint)
    {
        var decided = On(PaintKey.Of(paint));
        return new(Without(decided, Called(paint, NameOf(PaintKey.Of(paint))))) { Decision = decided };
    }

    /// <summary>
    /// A paint of the archive, which <see cref="Named"/> has given its name. That it leaves no colour follows from its role or from a
    /// decision, and either may be another one today.
    /// </summary>
    public Draft OnArchived(Paint paint) => new(paint with { Colourless = null }) { Decision = OnGiven(paint) };

    /// <summary>
    /// The archive under the names, sets and codes that people have decided on since it was written, so that every step calls
    /// a paint the same. A name that is taken was given in an earlier run, and what has the old one now is another paint.
    /// A colour that was published by mistake goes here, or it would keep out the right one.
    /// </summary>
    public IReadOnlyList<Paint> Named(IReadOnlyList<Paint> archive)
    {
        var names = archive.Select(paint => PaintKey.Of(paint)).Select(old => (Old: old, New: NameOf(aliases.GetValueOrDefault(old, old)))).ToList();
        var taken = names.Where(name => name.New == name.Old).Select(name => name.Old).ToHashSet();
        return [.. archive.Zip(names, (paint, name) => name.New != name.Old && taken.Contains(name.New) ? paint : Called(paint, name.New))
            .Select(paint => Without(OnGiven(paint), paint))];
    }

    /// <summary>All of a decision but the name, set and code, which had to be known before, and the role, which <see cref="Kinds"/> decides.</summary>
    public static Paint Apply(Draft draft)
    {
        if (draft.Decision is not { } decided) return draft.Paint;
        var paint = Without(decided, draft.Paint);
        var ean = decided.Ean ?? paint.Ean;
        var details = decided.Hex is { } hex ? paint.Details.Coloured(hex, HexBasis.Override) : paint.Details;
        return WithStatus(decided.IsDiscontinued, paint) with
        {
            Colourless = decided.Colourless ?? paint.Colourless,
            Ean = ean,
            AdditionalEans = Merge.Others(ean, [paint.Ean, .. paint.AdditionalEans, .. decided.AdditionalEans]),
            SupersededBy = decided.SupersededBy?.ToString() ?? paint.SupersededBy,
            Details = details.Holding(new NetContents(decided.VolumeMl, decided.WeightG, decided.Packaging).Over(NetContents.Of(details))),
        };
    }

    private PaintOverride? On(PaintKey source) => bySource.GetValueOrDefault(source) ?? bySource.GetValueOrDefault(source.WithoutCode);

    private PaintOverride? OnGiven(Paint paint) => byGivenName[PaintKey.Of(paint)].Concat(byGivenName[PaintKey.Of(paint).WithoutCode]).FirstOrDefault();

    private static Paint Without(PaintOverride? decided, Paint paint) =>
        paint.Details.Hex.Length > 0 && paint.Details.Hex.Equals(decided?.WrongHex, StringComparison.OrdinalIgnoreCase)
            ? paint with { Details = paint.Details.Coloured("", null) }
            : paint;

    private static Paint Called(Paint paint, PaintKey name) => paint with { Name = name.Name, ProductCode = name.Code, Details = paint.Details with { Set = name.Set } };

    private static Paint WithStatus(bool? isDiscontinued, Paint paint)
    {
        var status = isDiscontinued switch
        {
            true => Status.Discontinued,
            false when paint.Status is Status.Discontinued or Status.SuspectedDiscontinued => Status.Current,
            _ => paint.Status,
        };
        return status == paint.Status ? paint
            : paint with { Status = status, StatusBasis = paint.StatusBasis is null ? null : StatusBasis.Override, StatusDate = null };
    }
}
