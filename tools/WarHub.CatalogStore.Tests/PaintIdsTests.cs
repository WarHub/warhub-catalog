namespace WarHub.CatalogStore.Tests;

/// <summary>
/// Paint ids must depend only on the paint they name. The scheme before content qualification
/// sorted a name-collision group and appended -2/-3 by INDEX, so an id was really a statement
/// about the group's membership: inserting one paint renumbered its siblings, and a name
/// legitimately ending in a digit could collide with another name's positional suffix and silently
/// drop a record. Then ids were content-qualified but still recomputed on every publish; now they
/// are stored, and the rule below runs only for a record that has none.
///
/// The <see cref="PaintIds.Seed"/> cases are the publisher's old PaintIdTests, ported unchanged:
/// seeding has to reproduce what that rule published.
/// </summary>
public sealed class PaintIdsTests
{
    private static PaintIdSubject Paint(
        string name, string set, string hex, string? code = null, string? id = null, string? releaseKey = null) =>
        new(id, name, set, code, hex, releaseKey);

    [Fact]
    public void Colliding_names_are_qualified_by_set_and_nobody_keeps_the_bare_id()
    {
        // A consumer holding the old bare id should get a clean 404, never silently another colour.
        IReadOnlyList<string> ids = PaintIds.Seed("citadel-colour",
        [
            Paint("Hexwraith Flame", "Technical", "#29A236"),
            Paint("Hexwraith Flame", "Contrast", "#2AA337"),
        ]);

        Assert.Equal(["citadel-colour/hexwraith-flame-technical", "citadel-colour/hexwraith-flame-contrast"], ids);
    }

    [Fact]
    public void An_uncollided_name_keeps_its_bare_id()
    {
        Assert.Equal(["citadel-colour/mephiston-red"],
            PaintIds.Seed("citadel-colour", [Paint("Mephiston Red", "Base", "#9A0E05")]));
    }

    [Fact]
    public void Qualification_escalates_to_hex_when_set_and_code_are_both_equal()
    {
        // The reformulation case: same name, set and product code, different colour. Vallejo's
        // Viking Grey is exactly this, and qualifying on set alone silently dropped one of them.
        IReadOnlyList<string> ids = PaintIds.Seed("vallejo",
        [
            Paint("Viking Grey", "Xpress Color Intense", "#374855", "72.483"),
            Paint("Viking Grey", "Xpress Color Intense", "#45515D", "72.483"),
        ]);

        Assert.Equal(
            ["vallejo/viking-grey-xpress-color-intense-72-483-374855", "vallejo/viking-grey-xpress-color-intense-72-483-45515d"],
            ids);
    }

    [Fact]
    public void Only_the_members_that_still_clash_escalate()
    {
        // Kommando Khaki's shape: two Foundation pots with no code and different colours, beside a
        // third record of the name in another range. The code level says `-unknown` for a missing
        // code, exactly as the publisher's rule did (2 published ids carry it).
        IReadOnlyList<string> ids = PaintIds.Seed("citadel-colour",
        [
            Paint("Kommando Khaki", "Foundation (discontinued)", "#9B8C7B"),
            Paint("Kommando Khaki", "Foundation (discontinued)", "#9E915C"),
            Paint("Kommando Khaki", "Layer", "#A09B7A"),
        ]);

        Assert.Equal(
        [
            "citadel-colour/kommando-khaki-foundation-discontinued-unknown-9b8c7b",
            "citadel-colour/kommando-khaki-foundation-discontinued-unknown-9e915c",
            "citadel-colour/kommando-khaki-layer",
        ], ids);
    }

    [Fact]
    public void A_name_ending_in_a_digit_no_longer_collides_with_a_positional_suffix()
    {
        // Under the old scheme "Blue" + "Blue 2" could both want `brand/blue-2` and the dictionary
        // write silently kept one. Measured: 6 real records were lost this way.
        IReadOnlyList<string> ids = PaintIds.Seed("tamiya",
        [
            Paint("Blue", "Spray", "#0000FF"),
            Paint("Blue", "Aircraft Spray", "#0000EE"),
            Paint("Blue 2", "Spray", "#0000DD"),
        ]);

        Assert.Equal(3, ids.Distinct().Count());
        Assert.Contains("tamiya/blue-2", ids);
    }

