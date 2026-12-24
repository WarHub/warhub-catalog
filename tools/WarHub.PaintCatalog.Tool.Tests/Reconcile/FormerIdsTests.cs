using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;

namespace WarHub.PaintCatalog.Tool.Tests.Reconcile;

public class FormerIdsTests
{
    private static PaintRecord R(string id, List<string>? formerIds = null) => new()
    {
        Name = id, Id = id, Category = "paint", Status = "current", Availability = "unknown", FormerIds = formerIds,
        Details = new PaintDetails { Set = "Warfront", R = 0, G = 0, B = 0, Hex = "#000000" },
    };

    [Fact]
    public void ARetiredId_IsWrittenOnThePaintItLeadsTo_InOrder()
    {
        (List<PaintRecord> records, IReadOnlyList<string> violations) = FormerIds.Apply("scale75",
            [R("scale75/ocean-grey"), R("scale75/black")],
            ["scale75/a-box", "scale75/ocean-gray", "scale75/oceangrey"],
            new Dictionary<string, string?>
            {
                ["scale75/oceangrey"] = "scale75/ocean-grey",
                ["scale75/ocean-gray"] = "scale75/ocean-grey",
                ["scale75/a-box"] = null,
            });

        Assert.Empty(violations);
        Assert.Equal(["scale75/ocean-gray", "scale75/oceangrey"], records[0].FormerIds);
        Assert.Null(records[1].FormerIds);
    }

    [Fact]
    public void AnEntryTakenOutOfTheFile_LeavesTheRecord()
    {
        (List<PaintRecord> records, _) = FormerIds.Apply("scale75",
            [R("scale75/ocean-grey", ["scale75/ocean-gray"])], ["scale75/ocean-gray"], new Dictionary<string, string?>());

        Assert.Null(records[0].FormerIds);
    }

    [Fact]
    public void AnIdThatIsNotRetired_OrAPaintTheBrandDoesNotHold_IsAViolation()
    {
        (_, IReadOnlyList<string> violations) = FormerIds.Apply("scale75",
            [R("scale75/ocean-grey"), R("scale75/black")], ["scale75/ocean-gray"],
            new Dictionary<string, string?>
            {
                ["scale75/black"] = "scale75/ocean-grey",
                ["scale75/ocean-gray"] = "scale75/ocean-gery",
            });

        Assert.Equal(
        [
            "scale75: overrides.yaml formerIds 'scale75/black' is not a retired id of the brand",
            "scale75: overrides.yaml formerIds 'scale75/ocean-gray' leads to 'scale75/ocean-gery', which no paint of the brand holds",
        ], violations);
    }
}
