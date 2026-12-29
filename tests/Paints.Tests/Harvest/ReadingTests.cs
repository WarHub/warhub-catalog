using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints.Tests;

/// <summary>What becomes of a row whatever its brand, told with the brand whose titles are the names: Andrea Color.</summary>
public class ReadingTests
{
    private static HarvestFile Read(string yaml) => SmallHarvest.Read("andrea-color", yaml);

    [Fact]
    public void A_row_that_fits_no_range_is_refused_also_at_a_brand_that_gives_no_reason()
    {
        var harvest = SmallHarvest.Read("italeri", """
            harvest: {ranges: [{set: Acrylic, codes: '\d{4}AP'}]}
            rows: {mfr-italeri-paints: [{name: Flat White, sku: 4769AP}, {name: Cutting Mat, sku: '51200'}]}
            """);
        Assert.Equal("White", Assert.Single(harvest.Additions).Name);
        Assert.Equal(("Cutting Mat", "it fits no range of the brand"), (Assert.Single(harvest.Candidates).Name, harvest.Candidates[0].Reason));
    }

    [Fact]
    public void A_paint_of_the_archive_is_told_about_and_any_other_is_added()
    {
        var harvest = Read("""
            harvest: {ranges: [{set: Colors}]}
            rows: {mfr-andrea: [{name: BLACK!, sku: A1, priceEur: 2.5}, {name: Snow  White, sku: A2}]}
            archive: [{name: Black, set: Colors, code: A1}]
            """);
        Assert.Equal((2.5m, "A1"), (harvest.Enrich["Black|Colors"].PriceEur, harvest.Enrich["Black|Colors"].Sku));
        Assert.Equal("Snow White", Assert.Single(harvest.Additions).Name);
    }

    [Theory]
    [InlineData("skuIsListingId: true", "White:SuspectedDiscontinued")]
    [InlineData("skuIsListingId: false", "Black:")]
    public void A_number_of_the_shop_alone_does_not_tell_that_a_page_is_an_old_one(string numbers, string paints)
    {
        var harvest = Read($$"""
            harvest: {ranges: [{set: Colors}]}
            {{numbers}}
            rows: {mfr-andrea: [{name: Black, sku: '1', url: 'https://shop/black'}, {name: White, sku: '1', missStreak: 1, url: 'https://shop/white'}]}
            """);
        Assert.EndsWith(paints, string.Join(' ', harvest.Additions.Select(paint => $"{paint.Name}:{paint.Status}")), StringComparison.Ordinal);
        Assert.Equal(numbers.EndsWith("false", StringComparison.Ordinal), harvest.Additions.Any(paint => paint.ProductCode is not null));
    }

    [Fact]
    public void A_colour_sold_beside_the_pots_is_a_product_and_a_paint_too()
    {
        var harvest = Read("""
            harvest: {ranges: [{set: Colors}]}
            rows: {mfr-andrea: [{name: Black (pen), sku: A1}, {name: Six flesh tones (box), sku: B1}]}
            """);
        Assert.Equal("Black (pen)", Assert.Single(harvest.Additions).Name);
        Assert.Equal("Six flesh tones (box)", Assert.Single(harvest.Candidates).Name);
    }

    [Fact]
    public void A_paint_that_only_the_maker_names_stays_an_addition_when_the_archive_has_it()
    {
        var harvest = Read("""
            harvest: {ranges: [{set: Colors}, {set: Inks}]}
            rows: {mfr-andrea: [{name: Black, sku: A1}, {name: White, sku: A2}]}
            archive: [{name: Black, set: Colors, code: A1}, {name: White, set: Inks, code: A2}]
            upstream: [Inks]
            """);
        Assert.Equal("Black", Assert.Single(harvest.Additions).Name);
        Assert.Equal("White|Inks", Assert.Single(harvest.Enrich).Key);
    }

