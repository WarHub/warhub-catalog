using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// A box is a range, and its page lists the names of its paints. The pots are sold as variants of a page for all pigments,
/// all inks or all signature sets, so a pot belongs to the box that has its name.
/// </summary>
internal static partial class Kimera
{
    public static void Read(BrandReading brand)
    {
        brand.Find = paint => brand.Archive.Named(paint.Name, paint.Set);
        var rows = brand.Rows("mfr-pegaso");
        var boxed = brand.Boxes.SelectMany(box => box.Hints["contentNames"].Texts.Select(line => (Box: box, Paint: InBox(brand, box, line)))).Where(paint => paint.Paint.Set.Length > 0).ToList();
        var pots = new Dictionary<(string Set, string Name), Observation>();
        foreach (var row in rows)
        {
            var printed = row.Hints["variant"].Text ?? "";
            var isVelvet = row.Name.Contains("VELVET", StringComparison.Ordinal);
            // A pot of a signature set can have the artist before its name.
            string[] names = row.Name.Contains("SIGNATURE", StringComparison.Ordinal) ? [printed, printed[(printed.IndexOf(' ', StringComparison.Ordinal) + 1)..]] : [printed];
            var found = boxed.Select(paint => paint.Paint).Where(paint => paint.Set.StartsWith("Velvet", StringComparison.Ordinal) == isVelvet
                && names.Any(name => brand.Placed(row.Page() with { Name = name }, paint.Set).Name == paint.Name)).ToList();
            if (found is [var only]) pots.TryAdd((only.Set, only.Name), row);
            else brand.Refuse(row, printed.Length > 0 ? "in no box of paints" : "no paint, or several products at one price");
        }
        foreach (var (box, paint) in boxed)
        {
            var pot = pots.GetValueOrDefault((paint.Set, paint.Name));
            var page = pot is null ? paint with { SoldSeparately = false } : brand.Placed(pot.Page() with { Name = paint.Name, ProductCode = paint.ProductCode }, paint.Set);
            brand.File(pot ?? box, brand.HeldAs(paint) is { } held ? page with { ProductCode = held.ProductCode } : page with { Metallic = false });
        }
    }

    /// <summary>A line is <c>PB16 – Turquoise Deep</c>. Only in the second expansion set a paint has a pigment of its own, which is its number.</summary>
    private static Addition InBox(BrandReading brand, Observation box, string line)
    {
        var page = box.Page().PricedAs(null) with { Name = Pigments().Replace(line, ""), ProductCode = null, ImageUrl = null };
        var paint = brand.Placed(box, page, box.Sku);
        return paint.Set == "Kimera Kolors Expansion Set 2" ? paint with { ProductCode = OnePigment().Match(line) is { Success: true } one ? one.Groups[1].Value : null } : paint;
    }

    [GeneratedRegex(@"^P[A-Z]+[0-9]+(?:[:.][0-9])?(?:, P[A-Z]+[0-9]+(?:[:.][0-9])?)* – | – Series [0-9]\b.*\z", RegexOptions.CultureInvariant)] private static partial Regex Pigments();
    [GeneratedRegex("^(P[A-Z]+[0-9]+(?:[:.][0-9])?) – ", RegexOptions.CultureInvariant)] private static partial Regex OnePigment();
}