    [Fact]
    public void An_accented_name_seeds_the_id_production_published()
    {
        // Both ids are in release v2026.12.17.2, built under InvariantGlobalization, where the
        // accented letter was never decomposed. A rule that strips the accent instead would reseed
        // them as `olivgrun-base` and `ral-6007-grun` (40 published ids would move in all).
        IReadOnlyList<string> ids = PaintIds.Seed("ak-interactive",
        [
            Paint("Olivgrün Base", "AFV", "#5F7537", "AK172"),
            Paint("Ral 6007 Grün", "AFV (3rd Gen)", "#2A2D1C", "AK11308"),
        ]);

        Assert.Equal(["ak-interactive/olivgr-n-base", "ak-interactive/ral-6007-gr-n"], ids);
    }

    [Fact]
    public void Seed_ignores_whatever_is_stored()
    {
        Assert.Equal(["citadel-colour/mephiston-red"],
            PaintIds.Seed("citadel-colour", [Paint("Mephiston Red", "Base", "#9A0E05", id: "citadel-colour/anything")]));
    }

    [Fact]
    public void With_nothing_stored_assigning_is_seeding()
    {
        PaintIdSubject[] brand =
        [
            Paint("Hexwraith Flame", "Technical", "#29A236"),
            Paint("Hexwraith Flame", "Contrast", "#2AA337"),
            Paint("Viking Grey", "Xpress Color Intense", "#374855", "72.483"),
            Paint("Viking Grey", "Xpress Color Intense", "#45515D", "72.483"),
            Paint("Mephiston Red", "Base", "#9A0E05"),
        ];

        Assert.Equal(PaintIds.Seed("b", brand), PaintIds.AssignMissing("b", brand));
    }

    [Fact]
    public void A_stored_id_is_kept_verbatim_even_where_the_rule_would_now_say_otherwise()
    {
        // The stored bare id stays with the record that has it, though a second record of the name
        // now exists and the rule would qualify both.
        IReadOnlyList<string> ids = PaintIds.AssignMissing("citadel-colour",
        [
            Paint("Baal Red", "Shade", "#7A1F1A", id: "citadel-colour/baal-red"),
            Paint("Mephiston Red", "Base", "#9A0E05", id: "citadel-colour/renamed-long-ago"),
        ]);

        Assert.Equal(["citadel-colour/baal-red", "citadel-colour/renamed-long-ago"], ids);
    }

    [Fact]
    public void A_newcomer_sharing_a_stored_name_is_qualified_and_the_stored_record_keeps_the_bare_id()
    {
        IReadOnlyList<string> ids = PaintIds.AssignMissing("citadel-colour",
        [
            Paint("Baal Red", "Shade", "#7A1F1A", id: "citadel-colour/baal-red"),
            Paint("Baal Red", "Contrast", "#8B1A1A"),
        ]);

        Assert.Equal(["citadel-colour/baal-red", "citadel-colour/baal-red-contrast"], ids);
    }

    [Fact]
    public void A_newcomer_whose_qualified_id_is_taken_escalates_to_its_code()
    {
        IReadOnlyList<string> ids = PaintIds.AssignMissing("citadel-colour",
        [
            Paint("Abaddon Black", "Base", "#000000", code: "99189950232", id: "citadel-colour/abaddon-black-base"),
            Paint("Abaddon Black", "Air", "#000000", id: "citadel-colour/abaddon-black-air"),
            Paint("Abaddon Black", "Base", "#000000", code: "99189950289"),
        ]);

        Assert.Equal("citadel-colour/abaddon-black-base-99189950289", ids[2]);
    }

    [Fact]
    public void Newcomers_that_want_the_same_id_both_escalate()
    {
        // Symmetric, as seeding is: neither keeps the contested value, so the outcome does not
        // depend on which of the two the archive lists first.
        PaintIdSubject stored = Paint("Ghost Ash", "Technical", "#010203", id: "x/ghost-ash");
        PaintIdSubject a = Paint("Ghost Ash", "Layer", "#111111", code: "A1");
        PaintIdSubject b = Paint("Ghost Ash", "Layer", "#222222", code: "B2");

        Assert.Equal(["x/ghost-ash", "x/ghost-ash-layer-a1", "x/ghost-ash-layer-b2"], PaintIds.AssignMissing("x", [stored, a, b]));
        Assert.Equal(["x/ghost-ash", "x/ghost-ash-layer-b2", "x/ghost-ash-layer-a1"], PaintIds.AssignMissing("x", [stored, b, a]));
    }

