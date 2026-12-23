using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;

namespace WarHub.PaintCatalog.Tool.Tests.Reconcile;

public class KeptColoursTests
{
    private static readonly PaintRecordAdapter Adapter = new();

    private static PaintRecord P(string? code, string hex, string name = "Ivory", bool? colourless = null) => new()
    {
        Name = name,
        Category = "paint",
        Status = "current",
        Availability = "unknown",
        ProductCode = code,
        Colourless = colourless,
        Details = new PaintDetails { Set = "Base", R = hex == "" ? 0 : 1, G = 0, B = 0, Hex = hex, HexBasis = hex == "" ? null : "chart", Type = "Standard" },
    };

    private static List<PaintRecord> Fill(
        PaintRecord[] archived, PaintRecord[] fresh, Dictionary<string, string>? stated = null) =>
        KeptColours.Fill(archived, fresh, Adapter, stated ?? []);

    [Theory]
    [InlineData("C-1")]
    [InlineData(null)]
    public void A_paint_listed_without_a_colour_keeps_the_archived_one(string? archivedCode)
    {
        PaintDetails details = Assert.Single(Fill([P(archivedCode, "#010000")], [P("C-1", "")])).Details;
        Assert.Equal(("#010000", 1, "chart"), (details.Hex, details.R, details.HexBasis));
    }

    [Fact]
    public void The_record_with_its_own_code_is_taken_first()
        => Assert.Equal("#010000", Fill([P(null, "#020000"), P("C-1", "#010000")], [P("C-1", "")])[0].Details.Hex);

    [Fact]
    public void A_colour_that_may_be_another_paints_is_not_taken()
    {
        Assert.Equal("", Fill([P("C-2", "#010000"), P("C-1", "#010000", name: "Ebony")], [P("C-1", "")])[0].Details.Hex);
        Assert.Equal("", Fill([P(null, "#010000"), P(null, "#020000")], [P("C-1", "")])[0].Details.Hex);
        // The uncoded record is the uncoded paint's, which the source still lists.
        Assert.Equal("", Fill([P(null, "#010000")], [P(null, "#010000"), P("C-1", "")])[1].Details.Hex);
    }

    [Fact]
    public void A_paint_with_nothing_to_keep_is_left_as_it_is()
    {
        PaintRecord[] fresh = [P("C-1", "", colourless: true), P("C-2", "", name: "Ebony"), P("C-3", "#030000", name: "Onyx")];
        Assert.Equal(fresh, Fill([P("C-1", "#010000"), P("C-2", "", name: "Ebony"), P(null, "#020000", name: "Ebony"), P("C-3", "#010000", name: "Onyx")], fresh));
    }

    [Fact]
    public void A_renamed_paint_keeps_the_colour_its_alias_names()
    {
        PaintRecord[] archived = [P(null, "#010000", name: "Ivorie")];
        Assert.Equal("#010000", Fill(archived, [P("C-1", "")], new() { ["base|ivory|c-1|#010000"] = "base|ivorie||#010000" })[0].Details.Hex);
        // An alias to another colour is not about this one, and one without a colour names no record.
        Assert.Equal("", Fill(archived, [P("C-1", "")], new() { ["base|ivory|c-1|#020000"] = "base|ivorie||#010000" })[0].Details.Hex);
        Assert.Equal("", Fill(archived, [P("C-1", "")], new() { ["base|ivory|c-1|"] = "base|ivorie||#010000" })[0].Details.Hex);
    }
}
