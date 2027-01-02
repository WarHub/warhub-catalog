using System.Globalization;
using WarHub.Catalog.Core;
using static WarHub.Catalog.Paints.Tests.Small;

namespace WarHub.Catalog.Paints.Tests;

public class ListedBrandTests
{
    [Theory]
    [InlineData("Red|A1|Base|#FF0000", "the same")]
    [InlineData(" \"RED\" |a1|BASE|#ff0000", "written another way")]
    [InlineData("Red|A1|Base|#EE0000", "with a corrected colour")]
    [InlineData("Red|A9|Base|#FF0000", "with another code, which the alias tells", "{aliases: {acme: {'Base|Red|A9|#FF0000': 'Base|Red|A1|#FF0000'}}}")]
    [InlineData("Dark Red|A1|Base|#FF0000", "under another name, which the alias tells", "{aliases: {acme: {'Base|Dark Red|A1|': 'Base|Red|A1|'}}}")]
    [InlineData("Red|A1|Base|#FF0000", "with a name that people gave it", "{acme: {Red|Base: {name: Dark Red}}}")]
    [InlineData("Red|A1|Base|#FF0000", "in the set that people put it in", "{acme: {Red|Base: {set: Base Two}}}")]
    public void A_published_paint_is_found_again(string row, string how, string overrides = "{}")
    {
        var small = new Small { Upstream = [row], Published = [Was("acme/kept", "Red", code: "A1", hex: "#FF0000")], Overrides = overrides };
        Assert.True(small.Paint is { Id: "acme/kept", FirstSeen: var day } && day == Yesterday, how);
        Assert.Equal(row.Split('|')[3], small.Paint.Details.Hex, ignoreCase: true);
    }

    [Theory]
    [InlineData("#FF0000")]
    [InlineData("#EE0000")]
    public void A_paint_with_another_code_is_another_paint(string hex) =>
        Assert.Equal(["acme/red", "acme/red-base"], new Small { Upstream = [$"Red|A9|Base|{hex}"], Published = [Was("acme/red", "Red", code: "A1", hex: "#FF0000")] }.Ids);

    [Fact]
    public void A_decision_names_a_paint_as_its_list_does_and_all_of_it_counts()
    {
        var small = new Small { Upstream = ["Red|A1|Base|#FF0000"], Overrides = "{acme: {Red|Base: {name: Dark Red, set: Base Two, productCode: B1, volumeMl: 5}}}" };
        Assert.Equal(("Dark Red", "Base Two", "B1", 5), (small.Paint.Name, small.Paint.Details.Set, small.Paint.ProductCode, small.Paint.Details.VolumeMl));
    }

    [Fact]
    public void A_decision_with_a_code_goes_before_the_one_for_all_paints_of_that_name()
    {
        const string Overrides = "{acme: {Red|Base: {volumeMl: 1}, Red|Base|A2: {volumeMl: 2}}}";
        Assert.Equal([1, 2], new Small { Upstream = ["Red|A1|Base|#FF0000", "Red|A2|Base|#FF0000"], Overrides = Overrides }.Paints.Select(paint => paint.Details.VolumeMl));
        Assert.Equal([1, 2], new Small { Published = [Was("acme/one", "Red", code: "A1"), Was("acme/two", "Red", code: "A2")], Overrides = Overrides }.Paints.Select(paint => paint.Details.VolumeMl));
    }

    [Fact]
    public void What_the_list_adds_to_a_paint_does_not_make_it_another()
    {
        var small = new Small { Upstream = ["Red|A1|Base|#FF0000", "Blue|B1|Base|#0000FF"], Published = [Was("acme/kept", "Red"), Was("acme/kept-too", "Blue", code: "B1")] };
        Assert.Equal(("A1", "#FF0000", 1), (small["acme/kept"].ProductCode, small["acme/kept"].Details.Hex, small.Paints.Count(paint => paint.Name == "Red")));
        Assert.Equal("#0000FF", small["acme/kept-too"].Details.Hex);
    }

    [Fact]
    public void Two_paints_of_one_name_set_and_code_are_told_by_their_colours()
    {
        var small = new Small { Upstream = ["Red|A1|Base|#EE0000", "Red|A1|Base|#FF0000"], Published = [Was("acme/bright", "Red", code: "A1", hex: "#FF0000"), Was("acme/dark", "Red", code: "A1", hex: "#EE0000")] };
        Assert.Equal(["acme/dark", "acme/bright"], small.Ids);
        Assert.Equal("#EE0000", small["acme/dark"].Details.Hex);
    }

    [Fact]
    public void A_paint_that_could_be_either_of_two_is_neither()
    {
        string[] rows = ["Red|A1|Base|#FF0000", "Red|A2|Base|#EE0000"];
        Assert.Equal(["acme/red-base-a1", "acme/red-base-a2", "acme/red"], new Small { Upstream = rows, Published = [Was("acme/red", "Red")] }.Ids);
        Assert.Equal(["acme/red-base", "acme/red", "acme/rouge"], new Small { Upstream = rows[..1], Published = [Was("acme/red", "Red"), Was("acme/rouge", "Red", hex: "#0000FF")] }.Ids);
        // Its colour says which it is.
        Assert.Equal(["acme/red-base", "acme/red"], new Small { Upstream = rows, Published = [Was("acme/red", "Red", hex: "#EE0000")] }.Ids);
    }

    [Fact]
    public void A_paint_that_no_source_names_stays_as_it_was_and_can_still_be_decided_on()
    {
        var small = new Small
        {
            Published = [Was("acme/red", "Red", code: "A1", hex: "#FF0000", ean: "9900000000011"), Was("acme/blue", "Blue")],
            Overrides = "{acme: {Blue|Base: {name: Navy Blue, isDiscontinued: true}}}",
        };
        Assert.Equal(("A1", "#FF0000", "9900000000011", Status.Current), (small["acme/red"].ProductCode, small["acme/red"].Details.Hex, small["acme/red"].Ean, small["acme/red"].Status));
        Assert.Equal(("Navy Blue", Status.Discontinued), (small["acme/blue"].Name, small["acme/blue"].Status));
    }

    [Theory]
    [InlineData("{acmee: {Red|Base: {volumeMl: 1}}}")]
    [InlineData("{aliases: {acmee: {}}}")]
    [InlineData("{retract: {acmee: []}}")]
    [InlineData("{formerIds: {acmee: {}}}")]
    [InlineData("{adopt: {acmee: {}}}")]
    public void A_decision_under_a_name_that_is_no_brand_is_a_fault(string overrides) =>
        Assert.Equal("data/paints/overrides.yaml: 'acmee' has no file in data/paints/makers", Assert.Throws<DataException>(() => new Small { Overrides = overrides }.Catalog).Message);

    [Fact]
    public void A_brand_has_a_makers_file_and_a_place_in_the_order() =>
        Assert.Equal("data/paints/brand-order.yaml: the brand old has no place in it\ndata/paints/brand-order.yaml: 'nwe' has no file in data/paints/makers",
            Assert.Throws<DataException>(() => PaintBuild.Run(new Small().Inputs with { BrandOrder = ["acme", "new", "nwe"] }, Small.Today, new())).Message);

    [Fact]
    public void A_decision_that_fits_no_paint_is_told()
    {
        var small = new Small { Upstream = ["Red|A1|Base|#FF0000"], Overrides = "{acme: {Red|Base: {volumeMl: 1}, Redd|Base: {volumeMl: 1}}}" };
        Assert.Equal(["overrides.yaml: 'Redd|Base' names no paint"], small.Notices);
        var renamed = new Small { Upstream = ["Red|A1|Base|#FF0000"], Overrides = "{aliases: {acme: {'Base|Red|A1|': 'Base|Rot|A1|', 'Base|Redd|A1|': 'Base|Rott|A1|'}}}" };
        Assert.Equal(["overrides.yaml: aliases: 'Base|Redd|A1|' names no paint"], renamed.Notices);
    }

