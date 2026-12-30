using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints.Tests;

/// <summary>What a maker's printed list adds to its shop, told with the shop of Andrea Color.</summary>
public class PrintedPaintsTests
{
    private static HarvestFile Read(string list, string rest = "", string printed = "https://maker/list.pdf") => SmallHarvest.Read("andrea-color", $$"""
        harvest: {ranges: [{set: Colors, codes: 'A\d', volumeMl: 17}]}
        list:
          source: the-list
          lists: [{title: List, url: '{{printed}}', page: 'https://maker/list', read: 2026-12-01}]
          {{list}}
        {{(rest.Contains("rows:", StringComparison.Ordinal) ? "" : "rows: {mfr-andrea: []}")}}
        {{rest}}
        """);

    [Fact]
    public void A_paint_that_the_shop_lacks_is_added()
    {
        var harvest = Read("ranges: [{set: Colors, status: discontinued, container: jar, soldSeparately: false, paints: {A1: {name: Black, finish: Matte, imageUrl: 'https://archive/black.gif'}, A2: {name: White, volumeMl: 60}}}]",
            "rows: {mfr-andrea: [{name: WEISS, sku: A2, priceEur: 2, missStreak: 1}]}");
        var (black, white) = (harvest.Additions[0], harvest.Additions[1]);
        Assert.Equal(("A1", 17, Container.Jar, Status.Discontinued, "Matte", false), (black.ProductCode, black.VolumeMl, black.Container, black.Status, black.Finish, black.SoldSeparately));
        Assert.Equal(("the-list", "https://maker/list.pdf", "https://archive/black.gif"), (black.Source, black.SourceUrl, black.ImageUrl));
        Assert.Equal(("White", "A2", 60, 2m, "mfr-andrea", null), (white.Name, white.ProductCode, white.VolumeMl, white.PriceEur, white.Source, white.SoldSeparately));
        Assert.Equal(Status.Discontinued, white.Status); // And not only suspected, because the shop's page is missing.
        Assert.Equal(2, harvest.Additions.Count);
    }

    [Fact]
    public void A_powder_has_a_weight()
    {
        var harvest = Read("ranges: [{set: Pigments, weightG: 5, paints: [{name: Rust}, {name: Soot, weightG: 6}]}]");
        Assert.Equal([5, 6], harvest.Additions.Select(paint => paint.WeightG));
    }

    [Fact]
    public void A_list_says_which_of_its_paints_only_others_than_the_maker_name()
    {
        var harvest = Read("ranges: [{set: Colors, statedBy: maker-print, paints: {A1: {name: Black}, A2: {name: White, statedBy: shop}}}, {set: Inks, paints: {B1: {name: Red}}}]");
        Assert.Equal([("Black", StatedBy.MakerPrint), ("White", StatedBy.Shop), ("Red", null)], harvest.Additions.Select(paint => (paint.Name, paint.StatedBy)).ToList());
    }

    [Fact]
    public void A_paint_of_the_list_may_have_barcodes_of_other_issues()
    {
        var paint = Assert.Single(Read("ranges: [{set: Colors, paints: {A1: {name: Black, barcode: '5011921000005', otherBarcodes: ['036000291452', '5011921000006']}}}]").Additions);
        // As in a shop, one of 12 digits gets its zero, and one with a wrong check digit counts for nothing.
        Assert.Equal(("5011921000005", "0036000291452"), (paint.Ean, Assert.Single(paint.AdditionalEans)));

        // The shop's page may have one of them, and the other stays.
        paint = Assert.Single(Read("ranges: [{set: Colors, paints: {A1: {name: Black, barcode: '5011921000005', otherBarcodes: ['036000291452']}}}]",
            "rows: {mfr-andrea: [{name: BLACK, sku: A1, ean: '0036000291452'}]}").Additions);
        Assert.Equal(["0036000291452", "5011921000005"], paint.AdditionalEans.Append(paint.Ean).Order(StringComparer.Ordinal).ToList());
    }