    [Fact]
    public void A_retired_id_is_never_handed_out_again()
    {
        // `x/foo` named a paint that was retracted. A new, unrelated "Foo" is alone in its name
        // group, which would normally earn the bare id; it is qualified instead.
        Assert.Equal(["x/foo-base"],
            PaintIds.AssignMissing("x", [Paint("Foo", "Base", "#123456")], retired: ["x/foo"]));
    }

    [Fact]
    public void A_bare_id_taken_by_another_name_group_is_not_reused()
    {
        // "Blue" in a range literally called "2" was stored as `t/blue-2`; a new "Blue 2" is alone
        // in its own name group, but its bare id is taken.
        IReadOnlyList<string> ids = PaintIds.AssignMissing("t",
        [
            Paint("Blue", "2", "#0000FF", id: "t/blue-2"),
            Paint("Blue", "Spray", "#0000EE", id: "t/blue-spray"),
            Paint("Blue 2", "Spray", "#0000DD"),
        ]);

        Assert.Equal("t/blue-2-spray", ids[2]);
    }

    [Fact]
    public void The_release_key_is_the_last_qualifier()
    {
        // Two releases of one colour that agree on everything else -- the case a roster brand can
        // produce, where the release key is the only field that tells them apart.
        IReadOnlyList<string> ids = PaintIds.AssignMissing("w",
        [
            Paint("Baal Red", "Contrast", "", releaseKey: "gw:29-67/contrast/18ml"),
            Paint("Baal Red", "Contrast", "", releaseKey: "gw:29-67/contrast/24ml"),
        ]);

        Assert.Equal(
            ["w/baal-red-contrast-unknown-gw-29-67-contrast-18ml", "w/baal-red-contrast-unknown-gw-29-67-contrast-24ml"],
            ids);
    }

    [Fact]
    public void Two_indistinguishable_newcomers_are_refused()
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => PaintIds.AssignMissing("x",
        [
            Paint("Twin", "Range", "#000000", code: "T1"),
            Paint("Twin", "Range", "#000000", code: "T1"),
        ]));
        Assert.Contains("'Twin' [Range]", ex.Message);
    }

    [Theory]
    [InlineData(null, "no stored id")]
    [InlineData("  ", "no stored id")]
    [InlineData("citadel-colour/Abaddon-Black", "does not match")]
    [InlineData("citadel-colour/abaddon black", "does not match")]
    [InlineData("abaddon-black", "does not match")]
    [InlineData("vallejo/abaddon-black", "is not prefixed by its brand slug 'citadel-colour/'")]
    [InlineData("citadel-colour-x/abaddon-black", "is not prefixed by its brand slug 'citadel-colour/'")]
    public void A_stored_id_that_breaks_the_grammar_is_described(string? id, string expected)
    {
        Assert.Contains(expected, PaintIds.Problem(id, "citadel-colour"));
    }

    [Fact]
    public void A_well_formed_id_of_the_brand_has_no_problem()
    {
        Assert.Null(PaintIds.Problem("citadel-colour/abaddon-black-base", "citadel-colour"));
    }

    [Theory]
    [InlineData("citadel-colour/abaddon-black\n", @"'citadel-colour/abaddon-black\n'")]
    [InlineData("citadel-colour/abaddon-black\r\n", @"'citadel-colour/abaddon-black\r\n'")]
    [InlineData("citadel-colour/abaddon-black\n\n", @"'citadel-colour/abaddon-black\n\n'")]
    public void A_trailing_newline_breaks_the_grammar(string id, string shown)
    {
        // In .NET, `$` also matches just before a final "\n", so a check run on the published
        // pattern itself accepted the first of these: the archive's `id: >` block scalar, say. It
        // then published verbatim, did not count as taken for the visually identical bare id, and
        // an ECMA-262 schema validator, where `$` is the end of the input, rejected paints.json.
        // The message escapes the newline, so it is visible.
        string? problem = PaintIds.Problem(id, "citadel-colour");

        Assert.Contains($"id {shown} does not match", problem);
    }
}