    [Fact]
    public void A_paint_that_the_archive_has_from_the_last_harvest_stays_an_addition_and_keeps_its_name()
    {
        var harvest = Read("""
            harvest: {ranges: [{set: Colors}]}
            rows: {mfr-andrea: [{name: Black (new label), sku: A1}]}
            archive: [{name: Black, set: Colors, code: A1}]
            last: {additions: [{name: Black, set: Colors, productCode: A1, source: mfr-andrea, sourceUrl: ''}]}
            """);
        Assert.Empty(harvest.Enrich);
        Assert.Equal("Black", Assert.Single(harvest.Additions).Name);
    }

    [Fact]
    public void Of_the_last_additions_with_one_code_the_one_of_the_same_range_and_name_is_meant()
    {
        var harvest = Read("""
            harvest: {ranges: [{set: Colors}]}
            rows: {mfr-andrea: [{name: THINNER 60 ML, sku: A1}, {name: Thinner, sku: A1}, {name: Red, sku: A2}]}
            last: {additions: [{name: Thinner, set: Colors, productCode: A1, source: '', sourceUrl: ''}, {name: Thinner 60 ml, set: Colors, productCode: A1, source: '', sourceUrl: ''},
              {name: Red of another range, set: Inks, productCode: A2, source: '', sourceUrl: ''}]}
            """);
        Assert.Equal(["Red", "Thinner", "Thinner 60 ml"], harvest.Additions.Select(paint => paint.Name).ToList());
    }

    [Fact]
    public void One_product_on_two_pages_is_one_paint_and_the_second_page_fills_in()
    {
        var harvest = Read("""
            harvest:
              ranges: [{set: Colors, shelves: [inks], type: Ink, finish: Gloss, metallic: true}, {set: Colors}]
              paints: {B1: {code: A1}}
            rows:
              mfr-andrea:
              - {name: Black, sku: A1, url: first}
              - {name: Black, sku: B1, url: second, ean: '5060843100102', imageUrl: picture, priceEur: 2.5, priceGbp: 2, priceSince: '2026-12-25', hints: {collections: [inks], sizes: [15 g]}}
              - {name: Black, sku: A1, url: third, imageUrl: another, priceEur: 4, priceUsd: 3}
            archive: [{name: Black, set: Colors, code: A1}]
            """);
        var expected = new Enrichment
        {
            Sku = "A1", SourceUrl = "first", Source = "mfr-andrea", Ean = "5060843100102", ImageUrl = "picture", PriceEur = 2.5m, PriceGbp = 2, PriceDate = new(2026, 12, 25), WeightG = 15, ItemNumber = "B1",
            Type = "Ink", Finish = "Gloss", Metallic = true,
        };
        Assert.Equal(expected, harvest.Enrich["Black|Colors"] with { AdditionalEans = expected.AdditionalEans }); // the price of the third page has another day
    }

    [Fact]
    public void Of_two_pages_that_are_both_gone_the_one_that_was_there_last_counts_most()
    {
        var paint = Assert.Single(Read("""
            harvest: {ranges: [{set: Colors}]}
            rows: {mfr-andrea: [{name: Black, sku: A1, url: old, priceEur: 4, missStreak: 40}, {name: Black, sku: A1, url: new, priceEur: 5, priceSince: '2026-12-25', missStreak: 1}]}
            archive: [{name: Black, set: Colors, code: A1}]
            """).Enrich).Value;
        Assert.Equal(("new", 5m, new DateOnly(2026, 12, 25)), (paint.SourceUrl, paint.PriceEur, paint.PriceDate));
    }