    [Theory]
    [InlineData("Base|Oops|A2|#FF0001", "A2")]
    [InlineData("base|OOPS||#ff0001", null)]
    public void A_record_that_people_took_back_is_neither_kept_nor_taken_from_the_list(string key, string? publishedCode)
    {
        var small = new Small
        {
            Upstream = ["Oops|A2|Base|#0000FF", "Oops||Base|#FF0001"], Published = [Was("acme/blue", "Oops", code: "A2", hex: "#0000FF"), Was("acme/oops", "Oops", code: publishedCode, hex: "#ff0001", ean: "9900000000011")],
            Overrides = $"{{acme: {{Oops|Base: {{productCode: A2}}}}, retract: {{acme: ['{key}']}}}}",
        };
        // One of another colour is another record.
        Assert.Equal(["acme/blue"], small.Ids);
        // Whether its barcode may go is not asked here: the command looks for it among the products too.
        Assert.Empty(small.Faults);
    }

    [Theory]
    [InlineData("Base", "{}", "", "", null, "the range has no size")]
    [InlineData("Sized", "{}", "", "", "10 Pot", "the range")]
    [InlineData("Sized", "{}", "", "volumeMl: 20", "20 Pot", "the maker over the range")]
    [InlineData("Sized", "{}", "", "volumeMl: 20, container: tin", "20 Tin", "the maker over the range")]
    [InlineData("Sized", "volumeMl: 30", "", "volumeMl: 20", "30 Pot", "people over the maker")]
    [InlineData("Sized", "packaging: jar", "", "volumeMl: 20", "20 Jar", "people over the maker")]
    [InlineData("Base", "{}", "17 Dropper", "", "17 Dropper", "what was published, when nobody says anything")]
    [InlineData("Sized", "{}", "17 Dropper", "", "10 Pot", "the range over what was published")]
    [InlineData("Sized", "{}", "", "weightG: 35", "35 g", "a weight is another pot")]
    [InlineData("Sized", "weightG: 35, packaging: jar", "17 Dropper", "", "35 g Jar", "a weight is another pot")]
    [InlineData("Base", "volumeMl: 20", "", "weightG: 35, container: jar", "20 Jar", "a volume takes the place of a weight")]
    public void What_a_pot_holds(string set, string decided, string published, string stated, string? expected, string why)
    {
        var small = new Small
        {
            Upstream = [$"Red|A1|{set}|#FF0000"], Enrich = $"{{Red|{set}: {{source: mfr-acme, sourceUrl: https://a, {stated}}}}}", Overrides = $"{{acme: {{Red|{set}: {(decided == "{}" ? decided : $"{{{decided}}}")}}}}}",
            Published = published.Length == 0 ? [] : [Was("acme/red", "Red", set, "A1") with { Details = Was("", "", set).Details with { VolumeMl = 17, Container = Container.Dropper } }],
        };
        var details = small.Paint.Details;
        var held = $"{details.VolumeMl}{(details.WeightG is { } grams ? $"{grams} g" : "")} {details.Container}".Trim();
        Assert.True((expected ?? "") == held, $"{why}: {held}");
    }

    [Fact]
    public void Facts_are_taken_from_the_maker_then_from_the_archive_and_people_have_the_last_word()
    {
        const string Stated = "source: mfr-acme, sourceUrl: https://a, ean: '9900000000028', imageUrl: https://a/new.png, priceEur: 3.5, itemNumber: I-1, additionalEans: ['9900000000042']";
        var published = Was("acme/red", "Red", code: "A1", ean: "9900000000011") with { Url = "https://a/old", ImageUrl = "https://a/old.png", Skus = [new() { Code = "I-0" }], SoldSeparately = false, SupersededBy = "acme/gone", AdditionalEans = ["9900000000042"] };
        var small = new Small { Upstream = ["Red|A1|Base|#FF0000"], Enrich = $"{{Red|Base: {{{Stated}}}}}", Published = [published] };
        var paint = small.Paint;
        Assert.Equal(("9900000000028", "https://a", "https://a/new.png", 3.5m, "I-1"), (paint.Ean, paint.Url, paint.ImageUrl, paint.PriceEur, Assert.Single(paint.Skus).Code));
        // People still scan the old pot. What people once decided goes when they take it back.
        Assert.Equal(["9900000000011", "9900000000042"], paint.AdditionalEans);
        Assert.Equal((null, null), (paint.SoldSeparately, paint.SupersededBy));

        var decided = new Small
        {
            Upstream = small.Upstream, Enrich = small.Enrich, Published = small.Published,
            Overrides = "{acme: {Red|Base: {ean: '9900000000035', additionalEans: ['9900000000059'], hex: '#AA0000', role: texture}}}",
        }.Paint;
        Assert.Equal(("9900000000035", "#AA0000", HexBasis.Override, Role.Texture), (decided.Ean, decided.Details.Hex, decided.Details.HexBasis, decided.Role));
        Assert.Equal(["9900000000011", "9900000000028", "9900000000042", "9900000000059"], decided.AdditionalEans);

        var silent = new Small { Upstream = small.Upstream, Published = small.Published }.Paint;
        Assert.Equal(("9900000000011", "https://a/old", "https://a/old.png", "I-0"), (silent.Ean, silent.Url, silent.ImageUrl, Assert.Single(silent.Skus).Code));
    }

    [Theory]
    [InlineData("Usd 4 2026-01-01", "Usd 5 2026-05-05", "Usd 5 2026-05-05")]
    [InlineData("Usd 4 2026-01-01", "Usd 4 2026-05-05", "Usd 4 2026-05-05")] // it asked something else in between
    [InlineData("Usd 4 2026-01-01", "Eur 4 2026-05-05", "Eur 4 2026-05-05")]
    [InlineData("Usd 4 2026-01-01", "", "Usd 4 2026-01-01")]
    [InlineData("Usd 4 ", "Usd 4 2026-05-05", "Usd 4 2026-05-05")]
    [InlineData("Usd 4 ", "", "Usd 4 ")]
    [InlineData("", "", "")]
    public void A_price_and_its_day_stay_together(string published, string stated, string expected)
    {
        var fields = stated.Split(' ') is [var currency, var amount, var day] ? $"price{currency}: {amount}, priceDate: '{day}'" : "";
        var small = new Small { Upstream = ["Red|A1|Base|#FF0000"], Enrich = $"{{Red|Base: {{source: mfr-acme, {fields}}}}}", Published = [Priced(Was("acme/red", "Red", code: "A1"), published)] };
        Assert.Equal(Priced(small.Paint with { PriceUsd = null, PriceEur = null, PriceDate = null }, expected), small.Paint);

        static Paint Priced(Paint paint, string price) => price.Split(' ') is not [var currency, var amount, var day] ? paint : paint with
        {
            PriceUsd = currency == "Usd" ? decimal.Parse(amount, CultureInfo.InvariantCulture) : null,
            PriceEur = currency == "Eur" ? decimal.Parse(amount, CultureInfo.InvariantCulture) : null,
            PriceDate = day.Length > 0 ? DateOnly.Parse(day, CultureInfo.InvariantCulture) : null,
        };
    }

    [Fact]
    public void A_paint_takes_no_price_from_a_second_page_when_the_first_has_one()
    {
        var paint = new Small { Additions = "[{name: Red, set: Base, source: mfr-acme, sourceUrl: a, priceEur: 3, priceDate: '2026-01-01'}]", Enrich = "{Red|Base: {source: mfr-acme, priceUsd: 4, priceDate: '2026-05-05'}}" }.Paint;
        Assert.Equal((3m, null, new DateOnly(2026, 1, 1)), (paint.PriceEur, paint.PriceUsd, paint.PriceDate));
    }

