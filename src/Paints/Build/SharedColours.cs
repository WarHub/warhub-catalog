using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// Games Workshop sells one paint under two labels and in several sizes, and its colour is often known of one of them alone.
/// The others take it from there.
/// </summary>
internal static class SharedColours
{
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
}
