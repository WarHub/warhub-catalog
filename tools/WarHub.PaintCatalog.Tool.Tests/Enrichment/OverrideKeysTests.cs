using WarHub.PaintCatalog.Tool.Enrichment;
using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Roster;

namespace WarHub.PaintCatalog.Tool.Tests.Enrichment;

/// <summary>
/// How a roster brand's records answer to overrides.yaml keys: by their own name and set, by any
/// name they have had, never by another record's own name and set; and the override pass built on
/// it (PaintCatalogApp.ApplyRosterOverrides), which names a release also by its archived record.
/// </summary>
public class OverrideKeysTests
{
    private static readonly (string Name, string Set)[] NoOtherNames = [];

    [Fact]
    public void Find_TheOwnExactKey_AndKeysNamingARecordByAnyOfItsNames()
    {
        var keys = new OverrideKeys(["Nurgle's Rot|Technical", "Nurgles Rot|Technical", "Abaddon Black|Base"]);

        Assert.Equal(["Abaddon Black|Base"], keys.Find("Abaddon Black", "Base", NoOtherNames));
        // Spelling aside (case, spacing, a set's "(discontinued)" suffix), a key names its record.
        Assert.Equal(["Abaddon Black|Base"], keys.Find("abaddon  black", "Base (discontinued)", NoOtherNames));
        // By a former name.
        Assert.Equal(["Nurgles Rot|Technical"], new OverrideKeys(["Nurgles Rot|Technical"]).Find("Nurgle's Rot", "Technical", [("Nurgles Rot", "Technical")]));
        // Two keys naming one record: the own exact key first, then the other.
        Assert.Equal(["Nurgle's Rot|Technical", "Nurgles Rot|Technical"], keys.Find("Nurgle's Rot", "Technical", [("Nurgles Rot", "Technical")]));
        // A name it never had names nothing.
        Assert.Empty(keys.Find("Nurgles Rot", "Contrast", NoOtherNames));
    }

    /// <summary>
    /// A key that is another record's own exact name and set stays that record's: the discontinued
    /// Nuln Oil's override never reaches the current release whose name it shares once the suffix
    /// is dropped. The record holding the release and its fresh record are one record.
    /// </summary>
    [Fact]
    public void Find_NeverTakesAKeyThatIsAnotherRecordsOwnName()
    {
        var keys = new OverrideKeys(["Nuln Oil|Shade (discontinued)"]);
        Paint release = new() { Name = "Nuln Oil", Set = "Shade", ReleaseKey = "k-nuln", Hex = "", R = 0, G = 0, B = 0 };
        PaintRecord legacy = Record("citadel-colour/nuln-oil-old", "Nuln Oil", "Shade (discontinued)", key: null);

        Func<Paint, string, bool> owned = OverrideKeys.OwnedByAnother([release], [legacy]);
        Assert.Empty(keys.Find(release.Name, release.Set, NoOtherNames, key => owned(release, key)));

        // When the discontinued record IS the release's archived record (adoption tied them), the
        // key is the release's own.
        PaintRecord holder = legacy with { ReleaseKey = "k-nuln" };
        owned = OverrideKeys.OwnedByAnother([release], [holder]);
        Assert.Equal(["Nuln Oil|Shade (discontinued)"], keys.Find(release.Name, release.Set, NoOtherNames, key => owned(release, key)));
    }

    /// <summary>
    /// The override pass of a roster brand names a release by its archived record's name and set,
    /// so a key written for the archive keeps applying after GW's spelling and set replaced them
    /// (here Hexwraith Flame, archived under Technical, a Contrast release now); a key naming
    /// nothing applies to nothing, and is not among the matched keys.
    /// </summary>
    [Fact]
    public void ApplyRosterOverrides_NamesAReleaseByItsArchivedRecord()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "citadel-colour:\n  \"Hexwraith Flame|Technical\":\n    volumeMl: 30\n  \"Gone|Base\":\n    volumeMl: 12\n");
            Paint fresh = new() { Name = "Hexwraith Flame", Set = "Contrast", ReleaseKey = "k-hex", Hex = "", R = 0, G = 0, B = 0, VolumeMl = 18, Status = "current", StatusBasis = "gw-storefront" };
            PaintRecord archived = Record("citadel-colour/hexwraith-flame", "Hexwraith Flame", "Technical", key: "k-hex");
            var roster = new PaintRoster
            {
                Brand = "Citadel Colour",
                BrandSlug = "citadel-colour",
                Releases = [new RosterRelease { ReleaseKey = "k-hex", Name = "Hexwraith Flame", NameSource = "storefront", Set = "Contrast", Status = "current", StatusBasis = "gw-storefront" }],
            };
            var keys = new PaintCatalogApp.RosterOverrideKeys(OverrideKeys.OwnedByAnother([fresh], [archived]));
            var violations = new List<string>();

            (List<Paint> paints, IReadOnlyDictionary<string, string> nameSources) = PaintCatalogApp.ApplyRosterOverrides(
                "citadel-colour", [fresh], [archived], roster, path, keys, violations);

            Assert.Empty(violations);
            Assert.Equal(30, Assert.Single(paints).VolumeMl);
            Assert.Equal(["Hexwraith Flame|Technical"], keys.Matched);
            Assert.Equal("storefront", nameSources["k-hex"]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static PaintRecord Record(string id, string name, string set, string? key) => new()
    {
        Id = id,
        Name = name,
        Category = "paint",
        Status = "current",
        Availability = "unknown",
        ReleaseKey = key,
        Details = new PaintDetails { Set = set, R = 0, G = 0, B = 0, Hex = "" },
    };
}
