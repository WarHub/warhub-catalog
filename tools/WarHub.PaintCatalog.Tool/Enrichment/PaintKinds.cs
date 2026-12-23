using WarHub.PaintCatalog.Tool.Configuration;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Enrichment;

/// <summary>
/// Sets the <c>type</c> and <c>finish</c> of every record of an archive, once it is otherwise
/// finished. Both are derived, so they are recomputed on every run from what the record ends up
/// saying: a record no source asserted this run follows the current rules like any other, and one
/// that kept its archived name (`Cryptek Armourshade Gloss`, which GW's trade files call `Cryptek
/// Armourshade`) is read by that name.
///
/// Sets <see cref="PaintRecord.Colourless"/> too, on a varnish, medium or cleaner without a colour.
/// The role says the paint has none, so a new varnish from a maker's shop needs no declaration. One
/// that does carry a colour is a contradiction and stays one: <see cref="RoleInvariant"/> refuses it.
/// </summary>
public static class PaintKinds
{
    public static BrandArchive Apply(BrandArchive archive, IReadOnlyDictionary<string, HarvestApplier.BrandHarvest> harvests)
    {
        HarvestApplier.StatedKinds stated = HarvestApplier.StatedKindsOf(archive.BrandSlug, archive.Paints, harvests);
        return archive with { Paints = [.. archive.Paints.Select(p => Apply(p, archive.BrandSlug, stated))] };
    }

    /// <summary>The ranges of an archive that <see cref="RangeTypes"/> does not name, each with the type guessed from its words.</summary>
    public static IEnumerable<string> UnnamedRanges(BrandArchive archive) => archive.Paints
        .Select(p => RangeTypes.Clean(p.Details.Set))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Where(range => RangeTypes.Lookup(archive.BrandSlug, range) is null)
        .Order(StringComparer.Ordinal)
        .Select(range => $"{archive.BrandSlug}: range '{range}' has no type in RangeTypes; published as {RangeTypes.Guess(range)}");

    private static PaintRecord Apply(PaintRecord record, string brandSlug, HarvestApplier.StatedKinds stated)
    {
        PaintDetails details = record.Details;
        string role = record.Role ?? RoleClassifier.Classify(brandSlug, details.Set, record.Name, record.ProductCode);
        (string? type, bool? metallic, string? finish) = stated.Of(record);
        bool isMetallic = FinishClassifier.IsMetallic(brandSlug, details.Set, record.Name, role, metallic, details.ColourFamily);
        bool colourless = RoleClassifier.ColourlessRoles.Contains(role) && string.IsNullOrWhiteSpace(details.Hex);
        return record with
        {
            Colourless = colourless ? true : record.Colourless,
            Details = details with
            {
                Type = PaintTypeClassifier.Classify(brandSlug, details.Set, record.Name, role, type, isMetallic),
                Finish = finish ?? FinishClassifier.Classify(brandSlug, details.Set, record.Name, isMetallic),
            },
        };
    }
}
