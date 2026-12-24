using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;

namespace WarHub.PaintCatalog.Tool.Tests.Reconcile;

public class GainedIdentitiesTests
{
    private static readonly PaintRecordAdapter Adapter = new();

    private static PaintRecord P(string? code, string hex, string name = "Ivory") => new()
    {
        Name = name,
        Category = "paint",
        Status = "current",
        Availability = "unknown",
        ProductCode = code,
        Details = new PaintDetails { Set = "Base", R = 0, G = 0, B = 0, Hex = hex, Type = "Standard" },
    };

    private static string? OldKeyOf(PaintRecord fresh, PaintRecord[] archived, Dictionary<string, string>? stated = null) =>
        GainedIdentities.Aliases(archived, [fresh], Adapter, stated ?? []).GetValueOrDefault(Adapter.IdentityKey(fresh));

    [Theory]
    [InlineData("C-1", "")]
    [InlineData(null, "#FFFFF0")]
    [InlineData(null, "")]
    public void A_paint_that_gained_a_code_or_a_hex_is_the_one_archived_without_it(string? code, string hex)
        => Assert.Equal(Adapter.IdentityKey(P(code, hex)), OldKeyOf(P("C-1", "#FFFFF0"), [P(code, hex)]));

    [Fact]
    public void The_record_that_lacks_least_is_taken()
        => Assert.Equal("base|ivory|c-1|", OldKeyOf(P("C-1", "#FFFFF0"), [P(null, ""), P(null, "#FFFFF0"), P("C-1", "")]));

    [Fact]
    public void A_paint_that_differs_in_what_it_states_is_another_paint()
        => Assert.Null(OldKeyOf(P("C-1", "#FFFFF0"), [P("C-2", "#FFFFF0"), P(null, "#000000"), P("C-1", "", name: "Ebony")]));

    [Fact]
    public void A_stated_alias_wins_until_its_rename_is_done()
    {
        var stated = new Dictionary<string, string> { ["base|ivory|c-1|#fffff0"] = "base|ivorie||#fffff0" };
        Assert.Equal("base|ivorie||#fffff0", OldKeyOf(P("C-1", "#FFFFF0"), [P(null, "#FFFFF0", name: "Ivorie"), P("C-1", "")], stated));
        Assert.Equal("base|ivory||#fffff0", OldKeyOf(P("C-1", "#FFFFF0"), [P(null, "#FFFFF0")], stated));
    }
}