    [Fact]
    public void A_finish_of_the_list_is_that_of_every_paint_with_the_code()
    {
        var harvest = Read("finishes: {Gloss: [A1, A2], Satin: [A9]}",
            "rows: {mfr-andrea: [{name: WEISS, sku: A2}]}\narchive: [{name: Black, set: Colors, code: A1}, {name: Black, set: Large Pots, code: A1}, {name: Red, set: Colors, code: A3}]");
        Assert.Equal([("Black|Colors", "Gloss", "the-list"), ("Black|Large Pots", "Gloss", "the-list")], harvest.Enrich.Select(entry => (entry.Key, entry.Value.Finish, entry.Value.Source)).ToList());
        Assert.Equal(("Gloss", "mfr-andrea"), (Assert.Single(harvest.Additions).Finish, harvest.Additions[0].Source));
        Assert.Equal(("A9", "the list says that it is Satin, and no paint has the code"), (Assert.Single(harvest.Candidates).Sku, harvest.Candidates[0].Reason));
    }

    [Fact]
    public void A_paint_that_the_makers_site_shows_only_in_a_box_is_not_sold_on_its_own() =>
        Assert.False(Assert.Single(Read("ranges: [{set: Colors, paints: {A1: {name: Black}}}]", "rows: {mfr-andrea: [{name: SCHWARZ, sku: A1, hints: {onlyInBox: true}}]}").Additions).SoldSeparately);

    [Fact]
    public void A_paint_that_the_archive_has_from_the_list_stays_an_addition()
    {
        var harvest = Read("ranges: [{set: Colors, paints: {A1: {name: Black}}}]", "rows: {mfr-andrea: [{name: Black, sku: A1}]}\narchive: [{name: Black, set: Colors, code: A1}]");
        Assert.Empty(harvest.Enrich);
        Assert.Equal("mfr-andrea", Assert.Single(harvest.Additions).Source);
    }

    [Fact]
    public void Where_the_maker_prints_no_codes_the_name_tells_whether_the_shop_has_it()
    {
        var harvest = Read("ranges: [{set: Colors, url: 'https://maker/colors', paints: [{name: Black}, {name: Grey}]}, {set: Blends, paints: [{name: Black}]}]", "rows: {mfr-andrea: [{name: BLACK, sku: A1}]}");
        // The black of another range is another paint.
        Assert.Equal([("Black", "Blends"), ("BLACK", "Colors"), ("Grey", "Colors")], harvest.Additions.Select(paint => (paint.Name, paint.Set)).ToList());
        Assert.Equal("https://maker/colors", harvest.Additions[2].SourceUrl);
    }

    [Theory]
    [InlineData("WHITE", "numbersReused: true, ", "Black of the-list, WHITE of mfr-andrea")]
    [InlineData("WHITE", "numbersReused: true, ", "Black of the-list, WHITE of mfr-andrea", "archive: [{name: Black, set: Colors, code: A1}]")]
    [InlineData("WHITE", "numbersReused: true, ", "Black of the-list", "archive: [{name: White, set: Colors, code: A1}]")] // the new one is known already, and the old one only now
    [InlineData("WHITE", "numbersReused: true, ", "Black of the-list, WHITE of mfr-andrea", "last: {additions: [{name: Black, set: Colors, productCode: A1, source: mfr-andrea, sourceUrl: 'https://a'}]}")]
    [InlineData("BLACK", "numbersReused: true, ", "Black of mfr-andrea")]
    [InlineData("SCHWARZ", "", "Black of mfr-andrea")] // the shop just calls it otherwise
    public void Where_a_maker_gave_the_numbers_to_new_paints_the_name_must_agree_too(string page, string says, string paints, string archive = "")
    {
        var harvest = Read($"ranges: [{{set: Colors, status: discontinued, {says}paints: {{A1: {{name: Black}}}}}}]", $"rows: {{mfr-andrea: [{{name: {page}, sku: A1}}]}}\n{archive}");
        Assert.Equal(paints, string.Join(", ", harvest.Additions.Select(paint => $"{paint.Name} of {paint.Source}")));
    }

