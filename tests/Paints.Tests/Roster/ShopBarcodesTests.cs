using WarHub.Catalog.Core;
using static WarHub.Catalog.Paints.Tests.SmallRoster;

namespace WarHub.Catalog.Paints.Tests;

public class ShopBarcodesTests
{
    private const string Old = "99100000001", New = "99100000002", Blue1 = "99100000003", Blue2 = "99100000004", Dice = "99100000005";

    /// <summary>Red in both brands, Citadel's up to barcode 20 and the other's from 40; two paints of nearly one name; and a box of dice.</summary>
    private static SmallRoster With(params Observation[] rows) => new()
    {
        Trade =
        [
            Row(Old, "BASE: BLOOD RED (12ML)", ean: Ean(20)), Row(New, "B: BLOOD RED 12ML ROW X6", ean: Ean(40)),
            Row(Blue1, "BLUE 1", "21-02"), Row(Blue2, "BLUE 2 (24ML)", "21-03"), Row(Dice, "DICE", "65-02", Ean(77)),
        ],
        OtherShops = rows,
    };

    /// <summary>Which release got the barcode of the row: "citadel-colour gw:21-01/base/12ml".</summary>
    private static string? Place(SmallRoster small) => small.Result.Rosters.SelectMany(roster => roster.Value.Releases, (roster, release) => (roster.Key, release))
        .Where(held => held.release.ShopBarcodes.Count > 0).Select(held => $"{held.Key} {held.release.ReleaseKey}").SingleOrDefault();

    [Theory]
    [InlineData("Citadel Base: Blood Red 12ml", "21-01", 10, "citadel-colour gw:21-01/base/12ml")]
    [InlineData("Blood Red", "GWS21-01", 41, "warhammer-colour gw:21-01/base/12ml")]
    [InlineData("Blood Red", "GW-21-01-12ML", 41, "warhammer-colour gw:21-01/base/12ml")]
    [InlineData("Blood Red - 21-01", "x", 41, "warhammer-colour gw:21-01/base/12ml")]
    [InlineData("Blood Red", Old, 41, "warhammer-colour gw:21-01/base/12ml")]
    [InlineData("Blood Red", Old + "06", 41, "warhammer-colour gw:21-01/base/12ml")]
    [InlineData("Bloode Red", "21-01", 41, "warhammer-colour gw:21-01/base/12ml")]
    [InlineData("Citadel Paint: Bloode Red", "21-01", 41, "warhammer-colour gw:21-01/base/12ml")]
    [InlineData("Red", "21-01", 41, "warhammer-colour gw:21-01/base/12ml")]
    [InlineData("Blood Red of Khorne", "21-01", 41, "warhammer-colour gw:21-01/base/12ml")]
    [InlineData("Blood Red 12 ml", "21-01", 41, "warhammer-colour gw:21-01/base/12ml")]
    [InlineData("Layer: Blood Red", "21-01", 41, "warhammer-colour gw:21-01/base/12ml")] // there is only one
    [InlineData("Citadel Paint", "21-01", 41, null)] // it names nothing
    [InlineData("Blood Red (24ml)", "21-01", 41, null)] // there is no such size
    [InlineData("Blood Red", "21-01", 30, null)] // it can be either brand's
    [InlineData("Blood Red", "21-01", 77, null)] // it is on the dice
    [InlineData("Brown Red", "21-01", 41, null)] // the short code is wrong
    [InlineData("Blue 1", "21-02", 50, "citadel-colour gw:21-02/base")]
    [InlineData("Blue 2", "21-02", 50, null)]
    [InlineData("Blood Red 21-01 and Blue 21-02", "x", 41, null)]
    public void A_barcode_goes_to_the_paint_of_the_short_code_in_the_brand_that_counted_so_far(string title, string sku, int ean, string? release) =>
        Assert.Equal(release, Place(With(Sold("shop", title, Ean(ean), sku))));

    [Fact]
    public void Barcodes_that_were_not_counted_up_tell_no_brand()
    {
        var small = new SmallRoster { Trade = [Row(Old, "BASE: RED (12ML)", ean: Ean(50)), Row(New, "B: RED 12ML ROW X6", ean: Ean(40))], OtherShops = [Sold("shop", "Red", Ean(10), "21-01")] };
        Assert.Null(Place(small));
        Assert.Equal([$"shop:Red Red (21-01) has the barcode {Ean(10)}: Games Workshop's barcodes do not tell whether it is the Citadel pot or the Warhammer Colour one"], small.Refused);
        // What is below a barcode of the old brand is of it, also when none of the new brand is known.
        var newer = new SmallRoster { Trade = [Row(Old, "BASE: RED (12ML)", ean: Ean(50)), Row(New, "B: RED 12ML ROW X6")], OtherShops = [Sold("shop", "Red", Ean(10), "21-01")] };
        Assert.Equal("citadel-colour gw:21-01/base/12ml", Place(newer));
    }

    [Fact]
    public void A_shop_may_still_call_a_paint_by_its_former_name()
    {
        var small = new SmallRoster
        {
            Trade = [Row(Blue1, "BLUE", "21-02"), Row(Blue2, "BLUE", "21-02")],
            Shop = [Page(Blue1, "Azure"), Page(Blue2, "Cobalt", missed: 1)],
            OtherShops = [Sold("shop", "Cobalt", Ean(50), "21-02")],
        };
        Assert.Equal("citadel-colour gw:21-02/base", Place(small));
    }

