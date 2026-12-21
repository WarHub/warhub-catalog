namespace WarHub.CatalogStore.Tests;

/// <summary>
/// The lineage rule the paint tool checks before it writes (LineageInvariant) and the publisher
/// checks before it publishes (PaintReleaseModelTests drive it through the publisher). These cases
/// pin the rule itself: what a value may name, how it resolves, and that the two directions agree.
/// </summary>
public sealed class PaintLineageTests
{
    private static PaintLineageSubject P(
        string id, string name, string set, string? supersededBy = null, params string[] supersedes) =>
        new(id[..id.IndexOf('/')], id, name, set, supersedes.Length > 0 ? supersedes : null, supersededBy, $"{id} '{name}' [{set}]");

    [Fact]
    public void Ids_of_any_brand_and_transitional_keys_resolve_to_ids_and_an_agreeing_chain_holds()
    {
        PaintLineageResult result = PaintLineage.Resolve(
        [
            P("citadel-colour/hexwraith-flame-technical", "Hexwraith Flame", "Technical", supersededBy: "Hexwraith Flame|Contrast"),
            P("citadel-colour/hexwraith-flame-contrast", "Hexwraith Flame", "Contrast",
                "warhammer-colour/hexwraith-flame", "Hexwraith Flame|Technical"),
            P("warhammer-colour/hexwraith-flame", "Hexwraith Flame", "Contrast", null, "citadel-colour/hexwraith-flame-contrast"),
        ]);

        Assert.Empty(result.Problems);
        Assert.Null(result.Links[0].Supersedes);
        Assert.Equal("citadel-colour/hexwraith-flame-contrast", result.Links[0].SupersededBy);
        Assert.Equal(["citadel-colour/hexwraith-flame-technical"], result.Links[1].Supersedes);
        Assert.Equal("warhammer-colour/hexwraith-flame", result.Links[1].SupersededBy);
        Assert.Equal(["citadel-colour/hexwraith-flame-contrast"], result.Links[2].Supersedes);
        Assert.Null(result.Links[2].SupersededBy);
    }

    [Fact]
    public void Supersedes_is_trimmed_matched_without_case_deduplicated_and_ordered()
    {
        // The same predecessor named twice, once by key (in other case, padded) and once by id.
        PaintLineageResult result = PaintLineage.Resolve(
        [
            P("v/grey", "Grey", "Model Color", null, " old grey|model color ", "v/older-grey", "v/old-grey"),
            P("v/old-grey", "Old Grey", "Model Color", supersededBy: "v/grey"),
            P("v/older-grey", "Older Grey", "Model Color", supersededBy: " Grey|Model Color "),
        ]);

        Assert.Empty(result.Problems);
        Assert.Equal(["v/old-grey", "v/older-grey"], result.Links[0].Supersedes);
        Assert.Equal("v/grey", result.Links[2].SupersededBy);
    }

    [Theory]
    [InlineData("w/nothing", "lineage id 'w/nothing' names no paint")]
    [InlineData("Nothing At All|Contrast", "lineage 'Nothing At All|Contrast' names no paint in 'c'")]
    [InlineData("Twin|Layer", "lineage 'Twin|Layer' names more than one paint in 'c'; name it by id")]
    [InlineData("c/ghost-ash", "lineage 'c/ghost-ash' names the record itself")]
    [InlineData("Ghost Ash|Technical", "lineage 'Ghost Ash|Technical' names the record itself")]
    public void A_value_that_names_no_other_single_paint_is_a_problem(string successor, string expected)
    {
        PaintLineageResult result = PaintLineage.Resolve(
        [
            P("c/ghost-ash", "Ghost Ash", "Technical", supersededBy: successor),
            P("c/twin-a1", "Twin", "Layer"),
            P("c/twin-b2", "Twin", "Layer"),
        ]);

        // One problem, not two: agreement is not checked once a value fails to resolve.
        Assert.Equal([$"c/ghost-ash 'Ghost Ash' [Technical]: {expected}"], result.Problems);
        Assert.Null(result.Links[0].SupersededBy);
    }

    [Fact]
    public void A_predecessor_whose_successor_lost_the_back_link_is_a_problem()
    {
        // What a clean paint-tool run wrote on 2026-12-20 once the Technical row left the upstream
        // file: the unseen Technical pot kept its supersededBy, the fresh Contrast pot lost its
        // supersedes.
        PaintLineageResult result = PaintLineage.Resolve(
        [
            P("citadel-colour/hexwraith-flame-technical", "Hexwraith Flame", "Technical", supersededBy: "Hexwraith Flame|Contrast"),
            P("citadel-colour/hexwraith-flame-contrast", "Hexwraith Flame", "Contrast"),
        ]);

        Assert.Equal(
            ["citadel-colour/hexwraith-flame-technical 'Hexwraith Flame' [Technical]: superseded by "
                + "'citadel-colour/hexwraith-flame-contrast', which does not list "
                + "'citadel-colour/hexwraith-flame-technical' in its supersedes"],
            result.Problems);
    }