    [Fact]
    public void A_gradient_that_was_published_stays_and_one_of_a_chart_takes_its_place()
    {
        string Stop(string hex) => $"{{axis: horizontal, shows: thickness, stops: [{{pos: 0, hex: '{hex}'}}, {{pos: 1, hex: '#FFFFFF'}}]}}";
        var published = Was("acme/red", "Red", code: "A1");
        published = published with { Details = published.Details with { Gradient = Yaml.Parse<Gradient>(Stop("#110000"), "gradient") } };
        var small = new Small { Upstream = ["Red|A1|Base|#FF0000"], Published = [published] };
        Assert.Equal("#110000", small.Paint.Details.Gradient!.Stops[0].Hex);
        var charted = new Small { Upstream = small.Upstream, Published = small.Published, Swatches = $"{{Red|Base|A1: {{chart: c, source: s, confidence: high, method: pdf-chart, gradient: {Stop("#220000")}}}}}" };
        Assert.Equal("#220000", charted.Paint.Details.Gradient!.Stops[0].Hex);
    }

    [Fact]
    public void A_barcode_that_was_published_on_the_wrong_paint_goes_to_the_right_one()
    {
        const string Rest = "source: mfr-acme, sourceUrl: https://a";
        var small = new Small
        {
            Upstream = ["Red|A1|Base|#FF0000", "Blue|A2|Base|#0000FF"], Published = [Was("acme/red", "Red", code: "A1", ean: "9900000000028"), Was("acme/blue", "Blue", code: "A2")],
            Enrich = $"{{Red|Base: {{ean: '9900000000011', {Rest}}}, Blue|Base: {{ean: '9900000000028', {Rest}}}}}",
        };
        Assert.Equal(("9900000000011", 0, "9900000000028"), (small["acme/red"].Ean, small["acme/red"].AdditionalEans.Count, small["acme/blue"].Ean));
    }

    [Theory]
    [InlineData("Base", Status.Current, "", "{}", Status.Current)]
    [InlineData("Base (discontinued)", Status.Current, "", "{}", Status.Discontinued)]
    [InlineData("Base (discontinued)", Status.Current, "status: current, ", "{}", Status.Current)]
    [InlineData("Base", Status.Discontinued, "", "{}", Status.Discontinued)]
    [InlineData("Base", Status.Discontinued, "status: suspected-discontinued, ", "{}", Status.Discontinued)]
    [InlineData("Base", Status.SuspectedDiscontinued, "", "{}", Status.Current)]
    [InlineData("Base", Status.Current, "", "{isDiscontinued: true}", Status.Discontinued)]
    [InlineData("Base", Status.Discontinued, "", "{isDiscontinued: false}", Status.Current)]
    [InlineData("Base", Status.Current, "status: suspected-discontinued, ", "{isDiscontinued: false}", Status.Current)]
    [InlineData("Base", Status.Current, "status: upcoming, ", "{isDiscontinued: false}", Status.Upcoming)]
    public void Whether_a_paint_is_still_made(string set, Status published, string stated, string decided, Status expected)
    {
        var small = new Small
        {
            Upstream = [$"Red|A1|{set}|#FF0000"], Published = [Was("acme/red", "Red", set, "A1") with { Status = published }],
            Enrich = $"{{Red|{set}: {{{stated}source: mfr-acme, sourceUrl: https://a}}}}", Overrides = $"{{acme: {{Red|{set}: {decided}}}}}",
        };
        Assert.Equal((expected, null), (small.Paint.Status, small.Paint.StatusBasis));
    }

    [Fact]
    public void A_code_comes_from_the_maker_alone_and_only_when_no_other_paint_has_it_or_would_get_it()
    {
        string Entry(string name, string code, string source = "mfr-acme") => $"{name}|Base: {{sku: {code}, source: {source}, sourceUrl: https://a}}";
        var small = new Small
        {
            Upstream = ["Red|null|Base|#FF0000", "Blue||Base|#0000FF", "Green||Base|#00FF00", "Grey||Base|#888888", "Black||Base|#000000", "White|C5|Base|#FFFFFF"],
            Enrich = $"{{{Entry("Red", "C1")}, {Entry("Blue", "C2", "store-one")}, {Entry("Green", "C3")}, {Entry("Grey", "c3")}, {Entry("Black", "C5")}, {Entry("White", "C6")}}}",
        };
        Assert.Equal("Black  Blue  Green  Grey  Red C1 White C5", string.Join(' ', small.Paints.Select(paint => $"{paint.Name} {paint.ProductCode}")));
    }

    [Fact]
    public void An_entry_that_could_mean_two_paints_means_the_one_with_its_code_or_none()
    {
        const string Rest = "source: mfr-acme, sourceUrl: https://a";
        string[] rows = ["Black|A1|Base|#000000", "Black|A2|Base|#010101"];
        Assert.All(new Small { Upstream = rows, Enrich = $"{{Black|Base: {{priceEur: 1, {Rest}}}}}" }.Paints, paint => Assert.Null(paint.PriceEur));
        Assert.Equal([null, 1m], new Small { Upstream = rows, Enrich = $"{{Black|Base: {{priceEur: 1, sku: A2, {Rest}}}}}" }.Paints.Select(paint => paint.PriceEur).ToList());
        Assert.Equal([2m, 1m], new Small { Upstream = rows, Enrich = $"{{Black|Base: {{priceEur: 1, sku: A2, {Rest}}}, Black|Base|A1: {{priceEur: 2, {Rest}}}}}" }.Paints.Select(paint => paint.PriceEur).ToList());
        Assert.Equal([null, 2m], new Small { Upstream = rows, Enrich = $"{{Black|Base: {{priceEur: 1, sku: A2, {Rest}}}, Black|Base|A2: {{priceEur: 2, {Rest}}}}}" }.Paints.Select(paint => paint.PriceEur).ToList());
    }

    [Fact]
    public void An_entry_of_two_paints_that_only_their_colours_tell_apart_means_neither()
    {
        var small = new Small { Upstream = ["Black|A1|Base|#000000", "Black|A1|Base|#010101"], Enrich = "{Black|Base|A1: {priceEur: 1, source: mfr-acme, sourceUrl: https://a}}" };
        Assert.All(small.Paints, paint => Assert.Null(paint.PriceEur));
    }

    [Fact]
    public void The_harvest_adds_paints_that_are_not_there_yet()
    {
        var small = new Small
        {
            Upstream = ["Red|A1|Base|#FF0000"],
            Additions = """
                [{name: Red, set: Base, productCode: a1, source: mfr-acme, sourceUrl: https://a, priceEur: 1},
                {name: Gold, set: Metals, productCode: A2, source: mfr-acme, sourceUrl: https://a, itemNumber: I-1, additionalItemNumbers: [I-2], volumeMl: 12, soldSeparately: false, status: discontinued},
                {name: Navy, set: Base, source: acme-list, sourceUrl: https://a, ean: '9900000000011', status: upcoming, soldSeparately: false, volumeMl: 8, container: jar}]
                """,
            Overrides = "{acme: {Navy|Base: {hex: '#000080'}}}",
        };
        Assert.Equal(["acme/red", "acme/navy", "acme/gold"], small.Ids.OrderByDescending(id => id == "acme/red").ThenByDescending(id => id, StringComparer.Ordinal).ToList());
        Assert.Equal(1, small["acme/red"].PriceEur);
        var gold = small["acme/gold"];
        Assert.Equal((12, false, Status.Discontinued, "I-1 I-2"), (gold.Details.VolumeMl, gold.SoldSeparately, gold.Status, string.Join(' ', gold.Skus.Select(sku => sku.Code))));
        var navy = small["acme/navy"];
        Assert.Equal(("9900000000011", Status.Upcoming, false, 8, Container.Jar, "#000080"), (navy.Ean, navy.Status, navy.SoldSeparately, navy.Details.VolumeMl, navy.Details.Container, navy.Details.Hex));
    }

    [Fact]
    public void A_paint_that_the_list_takes_up_keeps_what_its_makers_shop_says_of_it()
    {
        var small = new Small
        {
            Upstream = ["Red||Base|#FF0000", "Blue|PB 60|Base|#0000FF", "Pink|A3|Base (discontinued)|#FF00FF"],
            Additions = """
                [{name: Red, set: Base, productCode: A1, volumeMl: 60, container: bottle, ean: '9900000000011', soldSeparately: false, source: mfr-acme, sourceUrl: https://a},
                {name: Blue, set: Base, type: Ink, finish: Gloss, status: suspected-discontinued, itemNumber: I-1, source: mfr-acme, sourceUrl: https://a},
                {name: Pink, set: Base (discontinued), productCode: A3, source: mfr-acme, sourceUrl: https://a}]
                """,
            Published = [Was("acme/kept", "Red", code: "A1", hex: "#EE0000", ean: "9900000000011"), Was("acme/kept-too", "Blue")],
        };
        var red = small["acme/kept"];
        Assert.Equal(("A1", 60, Container.Bottle, "9900000000011", false, "#FF0000"), (red.ProductCode, red.Details.VolumeMl, red.Details.Container, red.Ean, red.SoldSeparately, red.Details.Hex));
        var blue = small["acme/kept-too"];
        Assert.Equal(("PB 60", "Ink", "Gloss", Status.SuspectedDiscontinued, "I-1"), (blue.ProductCode, blue.Details.Type, blue.Details.Finish, blue.Status, Assert.Single(blue.Skus).Code));
        // A shop that says nothing of the status does not take back what the list says.
        Assert.Equal((3, Status.Discontinued), (small.Paints.Count, small.Paints.Single(paint => paint.Name == "Pink").Status));
    }

    [Fact]
    public void A_paint_of_a_shop_that_could_be_either_of_two_is_neither()
    {
        string Added(string code) => $"{{name: Red, set: Base, productCode: {code}, priceEur: 1, source: mfr-acme, sourceUrl: https://a}}";
        // The list has one Red without a code, and the shop has two.
        var two = new Small { Upstream = ["Red||Base|#FF0000"], Additions = $"[{Added("A1")}, {Added("A2")}]" };
        Assert.Equal([null, 1m, 1m], two.Paints.OrderBy(paint => paint.ProductCode, StringComparer.Ordinal).Select(paint => paint.PriceEur).ToList());
        // The list has two with one code.
        Assert.All(new Small { Upstream = ["Red|A1|Base|#FF0000", "Red|A1|Base|#EE0000"], Additions = $"[{Added("A1")}]" }.Paints, paint => Assert.Null(paint.PriceEur));
    }

    [Fact]
    public void A_set_that_the_list_calls_otherwise_is_the_one_we_have()
    {
        var small = new Small
        {
            Maker = "arcturusSets: {Base Vol. 1: Base, Base Vol. 2: Base, Base Vol. 3: Base}", Upstream = ["Red|AB01|Base Vol. 1|#FF0000", "Bleu||Base Vol. 2|#0000FF"],
            Published = [Was("acme/red", "Red", code: "AB-01"), Was("acme/blue", "Blue", code: "AB-02")],
            // A decision goes by our name of the set.
            Overrides = "{acme: {Bleu|Base: {name: Blue, productCode: AB-02}}}",
        };
        Assert.Equal(["acme/blue", "acme/red"], small.Ids);
        Assert.Equal(("AB-01", "Base", "#FF0000"), (small["acme/red"].ProductCode, small["acme/red"].Details.Set, small["acme/red"].Details.Hex));
        Assert.Equal(["data/paints/makers/acme.yaml: arcturusSets: the list has no set 'Base Vol. 3'"], small.Notices);
    }

    [Fact]
    public void A_set_that_lists_paints_again_is_left_out_but_for_what_stands_only_there()
    {
        var small = new Small
        {
            Maker = "arcturusRepeats: [Wartime, Modern]",
            Upstream = ["Red|A1|Base|#FF0000", "Blue||Base|#0000FF", "Red|A-1|Wartime|#FF0000", "BLUE||Wartime|#0000FF", "Red|A2|Wartime|#EE0000"],
        };
        Assert.Equal(["Blue  Base", "Red A1 Base", "Red A2 Wartime"], small.Paints.Select(paint => $"{paint.Name} {paint.ProductCode} {paint.Details.Set}").Order(StringComparer.Ordinal).ToList());
        Assert.Contains("data/paints/makers/acme.yaml: arcturusRepeats: 'Wartime' has 1 that stand in no other set: Red", small.Notices, StringComparer.Ordinal);
        Assert.Contains("data/paints/makers/acme.yaml: arcturusRepeats: the list has no set 'Modern'", small.Notices, StringComparer.Ordinal);
    }

    [Fact]
    public void New_paints_with_the_name_or_code_of_a_published_one_are_told()
    {
        var small = new Small
        {
            Upstream = ["Red-Brown||Inks|#FF0000", "Navy|A 2|Inks|#0000FF", "Green|A3|Inks|#00FF00", "Grey|A4|Metals|#888888", "Black|A5|Base|#000000"],
            Published = [Was("acme/red", "Red Brown", code: "A1"), Was("acme/blue", "Blue", code: "A2"), Was("acme/black", "Black", code: "A5")],
        };
        Assert.Equal(["2 of the 3 new paints in 'Inks' have the name or code of a published one (the first: acme/red), and may be the same: Red-Brown, Navy"], small.Notices);
    }

    [Fact]
    public void A_range_that_its_maker_ended_takes_no_new_paint_from_the_list()
    {
        var small = new Small
        {
            Upstream = ["Red|A1|Ended|#FF0000", "Rouge|A2|Ended|#EE0000", "Blue|A3|Ended|#0000FF", "Green|A4|Base|#00FF00"],
            Published = [Was("acme/red", "Red", "Ended"), Was("acme/dark-red", "Dark Red", "Ended"), Was("acme/gone", "Gone", "Ended")],
            Overrides = "{acme: {Rouge|Ended: {name: Dark Red}}}",
        };
        Assert.Equal(["acme/dark-red", "acme/gone", "acme/green", "acme/red"], small.Ids.Order(StringComparer.Ordinal).ToList());
        Assert.Equal(["'Ended' is closed. The list has 1 there that we do not, left out: Blue"], small.Notices);
    }

    [Fact]
    public void Every_fact_of_an_addition_and_of_an_entry_reaches_its_paint()
    {
        string Facts(string first, string more) => $"ean: '{first}', additionalEans: ['9900000000028'], itemNumber: I-1, imageUrl: https://a/1.png, priceGbp: 1, priceUsd: 2, priceEur: 3, "
            + $"weightG: 30, container: jar, supersededBy: Red|Base, status: discontinued, source: mfr-acme, sourceUrl: https://a{more}";
        string Enriched(string facts) => $"{{Blue|Sized: {{{facts}}}}}";
        string Text(Small small) => Yaml.Write(small["acme/blue"] with { Details = small["acme/blue"].Details with { Hex = "" } });
        const string Red = "Red|A1|Base|#FF0000", Blue = "Blue|B1|Sized|#000000", Ean = "9900000000011";

        var addition = $"[{{name: Blue, set: Sized, productCode: B1, {Facts(Ean, "")}}}]";
        var added = Text(new() { Upstream = [Red], Additions = addition });
        Assert.Equal("""
            name: Blue
            id: acme/blue
            status: discontinued
            role: colour
            firstSeen: '2026-12-25'
            productCode: B1
            ean: '9900000000011'
            additionalEans: ['9900000000028']
            skus:
              - {code: I-1}
            url: https://a
            imageUrl: https://a/1.png
            priceGbp: 1.0
            priceUsd: 2.0
            priceEur: 3.0
            supersededBy: acme/red
            details: {set: Sized, hex: '', weightG: 30, container: jar, type: Standard}

            """, added);
        Assert.Equal(added, Text(new() { Upstream = [Red, Blue], Enrich = Enriched(Facts(Ean, "")) }));
        var older = Was("acme/blue", "Blue", "Sized", "B1", ean: Ean) with { FirstSeen = Today, Url = "https://a/9", ImageUrl = "https://a/9.png", PriceGbp = 9, PriceUsd = 9, PriceEur = 9, Skus = [new() { Code = "I-9" }] };
        Assert.Equal(added, Text(new() { Upstream = [Red, Blue], Enrich = Enriched(Facts(Ean, "")), Published = [older] }));
        // Where both speak the addition counts, but what the pot holds and whether it is sold are what the maker says now.
        const string Other = "ean: '9900000000035', itemNumber: I-9, imageUrl: https://a/9.png, priceGbp: 9, priceUsd: 9, priceEur: 9, supersededBy: None|Base, source: store-one, sourceUrl: https://b";
        Assert.Equal(added, Text(new() { Upstream = [Red], Additions = addition, Enrich = Enriched(Other) }));
        var now = new Small { Additions = addition.Replace("supersededBy: Red|Base, ", "", StringComparison.Ordinal), Enrich = Enriched("volumeMl: 15, status: upcoming, source: mfr-acme, sourceUrl: https://a") }.Paint;
        Assert.Equal((15, null, Status.Upcoming), (now.Details.VolumeMl, now.Details.WeightG, now.Status));
    }

    [Fact]
    public void What_a_source_no_longer_says_of_a_paint_is_kept()
    {
        var published = Was("acme/red", "Red", code: "A1", ean: "9900000000011") with
        {
            AdditionalEans = ["9900000000028"], Url = "https://a/red", ImageUrl = "https://a/1.png", PriceGbp = 1, PriceUsd = 2, PriceEur = 3, PriceCad = 4, Skus = [new() { Code = "I-1" }],
            Details = Was("", "").Details with { Hex = "#010203", HexBasis = HexBasis.Chart, WeightG = 30, Container = Container.Jar },
        };
        Assert.Equal(Yaml.Write(published), Yaml.Write(new Small { Additions = "[{name: Red, set: Base, productCode: A1, source: the-list, sourceUrl: https://a}]", Published = [published] }.Paint));
    }

    [Theory]
    [InlineData("mfr-acme", "https://a/red")]
    [InlineData("mfr-acme+store-one", "https://a/red")]
    [InlineData("the-list", null)]
    [InlineData("store-one", null)]
    public void Only_a_page_of_the_maker_is_the_page_of_a_paint(string source, string? page)
    {
        var facts = $"source: {source}, sourceUrl: https://a/red";
        Assert.Equal(page, new Small { Additions = $"[{{name: Red, set: Base, {facts}}}]" }.Paint.Url);
        Assert.Equal(page, new Small { Upstream = ["Red|A1|Base|#FF0000"], Enrich = $"{{Red|Base: {{{facts}}}}}" }.Paint.Url);
    }

    [Theory]
    [InlineData("", "{}", "")] // nobody shows another
    [InlineData("", "{Red|Base|A1: {hex: '#E72EBA', method: stated, chart: c, source: s, confidence: high}}", "")] // the source is still wrong
    [InlineData("", "{Red|Base|A1: {hex: '#EE0000', method: stated, chart: c, source: s, confidence: high}}", "#EE0000")]
    [InlineData("Red|A1|Base|#E72EBA", "{Red|Base|A1: {hex: '#EE0000', method: stated, chart: c, source: s, confidence: high}}", "#EE0000")] // the list is the wrong one
    [InlineData("Red|A1|Base|#FF0000", "{}", "#FF0000")]
    public void A_colour_that_was_a_mistake_goes_and_makes_room_for_the_right_one(string row, string swatches, string hex)
    {
        var small = new Small
        {
            Upstream = row.Length > 0 ? [row] : [],
            Additions = row.Length > 0 ? "[]" : "[{name: Red, set: Base, productCode: A1, source: mfr-acme, sourceUrl: https://a}]",
            Published = [Was("acme/red", "Red", code: "A1", hex: "#E72EBA")],
            Overrides = "{acme: {Red|Base|A1: {wrongHex: '#E72EBA'}}}",
            Swatches = swatches,
        };
        Assert.Equal(("acme/red", hex), (small.Paint.Id, small.Paint.Details.Hex));
    }

    [Fact]
    public void Who_else_states_a_paint_is_told_until_the_maker_does()
    {
        const string Rest = "set: Base, productCode: A1, source: the-list, sourceUrl: https://a";
        var red = new Small { Additions = $"[{{name: Red, {Rest}, statedBy: shop}}]" }.Paint;
        Assert.Equal(StatedBy.Shop, red.StatedBy);
        Assert.Null(new Small { Additions = $"[{{name: Red, {Rest}}}]", Published = [red] }.Paint.StatedBy);
        Assert.Null(new Small { Upstream = ["Red|A1|Base|#FF0000"], Additions = $"[{{name: Red, {Rest}, statedBy: shop}}]" }.Paint.StatedBy);
    }

    [Theory]
    [InlineData("#112233", HexBasis.Chart, "#112233", HexBasis.Chart)] // the maker's stays
    [InlineData("#112233", null, "#112233", null)]
    [InlineData("#112233", HexBasis.Community, "#EE0000", HexBasis.Shop)]
    [InlineData("#112233", HexBasis.Estimate, "#EE0000", HexBasis.Shop)]
    [InlineData("", null, "#EE0000", HexBasis.Shop)]
    public void A_colour_of_a_shop_fills_an_empty_one_and_changes_none_of_the_maker(string was, HexBasis? wasBasis, string hex, HexBasis? basis)
    {
        var red = Was("acme/red", "Red", code: "A1", hex: was);
        var small = new Small
        {
            Additions = "[{name: Red, set: Base, productCode: A1, source: the-list, sourceUrl: https://a}]",
            Published = [red with { Details = red.Details with { HexBasis = wasBasis } }],
            Swatches = "{Red|Base|A1: {hex: '#EE0000', method: stated-by-shop, chart: c, source: s, confidence: high}}",
        };
        Assert.Equal((hex, basis), (small.Paint.Details.Hex, small.Paint.Details.HexBasis));
    }

    [Fact]
    public void A_colour_of_the_list_takes_the_place_of_a_shops()
    {
        var red = Was("acme/red", "Red", code: "A1", hex: "#FF0000");
        foreach (var listed in (string[])["#FF0000", "#FF0001"])
        {
            var details = new Small { Upstream = [$"Red|A1|Base|{listed}"], Published = [red with { Details = red.Details with { HexBasis = HexBasis.Shop } }] }.Paint.Details;
            Assert.Equal((listed, null), (details.Hex, details.HexBasis));
        }
    }

    [Theory]
    [InlineData("#FF0000", "#FF0000", HexBasis.Chart)]
    [InlineData("#FF0001", "#FF0001", null)]
    public void The_colour_of_the_list_wins_and_one_that_a_chart_had_too_still_says_so(string listed, string hex, HexBasis? basis)
    {
        var red = Was("acme/red", "Red", code: "A1", hex: "#FF0000");
        var paint = new Small { Upstream = [$"Red|A1|Base|{listed}"], Published = [red with { Details = red.Details with { HexBasis = HexBasis.Chart } }] }.Paint;
        Assert.Equal(("acme/red", hex, basis), (paint.Id, paint.Details.Hex, paint.Details.HexBasis));
    }

    [Theory]
    [InlineData("Ab-1", "AB-1")]
    [InlineData("AB1", "AB-1")]
    [InlineData("A B 1", "AB1")]
    public void A_code_that_is_written_in_another_way_stays_as_it_was_published(string listed, string published)
    {
        var paint = new Small { Upstream = [$"Red|{listed}|Base|#FF0000"], Published = [Was("acme/kept", "Red", code: published)] }.Paint;
        Assert.Equal(("acme/kept", published), (paint.Id, paint.ProductCode));
    }

    [Fact]
    public void A_paint_that_is_added_is_the_same_in_another_spelling_or_under_the_name_that_people_gave_it()
    {
        string Added(string name) => $"{{name: {name}, set: Base, productCode: A1, source: mfr-acme, sourceUrl: https://a}}";
        var small = new Small { Upstream = ["Red|A1|Base|#FF0000"], Additions = $"[{Added("' Red'")}, {Added("Rouge")}, {Added("Dark Red")}, {Added("dark  red")}]", Overrides = "{acme: {Rouge|Base: {name: Dark Red}}}" };
        Assert.Equal(["Dark Red", "Red"], small.Paints.Select(paint => paint.Name).ToList());
    }

    [Fact]
    public void A_paint_that_people_renamed_is_what_its_maker_says_of_it_from_the_first_run_on()
    {
        var small = new Small
        {
            Additions = "[{name: Rouge, set: Base, type: Ink, finish: Gloss, source: mfr-acme, sourceUrl: https://a}]", Overrides = "{acme: {Rouge|Base: {name: Red}}}",
        };
        Assert.Equal(("Red", "Ink", "Gloss"), (small.Paint.Name, small.Paint.Details.Type, small.Paint.Details.Finish));
    }

    [Fact]
    public void A_decision_that_was_carried_out_does_not_rename_the_paint_that_has_the_old_name_now()
    {
        var small = new Small { Published = [Was("acme/red", "Dark Red"), Was("acme/red-2", "Red"), Was("acme/blue", "Navy")], Overrides = "{acme: {Red|Base: {name: Dark Red, volumeMl: 9}, Blue|Base: {name: Navy, role: texture}}}" };
        Assert.Equal(("Dark Red", 9, "Red", null), (small["acme/red"].Name, small["acme/red"].Details.VolumeMl, small["acme/red-2"].Name, small["acme/red-2"].Details.VolumeMl));
        // What people decided counts as long as they say it.
        Assert.Equal(Role.Texture, small["acme/blue"].Role);
    }

    [Theory]
    [InlineData("10.001", "9900000100018")]
    [InlineData("10001", "9900000100018")]
    [InlineData("1001", "9900000010010")]
    [InlineData("101", "9900000001018")]
    [InlineData("X101", null)]
    [InlineData("AMIG1001", "9900000010010")]
    [InlineData("X-10001", "9900000100018")]
    [InlineData("X-1001", null)]
    [InlineData("100010", null)]
    public void Where_barcodes_are_made_of_codes_a_paint_has_its_own_before_any_that_a_shop_states(string code, string? barcode)
    {
        var small = new Small { Maker = "barcodeBlock: '9900000'\nbarcodeCodes: '.*'", Upstream = [$"Red|{code}|Base|#FF0000"] };
        Assert.Equal(barcode, small.Paint.Ean);
        Assert.Null(new Small { Upstream = small.Upstream }.Paint.Ean);
        Assert.Equal(barcode ?? "9900000000028", new Small { Maker = small.Maker, Upstream = small.Upstream, Enrich = $"{{Red|Base: {{ean: '9900000000028', source: mfr-acme, sourceUrl: https://a}}}}" }.Paint.Ean);
    }

    [Theory]
    [InlineData("X-1001", "9900000910013")]
    [InlineData("YY501", "9900000805012")]
    [InlineData("X-10001", "9900000100018")]
    [InlineData("X-501", null)]
    [InlineData("Z-1001", null)]
    [InlineData("AMIG1001", "9900000010010")]
    [InlineData("3001", "9900000300104")]
    [InlineData("93012", "9900000009120")]
    public void A_code_can_have_other_digits_in_the_barcode_than_its_own(string code, string? barcode) =>
        Assert.Equal(barcode, new Small
        {
            Maker = "barcodeBlock: '9900000'\nbarcodeCodes: '.*'\nbarcodeNumbers: {'X-([0-9]+)': '9\\1', 'YY([0-9]{3})': '80\\1', '(3[0-9]{3})': '\\10', '930([0-9]{2})': '009\\1'}",
            Upstream = [$"Red|{code}|Base|#FF0000"],
        }.Paint.Ean);

    [Fact]
    public void A_paint_whose_code_is_no_item_number_has_the_barcode_of_its_item_number_when_nobody_states_one()
    {
        var small = new Small
        {
            Maker = "barcodeBlock: '9900000'\nbarcodeCodes: '85[0-9]{3}'", Upstream = ["Red|TS-1|Sprays|#FF0000", "Blue|TS-2|Sprays|#0000FF", "Pink|TS-3|Sprays|#FF00FF"],
            Enrich = "{Red|Sprays: {itemNumber: '85001', source: mfr-acme, sourceUrl: https://a}, Blue|Sprays: {itemNumber: '85002', ean: '9900000000028', source: mfr-acme, sourceUrl: https://a}, "
                + "Pink|Sprays: {itemNumber: '86003', source: mfr-acme, sourceUrl: https://a}}",
        };
        Assert.Equal(("9900000850012", "9900000000028", null), (small["acme/red"].Ean, small["acme/blue"].Ean, small["acme/pink"].Ean));
    }

    [Fact]
    public void Where_no_source_confirms_the_rule_a_paint_has_only_a_barcode_that_somebody_states()
    {
        var small = new Small
        {
            Maker = "barcodeBlock: '9900000'\nbarcodeCodes: '0?1[0-9]{3}'", Upstream = ["Red|1001|Base|#FF0000", "Blue|21001|Base|#0000FF", "Pink|21002|Base|#FF00FF", "Grey||Base|#888888"],
            Enrich = "{Pink|Base: {ean: '9900000210027', source: mfr-acme, sourceUrl: https://a}}",
        };
        Assert.Equal(("9900000010010", null, "9900000210027", null), (small["acme/red"].Ean, small["acme/blue"].Ean, small["acme/pink"].Ean, small["acme/grey"].Ean));
        Assert.Null(new Small { Maker = "barcodeBlock: '9900000'", Upstream = ["Red|1001|Base|#FF0000"] }.Paint.Ean);
    }

    [Fact]
    public void A_paint_that_comes_in_a_box_or_was_labelled_anew_has_no_barcode_of_its_own()
    {
        var small = new Small
        {
            Maker = "barcodeBlock: '9900000'\nbarcodeCodes: '.*'", Upstream = ["Red|1001|Base|#FF0000", "Old Red|1001|Base|#FF0000"], Overrides = "{acme: {Old Red|Base: {supersededBy: acme/red}}}",
            Additions = "[{name: Gold, set: Metals, productCode: '10.002', soldSeparately: false, source: mfr-acme, sourceUrl: https://a}]",
        };
        Assert.Equal((null, null, "9900000010010"), (small["acme/gold"].Ean, small["acme/old-red"].Ean, small["acme/red"].Ean));
    }

    [Fact]
    public void The_paints_of_a_range_that_comes_in_boxes_are_not_sold_alone()
    {
        var small = new Small
        {
            Maker = "barcodeBlock: '9900000'\nbarcodeCodes: '.*'", Upstream = ["Red|1001|Boxed|#FF0000", "Pink|1003|Base|#FF00FF"],
            Additions = "[{name: Blue, set: Boxed, productCode: '1002', soldSeparately: true, source: mfr-acme, sourceUrl: https://a}]",
        };
        Assert.Equal((false, null), (small["acme/red"].SoldSeparately, small["acme/red"].Ean));
        Assert.Equal((true, "9900000010027"), (small["acme/blue"].SoldSeparately, small["acme/blue"].Ean)); // the maker says more of this one
        Assert.Equal((null, "9900000010034"), (small["acme/pink"].SoldSeparately, small["acme/pink"].Ean));
    }

    [Fact]
    public void A_colour_from_a_chart_fills_what_is_empty()
    {
        const string Rest = "chart: c, source: s, confidence: high";
        var small = new Small
        {
            Upstream = ["Red|A1|Base|#FF0000"], Published = [Was("acme/blue", "Blue", code: "A2"), Was("acme/green", "Green", code: "A3", hex: "#00FF00")],
            Added = ["Pink|Base"],
            Additions = "[{name: Blue, set: Base, productCode: A2, source: mfr-acme, sourceUrl: https://a}, {name: Green, set: Base, productCode: A3, source: mfr-acme, sourceUrl: https://a}]",
            Swatches = $"{{Red|Base|A1: {{hex: '#EE0000', method: pdf-chart, {Rest}}}, Blue|Base|A2: {{hex: '#0000EE', method: svg-fill, {Rest}}}, Pink|Base: {{hex: '#EE00EE', method: pdf-chart, {Rest}}}}}",
        };
        Assert.Equal(("#FF0000", null), (small["acme/red"].Details.Hex, small["acme/red"].Details.HexBasis));
        Assert.Equal(("#0000EE", HexBasis.SvgFill), (small["acme/blue"].Details.Hex, small["acme/blue"].Details.HexBasis));
        Assert.Equal("#00FF00", small["acme/green"].Details.Hex);
        Assert.Equal(HexBasis.Chart, small["acme/pink"].Details.HexBasis);
    }

    [Fact]
    public void A_chart_that_people_trust_counts_before_the_list_for_a_paint_that_covers()
    {
        const string Rest = "method: pdf-chart, source: s, confidence: high";
        var small = new Small
        {
            Maker = "chartsBeforeList: [own, gone]", Upstream = ["Red|A1|Base|#FF0000", "Blue|A2|Base|#0000FF", "Red Wash|A3|Base|#880000", "Gold|A4|Base|#CCAA00", "Pink|A5|Base|#FF00FF"],
            Overrides = "{acme: {Pink|Base: {hex: '#FF11FF'}}}",
            Swatches = $"{{Red|Base|A1: {{hex: '#EE0000', chart: own, {Rest}}}, Blue|Base|A2: {{hex: '#0000EE', chart: other, {Rest}}}, Red Wash|Base|A3: {{hex: '#770000', chart: own, {Rest}}}, Gold|Base|A4: {{hex: '#BB9900', chart: own, {Rest}}}, Pink|Base|A5: {{hex: '#EE00EE', chart: own, {Rest}}}}}",
        };
        Assert.Equal(("#EE0000", HexBasis.Chart), (small["acme/red"].Details.Hex, small["acme/red"].Details.HexBasis));
        Assert.Equal(["#0000FF", "#880000", "#CCAA00", "#FF11FF"], (string[])[.. new[] { "acme/blue", "acme/red-wash", "acme/gold", "acme/pink" }.Select(id => small[id].Details.Hex)]);
        Assert.Equal(["data/paints/makers/acme.yaml: chartsBeforeList: no colour was read off the chart 'gone'"], small.Notices);
    }

    [Theory]
    [InlineData("item-image", "photos", "#770000", "#BB9900")]
    [InlineData("item-image", "other", "#880000", "#CCAA00")]
    [InlineData("grid-image", "photos", "#880000", "#CCAA00")] // one print of many
    public void Pictures_of_each_paint_that_people_trust_count_before_the_list_for_inks_and_metals_too(string method, string trusted, string wash, string gold)
    {
        var small = new Small
        {
            Maker = $"chartsBeforeList: [{trusted}]", Upstream = ["Red Wash|A3|Base|#880000", "Gold|A4|Base|#CCAA00"],
            Swatches = $"{{Red Wash|Base|A3: {{hex: '#770000', chart: photos, method: {method}}}, Gold|Base|A4: {{hex: '#BB9900', chart: photos, method: {method}}}}}",
        };
        Assert.Equal((wash, gold), (small["acme/red-wash"].Details.Hex, small["acme/gold"].Details.Hex));
    }

    [Theory]
    [InlineData("#7A5C2A", "", "#7A5C2A", true)] // the colour of the list is in the run
    [InlineData("#62732F", "", "#62732F", false)]
    [InlineData("#62732F", "chartsBeforeList: [photos]", "#C09A40", true)]
    [InlineData("#7A5C2A", "chartsBeforeList: [photos]", "#7A5C2A", true)]
    public void A_metal_takes_the_run_that_holds_its_colour_or_both_from_a_chart_that_people_trust(string listed, string maker, string hex, bool hasRun)
    {
        const string Run = "gradient: {axis: horizontal, shows: sheen, stops: [{pos: 0.1, hex: '#7A5C2A'}, {pos: 0.5, hex: '#C09A40'}, {pos: 0.9, hex: '#EED58A'}]}";
        var middle = listed == "#62732F" ? "hex: '#C09A40', " : ""; // it is noted only where the run lacks the colour
        var first = Build();
        Assert.Equal((hex, hasRun), (first.Details.Hex, first.Details.Gradient is not null));
        Assert.Equal(hex == listed ? null : HexBasis.Chart, first.Details.HexBasis);

        // The next run finds the paint in the brand's file, and makes the same of it.
        var next = Build(first);
        Assert.Equal((hex, hasRun, first.Details.HexBasis), (next.Details.Hex, next.Details.Gradient is not null, next.Details.HexBasis));

        Paint Build(params Paint[] published) => new Small
        {
            Maker = maker, Upstream = [$"Gold|A4|Base|{listed}"], Published = published,
            Swatches = $"{{Gold|Base|A4: {{{middle}chart: photos, method: item-image, source: s, {Run}}}}}",
        }["acme/gold"];
    }

    [Fact]
    public void The_number_of_a_standard_in_the_name_says_the_colour_where_nobody_shows_it()
    {
        const string Rest = "set: Base, source: mfr-acme, sourceUrl: https://a";
        string[] names = ["FS16375 Ghost Grey", "Grey (RAL 7021)", "Grey FS36375 / FS36320", "FS99999 Grey", "Steel FS36375", "FS36375 Wash", "FS 36320 Shown", "FS36320 Shop", "Steel FS37178"];
        var small = new Small
        {
            Additions = $"[{string.Join(", ", names.Select(name => $"{{name: {name}, {Rest}}}"))}]",
            Standards = @"{FS: {title: t, source: u, number: 'FS ?([0-9]{5})', sheens: ['3', '1'], metals: ['17178'], colours: {'36375': '#9BA3AA', '36320': '#777F86', '17178': '#8F9293'}}, RAL: {title: t, source: u, number: 'RAL ?([0-9]{4})', colours: {'7021': '#2E3234'}}}",
            Swatches = "{FS 36320 Shown|Base: {hex: '#70787F', method: pdf-chart, chart: c}, FS36320 Shop|Base: {hex: '#111111', method: stated-by-shop, chart: c}}",
        };
        var hexes = names.Select(name => small.Paints.Single(paint => paint.Name == name).Details).Select(details => $"{details.Hex} {details.HexBasis}").ToList();
        Assert.Equal(["#9BA3AA Standard", "#2E3234 Standard", " ", " ", " ", " ", "#70787F Chart", "#777F86 Standard", "#8F9293 Standard"], hexes);
    }

    [Theory]
    [InlineData("#FF0000", "Red 60 ml", "Red|A1|Base|#FF0000")]
    [InlineData("#FF0000", "Red (60ml)", "Red 17 ml|A1|Base|#FF0000")]
    [InlineData("#FF0000", "Red 60 ml", "Red|A1|Base|#FF0000", "Red 200 ml|A3|Base|#FF0000")]
    [InlineData("#EE0000", "Red 60 ml", "Red|A1|Base|#FF0000", "Red 60 ml|A2|Base|#EE0000")] // it has its own
    [InlineData("", "Red 60 ml", "Red|A1|Base|#FF0000", "Red 200 ml|A3|Base|#EE0000")] // which of the two?
    [InlineData("", "Red 60 ml", "Red|A1|Base Two|#FF0000")]
    [InlineData("", "Red 60 ml", "Dark Red|A1|Base|#FF0000")]
    [InlineData("", "Red 60 ml", "Red (60 ml)|A1|Base|#FF0000")] // no other size
    public void A_bottle_of_another_size_has_the_same_colour(string hex, string size, params string[] rows)
    {
        var small = new Small { Upstream = rows, Added = [$"{size}|Base|A2"] };
        Assert.Equal(hex, small.Paints.Single(paint => paint.ProductCode == "A2").Details.Hex);
    }

    [Theory]
    [InlineData("{}", "#FF0000", null)]
    [InlineData("{acme: {Red 60 ml|Base: {hex: '#AA0000'}}}", "#AA0000", HexBasis.Override)]
    public void A_colour_that_a_person_gives_no_more_makes_room_for_that_of_another_size(string overrides, string hex, HexBasis? basis)
    {
        var was = Was("acme/large", "Red 60 ml", code: "A2", hex: "#AA0000");
        var small = new Small { Upstream = ["Red|A1|Base|#FF0000"], Published = [was with { Details = was.Details with { HexBasis = HexBasis.Override } }], Overrides = overrides };
        Assert.Equal((hex, basis), (small["acme/large"].Details.Hex, small["acme/large"].Details.HexBasis));
    }

    [Theory]
    [InlineData("", "Red|A1|Base|#00FF00", "#00FF00", "#00FF00")] // the list has another colour now
    [InlineData("Red|Base: {hex: '#0000FF'}", "Red|A1|Base|#FF0000", "#0000FF", "#0000FF")]
    [InlineData("Red|Base: {wrongHex: '#FF0000'}", "Red|A1|Base|#FF0000", "", "")]
    [InlineData("Red 60 ml|Base: {wrongHex: '#FF0000'}", "Red|A1|Base|#00FF00", "#00FF00", "#00FF00")]
    [InlineData("Red 60 ml|Base: {wrongHex: '#FF0000'}", "Red|A1|Base|#FF0000", "#FF0000", "")] // the list still says it of the other
    [InlineData("Red 60 ml|Base: {hex: '#0000FF'}", "Red|A1|Base|#00FF00", "#00FF00", "#0000FF")] // each has its own
    [InlineData("", "Red|A1|Base|#FF0000", "#FF0000", "#FF0000")]
    public void Two_sizes_of_one_colour_are_corrected_together(string decided, string listed, string small, string large)
    {
        var made = new Small
        {
            Upstream = [listed], Overrides = $"{{acme: {{{decided}}}}}",
            Published = [Was("acme/red", "Red", code: "A1", hex: "#FF0000"), Was("acme/large", "Red 60 ml", code: "A2", hex: "#FF0000")],
        };
        Assert.Equal((small, large), (made["acme/red"].Details.Hex, made["acme/large"].Details.Hex));
    }

    [Fact]
    public void A_size_that_was_published_in_another_colour_keeps_it_when_the_first_one_changes()
    {
        var made = new Small { Upstream = ["Red|A1|Base|#00FF00"], Published = [Was("acme/red", "Red", code: "A1", hex: "#FF0000"), Was("acme/large", "Red 60 ml", code: "A2", hex: "#EE0000")] };
        Assert.Equal("#EE0000", made["acme/large"].Details.Hex);
        // So does one of three when the list shows the old colour on the second and a new one on the first.
        made = new Small
        {
            Upstream = ["Red|A1|Base|#00FF00", "Red 200 ml|A3|Base|#FF0000"],
            Published = [Was("acme/red", "Red", code: "A1", hex: "#FF0000"), Was("acme/large", "Red 60 ml", code: "A2", hex: "#FF0000"), Was("acme/largest", "Red 200 ml", code: "A3", hex: "#FF0000")],
        };
        Assert.Equal("#FF0000", made["acme/large"].Details.Hex);
    }

    [Fact]
    public void A_varnish_takes_no_colour_from_another_size()
    {
        var small = new Small { Upstream = ["Varnish|A1|Base|#FF0000"], Added = ["Varnish 60 ml|Base"], Overrides = "{acme: {Varnish|Base: {role: colour}}}" };
        Assert.Equal("", small.Paints.Single(paint => paint.Name == "Varnish 60 ml").Details.Hex);
    }

    [Fact]
    public void A_row_that_cannot_be_read_is_told_and_its_paint_stays()
    {
        string[] unreadable = ["|Blue|A2|Base|1|2||", "|Green|A3|Base|1|2|3|`#00FF0`|", "|Grey|A4|Base|1|2|x|`#888888`|"];
        var small = new Small { Upstream = ["Red|A1|Base|#FF0000", .. unreadable], Published = [Was("acme/blue", "Blue", code: "A2")] };
        Assert.Equal(["acme/blue", "acme/red"], small.Ids);
        Assert.Equal(unreadable.Select(row => $"the upstream row '{row}' cannot be read").ToList(), small.Notices);
    }

    [Fact]
    public void A_row_is_read_without_its_spaces_and_says_by_its_set_that_a_paint_is_gone()
    {
        var small = new Small { Upstream = ["|  Dark   Red |  | Base   Two (Discontinued) |1|2|3| `#ff00aa` |"] };
        Assert.Equal(("Dark Red", "Base Two (Discontinued)", null, "#FF00AA", Status.Discontinued), (small.Paint.Name, small.Paint.Details.Set, small.Paint.ProductCode, small.Paint.Details.Hex, small.Paint.Status));
        // Its range is known, for the word says something of the paints only.
        Assert.Empty(small.Notices);
    }

    [Fact]
    public void A_list_may_have_no_codes()
    {
        var small = new Small { Upstream = ["|Red|Base|255|0|0|![#FF0000](x) `#FF0000`|"] };
        Assert.Equal(("Red", "Base", null, "#FF0000"), (small.Paint.Name, small.Paint.Details.Set, small.Paint.ProductCode, small.Paint.Details.Hex));
    }

    [Fact]
    public void A_list_that_is_not_there_stops_the_build()
    {
        var inputs = new Small { Published = [Was("acme/red", "Red")] }.Inputs with { Arcturus = new Dictionary<string, string>(StringComparer.Ordinal) };
        Assert.Equal("its maker's file names the list 'Acme', and data/paints/arcturus has no Acme.md", Assert.Single(PaintBuild.Run(inputs, Today, new Review()).Problems).Message);
    }

    [Fact]
    public void A_range_that_the_makers_file_lacks_is_told()
    {
        var small = new Small { Upstream = ["Red|A1|Mystery|#FF0000", "Blue|A2|Mystery (discontinued)|#0000FF"] };
        Assert.Equal(2, small.Notices.Count);
        Assert.StartsWith("data/paints/makers/acme.yaml has no range 'Mystery', ", small.Notices[0], StringComparison.Ordinal);
    }
}
