using WarHub.PaintCatalog.Tool.Enrichment;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Reconcile;

/// <summary>
/// Converts between the archival <see cref="PaintRecord"/> and the flat working <see cref="Paint"/>.
///
/// LOSSLESS IN BOTH DIRECTIONS, for every field (PaintRecordMapperTests checks it by reflection,
/// so a field added to one shape and not the other fails a test instead of being erased).
/// OverrideApplier.ApplyToArchived maps every unseen and archive-only record to the working shape
/// and back on every run; the equivalence pass reads the archive through <see cref="ToPaint"/>.
///
/// The working shape keeps one field of its own: <see cref="Paint.IsDiscontinued"/>, the only
/// status a source or an override states. <see cref="ToPaint"/> derives it from the record's
/// status, and <see cref="ToRecord"/> keeps the carried status while the two agree; see there.
/// </summary>
public static class PaintRecordMapper
{
    /// <summary>The statuses <see cref="Paint.IsDiscontinued"/> reads as "not on sale".</summary>
    public static bool CountsAsDiscontinued(string? status) =>
        status is "discontinued" or "suspected-discontinued";

    public static Paint ToPaint(PaintRecord r) => new()
    {
        Name = r.Name,
        Id = r.Id,
        Category = r.Category,
        Status = r.Status,
        StatusBasis = r.StatusBasis,
        StatusDate = r.StatusDate,
        Availability = r.Availability,
        FirstSeen = r.FirstSeen,
        Introduced = r.Introduced,
        ReleaseKey = r.ReleaseKey,
        Lineage = r.Lineage,
        FormerNames = Copy(r.FormerNames),
        FormerIds = Copy(r.FormerIds),
        Skus = Copy(r.Skus),
        Set = r.Details.Set,
        R = r.Details.R,
        G = r.Details.G,
        B = r.Details.B,
        Hex = r.Details.Hex,
        HexBasis = r.Details.HexBasis,
        Gradient = r.Details.Gradient,
        ColourFamily = r.Details.ColourFamily,
        ColourGroup = r.Details.ColourGroup,
        Tone = r.Details.Tone,
        ProductCode = r.ProductCode,
        Ean = r.Ean,
        AdditionalEans = Copy(r.AdditionalEans),
        ImageUrl = r.ImageUrl,
        PriceGbp = r.PriceGbp,
        PriceUsd = r.PriceUsd,
        PriceEur = r.PriceEur,
        PriceCad = r.PriceCad,
        VolumeMl = r.Details.VolumeMl,
        WeightG = r.Details.WeightG,
        Packaging = r.Details.Container,
        Type = r.Details.Type,
        Finish = r.Details.Finish,
        Supersedes = Copy(r.Supersedes),
        SupersededBy = r.SupersededBy,
        SoldSeparately = r.SoldSeparately,
        Colourless = r.Colourless,
        Role = r.Role,
        IsDiscontinued = CountsAsDiscontinued(r.Status),
    };

    /// <summary>
    /// The archival record. Status and availability: a fresh paint carries none, so both derive
    /// from <see cref="Paint.IsDiscontinued"/> (<c>discontinued</c>/<c>out_of_stock</c> or
    /// <c>current</c>/<c>unknown</c>), unless its harvest states the status; nobody knows whether a
    /// <c>suspected-discontinued</c> paint can still be bought. An archived paint carries both, and they are kept while the
    /// flag still agrees with the status; when it does not, an override flipped the flag, and the
    /// flag wins exactly as it does on the fresh path. The status's basis and date describe the
    /// status they came with, so a flip replaces them too: a record that had a basis (a roster
    /// record) gets <c>override</c> and loses the date, and one that had none keeps none.
    /// <c>firstSeen</c> is carried; the reconciler stamps it on an insert, so a fresh paint's null
    /// stays null.
    /// </summary>
    public static PaintRecord ToRecord(Paint p)
    {
        bool carried = p.Status is not null && CountsAsDiscontinued(p.Status) == p.IsDiscontinued;
        bool flipped = p.Status is not null && !carried;
        return new PaintRecord
        {
            Name = p.Name,
            Id = p.Id,
            Category = p.Category,
            Status = carried ? p.Status! : p.IsDiscontinued ? "discontinued" : "current",
            StatusBasis = flipped && p.StatusBasis is not null ? "override" : p.StatusBasis,
            StatusDate = flipped ? null : p.StatusDate,
            Availability = carried && p.Availability is not null
                ? p.Availability
                : p.IsDiscontinued && !(carried && p.Status == "suspected-discontinued") ? "out_of_stock" : "unknown",
            SoldSeparately = p.SoldSeparately,
            Colourless = p.Colourless,
            Role = p.Role,
            FirstSeen = p.FirstSeen,
            Introduced = p.Introduced,
            ReleaseKey = p.ReleaseKey,
            Lineage = p.Lineage,
            FormerNames = Copy(p.FormerNames),
            FormerIds = Copy(p.FormerIds),
            ProductCode = p.ProductCode,
            Ean = BarcodeSet.Canonical(p.Ean),
            AdditionalEans = BarcodeSet.Union(p.Ean, p.AdditionalEans),
            Skus = Copy(p.Skus),
            ImageUrl = p.ImageUrl,
            PriceGbp = p.PriceGbp,
            PriceUsd = p.PriceUsd,
            PriceEur = p.PriceEur,
            PriceCad = p.PriceCad,
            Supersedes = Copy(p.Supersedes),
            SupersededBy = p.SupersededBy,
            Details = new PaintDetails
            {
                Set = p.Set,
                R = p.R,
                G = p.G,
                B = p.B,
                Hex = p.Hex,
                HexBasis = p.HexBasis,
                Gradient = p.Gradient,
                ColourFamily = p.ColourFamily,
                ColourGroup = p.ColourGroup,
                Tone = p.Tone,
                VolumeMl = p.VolumeMl,
                WeightG = p.WeightG,
                Container = p.Packaging,
                Type = p.Type,
                Finish = p.Finish,
            },
        };
    }

    // Lists are copied so the two shapes never share one, and an empty list becomes null: the
    // archive's rule is "never empty", so the key is omitted rather than written as [].
    private static List<T>? Copy<T>(List<T>? list) => list is { Count: > 0 } ? [.. list] : null;
}
