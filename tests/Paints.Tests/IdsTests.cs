using WarHub.Catalog.Core;
using static WarHub.Catalog.Paints.Tests.Small;

namespace WarHub.Catalog.Paints.Tests;

public class IdsTests
{
    [Fact]
    public void A_second_run_changes_no_id_and_nothing_else()
    {
        var first = new Small
        {
            Maker = "barcodeBlock: '9900000'\nbarcodeCodes: '.*'",
            Upstream = ["Red|10.001|Base|#FF0000", "Red||Base Two|#FE0000", "Red|10.003|Base|#FD0000", "Blue|null|Base (discontinued)|#0000FF", " \"Black  Ink\" |B1|Inks|#000000", "White|W1|Base|#FFFFFF"],
            Enrich = "{Blue|Base (discontinued): {sku: B9, source: mfr-acme, sourceUrl: https://a, ean: '9900000000028', volumeMl: 20}}",
            Additions = "[{name: Gold, set: Metals, productCode: G1, source: mfr-acme, sourceUrl: https://a, weightG: 30, finish: Gloss}]",
            Overrides = """
                acme:
                  White|Base: {name: Bright White, productCode: W2, hex: '#FEFEFE'}
                  Gold|Metals: {ean: '9900000000035', supersededBy: Red|Base Two}
                additions:
                  acme: [{name: Varnish, set: Base}]
                """,
            New = [Release("n1/12ml", "Green", ean: "9900000000042"), Release("n1/18ml", "Green", code: "99100000002") with { NameSource = NameSource.Trade }],
            Old = [Release("n1/12ml", "Grass Green", code: "99100000003") with { StatusBasis = StatusBasis.GwRegister, SupersededBy = new("new", "n1/12ml", Succession.Relabel) }],
        };
        Assert.Empty(first.Faults);
        Assert.Equal(11, first.Paints.Count);
        var second = new Small
        {
            Maker = first.Maker, Upstream = first.Upstream, Enrich = first.Enrich, Additions = first.Additions, Overrides = first.Overrides, New = first.New, Old = first.Old,
            Published = [.. first.Paints.Select(paint => paint with { FirstSeen = paint.FirstSeen.AddDays(-1) })],
        };
        Assert.Empty(second.Faults);
        Assert.Equal(Yaml.Write(first.Paints.Select(paint => paint with { FirstSeen = Yesterday })), Yaml.Write(second.Paints));
    }

    [Fact]
    public void A_new_paint_is_called_by_its_name_and_each_further_part_only_tells_namesakes_apart()
    {
        string[] rows = ["Red|1|Base|#FF0000", "Blue|1|Base|#0000F0", "Blue||Base|#0000F1", "Blue|3|Inks|#0000F2", "Green|4|Base|#00FF00", "Green|4|Base|#00EE00"];
        var small = new Small { Upstream = rows };
        Assert.Equal(["acme/blue-base-1", "acme/blue-base-unknown", "acme/blue-inks", "acme/green-base-4-00ee00", "acme/green-base-4-00ff00", "acme/red"], small.Ids.Order(StringComparer.Ordinal).ToList());
        Assert.All(small.Paints, paint => Assert.Equal(Today, paint.FirstSeen));
        Assert.Equal<IReadOnlyList<string>>(small.Ids, new Small { Upstream = [.. rows.Reverse()] }.Ids);
        // Neither has a colour to tell them by.
        var sizes = new Small { New = [Release("n1/12ml", "Red"), Release("n1/24ml", "Red") with { VolumeMl = 24 }] };
        Assert.Equal(["new/red-base-99100000001-n1-12ml", "new/red-base-99100000001-n1-24ml"], sizes.Ids);
    }

    [Fact]
    public void The_name_of_one_paint_may_be_the_name_and_set_of_another()
    {
        var small = new Small { Upstream = ["Red Base|1|Metals|#FF0000", "Red|2|Base|#EE0000", "Red|3|Inks|#DD0000"] };
        Assert.Equal(["acme/red-base", "acme/red-base-metals", "acme/red-inks"], small.Ids.Order(StringComparer.Ordinal).ToList());
        Assert.Equal("Red", small["acme/red-base"].Name);
        Assert.Equal(["acme/red-base", "acme/red-base-metals"], new Small { Upstream = ["Red Base|1|Metals|#FF0000"], Published = [Was("acme/red-base", "Red")] }.Ids);
    }

