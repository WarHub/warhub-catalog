using WarHub.Catalog.Core;
using static WarHub.Catalog.Paints.Tests.SmallRoster;

namespace WarHub.Catalog.Paints.Tests;

public class FormerShopPotsTests
{
    // The former shop counted its pots and its sprays so. Nothing real has these numbers.
    private const string A = "99100000001", B = "99100000002", Pot = "99189900001", LaterPot = "99189900002", Spray = "99209900001";

    private static readonly Observation[] Trade = [Row(A, "BASE: RED (12ML)"), Row(B, "LAYER: LIME SATIN VARNISH (18ML)", "22-01")];

    private static SmallRoster With(params Observation[] pages) => new() { Trade = Trade, FormerShop = pages };

    [Theory]
    [InlineData("Base: Red (12ml)", null, "https://a/red")]
    [InlineData("Red", "Paint by Type - Base", "https://a/red-12ML")]
    [InlineData("Red (Lenton)", "Citadel Paints", "https://a/red")]
    public void A_code_goes_to_the_release_that_its_page_fits(string title, string? shelf, string url)
    {
        var small = With(FormerPage(Pot, title, shelf is null ? null : [shelf], url: url));
        Assert.Equal([new() { Code = Pot }, new() { Code = A }], small.Citadel("gw:21-01/base/12ml").Skus.OrderByDescending(sku => sku.Code, StringComparer.Ordinal));
        Assert.Equal((A, 2), (small.Citadel("gw:21-01/base/12ml").ProductCode, small.Releases.Count));
    }

    [Fact]
    public void A_page_may_have_a_name_that_the_shop_gave_up()
    {
        var small = new SmallRoster { Trade = [Row(A, "BLUE"), Row(B, "BLUE")], Shop = [Page(A, "Azure"), Page(B, "Cobalt", missed: 1)], FormerShop = [FormerPage(Pot, "Cobalt")] };
        Assert.Equal(3, Assert.Single(small.Releases).Skus.Count);
    }

    [Fact]
    public void The_former_shop_never_had_a_pot_of_the_new_brand()
    {
        var small = new SmallRoster { Trade = [Row(A, "B: RED 12ML ROW X6")], FormerShop = [FormerPage(Pot, "Base: Red (12ml)")] };
        Assert.Equal(Pot, small.Citadel($"gw:{Pot}/base/12ml").ProductCode);
    }

    [Fact]
    public void Of_two_sets_with_one_name_the_page_says_which()
    {
        var small = new SmallRoster { Trade = [Row(A, "BASE: RED (12ML)"), Row(B, "LAYER: RED (12ML)", "22-02")], FormerShop = [FormerPage(Pot, "Base: Red (12ml)")] };
        Assert.Equal([2, 1], small.Releases.Select(release => release.Skus.Count));
    }

    [Fact]
    public void A_release_whose_size_nobody_knows_takes_a_page_with_a_size()
    {
        var small = new SmallRoster { Trade = [Row(A, "RED")], FormerShop = [FormerPage(Pot, "Base: Red 12ml")] };
        Assert.Equal(2, small.Citadel("gw:21-01/base").Skus.Count);
    }

    [Fact]
    public void A_code_that_the_trade_files_know_stays_where_they_have_it()
    {
        var small = new SmallRoster { Trade = [.. Trade, Row(Pot, "LAYER: LIME SATIN VARNISH (18ML)", "22-01")], FormerShop = [FormerPage(Pot, "Base: Red (12ml)")] };
        Assert.Equal([1, 2], small.Releases.Select(release => release.Skus.Count));
    }

    [Fact]
    public void An_earlier_size_is_a_release_that_the_later_one_took_the_place_of()
    {
        var small = With(FormerPage(Pot, "Citadel Red", ml: 17), FormerPage(LaterPot, "Red", ["Base"], url: "https://a/red-17ML"));
        var release = small.Citadel("gw:21-01/base/17ml");
        Assert.Equal(("Red", NameSource.Archive, Status.Discontinued, StatusBasis.Superseded, LaterPot), (release.Name, release.NameSource, release.Status, release.StatusBasis, release.ProductCode));
        Assert.Equal(new("citadel-colour", "gw:21-01/base/12ml", Succession.Resize), release.SupersededBy);
        Assert.Equal([Pot, LaterPot], release.Skus.Select(sku => sku.Code).ToList());
    }

