using WarHub.Catalog.Core;
using static WarHub.Catalog.Paints.Tests.Small;

namespace WarHub.Catalog.Paints.Tests;

public class RosterBrandTests
{
    private const string Ean = "9900000000011", OtherEan = "9900000000028", NotTheirs = "overrides.yaml: 'Red|Base' cannot change a name, set or code, which are those of the roster";

    /// <summary>A paint of <c>new</c> as an earlier build left it, with its release.</summary>
    private static Paint WasReleased(string id, string name, string? release, string code = "99100000001", string? ean = null) => Was(id, name, code: code, ean: ean) with { ReleaseKey = release, Lineage = release?.Split('/')[0] };

    [Fact]
    public void What_the_roster_says_of_a_release_replaces_what_was_published()
    {
        var small = new Small
        {
            New = [Release("n1/12ml", "Red", code: "99100000002", ean: OtherEan) with { ColourFamily = "Red", Status = Status.Discontinued, StatusBasis = StatusBasis.GwRegister, StatusDate = Yesterday, Skus = [new() { Code = "99100000003", Listed = true }, new() { Code = "99100000002", Listed = true }] }],
            Published = [WasReleased("new/red", "Red", "n1/12ml", ean: OtherEan) with
            {
                Skus = [new() { Code = "99100000001" }], ImageUrl = "https://a/old.png", StatusBasis = StatusBasis.GwStorefront,
                Details = Was("", "", hex: "#FF0000").Details with { VolumeMl = 99, ColourFamily = "Blue" },
            }],
        };
        var paint = small.Paint;
        Assert.Equal(("new/red", "99100000002", Status.Discontinued, StatusBasis.GwRegister, Yesterday), (paint.Id, paint.ProductCode, paint.Status, paint.StatusBasis, paint.StatusDate));
        Assert.Equal("99100000002 99100000003", string.Join(' ', paint.Skus.Select(sku => sku.Code + sku.Listed)));
        Assert.Equal((12, "Red", Container.Pot, "Base"), (paint.Details.VolumeMl, paint.Details.ColourFamily, paint.Details.Container, paint.Details.Type));
        // What the maker does not say is kept.
        Assert.Equal(("https://a/old.png", "#FF0000"), (paint.ImageUrl, paint.Details.Hex));
        Assert.Empty(small.Faults);
    }

    [Theory]
    [InlineData("volumeMl: 12")]
    [InlineData("weightG: 35")]
    public void What_the_roster_no_longer_says_of_a_release_is_gone(string held)
    {
        var published = WasReleased("new/red", "Red", "n1/12ml") with
        {
            Skus = [new() { Code = "99100000001" }], Details = Yaml.Parse<PaintDetails>($"{{set: Base, r: 0, g: 0, b: 0, hex: '', type: Base, colourFamily: Red, {held}}}", "published"),
        };
        var paint = new Small { New = [Release("n1/12ml", "Red") with { VolumeMl = null, Skus = [] }], Published = [published] }.Paint;
        Assert.Equal((0, null, null, null), (paint.Skus.Count, paint.Details.ColourFamily, paint.Details.VolumeMl, paint.Details.WeightG));
    }

    [Fact]
    public void Every_fact_of_a_release_reaches_its_paint()
    {
        var release = Release("n1/12ml", "Red", ean: Ean) with
        {
            FormerNames = ["Rouge"], Status = Status.Upcoming, StatusBasis = StatusBasis.GwRegister, StatusDate = Yesterday, Introduced = Yesterday, AdditionalEans = [OtherEan], ColourFamily = "Red",
            ColourGroup = "Bright", Tone = 3, ImageUrl = "https://a/1.png", Skus = [new() { Code = "99100000001", Ean = Ean, Region = "UK", Introduced = Yesterday, Withdrawn = Today, Listed = true }],
        };
        Assert.Equal("""
            name: Red
            id: new/red
            category: paint
            status: upcoming
            statusBasis: gw-register
            statusDate: '2026-12-24'
            availability: unknown
            role: colour
            firstSeen: '2026-12-25'
            introduced: '2026-12-24'
            releaseKey: n1/12ml
            lineage: n1
            formerNames:
              - Rouge
            productCode: '99100000001'
            ean: '9900000000011'
            additionalEans:
              - '9900000000028'
            skus:
              - code: '99100000001'
                ean: '9900000000011'
                region: UK
                introduced: '2026-12-24'
                withdrawn: '2026-12-25'
            imageUrl: https://a/1.png
            details:
              set: Base
              r: 0
              g: 0
              b: 0
              hex: ''
              colourFamily: Red
              colourGroup: Bright
              tone: 3
              volumeMl: 12
              container: pot
              type: Base

            """, Yaml.Write(new Small { New = [release] }.Paint));
        // A colour that was published for a medium goes when the maker says that it has none.
        var medium = new Small { New = [Release("n1/12ml", "Gloss Medium") with { Colourless = true }], Published = [WasReleased("new/medium", "Gloss Medium", "n1/12ml") with { Details = Was("", "", hex: "#FFFFFF").Details }] };
        Assert.Equal("", medium.Paint.Details.Hex);
        Assert.Empty(medium.Faults);
    }

