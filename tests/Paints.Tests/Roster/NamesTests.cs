using WarHub.Catalog.Core;
using static WarHub.Catalog.Paints.Tests.SmallRoster;

namespace WarHub.Catalog.Paints.Tests;

public class NamesTests
{
    private const string A = "99100000001", B = "99100000002", C = "99100000003";

    [Theory]
    [InlineData("C: GARAGHAK'S SEWER 18ML ROW X6", "Garaghak's Sewer")]
    [InlineData("T: BLOOD FOR THE BLOOD GOD (12ML) 6-PACK", "Blood for the Blood God")]
    [InlineData("CONTRAST: GORE-GRUNTA FUR (18ML) (6 PCK)", "Gore-grunta Fur")]
    [InlineData("MECH.STANDARD GREY SPRAY (UK/ROW) (6-PK)", "Mech.Standard Grey")]
    [InlineData("AIR:\u00a0XV-88 (24ML) (6-PACK)", "XV-88")]
    [InlineData("BASE: THE FANG (12ML)", "The Fang")]
    [InlineData("BASE: OIL AND DUST OF MARS (12ML)", "Oil and Dust of Mars")]
    [InlineData("PURITY SEAL SPRAY: GLOBAL", "Purity Seal")]
    [InlineData("BASE: (12ML)", "gw:21-01/base/12ml")]
    [InlineData("CITADEL MUNITORUM VARNISH SPRAY PAINT (GLOBAL) (X6)", "Munitorum Varnish")]
    public void A_name_is_what_a_trade_text_leaves(string text, string name)
    {
        var release = Assert.Single(new SmallRoster { Trade = [Row(A, text)] }.Releases);
        Assert.Equal((name, NameSource.Trade), (release.Name, release.NameSource));
    }

    [Fact]
    public void The_main_code_names_a_release_and_the_text_of_a_change_only_when_no_other_does()
    {
        Assert.Equal("Newer", Name(new() { Register = [Inserted("2021-01-01", A, "OLD (12ML)"), Inserted("2022-01-01", B, "NEW (12ML)"), Deleted("2022-02-01", B, "NEWER (12ML)"), Recoded("2022-03-01", A, B, "EITHER (12ML)")] }));
        Assert.Equal("Older", Name(new() { Register = [Inserted("2021-01-01", A, "OLD (12ML)"), Inserted("2022-01-01", B, "NEW (12ML)"), Deleted("2023-01-01", A, "OLDER (12ML)")] }));
        Assert.Equal("New", Name(new() { Register = [Inserted("2021-01-01", A, "OLD (12ML)"), Inserted("2022-01-01", B, "NEW (12ML)"), Inserted("2023-01-01", C, "(12ML)")] }));
        Assert.Equal("Back", Name(new() { Register = [Deleted("2021-01-01", A, "OLD (12ML)"), Inserted("2022-01-01", A, "BACK (12ML)")] }));
        Assert.Equal("Azure", Name(new() { Register = [Inserted("2022-01-01", A, "BLUE (12ML)"), Inserted("2022-01-01", A, "AZURE (12ML)")] }));
        Assert.Equal("Listed", Name(new() { Trade = [Row(B, "LISTED (12ML)")], Register = [Inserted("2022-01-01", B, "NEW (12ML)")] }));
        Assert.Equal("Old", Name(new() { Trade = [Row(A, "OLD")], Register = [Recoded("2022-01-01", B, A, "(12ML)"), Deleted("2023-01-01", B, "(12ML)")] }));

        static string Name(SmallRoster small) => Assert.Single(small.Releases).Name;
    }

    [Fact]
    public void The_shop_names_the_release_it_sells_and_through_it_the_others_of_the_paint()
    {
        var small = new SmallRoster
        {
            Trade = [Row(A, "TECHNICAL: MUD (24ML)", "27-01"), Row(B, "TE: MUD 24ML ROW X6", "27-01"), Row(C, "TE: MUD 24ML ROW X6", "27-01")],
            Shop = [Page(B, "Technical Texture: Old Mud", "Technical", missed: 1), Page(C, "Technical Texture: Mire", "Technical")],
        };
        Assert.Equal(["Mire Storefront", "Mire Storefront"], small.Releases.Select(release => $"{release.Name} {release.NameSource}").ToList());
        Assert.Equal(["", "Old Mud"], small.Releases.Select(release => string.Join(' ', release.FormerNames)).ToList());
        // Of two pages that are as sure as each other it is that of the lower code.
        var both = new SmallRoster { Trade = [Row(A, "MUD", "27-01"), Row(B, "MUD", "27-01")], Shop = [Page(B, "Mire", "Technical", image: "b"), Page(A, "Mud", "Technical", image: "a")] };
        Assert.Equal(("Mud", "a", "Mire"), (both.Releases[0].Name, both.Releases[0].ImageUrl, Assert.Single(both.Releases[0].FormerNames)));
    }

    [Fact]
    public void A_release_that_the_shop_lacks_is_named_like_the_newest_that_it_has()
    {
        Observation[] trade = [Row(A, "RED (12ML)"), Row(B, "RED (18ML)", releaseDate: "2021-01-01"), Row(C, "RED (24ML)", releaseDate: "2022-01-01")];
        Assert.Equal(["Red Soil", "Red Earth", "Red Soil"], Names(Page(B, "Red Earth"), Page(C, "Red Soil")));
        Assert.Equal(["Red Earth", "Red Earth", "Red Soil"], Names(Page(B, "Red Earth"), Page(C, "Red Soil", missed: 1)));

        List<string> Names(params Observation[] pages) => [.. new SmallRoster { Trade = trade, Shop = pages }.Releases.Select(release => release.Name)];
    }

    [Fact]
    public void A_paint_has_the_colour_that_its_pages_agree_on_and_a_page_shows_only_its_own_pot()
    {
        Observation[] trade = [Row(A, "RED (12ML)"), Row(B, "RED (18ML)"), Row(C, "RED (24ML)")];
        Assert.Equal(["Red  Deep 1", "Red x Deep 2", "Red  Deep 1"], Colours(Page(A, "Red", tone: ("Deep", 1)), Page(B, "Red", tone: ("Deep", 2), image: "x"), Page(C, "Red", family: null, tone: ("Deep", 1))));
        Assert.Equal(["Red x Deep 1", "Red  Deep 1", "Red  Deep 1"], Colours(Page(A, "Red", tone: ("Deep", 1), image: "x")));
        Assert.Equal(["Red  ", "Blue  ", "  "], Colours(Page(A, "Red"), Page(B, "Red", family: "Blue")));
        Assert.Equal(["none  ", "none  ", "none  "], Colours(Page(A, "Medium", family: null)));
        Assert.Equal(["  ", "  ", "  "], Colours()); // no page says nothing

        List<string> Colours(params Observation[] pages) => [.. new SmallRoster { Trade = trade, Shop = pages }.Releases
            .Select(release => $"{(release.Colourless == true ? "none" : release.ColourFamily)} {release.ImageUrl} {release.ColourGroup}{(release.Tone is { } tone ? $" {tone}" : "")}")];
    }
}
