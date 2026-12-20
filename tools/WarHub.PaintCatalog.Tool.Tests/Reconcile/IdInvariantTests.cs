using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;

namespace WarHub.PaintCatalog.Tool.Tests.Reconcile;

public class IdInvariantTests
{
    private static PaintRecord R(string name, string? id, string set = "Base", string? code = "C1") => new()
    {
        Name = name, Id = id, Category = "paint", Status = "current", Availability = "unknown",
        Role = "colour", ProductCode = code,
        Details = new PaintDetails { Set = set, R = 0, G = 0, B = 0, Hex = "#000000" },
    };

    [Fact]
    public void AConsistentBrandHasNoViolations()
    {
        Assert.Empty(IdInvariant.Violations("citadel-colour",
        [
            R("Abaddon Black", "citadel-colour/abaddon-black-base"),
            R("Abaddon Black", "citadel-colour/abaddon-black-air", set: "Air"),
            R("Mephiston Red", "citadel-colour/mephiston-red"),
        ], ["citadel-colour/retracted-long-ago"]));
    }

    [Fact]
    public void AMissingMalformedOrForeignIdIsAViolation()
    {
        IReadOnlyList<string> violations = IdInvariant.Violations("citadel-colour",
        [
            R("Abaddon Black", null),
            R("Mephiston Red", "citadel-colour/Mephiston-Red", code: null),
            R("Ghost Ash", "vallejo/ghost-ash"),
        ]);

        Assert.Equal(3, violations.Count);
        Assert.Equal("citadel-colour: 'Abaddon Black' [Base] C1: no stored id", violations[0]);
        Assert.Contains("'Mephiston Red' [Base]: id 'citadel-colour/Mephiston-Red' does not match", violations[1]);
        Assert.Contains("is not prefixed by its brand slug 'citadel-colour/'", violations[2]);
    }

    [Fact]
    public void AnIdWithATrailingNewlineIsAViolation()
    {
        // What a hand-written `id: >` block scalar loads as. .NET's `$` matches before a final
        // newline, so a check run on the published pattern string let this through.
        string violation = Assert.Single(IdInvariant.Violations("citadel-colour",
            [R("Abaddon Black", "citadel-colour/abaddon-black\n")]));

        Assert.Contains("does not match", violation);
    }

    [Fact]
    public void AnIdHeldTwiceOrRetiredIsAViolation()
    {
        IReadOnlyList<string> violations = IdInvariant.Violations("citadel-colour",
        [
            R("Abaddon Black", "citadel-colour/abaddon-black"),
            R("Abaddon Black", "citadel-colour/abaddon-black", set: "Air"),
            R("Hexwraith Flame", "citadel-colour/hexwraith-flame"),
        ], ["citadel-colour/hexwraith-flame"]);

        Assert.Equal(2, violations.Count);
        Assert.Contains("'Hexwraith Flame' [Base] C1: id 'citadel-colour/hexwraith-flame' is retired", violations[0]);
        Assert.Equal("citadel-colour: id 'citadel-colour/abaddon-black' is held by 2 records", violations[1]);
    }
}
