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

    /// <summary>The paint, of which the kind is known, with the colour of its maker's own chart where that counts before the list's.</summary>
    public static Paint OfMaker(Brand brand, Paint paint) =>
        paint.Details is { Hex.Length: > 0, HexBasis: null } && brand.Swatches.GetValueOrDefault(PaintKey.Of(paint)) is { Hex: { } hex } swatch
        && brand.Maker.ChartsBeforeList.Contains(swatch.Chart, StringComparer.Ordinal) && paint.Details.Finish != Kinds.Metallic && !Kinds.IsSeeThrough(brand.Maker, paint)
            ? paint with { Details = paint.Details.Coloured(hex, BasisOf(swatch.Method)) } : paint;

    private static HexBasis BasisOf(string method) => method switch
    {
        "gw-tile" => HexBasis.GwTile,
        "svg-fill" => HexBasis.SvgFill,
        "stated-by-shop" => HexBasis.Shop,
        "stated-by-community" => HexBasis.Community,
        _ => HexBasis.Chart,
    };
}
