using WarHub.Catalog.Core;
using static WarHub.Catalog.Paints.Tests.Small;

namespace WarHub.Catalog.Paints.Tests;

public class LinksTests
{
    private static ReleaseLink To(string brand, string release) => new(brand, release, Succession.Relabel);

    [Fact]
    public void Either_release_may_name_the_other_and_both_paints_get_the_link()
    {
        var small = new Small
        {
            New = [Release("n1/12ml", "Red") with { Supersedes = [To("old", "n1/12ml")] }, Release("n2/12ml", "Blue", code: "99100000002")],
            Old = [Release("n1/12ml", "Rouge", code: "99100000003"), Release("n2/12ml", "Bleu", code: "99100000004") with { SupersededBy = To("new", "n2/12ml") }],
        };
        Assert.Empty(small.Faults);
        Assert.Equal(("new/red", "new/blue"), (small["old/rouge"].SupersededBy, small["old/bleu"].SupersededBy));
        Assert.Equal(("old/rouge", "old/bleu"), (Assert.Single(small["new/red"].Supersedes), Assert.Single(small["new/blue"].Supersedes)));
        Assert.Null(small["new/red"].SupersededBy);
    }

    [Fact]
    public void One_paint_may_take_the_place_of_two_and_both_sides_may_say_so()
    {
        var small = new Small
        {
            New = [Release("n1/12ml", "Red") with { Supersedes = [To("old", "n2/12ml"), To("old", "n1/12ml")] }],
            Old = [Release("n1/12ml", "Zinnober", code: "99100000002") with { SupersededBy = To("new", "n1/12ml") }, Release("n2/12ml", "Rouge", code: "99100000003")],
        };
        Assert.Empty(small.Faults);
        Assert.Equal(["old/rouge", "old/zinnober"], small["new/red"].Supersedes);
    }

    [Fact]
    public void What_people_say_goes_before_the_rosters()
    {
        var small = new Small
        {
            New = [Release("n1/12ml", "Red") with { Supersedes = [To("old", "n1/12ml")] }, Release("n2/12ml", "Blue", code: "99100000002")], Old = [Release("n1/12ml", "Rouge", code: "99100000003")],
            Overrides = "{old: {Rouge|Base: {supersededBy: new/blue}}}",
        };
        Assert.Equal("new/blue", small["old/rouge"].SupersededBy);
        Assert.Empty(small["new/red"].Supersedes);
    }

    [Fact]
    public void A_maker_may_name_a_successor_and_people_another()
    {
        var small = new Small { Upstream = ["Red|1|Base|#FF0000", "Blue|2|Base|#0000FF", "Green|3|Base|#00FF00"], Enrich = "{Red|Base: {supersededBy: Blue|Base, source: mfr-acme, sourceUrl: https://a}}" };
        Assert.Equal("acme/blue", small["acme/red"].SupersededBy);
        Assert.Equal("acme/green", new Small { Upstream = small.Upstream, Enrich = small.Enrich, Overrides = "{acme: {Red|Base: {supersededBy: Green|Base}}}" }["acme/red"].SupersededBy);
        // Of a paint that no source names any more it stays as it was published.
        Assert.Equal("acme/blue", new Small { Upstream = small.Upstream, Published = [Was("acme/old", "Old", code: "9") with { SupersededBy = "acme/blue" }] }["acme/old"].SupersededBy);
    }

    [Theory]
    [InlineData("blue|base", "acme/blue", "")]
    [InlineData("acme/blue", "acme/blue", "")]
    [InlineData("acme/none", null, "no paint")]
    [InlineData("None|Base", null, "no paint")]
    [InlineData("Red|Base", null, "the paint itself")]
    [InlineData("Green|Base", null, "several paints: write the id")]
    public void A_successor_is_an_id_or_a_name_with_its_set_and_means_one_other_paint(string named, string? id, string fault)
    {
        var small = new Small
        {
            Upstream = ["Red|1|Base|#FF0000", "Blue|2|Base|#0000FF", "Green|3|Base|#00FF00", "Green|4|Base|#00EE00"], Overrides = $"{{acme: {{Red|Base: {{supersededBy: {named}}}}}}}",
            // A name means a paint of the same brand.
            New = [Release("n1/12ml", "Blue")],
        };
        Assert.Equal(id, small["acme/red"].SupersededBy);
        Assert.Equal(id is null ? [$"acme/red: supersededBy '{named}' names {fault}"] : [], small.Faults);
    }

    [Fact]
    public void A_roster_that_names_two_successors_or_a_release_nobody_has_stops_the_build()
    {
        var two = new Small
        {
            New = [Release("n1/12ml", "Red") with { Supersedes = [To("old", "n1/12ml")] }, Release("n2/12ml", "Blue", code: "99100000002") with { Supersedes = [To("old", "n1/12ml")] }],
            Old = [Release("n1/12ml", "Rouge", code: "99100000003")],
        };
        Assert.Equal("the rosters name several successors of release 'n1/12ml': n1/12ml, n2/12ml", Assert.Single(two.Faults));
        var none = new Small { New = [Release("n1/12ml", "Red") with { Supersedes = [To("old", "n9/12ml")], SupersededBy = To("new", "n8/12ml") }] };
        Assert.Equal(["the rosters say what took the place of release 'n9/12ml', which no paint is", "release 'n8/12ml' of new, the successor of 'n1/12ml', is no paint"], none.Faults);
    }
}
