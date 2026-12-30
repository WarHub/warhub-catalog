using WarHub.Catalog.Core;
using static WarHub.Catalog.Paints.Tests.Small;

namespace WarHub.Catalog.Paints.Tests;

public class KindsTests
{
    /// <summary>What a name says, and the names that only seem to say it.</summary>
    [Theory]
    [InlineData("Red Primer", "Base", "Primer Primer")]
    [InlineData("Track Primer", "Base", "Colour Standard")]
    [InlineData("Primer Red", "Base", "Primer Primer")]
    [InlineData("Red", "Primers", "Primer Primer")]
    [InlineData("Varnish Remover", "Base", "Cleaner Standard")]
    [InlineData("Remover for Varnish", "Base", "Cleaner Standard")]
    [InlineData("Gloss Medium and Varnish", "Base", "Varnish Varnish Gloss")]
    [InlineData("Gloss Medium", "Base", "Medium Standard Gloss")]
    [InlineData("Gloss Varnish", "Base", "Varnish Varnish Gloss")]
    [InlineData("Matt Clear", "Base", "Varnish Varnish Matte")]
    [InlineData("Clear Red", "Base", "Colour Transparent")]
    [InlineData("Clear Doped Linen", "Base", "Colour Standard")]
    [InlineData("Snow", "Base", "Texture Standard")]
    [InlineData("Snow White", "Base", "Colour Standard")]
    [InlineData("Mixing Balls", "Base", "Tool Standard")]
    [InlineData("Brown Wash", "Base", "Colour Wash")]
    [InlineData("Brown Wash", "Covers", "Colour Wash")]
    [InlineData("Brown Wash", "Grounds", "Colour Wash")]
    [InlineData("Brown Wash", "Oils", "Colour Standard")]
    [InlineData("Brown Wash", "Inks", "Colour Ink")]
    [InlineData("Brown Glaze", "Base", "Colour Glaze")]
    [InlineData("Red Ink", "Base", "Colour Ink")]
    [InlineData("Bronze", "Base", "Colour Standard Metallic")]
    [InlineData("Bronze Green", "Base", "Colour Standard")]
    [InlineData("Bronze 17 ml", "Base", "Colour Standard Metallic")]
    [InlineData("Steel Legion Drab", "Base", "Colour Standard")]
    [InlineData("Steel Primer", "Base", "Colour Standard")]
    [InlineData("Titanium White", "Base", "Colour Standard")]
    [InlineData("Titanium Buff", "Base", "Colour Standard")]
    [InlineData("Buff Titanium Light", "Base", "Colour Standard")]
    [InlineData("Non-Metallic Gold", "Base", "Colour Standard")]
    [InlineData("Metallic Red", "Base", "Colour Standard Metallic")]
    [InlineData("Red", "Metals", "Colour Metallic Metallic")]
    [InlineData("Red", "Shifts", "Colour Colorshift Metallic")]
    [InlineData("Gloss Varnish", "Primers", "Varnish Varnish Gloss")]
    [InlineData("Gloss Medium", "Metals", "Medium Metallic Gloss")]
    [InlineData("Gold", "Sprays", "Colour Spray Metallic")]
    [InlineData("Red", "Satin Colours", "Colour Standard Satin")]
    [InlineData("Flat Red", "Gloss Colours", "Colour Standard Gloss")]
    [InlineData("Gel Medium", "Base", "Medium Standard")]
    [InlineData("Thinner and Cleaner", "Base", "Cleaner Standard")]
    [InlineData("Modelling Putty", "Base", "Build Standard")]
    [InlineData("Black Base", "Metals", "Colour Standard Gloss")]
    [InlineData("Gold", "Inks", "Colour Ink")]
    [InlineData("Matt Black", "Base", "Colour Standard Matte")]
    [InlineData("Semi-Gloss Black", "Base", "Colour Standard Satin")]
    [InlineData("Matt Black", "Sprays", "Colour Spray Satin")]
    [InlineData("Red Primer", "Sprays", "Primer Spray Satin")]
    [InlineData("Gold", "Glazes", "Colour Glaze Metallic")]
    [InlineData("Brown Wash", "Markers", "Colour Marker")]
    [InlineData("Gold", "Markers", "Colour Marker Metallic")]
    [InlineData("Matt Varnish", "Markers", "Varnish Marker Matte")]
    [InlineData("Still Water", "Base", "Texture Standard Gloss")]
    public void Names_say_what_a_paint_is(string name, string set, string expected)
    {
        // Without a code and colour, so that a medium is no question.
        var paint = new Small { Added = [$"{name}|{set}"] }.Paint;
        Assert.Equal(expected, $"{paint.Role} {paint.Details.Type} {paint.Details.Finish}".TrimEnd());
    }

