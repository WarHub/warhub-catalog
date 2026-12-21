using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;

namespace WarHub.PaintCatalog.Tool.Tests.Reconcile;

public class BarcodeConservationTests
{
    private static PaintRecord Rec(string name, string? ean, params string[] extra) => new()
    {
        Name = name,
        Id = $"x/{name.ToLowerInvariant().Replace(' ', '-')}",
        Category = "paint",
        Status = "current",
        Availability = "unknown",
        Ean = ean,
        AdditionalEans = extra.Length == 0 ? null : [.. extra],
        Details = new PaintDetails { Set = "Base", R = 0, G = 0, B = 0, Hex = "" },
    };

    private static BrandArchive Archive(string slug, params PaintRecord[] paints) =>
        new() { Brand = slug, BrandSlug = slug, Paints = [.. paints] };

    /// <summary>
    /// The relabel moves Abaddon Black's ROW and JUC barcodes from the Citadel record to the
    /// Warhammer one: every barcode the Citadel record held is still held, so nothing is lost.
    /// </summary>
    [Fact]
    public void ABarcodeThatMovedToAnotherBrandsRecord_IsConserved()
    {
        var loaded = new Dictionary<string, IReadOnlyList<PaintRecord>>
        {
            ["citadel-colour"] = [Rec("Abaddon Black", "5011921026814", "5011921100011", "5011921200018")],
        };

        Assert.Empty(BarcodeConservation.Violations(loaded,
        [
            Archive("citadel-colour", Rec("Abaddon Black", "5011921026814")),
            Archive("warhammer-colour", Rec("Abaddon Black", "5011921100011", "5011921200018")),
        ]));
    }

    [Fact]
    public void ABarcodeNoRecordHoldsAfterTheRun_IsAViolation()
    {
        var loaded = new Dictionary<string, IReadOnlyList<PaintRecord>>
        {
            ["citadel-colour"] = [Rec("Abaddon Black", "5011921026814", "5011921200018")],
        };

        IReadOnlyList<string> violations = BarcodeConservation.Violations(loaded,
        [
            Archive("citadel-colour", Rec("Abaddon Black", "5011921026814")),
            Archive("warhammer-colour", Rec("Abaddon Black", "5011921100011")),
        ]);

        Assert.Equal("citadel-colour: barcode 5011921200018, held by 'Abaddon Black' [Base] (x/abaddon-black) when the run loaded it, "
            + "is held by no record after it; a barcode may move to another record, never leave the archive", Assert.Single(violations));
    }
}
