using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>One paint is sold in several sizes, and at Games Workshop under two labels. Its colour is often known of one of them alone, and the others take it from there.</summary>
internal static partial class SharedColours
{
    /// <summary>
    /// "Black 200 ml" holds the paint of "Black", so it has the colour of that when it has none of its own. A colour that a
    /// person once gave and gives no more is none. Where two sizes show two colours, nobody knows which a third has.
    /// </summary>
    /// <param name="archive">The paints as they were published.</param>
    public static IReadOnlyList<Draft> BetweenSizes(IReadOnlyList<Paint> archive, IReadOnlyList<Draft> drafts)
    {
        drafts = WithCorrected(archive, drafts);
        var pots = drafts.Where(draft => draft.Paint.Colourless != true && !LacksColour(draft)).ToLookup(Pot);
        return [.. drafts.Select(draft => draft.Paint.Colourless != true && LacksColour(draft) ? ColouredByOnly(draft, pots[Pot(draft)]) : draft)];

        static bool LacksColour(Draft draft) => draft.Paint.Details.Hex.Length == 0 || (draft.Paint.Details.HexBasis == HexBasis.Override && draft.Decision?.Hex is null);
    }

    /// <summary>
    /// Two sizes that were published in one colour stay alike: when a source or a person changes that of one, or calls it wrong,
    /// the other goes with it, unless something says its own.
    /// </summary>
    private static IReadOnlyList<Draft> WithCorrected(IReadOnlyList<Paint> archive, IReadOnlyList<Draft> drafts)
    {
        var published = archive.Where(paint => paint.Details.Hex.Length > 0).ToDictionary(paint => paint.Id, paint => paint.Details.Hex, StringComparer.Ordinal);
        var known = drafts.Where(draft => draft.Paint.Colourless != true && (IsStated(draft) || draft.Decision?.WrongHex is not null)).ToLookup(draft => (Pot(draft), Was(draft)));
        return [.. drafts.Select(draft => draft.Paint.Colourless != true && !IsStated(draft) && Was(draft) is { } was && known[(Pot(draft), was)] is var others && others.Any(other => other.Paint.Details.Hex != was) ? ColouredByOnly(draft, others) : draft)];

        string? Was(Draft draft) => published.GetValueOrDefault(draft.Paint.Id);
        static bool IsStated(Draft draft) => draft.IsShown || draft.Decision?.Hex is not null;
    }

    /// <summary>In the colour that the other sizes have, if that is one, and not one that a person calls wrong here.</summary>
    private static Draft ColouredByOnly(Draft draft, IEnumerable<Draft> others) =>
        others.Where(other => SizeIn(other) != SizeIn(draft)).Select(other => other.Paint.Details).DistinctBy(details => details.Hex, StringComparer.OrdinalIgnoreCase).ToList() is [var only]
            && !(only.Hex.Length > 0 && only.Hex.Equals(draft.Decision?.WrongHex, StringComparison.OrdinalIgnoreCase)) ? draft with { Paint = draft.Paint with { Details = draft.Paint.Details.Coloured(only.Hex, only.HexBasis) } } : draft;

    private static (string Set, string Name) Pot(Draft draft) => (draft.Paint.Details.Set, NameKey.Identity(Size().Replace(draft.Paint.Name, "")));

    private static string SizeIn(Draft draft) => Size().Match(draft.Paint.Name).Groups[1].Value;

    /// <summary>The same for Games Workshop, whose roster says which paints are one.</summary>
    public static IReadOnlyList<BrandFile> Share(IReadOnlyList<BrandFile> brands)
    {
        var paints = brands.SelectMany(brand => brand.Paints.Select(paint => (Brand: brand.BrandSlug, Paint: paint)))
            .Where(paint => paint.Paint is { Lineage: not null, Colourless: not true }).ToList();
        var details = paints.ToDictionary(paint => paint.Paint.Id, paint => paint.Paint.Details, StringComparer.Ordinal);
        var labels = paints.GroupBy(paint => (paint.Paint.Lineage, NameKey.Identity(paint.Paint.Details.Set), paint.Paint.Details.VolumeMl))
            .Select(label => label.ToList()).Where(label => label is [var one, var two] && one.Brand != two.Brand)
            .Select(label => (One: label[0].Paint.Id, Two: label[1].Paint.Id)).ToList();
        var sizes = paints.GroupBy(paint => (paint.Brand, paint.Paint.Lineage, PaintKey.NameAndSetOf(paint.Paint)))
            .Select(size => size.Select(paint => paint.Paint.Id).ToList()).ToList();

        // Until nothing changes, or the next run would go on where this one stopped, and a check of the committed files would fail.
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var (one, two) in labels)
            {
                changed |= Set(one, details[one].ColouredBy(details[two]));
                changed |= Set(two, details[two].ColouredBy(details[one]));
            }
            foreach (var size in sizes)
                // Only what the upstream list states: a tile shows the pot of one size, and two of them differ a little.
                if (size.Select(id => details[id]).Where(known => known is { Hex.Length: > 0, HexBasis: null }).Select(known => known.Hex).Distinct(StringComparer.Ordinal).ToList() is [var hex])
                    foreach (var id in size.Where(id => details[id].Hex.Length == 0)) changed |= Set(id, details[id].Coloured(hex, basis: null));
        }
        return [.. brands.Select(brand => brand with { Paints = [.. brand.Paints.Select(paint => details.TryGetValue(paint.Id, out var own) ? paint with { Details = own } : paint)] })];

        bool Set(string id, PaintDetails now)
        {
            if (now == details[id]) return false;
            details[id] = now;
            return true;
        }
    }

    [GeneratedRegex(@"[\s-]*\(?([0-9]+)\s?ml\)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Size();
}