    [Fact]
    public void A_paint_that_nothing_else_knows_has_its_code_for_a_number()
    {
        var release = With(FormerPage(Spray, "Spray: Citadel Purple Spray 400ml")).Citadel($"gw:{Spray}/spray/400ml");
        Assert.Equal(("Purple", StatusBasis.GwTrade, $"gw:{Spray}", null), (release.Name, release.StatusBasis, release.Lineage, release.SupersededBy));
        // The shelf says the set, in two ways.
        var small = With(FormerPage(Pot, "Mauve", ["Gifts", "Paint by Type - Shade"]), FormerPage(LaterPot, "Ochre", ["Dry paints"], url: "https://a/ochre"));
        Assert.Equal(["Shade", "Dry"], new[] { Pot, LaterPot }.Select(code => small.Releases.Single(paint => paint.ProductCode == code).Set).ToList());
        small = With(FormerPage(Pot, "Mauve", ["Glaze"]), FormerPage(LaterPot, "Mud", ["Texture"], url: "https://a/mud"));
        Assert.Equal(["Glaze", "Technical"], new[] { Pot, LaterPot }.Select(code => small.Releases.Single(paint => paint.ProductCode == code).Set).ToList());
    }

    [Fact]
    public void What_a_person_read_counts_like_a_page_and_its_name_comes_first()
    {
        var small = new SmallRoster
        {
            Trade = Trade, FormerShop = [FormerPage(LaterPot, "Citadel Mauv", ["Shade"])],
            OldPots = [Read("Base", 12, (Pot, "Red")), Read("Shade", null, (LaterPot, "Mauve")), Read("Foundation (discontinued)", 12, ("99-01", "Red"), ("99-02", "Grey"), (null, "Grey"), (null, "Old Rose"))],
        };
        Assert.Equal([A, Pot], small.Citadel("gw:21-01/base/12ml").Skus.Select(sku => sku.Code).Order(StringComparer.Ordinal).ToList());
        Assert.Equal("Mauve", small.Citadel($"gw:{LaterPot}/shade").Name);
        Assert.Equal([("Red", Status.Discontinued), ("Grey", Status.Discontinued)], new[] { "99-01", "99-02" }.Select(code => small.Citadel($"gw:{code}/foundation-discontinued/12ml")).Select(old => (old.Name, old.Status)).ToList());
        // A chart prints no codes, so its paint has its name for a number.
        var rose = small.Citadel("gw:old-rose/foundation-discontinued/12ml");
        Assert.Equal(("Old Rose", null, 5), (rose.Name, rose.ProductCode, small.Releases.Count(release => release.Set != "Layer")));
        Assert.Empty(rose.Skus);
    }

    [Fact]
    public void A_name_that_has_grown_is_known_by_its_beginning_when_set_and_size_are_the_same()
    {
        Assert.Equal(2, With(FormerPage(Pot, "Layer: Lime 18ml")).Citadel("gw:22-01/layer/18ml").Skus.Count);
        Assert.Single(With(FormerPage(Pot, "Layer: Lime")).Citadel("gw:22-01/layer/18ml").Skus);
        Assert.Single(With(FormerPage(Pot, "Base: Lime 18ml")).Citadel("gw:22-01/layer/18ml").Skus);
    }

    [Fact]
    public void A_page_that_fits_nothing_or_too_much_is_refused()
    {
        var small = new SmallRoster
        {
            Trade = [.. Trade, Row("99100000003", "BASE: RED (24ML)")],
            FormerShop = [FormerPage(Pot, "Unknown"), FormerPage(LaterPot, "Red"), FormerPage(Spray, "Black 400ml"), FormerPage(Spray, "Black 150ml"), FormerPage("99100000004", "Base: Dice"), FormerPage(Pot + "06", "Base: Dice")],
        };
        Assert.Equal(3, small.Releases.Count);
        Assert.Equal(
        [
            $"{Pot} Unknown: a page of the former shop fits no release",
            $"{LaterPot} Red: a page of the former shop fits citadel-colour gw:21-01/base/12ml and citadel-colour gw:21-01/base/24ml",
            $"{Spray} Black: the pages of the former shop have it as Spray and 400 ml and 150 ml",
        ], small.Refused.Where(line => line.Contains("former shop", StringComparison.Ordinal)).ToList());

        small = new() { Trade = Trade, FormerShop = [FormerPage(Pot, "Lime", ["Base"]), FormerPage(Pot, "Lime", ["Layer"], url: "https://a/lime")] };
        Assert.Contains($"{Pot} Lime: the pages of the former shop have it as Base and Layer", small.Refused, StringComparer.Ordinal);
    }

    [Fact]
    public void Two_releases_that_could_follow_an_earlier_one_are_none()
    {
        var small = new SmallRoster { Trade = [.. Trade, Row("99100000003", "BASE: RED (24ML)")], FormerShop = [FormerPage(Pot, "Base: Red 17ml")] };
        Assert.Null(small.Citadel("gw:21-01/base/17ml").SupersededBy);
    }
}
