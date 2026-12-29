using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>The colours read off a maker's charts and pictures, and those that others state. They fill what is empty, because a chart is a picture of a paint and no statement.</summary>
internal static class Swatches
{
    public static Paint Colour(IReadOnlyDictionary<PaintKey, SwatchEntry> swatches, Paint paint)
    {
        if (swatches.GetValueOrDefault(PaintKey.Of(paint)) is not { } swatch) return paint;
        var details = paint.Details.Hex.Length == 0 && swatch.Hex is { } hex ? paint.Details.Coloured(hex, BasisOf(swatch.Method)) : paint.Details;
        return paint with { Details = details with { Gradient = details.Gradient ?? swatch.Gradient } };
    }

    /// <summary>
    /// What can only be told of a paint that covers, once its kind is known: its maker's own chart may count before the list,
    /// and where nobody shows a colour, the number of a standard in its name says it.
    /// </summary>
    public static Paint ColourCovering(Brand brand, Paint paint)
    {
        if (paint.Role != Role.Colour || paint.Details.Effects.Any(effect => effect != Effect.Fluorescent) || paint.Details.Finish == Kinds.Metallic || Kinds.IsSeeThrough(brand.Maker, paint)) return paint;
        return (OfMaker(brand, paint) ?? OfStandard(brand, paint)) is var (hex, basis) ? paint with { Details = paint.Details.Coloured(hex, basis) } : paint;
    }

    private static (string Hex, HexBasis Basis)? OfMaker(Brand brand, Paint paint) =>
        paint.Details is { Hex.Length: > 0, HexBasis: null } && brand.Swatches.GetValueOrDefault(PaintKey.Of(paint)) is { Hex: { } hex } swatch
        && brand.Maker.ChartsBeforeList.Contains(swatch.Chart, StringComparer.Ordinal) ? (hex, BasisOf(swatch.Method)) : null;

    private static (string Hex, HexBasis Basis)? OfStandard(Brand brand, Paint paint) =>
        paint.Details.WantsColour && brand.Standards.Select(standard => standard.ColourIn(paint.Name)).OfType<string>().Distinct(StringComparer.Ordinal).ToList() is [var hex]
            ? (hex, HexBasis.Standard) : null;

    private static HexBasis BasisOf(string method) => method switch
    {
        "gw-tile" => HexBasis.GwTile,
        "svg-fill" => HexBasis.SvgFill,
        "stated-by-shop" => HexBasis.Shop,
        "stated-by-community" => HexBasis.Community,
        _ => HexBasis.Chart,
    };
}