    [Fact]
    public void A_label_in_the_title_decides_between_two_sets()
    {
        SmallRoster Named(string title) => new() { Trade = [Row(Old, "BASE: RED"), Row(New, "LAYER: RED")], OtherShops = [Sold("shop", title, Ean(1), "21-01")] };
        Assert.Equal("citadel-colour gw:21-01/layer", Place(Named("Layer: Red")));
        Assert.Null(Place(Named("Red")));
    }

    [Theory]
    [InlineData("Air: Red", 24)]
    [InlineData("Air: Red 24ml", 24)]
    [InlineData("Air: Red 12ml", 12)]
    public void A_title_without_a_size_means_the_pot_that_the_trade_files_have(string title, int ml)
    {
        var small = new SmallRoster { Trade = [Row(Old, "AIR: RED (24ML)")], FormerShop = [FormerPage("99189900001", "Air: Red (12ml)")], OtherShops = [Sold("shop", title, Ean(1), "21-01")] };
        Assert.Equal((2, FormattableString.Invariant($"citadel-colour gw:21-01/air/{ml}ml")), (small.Releases.Count, Place(small)));
    }

    [Fact]
    public void The_shops_that_state_a_barcode_are_named_and_the_highest_is_the_newest_pot()
    {
        var small = With(Sold("b-shop", "Blue 1", Ean(50), "21-02"), Sold("a-shop", "Blue 1", Ean(50), "21-02"), Sold("a-shop", "Blue 1 pot", Ean(51), "21-02"), Sold("a-shop", "Blood Red", Ean(41), "21-01"));
        var blue = small.Citadel("gw:21-02/base");
        Assert.Equal((Ean(51), Ean(50)), (blue.Ean, Assert.Single(blue.AdditionalEans)));
        Assert.Equal([$"{Ean(50)} a-shop b-shop", $"{Ean(51)} a-shop"], blue.ShopBarcodes.Select(barcode => $"{barcode.Ean} {string.Join(' ', barcode.StatedBy)}").ToList());
        // Where Games Workshop states one, that one stays the first.
        Assert.Equal((Ean(40), Ean(41)), (small.Warhammer("gw:21-01/base/12ml").Ean, Assert.Single(small.Warhammer("gw:21-01/base/12ml").AdditionalEans)));
    }

    [Fact]
    public void A_barcode_that_shops_give_to_two_releases_goes_to_neither()
    {
        var small = With(Sold("a-shop", "Blue 1", Ean(50), "21-02"), Sold("b-shop", "Blue 2", Ean(50), "21-03"));
        Assert.Null(Place(small));
        Assert.Equal([$"{Ean(50)}: shops give it to citadel-colour gw:21-02/base and to citadel-colour gw:21-03/base/24ml"], small.Refused);
    }

    [Fact]
    public void A_barcode_that_Games_Workshop_gives_to_another_paint_stays_there()
    {
        var small = new SmallRoster { Register = [Inserted("2020-01-01", Old) with { Ean = Ean(20) }, Inserted("2020-01-01", Blue1, "BLUE 1", "21-02")], OtherShops = [Sold("shop", "Blue 1", Ean(20), "21-02")] };
        Assert.Null(Place(small));
        Assert.Equal([$"shop:Blue 1 Blue 1 (21-02) has the barcode {Ean(20)}: Games Workshop gives it to citadel-colour gw:21-01/base/12ml"], small.Refused);
    }

    [Fact]
    public void Another_makers_barcode_is_refused_and_one_that_a_person_took_away_is_not_read()
    {
        var other = Sold("shop", "Blue 1", "9900000000011", "21-02");
        Assert.Equal(["shop:Blue 1 Blue 1 (21-02) has the barcode 9900000000011: it is no barcode of Games Workshop"], With(other).Refused);
        // Its own article can have a number that looks like a short code; a barcode that Games Workshop states needs no shop; a brush is no paint.
        Assert.Empty(With(other with { Manufacturer = "acme" }, Sold("shop", "Blood Red", Ean(20), "21-01"), Sold("shop", "Brush", Ean(60), "63-01")).Refused);
        var small = new SmallRoster { Trade = [Row(Blue1, "BLUE 1", "21-02")], OtherShops = [Sold("shop", "Blue 1", Ean(50), "21-02")], RejectEans = { ["shop:Blue 1"] = [Ean(50)] } };
        Assert.Null(Place(small));
        Assert.Empty(small.Refused);
    }

    [Fact]
    public void The_shelf_of_old_pots_states_several_barcodes_in_one_field()
    {
        var small = new SmallRoster { Trade = [Row(Blue1, "BLUE 1", "21-02")], Shelf = [new("21-02", $"{Ean(50)};{Ean(51)}", "Blue 1", "https://a/blue-1/", "a-shop")] };
        Assert.Equal([$"{Ean(50)} a-shop", $"{Ean(51)} a-shop"], Assert.Single(small.Releases).ShopBarcodes.Select(barcode => $"{barcode.Ean} {barcode.StatedBy[0]}").ToList());
        var other = new SmallRoster { Trade = small.Trade, Shelf = [new("21-02", "9900000000011", "Blue 1", "https://a/blue-1/", "a-shop")] };
        Assert.StartsWith("a-shop:blue-1 Blue 1 (21-02) has the barcode 9900000000011", Assert.Single(other.Refused), StringComparison.Ordinal);
    }
}
