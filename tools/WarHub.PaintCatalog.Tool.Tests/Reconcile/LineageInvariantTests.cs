using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;

namespace WarHub.PaintCatalog.Tool.Tests.Reconcile;

public class LineageInvariantTests
{
    private static PaintRecord R(
        string name, string set, string? id, string? supersededBy = null, List<string>? supersedes = null) => new()
    {
        Name = name, Id = id, Category = "paint", Status = "current", Availability = "unknown",
        Role = "colour", SupersededBy = supersededBy, Supersedes = supersedes,
        Details = new PaintDetails { Set = set, R = 0, G = 0, B = 0, Hex = "#000000" },
    };

    private static BrandArchive Brand(string slug, params PaintRecord[] paints) =>
        new() { Brand = slug, BrandSlug = slug, Paints = [.. paints] };

    [Fact]
    public void ASameBrandPairStoredAsIds_HasNoViolations()
    {
        Assert.Empty(LineageInvariant.Violations(
        [
            Brand("citadel-colour",
                R("Hexwraith Flame", "Technical", "citadel-colour/hexwraith-flame-technical", supersededBy: "citadel-colour/hexwraith-flame-contrast"),
                R("Hexwraith Flame", "Contrast", "citadel-colour/hexwraith-flame-contrast", supersedes: ["citadel-colour/hexwraith-flame-technical"])),
        ]));
    }

    [Fact]
    public void APairStoredByNameAndSet_IsAViolationBothWays()
    {
        // The {Name}|{Set} an overrides.yaml declaration may use, which LineageLinker resolves; an
        // archive holds ids only.
        Assert.Equal(
        [
            "citadel-colour: 'Hexwraith Flame' [Technical]: lineage id 'Hexwraith Flame|Contrast' names no paint",
            "citadel-colour: 'Hexwraith Flame' [Contrast]: lineage id 'Hexwraith Flame|Technical' names no paint",
        ],
        LineageInvariant.Violations(
        [
            Brand("citadel-colour",
                R("Hexwraith Flame", "Technical", "citadel-colour/hexwraith-flame-technical", supersededBy: "Hexwraith Flame|Contrast"),
                R("Hexwraith Flame", "Contrast", "citadel-colour/hexwraith-flame-contrast", supersedes: ["Hexwraith Flame|Technical"])),
        ]));
    }

    [Fact]
    public void APredecessorWhoseFreshSuccessorLostTheBackLink_IsAViolation()
    {
        // A full, clean run after the Technical row left the upstream file: the unseen predecessor
        // keeps supersededBy, the fresh successor's supersedes is gone (measured 2026-12-20).
        string violation = Assert.Single(LineageInvariant.Violations(
        [
            Brand("citadel-colour",
                R("Hexwraith Flame", "Technical", "citadel-colour/hexwraith-flame-technical", supersededBy: "citadel-colour/hexwraith-flame-contrast"),
                R("Hexwraith Flame", "Contrast", "citadel-colour/hexwraith-flame-contrast")),
        ]));

        Assert.Equal(
            "citadel-colour: 'Hexwraith Flame' [Technical]: superseded by 'citadel-colour/hexwraith-flame-contrast', "
            + "which does not list 'citadel-colour/hexwraith-flame-technical' in its supersedes",
            violation);
    }

    [Fact]
    public void ALinkIntoAnotherBrandResolvesOnlyWhenThatBrandIsPassed()
    {
        BrandArchive citadel = Brand("citadel-colour",
            R("Hexwraith Flame", "Contrast", "citadel-colour/hexwraith-flame-contrast", supersededBy: "warhammer-colour/hexwraith-flame"));
        BrandArchive warhammer = Brand("warhammer-colour",
            R("Hexwraith Flame", "Contrast", "warhammer-colour/hexwraith-flame", supersedes: ["citadel-colour/hexwraith-flame-contrast"]));

        Assert.Empty(LineageInvariant.Violations([citadel, warhammer]));
        Assert.Equal(
            "citadel-colour: 'Hexwraith Flame' [Contrast]: lineage id 'warhammer-colour/hexwraith-flame' names no paint",
            Assert.Single(LineageInvariant.Violations([citadel])));
    }

    [Fact]
    public void ARecordWithoutAUsableId_IsLeftToTheIdInvariant()
    {
        // No id, a foreign prefix, a repeat: IdInvariant reports each. Here they are simply not
        // subjects, so their links are not judged and nothing throws.
        Assert.Empty(LineageInvariant.Violations(
        [
            Brand("citadel-colour",
                R("Ghost Ash", "Technical", null, supersededBy: "citadel-colour/nothing"),
                R("Abaddon Black", "Base", "vallejo/abaddon-black", supersededBy: "citadel-colour/nothing"),
                R("Mephiston Red", "Base", "citadel-colour/mephiston-red"),
                R("Mephiston Red", "Air", "citadel-colour/mephiston-red", supersededBy: "citadel-colour/nothing")),
        ]));
    }
}
