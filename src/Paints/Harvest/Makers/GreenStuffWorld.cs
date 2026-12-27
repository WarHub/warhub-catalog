using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>The title says the range around the name, and often the size: "Crackle Paint - BADLANDS 60ml".</summary>
internal static partial class GreenStuffWorld
{
    public static void Read(BrandReading brand)
    {
        brand.Find = paint => brand.Archive.Numbered(paint.ProductCode, paint.Name) ?? brand.Archive.Named(paint.Name, paint.Set);
        brand.Read(brand.Rows("mfr-greenstuffworld"), (row, page) =>
        {
            var paint = brand.Placed(row, page);
            var usual = paint.VolumeMl ?? 17;
            paint = paint.WithSize(row);
            return paint with
            {
                Name = NameIn(page.Name, brand.Rules, usual, paint.VolumeMl),
                // The shop answers no request for a picture in this form any more; the original is still there.
                ImageUrl = paint.ImageUrl is { } picture ? ShopPicture().Replace(picture, "https://cdn.greenstuffworld.com/products/originals/$1.jpg") : null,
            };
        }, unplaced: row => $"unmapped category ({row.Hints["categorySlug"].Text})");
    }

    /// <summary>The size belongs to the name of a bottle that is not of the usual size.</summary>
    private static string NameIn(string title, PaintMakerHarvest rules, int usual, int? size)
    {
        var name = Titles.Capitalised(WaterEffect().Replace(title.Without(Size()).Without(Around()), "Water Effect "), rules);
        return size is null || size == usual ? name : $"{name} {size} ml";
    }

    [GeneratedRegex(@"^https://www\.greenstuffworld\.com/([0-9]+)-large_default/.+\z", RegexOptions.CultureInvariant)] private static partial Regex ShopPicture();
    [GeneratedRegex(@"(?: [-–])?\s*\b[0-9]+ ?ml\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Size();
    [GeneratedRegex("^water effect gel [-–] ", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex WaterEffect();
    [GeneratedRegex(@"^(?:acrylic (?:colors?|(?:white |black )?paint)(?! thinner)|dipping ink(?: marker)?|uv resin|dye for resins|metallic paint|chameleon(?: paint)?|fluor paint|dry brush|flexible paint|liquid pigments|chrome paint|maxx darth"
        + @"|(?:fluorescent )?airbrush paint|opaque colors|water soluble patina|crackle paint|glow in the dark|pure metal pigments|pigment(?: fluor)?(?! fixer)"
        + @"|(?:earth|mud|splash mud|rust|snow|sand|ground) textures|sand texture paint|textured paint(?: - martian)?|splash gel|spray)\b(?: [-–] | )| panel liner\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Around();
}