    [Theory]
    [InlineData("priceEur: 2.5", "2026-12-24")] // since the shop is read
    [InlineData("priceGbp: 2.5, priceSince: '2026-12-25'", "2026-12-25")]
    [InlineData("priceUsd: 2.5, hints: {archiveTimestamp: '20190102030405'}", "2019-01-02")]
    [InlineData("priceUsd: 2.5, url: 'https://web.archive.org/web/20190102030405/https://shop/a'", "2019-01-02")]
    [InlineData("priceEur: 0, priceSince: '2026-12-25'", null)]
    [InlineData("sku: A1", null)]
    public void A_price_has_the_first_day_on_which_the_shop_is_known_to_have_asked_it(string row, string? expected)
    {
        var harvest = Read($"{{harvest: {{ranges: [{{set: Colors}}]}}, rows: {{mfr-andrea: [{{name: Black, {row}}}]}}}}");
        Assert.Equal(expected, Assert.Single(harvest.Additions).PriceDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Two_products_that_claim_one_paint_tell_nothing_about_it()
    {
        var harvest = SmallHarvest.Read("scale75", """
            harvest: {ranges: [{set: Colors}]}
            rows: {mfr-scale75: [{name: Black, sku: B2}, {name: Black}, {name: Black, sku: A1}]}
            archive: [{name: Black, set: Colors}]
            """);
        Assert.Empty(harvest.Enrich);
        Assert.Equal(["contested identity (Black|Colors) -- 3 store products claim it: (none), A1, B2"], harvest.Candidates.Select(row => row.Reason).Distinct(StringComparer.Ordinal).ToList());
    }

    [Fact]
    public void Paints_of_one_name_and_set_are_told_apart_by_their_code()
    {
        var harvest = Read("""
            harvest: {ranges: [{set: Colors}]}
            rows: {mfr-andrea: [{name: Black, sku: A2}]}
            archive: [{name: Black, set: Colors, code: A1}, {name: Black, set: Colors, code: A2}]
            """);
        Assert.Equal(["Black|Colors|A2"], harvest.Enrich.Keys.ToList());
    }

    [Fact]
    public void Paints_that_even_the_code_does_not_tell_apart_get_nothing()
    {
        var harvest = Read("""
            harvest: {ranges: [{set: Colors}]}
            rows: {mfr-andrea: [{name: Black, sku: A1}]}
            archive: [{name: Black, set: Colors, code: A1}, {name: Black, set: Colors, code: A1}]
            """);
        Assert.Empty(harvest.Enrich);
        Assert.Equal("contested identity (Black|Colors) -- several paints share it and this code singles out none of them", Assert.Single(harvest.Candidates).Reason);
    }

    [Fact]
    public void A_code_that_two_paints_have_means_the_one_of_the_same_name()
    {
        var harvest = Read("""
            harvest: {ranges: [{set: Colors}]}
            rows: {mfr-andrea: [{name: New, sku: A1}]}
            archive: [{name: Old, set: Colors, code: A1}, {name: New, set: Colors, code: A1}]
            """);
        Assert.Equal(["New|Colors"], harvest.Enrich.Keys.ToList());
    }

    [Theory]
    [InlineData("Rouge")]
    [InlineData("Red")]
    public void A_paint_that_people_renamed_is_told_about_by_its_new_name_in_the_first_run_and_in_every_later_one(string archived)
    {
        var harvest = Read($$"""
            harvest: {ranges: [{set: Colors}]}
            rows: {mfr-andrea: [{name: Rouge, sku: A1}]}
            archive: [{name: {{archived}}, set: Colors, code: A1}]
            decided: {Rouge|Colors: { name: Red } }
            """);
        Assert.Equal(["Red|Colors"], harvest.Enrich.Keys.ToList());
    }

    [Fact]
    public void A_page_that_names_a_paint_as_its_maker_does_finds_the_one_that_people_renamed()
    {
        var harvest = SmallHarvest.Read("scale75", """
            harvest: {ranges: [{set: Colors}]}
            rows: {mfr-scale75: [{name: Rouge, sku: A1}]}
            archive: [{name: Red, set: Colors}]
            decided: {Rouge|Colors: { name: Red } }
            """);
        Assert.Equal(["Red|Colors"], harvest.Enrich.Keys.ToList());
        Assert.Empty(harvest.Additions);
    }

    [Fact]
    public void The_first_range_that_fits_counts_and_it_says_what_the_page_does_not()
    {
        var harvest = Read("""
            harvest:
              ranges:
              - {set: Sprays, titles: 'spray$', container: spray, volumeMl: 400}
              - {set: Inks, shelves: [inks], codes: 'I\d', volumeMl: 15, type: Ink, finish: Gloss, metallic: false, picture: false, names: {black: Black Ink}}
              - {set: Colors, codes: 'I\d', volumeMl: 17}
            rows:
              mfr-andrea:
              - {name: Black, sku: I1, imageUrl: picture, hints: {collections: [sale, inks]}}
              - {name: White SPRAY, sku: I2, hints: {collections: [inks]}}
              - {name: Red, sku: I3}
              - {name: Green 60 ml, sku: I4}
              - {name: Blue, sku: I55}
            """);
        Assert.Equal(["Green 60 ml: Colors, 60", "Red: Colors, 17", "Black Ink: Inks, 15", "White SPRAY: Sprays, 400"], harvest.Additions.Select(paint => $"{paint.Name}: {paint.Set}, {paint.VolumeMl}").ToList());
        Assert.Equal(Container.Spray, harvest.Additions[3].Container);
        var ink = harvest.Additions[2];
        Assert.Equal(("Ink", "Gloss", false, null), (ink.Type, ink.Finish, ink.Metallic, ink.ImageUrl));
        Assert.Equal(("Blue", "no paint"), (Assert.Single(harvest.Candidates).Name, harvest.Candidates[0].Reason));
    }

    [Fact]
    public void What_people_know_of_a_paint_is_better_than_its_page()
    {
        var harvest = Read("""
            harvest:
              ranges: [{set: Colors}]
              codes: {A1X: A1}
              metallics: [A2]
              paints:
                A1: {name: Black, volumeMl: 40, container: jar, finish: Matte, picture: false, barcode: false}
                A3: {name: Medium, set: Auxiliaries, code: M-3}
            rows: {mfr-andrea: [{name: BLAC, sku: A1X, ean: '5060843100102', imageUrl: picture}, {name: Silver, sku: A2}, {name: whatever, sku: A3}]}
            """);
        var (medium, black, silver) = (harvest.Additions[0], harvest.Additions[1], harvest.Additions[2]);
        Assert.Equal(("Black", "A1", 40, Container.Jar, "Matte", null, null), (black.Name, black.ProductCode, black.VolumeMl, black.Container, black.Finish, black.ImageUrl, black.Ean));
        Assert.Equal(("Medium", "Auxiliaries", "M-3", "A3"), (medium.Name, medium.Set, medium.ProductCode, medium.ItemNumber));
        Assert.True(silver.Metallic);
    }

    [Fact]
    public void A_paint_on_no_list_of_the_shop_is_added_from_its_page_once()
    {
        const string yaml = """
            harvest:
              ranges: [{set: Colors}]
              paints: {A9: {code: L-9, name: Lost, set: Colors, url: 'https://maker/a9', source: mfr-andrea}}
            rows: {mfr-andrea: [{name: Black, sku: A1}]}
            """;
        Assert.Equal(["", "https://maker/a9"], Read(yaml).Additions.Select(paint => paint.Name == "Lost" ? paint.SourceUrl : "").ToList());
        Assert.Equal(["", "https://shop/A9"], Read(yaml.Replace("sku: A1}", "sku: A1}, {name: Found, sku: A9}", StringComparison.Ordinal)).Additions.Select(paint => paint.Name == "Lost" ? paint.SourceUrl : "").ToList());
    }

    [Fact]
    public void A_paint_whose_page_is_missing_is_suspected()
    {
        var harvest = Read("""
            harvest: {ranges: [{set: Colors}]}
            rows: {mfr-andrea: [{name: Black, sku: A1, missStreak: 1}, {name: White, sku: '02', missStreak: 1}, {name: Red, sku: A3}]}
            archive: [{name: Black, set: Colors, code: A1}]
            """);
        Assert.Equal(Status.SuspectedDiscontinued, harvest.Enrich["Black|Colors"].Status);
        Assert.Equal([null, Status.SuspectedDiscontinued], harvest.Additions.Select(paint => paint.Status));
    }

    [Theory]
    [InlineData("false", Status.SuspectedDiscontinued)]
    [InlineData("true", null)]
    public void A_shop_that_hides_what_is_sold_out_says_nothing_with_a_missing_page(string hidesSoldOut, Status? expected) =>
        Assert.Equal(expected, Assert.Single(SmallHarvest.Read("acme", $$"""
            hidesSoldOut: {{hidesSoldOut}}
            harvest: {shop: {source: mfr-acme}, ranges: [{set: Colors}]}
            rows: {mfr-acme: [{name: Black, sku: A1, missStreak: 1}]}
            """).Additions).Status);

    [Fact]
    public void An_old_page_of_a_product_that_moved_is_not_read()
    {
        var harvest = Read("""
            harvest: {ranges: [{set: Colors}]}
            rows: {mfr-andrea: [{name: Old title, sku: A1, url: old, missStreak: 3}, {name: Black, sku: A1, url: new}]}
            """);
        Assert.Equal(("Black", "new", null), (Assert.Single(harvest.Additions).Name, harvest.Additions[0].SourceUrl, harvest.Additions[0].Status));
        Assert.Equal("old page of a product the shop lists at another address", Assert.Single(harvest.Candidates).Reason);
    }

    [Fact]
    public void A_boxed_set_belongs_to_the_products()
    {
        var harvest = Read("""
            harvest: {ranges: [{set: Colors}]}
            rows: {mfr-andrea: [{name: Six flesh tones (box), sku: ''}]}
            """);
        Assert.Empty(harvest.Additions);
        Assert.Equal((null, "boxed set -- crosses to the product catalog"), (Assert.Single(harvest.Candidates).Sku, harvest.Candidates[0].Reason));
    }

    [Fact]
    public void Additions_stand_by_set_and_name_and_candidates_by_reason()
    {
        var harvest = Read("""
            harvest: {ranges: [{set: B, codes: B.}, {set: A, codes: A.}]}
            rows: {mfr-andrea: [{name: x, sku: B1}, {name: b, sku: A1}, {name: a, sku: A2}, {name: z, sku: C1}, {name: y (box), sku: C2}]}
            """);
        Assert.Equal(["A a", "A b", "B x"], harvest.Additions.Select(paint => $"{paint.Set} {paint.Name}").ToList());
        Assert.Equal(["y (box)", "z"], harvest.Candidates.Select(row => row.Name).ToList());
    }

    [Fact]
    public void A_source_without_a_descriptor_stops_the_harvest()
    {
        var inputs = new HarvestInputs
        {
            Makers = new Dictionary<string, PaintMaker>(StringComparer.Ordinal) { ["andrea-color"] = new() { Name = "Andrea", Maker = "andrea" } },
            Sources = new Dictionary<string, Source>(StringComparer.Ordinal), Evidence = _ => [], Brands = [], Overrides = new() { Brands = new Dictionary<string, IReadOnlyDictionary<PaintKey, PaintOverride>>(StringComparer.Ordinal) }, Products = [],
            Codes = new(new Dictionary<string, Maker>(StringComparer.Ordinal)), Arcturus = new Dictionary<string, string>(StringComparer.Ordinal),
            Stores = new Dictionary<string, StoreFile>(StringComparer.Ordinal), StoreSources = new Dictionary<string, BrandStores>(StringComparer.Ordinal), MakerLists = new Dictionary<string, MakerList>(StringComparer.Ordinal), Harvests = new Dictionary<string, HarvestFile>(StringComparer.Ordinal),
        };
        Assert.Contains("mfr-andrea", Assert.ThrowsAny<Exception>(() => PaintHarvest.Run(inputs)).ToString(), StringComparison.Ordinal);
    }
}
