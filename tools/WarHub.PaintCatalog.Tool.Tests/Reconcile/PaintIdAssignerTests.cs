using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;

namespace WarHub.PaintCatalog.Tool.Tests.Reconcile;

public class PaintIdAssignerTests
{
    private static PaintRecord R(string name, string set = "Base", string? id = null, string hex = "#000000") => new()
    {
        Name = name, Id = id, Category = "paint", Status = "current", Availability = "unknown",
        Role = "colour",
        Details = new PaintDetails { Set = set, R = 0, G = 0, B = 0, Hex = hex },
    };

    [Fact]
    public void AnUnseededArchiveGetsThePublishersIds_InPlace()
    {
        List<PaintRecord> seeded = PaintIdAssigner.AssignMissing("citadel-colour",
            [R("Hexwraith Flame", "Technical"), R("Mephiston Red"), R("Hexwraith Flame", "Contrast", hex: "")], null);

        Assert.Equal(
            ["citadel-colour/hexwraith-flame-technical", "citadel-colour/mephiston-red", "citadel-colour/hexwraith-flame-contrast"],
            seeded.Select(r => r.Id));
        Assert.Equal(["Hexwraith Flame", "Mephiston Red", "Hexwraith Flame"], seeded.Select(r => r.Name));   // order kept
    }

    [Fact]
    public void StoredIdsAreNeverTouched_AndOnlyTheNewcomerIsMinted()
    {
        List<PaintRecord> result = PaintIdAssigner.AssignMissing("citadel-colour",
            [R("Baal Red", "Shade", id: "citadel-colour/baal-red"), R("Baal Red", "Contrast")],
            ["citadel-colour/baal-red-contrast"]);

        Assert.Equal("citadel-colour/baal-red", result[0].Id);
        // The newcomer's set-qualified id is retired, so it escalates to its (missing) code.
        Assert.Equal("citadel-colour/baal-red-contrast-unknown", result[1].Id);
    }

    [Fact]
    public void Retire_KeepsWhatWasRetired_AndAddsEveryIdThatLeft()
    {
        PaintRecord kept = R("Mephiston Red", id: "c/mephiston-red");
        PaintRecord gone = R("Ghost Ash", id: "c/ghost-ash");

        Assert.Equal(["c/abaddon-black", "c/ghost-ash"],
            PaintIdAssigner.Retire(["c/abaddon-black"], [kept, gone], [kept]));
        // A record that left without ever having an id retires nothing; nothing left -> null.
        Assert.Null(PaintIdAssigner.Retire(null, [kept, R("Never Seeded")], [kept]));
        // A renamed record keeps its id, so it is not retired.
        Assert.Null(PaintIdAssigner.Retire(null, [gone], [gone with { Name = "Ghost Ash Renamed" }]));
    }
}