    [Theory]
    [InlineData("suspected-discontinued", 0, null)]
    [InlineData("suspected-discontinued", 1, Status.SuspectedDiscontinued)]
    [InlineData("discontinued", 0, Status.Discontinued)] // the maker said so, and the shop sells what is left
    public void A_page_that_the_shop_has_disproves_what_the_list_only_suspects(string listed, int misses, Status? status)
    {
        var harvest = Read($"ranges: [{{set: Colors, status: {listed}, paints: {{A1: {{name: Black}}}}}}]", $"rows: {{mfr-andrea: [{{name: BLACK, sku: A1, missStreak: {misses}}}]}}");
        Assert.Equal(status, Assert.Single(harvest.Additions).Status);
    }

    [Fact]
    public void Where_ranges_share_their_numbers_the_item_number_tells_the_paints_apart()
    {
        var harvest = Read("ranges: [{set: Tins, paints: {A1: {name: Black, number: '33'}}}, {set: Pots, paints: {A2: {name: Black, number: '33'}, A3: {name: White, number: '34'}}}]",
            "rows: {mfr-andrea: [{name: SCHWARZ, sku: A1}]}");
        Assert.Equal([("Black", "Pots", "33", "A2"), ("White", "Pots", "34", "A3"), ("Black", "Tins", "33", "A1")],
            harvest.Additions.Select(paint => (paint.Name, paint.Set, paint.ProductCode, paint.ItemNumber)).ToList());
        Assert.Equal("mfr-andrea", harvest.Additions[2].Source);
    }

    [Fact]
    public void A_number_that_the_list_has_in_two_ranges_is_two_paints()
    {
        const string List = "ranges: [{set: Tubes, paints: {A1: {name: Black}}}, {set: Fluids, paints: {A1: {name: Black}, A2: {name: White}}}]";
        Assert.Equal([("Black", "Fluids", "A1"), ("White", "Fluids", "A2"), ("Black", "Tubes", "A1")], Read(List).Additions.Select(paint => (paint.Name, paint.Set, paint.ProductCode)).ToList());
        // The shop's page has the number too, and nothing tells which of the two it means: the first of the list.
        Assert.Equal([("White", "the-list"), ("Black", "mfr-andrea")], Read(List, "rows: {mfr-andrea: [{name: SCHWARZ, sku: A1}]}").Additions.Select(paint => (paint.Name, paint.Source)).ToList());
    }

    [Fact]
    public void A_name_without_a_number_that_the_list_has_in_two_ranges_is_two_paints() =>
        Assert.Equal(["Fluids", "Tubes"], Read("ranges: [{set: Tubes, paints: [{name: Black}]}, {set: Fluids, paints: [{name: Black}]}]").Additions.Select(paint => paint.Set).ToList());

    [Fact]
    public void Paints_of_one_name_in_one_range_stand_in_the_order_of_their_numbers() =>
        Assert.Equal(["A1", "A2"], Read("ranges: [{set: Colors, paints: {A2: {name: Black}, A1: {name: Black}}}]").Additions.Select(paint => paint.ProductCode).ToList());

    [Fact]
    public void A_price_list_states_the_barcodes_too()
    {
        var harvest = Read("ranges: [{set: Colors, paints: {A1: {name: Black, barcode: '991000000018'}, A2: {name: White, barcode: '991000000011'}}}]", "rows: {mfr-andrea: [{name: BLACK, sku: A1}]}");
        Assert.Equal(("0991000000018", null), (harvest.Additions[0].Ean, harvest.Additions[1].Ean)); // the second has a wrong check digit
    }

    [Fact]
    public void A_list_that_is_a_picture_is_cited_by_its_page() =>
        Assert.Equal("https://maker/list", Assert.Single(Read("ranges: [{set: Colors, paints: {A1: {name: Black}}}]", printed: "https://maker/list.png").Additions).SourceUrl);