    [Theory]
    [InlineData("type: Wash", "Wash")]
    [InlineData("finish: Satin", "Standard Satin")]
    [InlineData("metallic: false, finish: Satin", "Standard Satin")]
    [InlineData("metallic: true", "Standard Metallic")]
    [InlineData("metallic: false", "Standard Matte")]
    [InlineData("finish: Metallic", "Standard Metallic")]
    public void What_the_maker_says_goes_before_the_name(string stated, string expected)
    {
        const string Rest = "source: mfr-acme, sourceUrl: https://a";
        var entry = new Small { Upstream = ["Matt Bronze|A1|Base|#FF0000"], Enrich = $"{{Matt Bronze|Base: {{{stated}, {Rest}}}}}" }.Paint.Details;
        var addition = new Small { Additions = $"[{{name: Matt Bronze, set: Base, productCode: A1, {stated}, {Rest}}}]" }.Paint.Details;
        Assert.StartsWith(expected, $"{entry.Type} {entry.Finish}", StringComparison.Ordinal);
        Assert.Equal((entry.Type, entry.Finish), (addition.Type, addition.Finish));
    }

    [Theory]
    [InlineData("Bronze Wash", "Satin", "Wash Satin")]
    [InlineData("Brown Wash", "Metallic", "Standard Metallic")]
    [InlineData("Bronze Wash", "Satin, metallic: true", "Standard Satin")]
    public void A_stated_finish_also_says_whether_the_paint_is_a_metal(string name, string finish, string expected)
    {
        var details = new Small { Upstream = [$"{name}|A1|Base|#FF0000"], Enrich = $"{{{name}|Base: {{finish: {finish}, source: mfr-acme, sourceUrl: https://a}}}}" }.Paint.Details;
        Assert.Equal(expected, $"{details.Type} {details.Finish}");
    }

    [Fact]
    public void An_addition_and_an_entry_of_one_paint_complete_each_other()
    {
        const string Rest = "source: mfr-acme, sourceUrl: https://a";
        var small = new Small { Additions = $"[{{name: Red, set: Base, productCode: A1, finish: Satin, {Rest}}}]", Enrich = $"{{Red|Base: {{type: Wash, finish: Gloss, {Rest}}}}}" };
        Assert.Equal(("Wash", "Satin"), (small.Paint.Details.Type, small.Paint.Details.Finish));
        var other = new Small { Additions = $"[{{name: Red, set: Base, productCode: A1, type: Ink, {Rest}}}]", Enrich = small.Enrich };
        Assert.Equal(("Ink", "Gloss"), (other.Paint.Details.Type, other.Paint.Details.Finish));
        var metal = new Small { Additions = $"[{{name: Red, set: Base, productCode: A1, metallic: true, {Rest}}}]", Enrich = $"{{Red|Base: {{metallic: false, {Rest}}}}}" };
        Assert.Equal("Metallic", metal.Paint.Details.Finish);
    }

