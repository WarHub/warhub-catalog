using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;

namespace WarHub.PaintCatalog.Tool.Tests.Reconcile;

public class MisplacedBarcodesTests
{
    private static PaintRecord Record(string name, string? ean, params string[] extra) => new()
    {
        Name = name,
        Category = "paint",
        Status = "current",
        Availability = "unknown",
        Ean = ean,
        AdditionalEans = extra.Length > 0 ? [.. extra] : null,
        Details = new PaintDetails { Set = "Gundam", Hex = "#102030", R = 16, G = 32, B = 48 },
    };

    [Fact]
    public void ABarcodeAnotherPaintIsSoldUnder_LeavesTheOneItWasFirstPublishedOn()
    {
        IReadOnlyList<PaintRecord> result = MisplacedBarcodes.Remove(
            [Record("MS White", "1", "2"), Record("MS Blue", "2", "3", "9"), Record("MS Yellow", "3")]);

        Assert.Equal(["1", "2", "3"], result.Select(r => r.Ean));
        Assert.Equal([null, "9", null], result.Select(r => r.AdditionalEans is { } e ? string.Join(",", e) : null));
    }

    /// <summary>A barcode nobody else claims is history, and two paints that both had it once keep it.</summary>
    [Fact]
    public void ABarcodeNoPaintHasAsItsOwn_Stays()
    {
        PaintRecord[] records = [Record("Old", null, "7"), Record("Older", "5", "7")];

        Assert.Equal(records, MisplacedBarcodes.Remove(records));
    }
}