    [Fact]
    public void A_withdrawn_range_is_discontinued_and_its_paints_go_on_in_the_new_one()
    {
        var harvest = Read("ranges: []\n  withdrawn: {Old: New}", "archive: [{name: Black, set: Old, code: B1}, {name: Black, set: New, code: B2}, {name: White, set: Old, code: B3}]");
        Assert.Equal((Status.Discontinued, "andrea-color/Black", "https://maker/list.pdf"), (harvest.Enrich["Black|Old"].Status, harvest.Enrich["Black|Old"].SupersededBy, harvest.Enrich["Black|Old"].SourceUrl));
        Assert.Equal((Status.Discontinued, null), (harvest.Enrich["White|Old"].Status, harvest.Enrich["White|Old"].SupersededBy));
        Assert.Equal(2, harvest.Enrich.Count);
    }

    [Fact]
    public void What_the_list_just_lacks_is_only_suspected()
    {
        var harvest = Read("ranges: []\n  absent: {Old: New}\n  absentPaints: {why: [B3]}", "archive: [{name: Black, set: Old, code: B1}, {name: Red, set: New, code: B2}, {name: White, set: New, code: B3}, {name: Black, set: New, code: B4}]");
        Assert.Equal(["Black|Old", "White|New"], harvest.Enrich.Keys.ToList());
        Assert.All(harvest.Enrich.Values, paint => Assert.Equal(Status.SuspectedDiscontinued, paint.Status));
        Assert.Equal("andrea-color/Black", harvest.Enrich["Black|Old"].SupersededBy);
    }

    [Fact]
    public void A_paint_replaced_by_one_that_nobody_can_name_is_not_suspected()
    {
        var harvest = Read("ranges: []\n  absent: {Old: New}\n  replaces: {B9: B1}", "archive: [{name: Black, set: Old, code: B1}]");
        Assert.Empty(harvest.Enrich);
        Assert.Equal("B1", Assert.Single(harvest.Candidates).Sku);
    }

    [Fact]
    public void A_replaced_paint_is_discontinued_and_names_the_new_one()
    {
        var harvest = Read("ranges: [{set: Colors, paints: {A1: {name: Black}, A2: {name: Red, previous: B4}}}]\n  replaces: {B2: B1, A1: B3, B9: B5, A2: B7, B8: B6}\n  absentPaints: {why: [B6]}",
            "archive: [{name: Old White, set: Old, code: B1}, {name: White, set: New, code: B2}, {name: Old Black, set: Old, code: B3}, {name: Old Red, set: Old, code: B4}, {name: Old Blue, set: Old, code: B5}, {name: Gone, set: Old, code: B6}]");
        Assert.Equal(["Gone: ", "Old Black: Black|Colors", "Old Red: Red|Colors", "Old White: andrea-color/White"], harvest.Enrich.Select(paint => $"{paint.Key.Split('|')[0]}: {paint.Value.SupersededBy}").ToList());
        Assert.All(harvest.Enrich.Values.Skip(1), paint => Assert.Equal(Status.Discontinued, paint.Status));
        Assert.Equal(["B7: the old reference of A2, by a code alone: the catalogue does not name it", "B5: the old reference of B9, by a code alone: the catalogue does not name it"], harvest.Candidates.Select(row => $"{row.Sku}: {row.Reason}").ToList());
    }

    [Fact]
    public void A_new_paint_is_no_successor_by_a_name_that_the_archive_has_too()
    {
        var harvest = Read("ranges: [{set: Colors, paints: {A1: {name: Black}}}]\n  replaces: {A1: B1}", "archive: [{name: Black, set: Colors, code: B1}]");
        Assert.Empty(harvest.Enrich);
        Assert.Equal("B1", Assert.Single(harvest.Candidates).Sku);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, Status.Discontinued)]
    public void A_paint_that_the_shop_still_sells_is_not_gone(int misses, Status? status)
    {
        var harvest = Read("ranges: []\n  withdrawn: {Old: New}", $"rows: {{mfr-andrea: [{{name: Black, sku: B1, missStreak: {misses}}}]}}\narchive: [{{name: Black, set: Old, code: B1}}]");
        Assert.Equal(status, harvest.Enrich["Black|Old"].Status);
    }
}