    [Fact]
    public void The_makers_file_says_what_a_word_means_there_and_the_first_line_that_answers_a_question_decides()
    {
        var small = new Small
        {
            Maker = """
                finish: Matte
                names:
                  - {name: '^blood', isClear: true, finish: Gloss}
                  - {range: Base, code: '^a9', role: texture}
                  - {name: '^blood', role: medium, finish: Satin}
                  - {name: '^clear primer', role: primer, isColourless: true}
                """,
            Added = ["Blood|Base (discontinued)|A99", "Blood Varnish|Base|A97", "Bloody|Base Two|A98", "Blood Red|Base", "Blood Matt|Base", "Blood Spray|Sprays", "Satin Red|Base", "Red|Base", "Clear Primer|Base", "Primer|Base"],
            Overrides = "acme: {Blood Red|Base: {role: primer}}",
        };
        foreach (var id in (string[])["acme/blood", "acme/blood-varnish"]) Assert.Equal((Role.Texture, "Gloss"), (small[id].Role, small[id].Details.Finish));
        Assert.Equal((Role.Medium, "Gloss"), (small["acme/bloody"].Role, small["acme/bloody"].Details.Finish));
        Assert.Equal((Role.Primer, Role.Colour), (small["acme/blood-red"].Role, small["acme/red"].Role));
        Assert.Equal((Role.Primer, true, Role.Primer, (bool?)null), (small["acme/clear-primer"].Role, small["acme/clear-primer"].Colourless, small["acme/primer"].Role, small["acme/primer"].Colourless));
        // The range, then a line of the file, then the name, then what the brand mostly is.
        Assert.Equal(("Satin", "Gloss", "Satin", "Matte"), (small["acme/blood-spray"].Details.Finish, small["acme/blood-matt"].Details.Finish, small["acme/satin-red"].Details.Finish, small["acme/red"].Details.Finish));
    }

    [Fact]
    public void What_the_maker_says_of_the_very_paint_goes_before_what_his_file_says_of_a_word()
    {
        var small = new Small
        {
            Maker = "names: [{name: ' shade$', type: Wash}, {name: '^ruby$', isClear: true}]", Upstream = ["Red Shade|1|Base|#FF0000", "Blue Shade|2|Base|#0000FF", "Ruby|3|Base|#EE0000"],
            Enrich = "{Blue Shade|Base: {type: Ink, source: mfr-acme, sourceUrl: https://a}}",
        };
        Assert.Equal(("Wash", "Ink", "Transparent"), (small["acme/red-shade"].Details.Type, small["acme/blue-shade"].Details.Type, small["acme/ruby"].Details.Type));
    }

    [Fact]
    public void A_colour_family_says_whether_a_paint_of_the_big_maker_is_a_metal()
    {
        var small = new Small { New = [Release("n1/12ml", "Bronze Green") with { ColourFamily = "Bronze" }, Release("n2/12ml", "Steel", code: "99100000002") with { ColourFamily = "Grey" }] };
        Assert.Equal(("Metallic", null), (small["new/bronze-green"].Details.Finish, small["new/steel"].Details.Finish));
    }

    [Fact]
    public void A_medium_has_no_colour_whatever_a_source_shows_and_the_first_time_it_is_told()
    {
        foreach (var name in (string[])["Gloss Medium", "Gloss Varnish", "Brush Cleaner"]) Assert.True(new Small { Added = [$"{name}|Base"] }.Paint.Colourless);
        var first = new Small { Upstream = ["Gloss Medium|A1|Base|#FFFFFF"] };
        Assert.Equal((true, ""), (first.Paint.Colourless, first.Paint.Details.Hex));
        Assert.Empty(first.Faults);
        Assert.StartsWith("'Gloss Medium' is a medium, so the colour #FFFFFF that a source shows is left out. ", Assert.Single(first.Notices), StringComparison.Ordinal);
        Assert.Empty(new Small { Upstream = first.Upstream, Published = [.. first.Paints] }.Notices);
        // Also after it was published without one, and no source names it any more.
        Assert.Empty(new Small { Published = [.. first.Paints], Overrides = "{acme: {Gloss Medium|Base: {role: colour, hex: '#FFFFFF'}}}" }.Faults);
        // A person knows that it is a tinted paint.
        var tinted = new Small { Upstream = first.Upstream, Overrides = "{acme: {Gloss Medium|Base: {role: colour}}}" };
        Assert.Equal((null, "#FFFFFF"), (tinted.Paint.Colourless, tinted.Paint.Details.Hex));
        Assert.StartsWith("acme/gloss-medium is `colourless: false` and its role is medium: ", Assert.Single(new Small { Upstream = first.Upstream, Overrides = "{acme: {Gloss Medium|Base: {colourless: false}}}" }.Faults), StringComparison.Ordinal);
        Assert.StartsWith("acme/red is `colourless: true` and its role is colour: ", Assert.Single(new Small { Upstream = ["Red|A1|Base|#FF0000"], Overrides = "{acme: {Red|Base: {colourless: true}}}" }.Faults), StringComparison.Ordinal);
    }
}