    [Fact]
    public void A_tile_of_the_shop_gives_its_colour_to_the_release_it_shows()
    {
        var inputs = new Small { New = [Release("n1/12ml", "Red"), Release("n1/24ml", "Red", code: "99100000002")] }.Inputs with
        {
            Swatches = Yaml.Parse<Dictionary<string, IReadOnlyDictionary<string, SwatchEntry>>>("new: {'release:n1/24ml': {hex: '#EE0000', method: gw-tile, chart: c}}", "swatches"),
        };
        Assert.Equal(["n1/12ml  ", "n1/24ml #EE0000 GwTile"], PaintBuild.Run(inputs, Today, new Review()).Brands[0].Paints.Select(paint => $"{paint.ReleaseKey} {paint.Details.Hex} {paint.Details.HexBasis}").ToList());
    }

    [Fact]
    public void A_release_that_was_given_up_may_be_made_again()
    {
        var small = new Small { New = [Release("n1/12ml", "Red")], Published = [WasReleased("new/red", "Red", "n1/12ml") with { Status = Status.Discontinued, StatusBasis = StatusBasis.GwRegister }] };
        Assert.Equal((Status.Current, StatusBasis.GwStorefront), (small.Paint.Status, small.Paint.StatusBasis));
    }

    [Theory]
    [InlineData("Red", "99100000009", Ean, "a barcode")]
    [InlineData("Crimson", "99100000001", null, "a code")]
    [InlineData("Red", "99100000009", null, "the name and the set", "Base (discontinued)")]
    [InlineData("Red", "99100000009", null, "the name and the set", "Base", "Base (discontinued)")]
    public void A_release_under_a_new_key_is_found_by_what_it_kept(string name, string code, string? ean, string how, string set = "Base", string publishedSet = "Base")
    {
        var published = WasReleased("new/kept", "Red", "n1/12ml", ean: Ean);
        var small = new Small { New = [Release("n1x/12ml", name, set, code, ean)], Published = [published with { Details = published.Details with { Set = publishedSet } }] };
        Assert.True(small.Paint.Id == "new/kept", how);
        Assert.Equal(["new/kept was release 'n1/12ml' and is 'n1x/12ml' now"], small.Notices);
        if (ean is not null) Assert.Empty(small.Faults);
    }

    [Fact]
    public void A_barcode_beside_the_first_finds_its_release_too_and_so_does_one_of_a_single_article()
    {
        var small = new Small
        {
            New =
            [
                Release("n1x/12ml", "Scarlet", code: "99100000011", ean: Ean), Release("n2x/12ml", "Azure", code: "99100000012") with { Skus = [new() { Code = "99100000012", Ean = OtherEan }] },
                Release("n3x/12ml", "Lime", code: "99100000013") with { AdditionalEans = ["9900000000035"] }, Release("n4x/12ml", "Lemon", code: "99100000014") with { Skus = [new() { Code = "99100000004" }] },
                Release("n5x/12ml", "Ebony", code: "99100000005") with { Skus = [] },
            ],
            Published =
            [
                WasReleased("new/red", "Red", "n1/12ml") with { AdditionalEans = [Ean] }, WasReleased("new/blue", "Blue", "n2/12ml", "99100000002", OtherEan), WasReleased("new/green", "Green", "n3/12ml", "99100000003", "9900000000035"),
                WasReleased("new/yellow", "Yellow", "n4/12ml", "99100000004"), WasReleased("new/black", "Black", "n5/12ml", "99100000005"),
            ],
        };
        Assert.Equal(["new/black", "new/blue", "new/green", "new/red", "new/yellow"], small.Ids.Order(StringComparer.Ordinal).ToList());
    }

