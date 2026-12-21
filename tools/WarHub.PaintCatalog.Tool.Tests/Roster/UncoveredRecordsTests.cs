using WarHub.PaintCatalog.Tool.Enrichment;
using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Roster;

namespace WarHub.PaintCatalog.Tool.Tests.Roster;

/// <summary>
/// A roster brand's records that no release covers: listed every run, and given the status the
/// roster's storefront evidence implies (rule 4: not listed, so suspected discontinued) unless they
/// are discontinued already or overrides.yaml states their status.
/// </summary>
public class UncoveredRecordsTests
{
    private static readonly OverrideKeys NoneDeclared = new([]);

    private static PaintRecord Rec(string id, string status, string? basis = null, string? key = null, string name = "Waywatcher Green",
        List<string>? formerNames = null) => new()
    {
        Id = id,
        Name = name,
        FormerNames = formerNames,
        Category = "paint",
        Status = status,
        StatusBasis = basis,
        Availability = status == "discontinued" ? "out_of_stock" : "in_stock",
        ReleaseKey = key,
        Details = new PaintDetails { Set = "Glaze", R = 0, G = 0, B = 0, Hex = "" },
    };

    private static PaintRoster Roster(string basis) => new()
    {
        Brand = "Citadel Colour",
        BrandSlug = "citadel-colour",
        Releases = [new RosterRelease { ReleaseKey = "k", Name = "Abaddon Black", NameSource = "storefront", Set = "Base", Status = "current", StatusBasis = basis }],
    };

    [Theory]
    [InlineData("current")]
    [InlineData("upcoming")]
    public void Apply_AnUncoveredRecordOnSale_IsSuspectedDiscontinued_WhenTheStorefrontEvidenceDoesNotListIt(string status)
    {
        UncoveredResult result = UncoveredRecords.Apply("citadel-colour", [Rec("citadel-colour/x", status)], Roster("gw-storefront"), NoneDeclared);

        PaintRecord r = Assert.Single(result.Records);
        Assert.Equal(("suspected-discontinued", "absent-from-gw-storefront", null, "unknown"), (r.Status, r.StatusBasis, r.StatusDate, r.Availability));
        Assert.Same(r, Assert.Single(result.Uncovered));
        Assert.Equal($"citadel-colour: 'Waywatcher Green' [Glaze] (citadel-colour/x) is covered by no roster release and listed by none of the "
            + $"storefront evidence the roster carries: {status} -> suspected-discontinued (absent-from-gw-storefront)",
            Assert.Single(result.Changes));
    }

    [Fact]
    public void Apply_ASuspectedRecordWithoutABasis_TakesTheStorefrontsSilenceAsIts()
    {
        UncoveredResult result = UncoveredRecords.Apply("citadel-colour",
            [Rec("citadel-colour/x", "suspected-discontinued")], Roster("absent-from-gw-storefront"), NoneDeclared);

        Assert.Equal(("suspected-discontinued", "absent-from-gw-storefront"), (result.Records[0].Status, result.Records[0].StatusBasis));
        Assert.Single(result.Changes);
    }

    /// <summary>
    /// Nothing changes for a discontinued record, a record a release covers, a record whose status
    /// overrides.yaml states (by a former name here), or any record when the roster carries no
    /// storefront evidence; every record without a release key is still listed.
    /// </summary>
    [Fact]
    public void Apply_LeavesWhatTheRuleDoesNotDecide()
    {
        PaintRecord discontinued = Rec("citadel-colour/a", "discontinued");
        PaintRecord covered = Rec("citadel-colour/b", "current", "gw-trade", key: "k");
        PaintRecord declared = Rec("citadel-colour/c", "current", name: "Guilliman Blue", formerNames: ["Guilliman Blu"]);
        PaintRecord[] records = [discontinued, covered, declared];

        UncoveredResult result = UncoveredRecords.Apply("citadel-colour", records, Roster("gw-storefront"), new OverrideKeys(["Guilliman Blu|Glaze"]));
        Assert.Equal(records, result.Records);
        Assert.Equal([discontinued, declared], result.Uncovered);
        Assert.Empty(result.Changes);

        PaintRecord onSale = Rec("citadel-colour/d", "current");
        UncoveredResult tradeOnly = UncoveredRecords.Apply("citadel-colour", [onSale], Roster("gw-trade"), NoneDeclared);
        Assert.Same(onSale, Assert.Single(tradeOnly.Records));
        Assert.Same(onSale, Assert.Single(tradeOnly.Uncovered));
        Assert.Empty(tradeOnly.Changes);
    }
}