    [Theory]
    [InlineData("acme/Red")]
    [InlineData("acme/red\n")]
    [InlineData("new/red")]
    public void An_id_of_another_form_or_of_another_brand_stops_the_build(string id)
    {
        var small = new Small { Published = [Was("acme/red", "Red")] };
        var inputs = small.Inputs with { Archive = [small.Inputs.Archive[0] with { Paints = [Was(id, "Red")] }] };
        Assert.Contains($"'{id}' is no id of this brand", PaintBuild.Run(inputs, Today, new Review()).Problems.Select(problem => problem.Message), StringComparer.Ordinal);
    }

    [Fact]
    public void Two_paints_with_one_id_stop_the_build() =>
        Assert.Contains("2 paints have the id acme/red", new Small { Published = [Was("acme/red", "Red"), Was("acme/red", "Blue")] }.Faults, StringComparer.Ordinal);

    [Fact]
    public void A_newcomer_never_takes_the_id_of_a_namesake_and_the_namesake_keeps_it()
    {
        var small = new Small { Upstream = ["Red|1|Base|#FF0000", "Red|2|Inks|#EE0000"], Published = [Was("acme/red", "Red", code: "1", hex: "#FF0000")] };
        Assert.Equal(["acme/red", "acme/red-inks"], small.Ids);
        Assert.Equal((Yesterday, Today), (small["acme/red"].FirstSeen, small["acme/red-inks"].FirstSeen));
    }

    [Fact]
    public void A_name_is_shared_with_a_paint_that_has_it_now_whatever_its_id_says()
    {
        var small = new Small { Upstream = ["Red|1|Base|#FF0000", "Red|2|Inks|#EE0000"], Published = [Was("acme/scarlet", "Red", "Inks", code: "2")] };
        Assert.Equal(["acme/red-base", "acme/scarlet"], small.Ids);
    }

    [Fact]
    public void An_id_that_names_no_paint_any_more_is_never_given_again()
    {
        var small = new Small
        {
            Upstream = ["Red|1|Base|#FF0000"], RetiredIds = ["acme/blue", "acme/scarlet"], Published = [Was("acme/red", "Red", "Inks"), Was("acme/kept", "Blue", code: "2") with { FormerIds = ["acme/scarlet"] }],
            Overrides = "{retract: {acme: [Inks|Red||]}, formerIds: {acme: {acme/scarlet: acme/red-base, acme/red: acme/red-base, acme/blue: null}}}",
        };
        Assert.Equal(["acme/kept", "acme/red-base"], small.Ids);
        Assert.Equal(["acme/blue", "acme/red", "acme/scarlet"], small.Catalog.Brands[0].RetiredIds);
        Assert.Equal(["acme/red", "acme/scarlet"], small["acme/red-base"].FormerIds);
        // What a paint was called before is what people say now, and not what was published.
        Assert.Empty(small["acme/kept"].FormerIds);
        Assert.Empty(small.Faults);
    }

    [Theory]
    [InlineData("{formerIds: {acme: {acme/red: acme/blue}}}", "overrides.yaml: formerIds has 'acme/red', which is no retired id of the brand")]
    [InlineData("{formerIds: {acme: {acme/gone: acme/green}}}", "overrides.yaml: formerIds leads 'acme/gone' to 'acme/green', which no paint has")]
    public void A_former_id_leads_from_a_retired_one_to_a_paint(string overrides, string fault)
    {
        var small = new Small { Upstream = ["Red|1|Base|#FF0000", "Blue|2|Base|#0000FF"], RetiredIds = ["acme/gone"], Published = [Was("acme/red", "Red", code: "1"), Was("acme/blue", "Blue", code: "2")], Overrides = overrides };
        Assert.Contains(fault, small.Faults, StringComparer.Ordinal);
    }

    [Fact]
    public void Two_new_paints_that_nothing_tells_apart_stop_the_build()
    {
        var small = new Small { Upstream = ["Red!|1|Base|#FF0000", "Red|1|Base|#FF0000"] };
        Assert.Contains(small.Faults, fault => fault.Contains("cannot be told from another paint: acme/red-base-1-ff0000 is taken", StringComparison.Ordinal));
        Assert.Equal("data/paints/brands/acme.yaml", small.Catalog.Problems[0].File);
    }

    [Fact]
    public void A_retired_id_that_a_paint_has_stops_the_build()
    {
        var small = new Small { Upstream = ["Red|1|Base|#FF0000"], Published = [Was("acme/red", "Red", code: "1")], RetiredIds = ["acme/red"] };
        Assert.Equal("acme/red is retired and must not name a paint again", Assert.Single(small.Faults));
    }
}