    [Fact]
    public void Of_several_paints_that_a_release_could_be_the_surest_sign_decides()
    {
        Paint[] fromTheSurest =
        [
            WasReleased("new/key", "A", "n1/12ml", "99100000002"), WasReleased("new/adopted", "B", null, "99100000003"), WasReleased("new/barcode", "C", null, "99100000004", Ean),
            WasReleased("new/further-barcode", "D", null, "99100000005") with { AdditionalEans = [Ean] }, WasReleased("new/code", "E", null), WasReleased("new/name", "Red", null, "99100000006"),
        ];
        for (var first = 0; first < fromTheSurest.Length; first++)
        {
            var small = new Small { New = [Release("n1/12ml", "Red", ean: Ean)], Published = [.. fromTheSurest[first..]], Overrides = first <= 1 ? "{adopt: {new: {new/adopted: n1/12ml}}}" : "{}" };
            Assert.Equal(fromTheSurest[first].Id, small.Paints.Single(paint => paint.ReleaseKey is not null).Id);
        }
    }

    [Fact]
    public void A_release_that_people_took_back_is_a_new_paint_when_the_roster_still_has_it()
    {
        var small = new Small { New = [Release("n1/12ml", "Red")], Published = [Was("new/red", "Red", code: "99100000001", hex: "#FF0000") with { ReleaseKey = "n1/12ml", Lineage = "n1" }], Overrides = "{retract: {new: ['release:n1/12ml']}}" };
        Assert.Equal(("new/red-base", "new/red"), (small.Paint.Id, Assert.Single(small.Catalog.Brands[0].RetiredIds)));
    }

