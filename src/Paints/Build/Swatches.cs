using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>The colours read off a maker's charts and pictures, and those that others state. They fill what is empty, because a chart is a picture of a paint and no statement.</summary>
internal static class Swatches
{
    public static Paint Colour(IReadOnlyDictionary<PaintKey, SwatchEntry> swatches, Paint paint)
    {
        if (swatches.GetValueOrDefault(PaintKey.Of(paint)) is not { } swatch) return paint;
        var details = paint.Details.Hex.Length == 0 && swatch.Hex is { } hex ? paint.Details.Coloured(hex, BasisOf(swatch.Method)) : paint.Details;
        // A picture may show a metal in another colour than the list, and what an earlier run took from it is still in the brand's file.
        var gradient = details.Gradient ?? swatch.Gradient;
        return paint with { Details = details with { Gradient = gradient is { Shows: Shows.Sheen } && !gradient.Holds(details.Hex) ? null : gradient } };
    }

    /// <summary>
    /// What can be told once the kind of a paint is known. Its maker's own chart may count before the list: a picture of each paint
    /// for all of them, one print of many for those that cover, and for a metal where it shows the sheen. Where nobody shows
    /// the colour of a paint that covers, the number of a standard in its name says it, of a metal if the standard is one.
    /// </summary>
    public static Paint ColourByKind(Brand brand, Paint paint)
    {
        if (brand.Swatches.GetValueOrDefault(PaintKey.Of(paint))?.Gradient is { Shows: Shows.Sheen } sheen)
            return OfMaker(brand, paint) is var (tone, from) ? paint with { Details = paint.Details.Coloured(tone, from) with { Gradient = sheen } } : paint;
        if (OfMaker(brand, paint, "item-image") is var (drawn, by)) return paint with { Details = paint.Details.Coloured(drawn, by) };
        if (paint.Role != Role.Colour || paint.Details.Effects.Any(effect => effect is not (Effect.Fluorescent or Effect.Metallic)) || Kinds.IsSeeThrough(brand.Maker, paint)) return paint;
        var isMetal = paint.Details.Finish == Kinds.Metallic || paint.Details.Effects.Contains(Effect.Metallic);
        return ((isMetal ? null : OfMaker(brand, paint)) ?? OfStandard(brand, paint, isMetal)) is var (hex, basis) ? paint with { Details = paint.Details.Coloured(hex, basis) } : paint;
    }

    private static (string Hex, HexBasis Basis)? OfMaker(Brand brand, Paint paint, string? method = null) =>
        paint.Details is { Hex.Length: > 0, HexBasis: null } && brand.Swatches.GetValueOrDefault(PaintKey.Of(paint)) is { Hex: { } hex } swatch
        && swatch.Method == (method ?? swatch.Method)
        && brand.Maker.ChartsBeforeList.Contains(swatch.Chart, StringComparer.Ordinal) ? (hex, BasisOf(swatch.Method)) : null;

    private static (string Hex, HexBasis Basis)? OfStandard(Brand brand, Paint paint, bool isMetal) =>
        paint.Details.WantsColour && brand.Standards.Select(standard => standard.ColourIn(paint.Name, isMetal)).OfType<string>().Distinct(StringComparer.Ordinal).ToList() is [var hex]
            ? (hex, HexBasis.Standard) : null;

    private static HexBasis BasisOf(string method) => method switch
    {
        "gw-tile" => HexBasis.GwTile,
        "svg-fill" => HexBasis.SvgFill,
        "stated-by-shop" => HexBasis.Shop,
        "stated-by-community" => HexBasis.Community,
        "estimate" => HexBasis.Estimate,
        _ => HexBasis.Chart,
    };
}