    [Fact]
    public void A_successor_listing_a_predecessor_that_points_elsewhere_is_a_problem()
    {
        PaintLineageResult result = PaintLineage.Resolve(
        [
            P("c/mephiston-red", "Mephiston Red", "Base"),
            P("w/mephiston-red", "Mephiston Red", "Base", null, "c/mephiston-red"),
            P("w/evil-sunz-scarlet", "Evil Sunz Scarlet", "Layer", null, "c/khorne-red"),
            P("c/khorne-red", "Khorne Red", "Base", supersededBy: "w/mephiston-red"),
        ]);

        // Every problem is reported, not only the first.
        Assert.Equal(
        [
            "w/mephiston-red 'Mephiston Red' [Base]: supersedes 'c/mephiston-red', whose supersededBy is 'absent', not 'w/mephiston-red'",
            "w/evil-sunz-scarlet 'Evil Sunz Scarlet' [Layer]: supersedes 'c/khorne-red', whose supersededBy is 'w/mephiston-red', not 'w/evil-sunz-scarlet'",
            "c/khorne-red 'Khorne Red' [Base]: superseded by 'w/mephiston-red', which does not list 'c/khorne-red' in its supersedes",
        ], result.Problems);
    }

    [Fact]
    public void A_blank_successor_is_no_successor()
    {
        PaintLineageResult result = PaintLineage.Resolve([P("c/ghost-ash", "Ghost Ash", "Technical", supersededBy: "  ")]);

        Assert.Empty(result.Problems);
        Assert.Equal(new PaintLineageLinks(null, null), result.Links[0]);
    }

    [Fact]
    public void Two_subjects_with_one_id_are_refused_before_anything_resolves()
    {
        // Both callers refuse a duplicate id first; reaching here with one is a caller's bug.
        Assert.Throws<ArgumentException>(() => PaintLineage.Resolve(
            [P("c/ghost-ash", "Ghost Ash", "Technical"), P("c/ghost-ash", "Ghost Ash", "Layer")]));
        Assert.Throws<ArgumentException>(() => PaintLineage.Link(
            [P("c/ghost-ash", "Ghost Ash", "Technical"), P("c/ghost-ash", "Ghost Ash", "Layer")]));
    }

    /// <summary>
    /// Link reads only the forward direction and derives the other, across brands: the case
    /// <see cref="A_predecessor_whose_successor_lost_the_back_link_is_a_problem"/> refuses is the
    /// case Link repairs, and the stale back-link a record still carries is dropped.
    /// </summary>
    [Fact]
    public void Link_derives_every_supersedes_from_the_forward_links_and_ignores_the_stored_ones()
    {
        PaintLineageSubject[] subjects =
        [
            P("citadel-colour/hexwraith-flame-technical", "Hexwraith Flame", "Technical", supersededBy: "Hexwraith Flame|Contrast"),
            // Lost its back-link, and still lists a predecessor whose supersededBy points elsewhere.
            P("citadel-colour/hexwraith-flame-contrast", "Hexwraith Flame", "Contrast", "warhammer-colour/hexwraith-flame", "citadel-colour/khorne-red"),
            P("warhammer-colour/hexwraith-flame", "Hexwraith Flame", "Contrast"),
            P("citadel-colour/khorne-red", "Khorne Red", "Base", supersededBy: "warhammer-colour/hexwraith-flame"),
        ];

        PaintLineageResult linked = PaintLineage.Link(subjects);

        Assert.Empty(linked.Problems);
        Assert.Equal(new PaintLineageLinks(null, "citadel-colour/hexwraith-flame-contrast"), linked.Links[0]);
        Assert.Equal(["citadel-colour/hexwraith-flame-technical"], linked.Links[1].Supersedes);
        Assert.Equal("warhammer-colour/hexwraith-flame", linked.Links[1].SupersededBy);
        Assert.Equal(["citadel-colour/hexwraith-flame-contrast", "citadel-colour/khorne-red"], linked.Links[2].Supersedes);
        Assert.Null(linked.Links[2].SupersededBy);

        // What Link writes, Resolve accepts.
        PaintLineageSubject[] written = [.. subjects.Select((s, i) => s with
        {
            Supersedes = linked.Links[i].Supersedes,
            SupersededBy = linked.Links[i].SupersededBy,
        })];
        Assert.Empty(PaintLineage.Resolve(written).Problems);
    }

    [Theory]
    [InlineData("w/nothing", "lineage id 'w/nothing' names no paint")]
    [InlineData("Twin|Layer", "lineage 'Twin|Layer' names more than one paint in 'c'; name it by id")]
    [InlineData("c/ghost-ash", "lineage 'c/ghost-ash' names the record itself")]
    public void Link_refuses_a_forward_value_that_names_no_other_single_paint(string successor, string expected)
    {
        PaintLineageResult linked = PaintLineage.Link(
        [
            P("c/ghost-ash", "Ghost Ash", "Technical", supersededBy: successor),
            P("c/twin-a1", "Twin", "Layer"),
            P("c/twin-b2", "Twin", "Layer"),
        ]);

        Assert.Equal([$"c/ghost-ash 'Ghost Ash' [Technical]: {expected}"], linked.Problems);
        Assert.All(linked.Links, l => Assert.Equal(new PaintLineageLinks(null, null), l));
    }
}