    [Fact]
    public void A_release_that_nothing_ties_to_its_paint_is_a_question_and_no_new_paint()
    {
        var small = new Small { New = [Release("n9/12ml", "Azure", code: "99100000009")], Published = [WasReleased("new/red", "Red", "n1/12ml")] };
        Assert.StartsWith("new/red is release 'n1/12ml', which another paint is too or the roster no longer has", Assert.Single(small.Faults), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Red", "RED Go")]
    [InlineData("RED Gore", "Red")]
    [InlineData("Red", "Red Go", "Base (discontinued)")]
    [InlineData("Red", "Red Go", "Layer", false)]
    public void A_name_that_begins_another_is_a_question_because_the_trade_files_cut_names_short(string released, string published, string set = "Base", bool isAsked = true)
    {
        var small = new Small { New = [Release("n1/12ml", released, set, "99100000009")], Published = [WasReleased("new/kept", published, null)] };
        if (isAsked) Assert.StartsWith($"release 'n1/12ml', '{released}|{set}', is no published paint, but new/kept, '{published}|Base', could be it", Assert.Single(small.Faults), StringComparison.Ordinal);
        else Assert.Empty(small.Faults);
    }

    [Theory]
    [InlineData("new/kept: n1/12ml", null)]
    [InlineData("Red Go|Base: n1/12ml", null)]
    [InlineData("new/kept: n1/12ml", null, "n1/12ml")]
    [InlineData("Rouge|Base: n1/12ml", null, "n1/12ml")]
    [InlineData("new/kept: n7/12ml", "overrides.yaml: adopt 'new/kept' does not make one paint the release 'n7/12ml', which no paint is")]
    [InlineData("new/other: n1/12ml", "overrides.yaml: adopt 'new/other' does not make one paint the release 'n1/12ml', which no paint is")]
    [InlineData("new/other: n1/12ml", "overrides.yaml: adopt 'new/other' does not make one paint the release 'n1/12ml', which new/kept is", "n1/12ml")]
    public void People_say_which_release_a_paint_is(string adopt, string? fault, string? published = null)
    {
        var small = new Small { New = [Release("n1/12ml", "Azure", code: "99100000009")], Published = [WasReleased("new/kept", "Red Go", published) with { FormerNames = ["Rouge"] }], Overrides = $"{{adopt: {{new: {{{adopt}}}}}}}" };
        if (fault is null) Assert.Equal(("new/kept", "Azure", 0), (small.Paint.Id, small.Paint.Name, small.Faults.Count));
        else Assert.StartsWith(fault, Assert.Single(small.Faults), StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_shop_renames_a_paint_and_what_it_was_called_is_kept()
    {
        Paint[] published = [WasReleased("new/red", "Red", "n1/12ml") with { FormerNames = ["Rouge", "SCARLET"] }, WasReleased("new/blue", "Blue Horizon", "n2/12ml", "99100000002")];
        var small = new Small { New = [Release("n1/12ml", "Scarlet") with { FormerNames = ["rouge", "Crimson"] }, Release("n2/12ml", "Blue Hori", code: "99100000002") with { NameSource = NameSource.Trade }], Published = published };
        Assert.Equal(("Scarlet", "Crimson Red Rouge"), (small["new/red"].Name, string.Join(' ', small["new/red"].FormerNames)));
        Assert.Equal(("Blue Horizon", ""), (small["new/blue"].Name, string.Join(' ', small["new/blue"].FormerNames)));
    }

    [Theory]
    [InlineData("{Red|Base: {colourless: true}}", null)]
    [InlineData("{Rouge|Base: {colourless: true}}", null)]
    [InlineData("{Red|Base (discontinued): {colourless: true}}", null)]
    [InlineData("{Rouge|Base: {colourless: true}}", null, "Base (discontinued)")]
    [InlineData("{Red|Base: {}, Rouge|Base: {}}", "overrides.yaml names 'Red|Base' by 2 keys, 'Red|Base' and 'Rouge|Base': keep one")]
    [InlineData("{Red|Base: {name: Pink}}", NotTheirs)]
    [InlineData("{Red|Base: {set: Layer}}", NotTheirs)]
    [InlineData("{Red|Base: {productCode: '99100000002'}}", NotTheirs)]
    public void A_decision_names_a_paint_as_it_is_or_was_called(string decisions, string? fault, string set = "Base")
    {
        var small = new Small { New = [Release("n1/12ml", "Red", set) with { FormerNames = ["Rouge"] }], Overrides = $"{{new: {decisions}}}" };
        if (fault is null) Assert.True(small.Paint.Colourless);
        else Assert.Equal(fault, Assert.Single(small.Faults));
    }

    [Fact]
    public void A_decision_means_every_size_and_goes_to_the_paint_that_has_the_name_now()
    {
        var small = new Small
        {
            New = [Release("n1/12ml", "Red") with { FormerNames = ["Rouge"] }, Release("n2/12ml", "Rouge", code: "99100000002"), Release("n2/24ml", "Rouge", code: "99100000003")],
            Overrides = "{new: {Rouge|Base: {role: texture}}}",
        };
        Assert.Equal(["n1/12ml Colour", "n2/12ml Texture", "n2/24ml Texture"], small.Paints.Select(paint => $"{paint.ReleaseKey} {paint.Role}").ToList());
    }

    [Fact]
    public void What_people_say_against_the_maker_wins_and_is_told()
    {
        var small = new Small
        {
            New = [Release("n1/12ml", "Red") with { StatusDate = Yesterday }, Release("n2/12ml", "Blue", code: "99100000002") with { Status = Status.Discontinued }],
            Overrides = "{new: {Red|Base: {isDiscontinued: true}, Blue|Base: {isDiscontinued: true}, Gone|Base: {}}, additions: {new: [{name: Pink, set: Base}]}}",
        };
        Assert.Equal((Status.Discontinued, StatusBasis.Override, null), (small["new/red"].Status, small["new/red"].StatusBasis, small["new/red"].StatusDate));
        Assert.Equal(
        [
            "overrides.yaml adds 'Pink|Base', but only the roster adds paints to this brand", "overrides.yaml: 'Gone|Base' names no paint, by its name or one it had",
            "overrides.yaml: 'Red|Base' says isDiscontinued: true against GwStorefront, and wins",
        ], small.Notices);
    }

    [Theory]
    [InlineData(StatusBasis.GwStorefront, Status.Current, "", Status.SuspectedDiscontinued, StatusBasis.AbsentFromGwStorefront)]
    [InlineData(StatusBasis.AbsentFromGwStorefront, Status.SuspectedDiscontinued, "", Status.SuspectedDiscontinued, StatusBasis.AbsentFromGwStorefront)]
    [InlineData(StatusBasis.GwTrade, Status.Current, "", Status.Current, null)]
    [InlineData(StatusBasis.GwStorefront, Status.Discontinued, "", Status.Discontinued, null)]
    [InlineData(StatusBasis.GwStorefront, Status.Current, "isDiscontinued: false", Status.Current, null)]
    public void A_paint_that_is_no_release_is_most_likely_gone_when_the_shop_was_read(StatusBasis read, Status published, string decided, Status expected, StatusBasis? basis)
    {
        var small = new Small
        {
            New = [Release("n1/12ml", "Blue", code: "99100000009") with { StatusBasis = read }], Published = [WasReleased("new/red", "Red", null) with { Status = published, StatusDate = Yesterday }],
            Overrides = $"{{new: {{Red|Base: {{{decided}}}}}}}",
        };
        Assert.Equal((expected, basis, basis is null ? Yesterday : null), (small["new/red"].Status, small["new/red"].StatusBasis, small["new/red"].StatusDate));
    }

    [Fact]
    public void A_barcode_that_no_paint_has_any_more_stops_the_build_wherever_it_went()
    {
        var published = WasReleased("new/red", "Red", "n1/12ml", ean: Ean);
        foreach (var was in (Paint[])[published, published with { Ean = OtherEan, AdditionalEans = [Ean] }])
            Assert.Contains(Ean, Assert.Single(new Small { New = [Release("n1/12ml", "Red", ean: OtherEan)], Published = [was] }.Faults), StringComparison.Ordinal);
        Assert.Empty(new Small { New = [Release("n1/12ml", "Red", ean: OtherEan) with { AdditionalEans = [Ean] }], Published = [published] }.Faults);
        Assert.Empty(new Small { New = [Release("n1/12ml", "Red", ean: OtherEan)], Old = [Release("n1/12ml", "Red", ean: Ean)], Published = [published] }.Faults);
    }

    [Fact]
    public void Paints_with_releases_need_their_roster()
    {
        var small = new Small { Published = [WasReleased("new/red", "Red", "n1/12ml")] };
        Assert.Equal("its paints have release keys, so it needs a roster", Assert.Single(small.Faults));
    }

    [Fact]
    public void A_brand_that_goes_on_under_another_name_says_so()
    {
        var small = new Small { New = [Release("n1/12ml", "Red")], Old = [Release("n1/12ml", "Red")] };
        Assert.Equal(["new:   ", "old: former 2026-03-06 new"], small.Catalog.Brands.Select(brand => FormattableString.Invariant($"{brand.BrandSlug}: {brand.Status} {brand.RenamedOn:yyyy-MM-dd} {brand.SucceededBy}")).ToList());
        Assert.Null(new Small { Old = [Release("n1/12ml", "Red")] }.Catalog.Brands[0].Status);
    }

    [Fact]
    public void A_colour_goes_as_far_as_it_can_in_one_run()
    {
        var small = new Small
        {
            New = [Release("n1/12ml", "Red"), Release("n1/24ml", "Red", code: "99100000002") with { VolumeMl = 24 }],
            Old = [Release("n1/12ml", "Rouge", code: "99100000005")],
            Published = [WasReleased("new/red", "Red", "n1/24ml", "99100000002") with { Details = Was("", "", hex: "#FF0000").Details }],
        };
        Assert.All(small.Paints, paint => Assert.Equal("#FF0000", paint.Details.Hex));
        Assert.Equal(3, small.Paints.Count);
    }

    [Theory]
    [InlineData("the same", "#FF0000 Red")]
    [InlineData("its set written another way", "#FF0000 Red")]
    [InlineData("another set", "")]
    [InlineData("another size", "")]
    [InlineData("another paint", "")]
    [InlineData("a medium", "")]
    [InlineData("two of one label", "")]
    [InlineData("the same label", "", "new")]
    public void Two_labels_share_what_is_known_of_a_colour_when_they_are_one_paint(string which, string expected, string known = "old")
    {
        var release = Release("n1/12ml", which == "a medium" ? "Gloss Medium" : "Red");
        release = which switch
        {
            "its set written another way" => release with { Set = "BASE" },
            "another set" => release with { Set = "Layer" },
            "another size" => release with { VolumeMl = 24 },
            "another paint" => release with { Lineage = "n9" },
            _ => release,
        };
        var other = Release("n1/12ml-b", "Rouge", code: "99100000005") with { ColourFamily = "Red" };
        var gradient = Yaml.Parse<Gradient>("{axis: horizontal, shows: thickness, stops: [{pos: 0, hex: '#FF0000'}, {pos: 1, hex: '#FFFFFF'}]}", "gradient");
        var small = new Small
        {
            New = [release, .. known == "new" ? [other] : Array.Empty<Release>()],
            Old = known == "old" ? [other, .. which == "two of one label" ? [Release("n1/12ml-c", "Crimson", code: "99100000006")] : Array.Empty<Release>()] : null,
            Published = [WasReleased($"{known}/rouge", "Rouge", "n1/12ml-b", "99100000005") with { Details = Was("", "", hex: "#FF0000").Details with { Gradient = gradient } }],
        };
        var details = small.Paints.Single(paint => paint.ReleaseKey == "n1/12ml").Details;
        Assert.Equal((expected, expected.Length > 0), ($"{details.Hex} {details.ColourFamily}".Trim(), details.Gradient is not null));
    }

    [Theory]
    [InlineData("the same", "#FF0000")]
    [InlineData("another name", "")]
    [InlineData("another paint", "")]
    [InlineData("another label", "", "old")]
    [InlineData("two colours", "")]
    public void Two_sizes_share_a_colour_when_they_are_one_paint_and_only_one_is_known(string which, string expected, string known = "new")
    {
        var large = Release("n1/24ml", which == "another name" ? "Rouge" : "Red", code: "99100000002") with { VolumeMl = 24, Lineage = which == "another paint" ? "n9" : "n1" };
        Release[] largest = which == "two colours" ? [Release("n1/48ml", "Red", code: "99100000003") with { VolumeMl = 48 }] : [];
        var small = new Small
        {
            New = [Release("n1/12ml", "Red"), .. known == "new" ? [large, .. largest] : Array.Empty<Release>()], Old = known == "old" ? [large] : null,
            Published =
            [
                WasReleased($"{known}/large", large.Name, "n1/24ml", "99100000002") with { Details = Was("", "", hex: "#FF0000").Details },
                .. largest.Select(release => WasReleased("new/largest", "Red", release.ReleaseKey, release.ProductCode!) with { Details = Was("", "", hex: "#EE0000").Details }),
            ],
        };
        Assert.Equal(expected, small.Paints.Single(paint => paint.ReleaseKey == "n1/12ml").Details.Hex);
    }

    [Fact]
    public void A_colour_goes_from_one_label_to_the_other_and_from_one_size_to_the_next()
    {
        var colour = Was("", "", hex: "#FF0000").Details;
        var small = new Small
        {
            New =
            [
                Release("n1/12ml", "Red"), Release("n1/24ml", "Red", code: "99100000002") with { VolumeMl = 24 }, Release("n1/48ml", "Red", code: "99100000007") with { VolumeMl = 48 },
                Release("n2/12ml", "Blue", code: "99100000003"), Release("n2/24ml", "Blue", code: "99100000004") with { VolumeMl = 24 },
            ],
            Old = [Release("n1/12ml", "Rouge", code: "99100000005"), Release("n2/12ml", "Bleu", code: "99100000006")],
            Published = [WasReleased("old/rouge", "Rouge", "n1/12ml", "99100000005") with { Details = colour }, WasReleased("new/red", "Red", "n1/48ml", "99100000007") with { Details = colour with { Hex = "#EE0000", HexBasis = HexBasis.GwTile } }, WasReleased("old/bleu", "Bleu", "n2/12ml", "99100000006") with { Details = colour with { Hex = "#0000FF", HexBasis = HexBasis.GwTile } }],
        };
        Assert.Equal(
        [
            // A tile shows the pot of one size.
            "new/blue-base-99100000003: #0000FF GwTile", "new/blue-base-99100000004:  ", "new/red-base-99100000001: #FF0000 ", "new/red-base-99100000002: #FF0000 ", "new/red: #EE0000 GwTile", "old/bleu: #0000FF GwTile", "old/rouge: #FF0000 ",
        ], small.Paints.Select(paint => $"{paint.Id}: {paint.Details.Hex} {paint.Details.HexBasis}").Order(StringComparer.Ordinal).ToList());
    }
}
