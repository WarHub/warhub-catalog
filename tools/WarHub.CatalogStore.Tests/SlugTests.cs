namespace WarHub.CatalogStore.Tests;

/// <summary>
/// <see cref="Slug.Make"/> is half of every paint id the tool seeds or mints, so its output is a
/// published contract: a change re-keys no stored id, but it hands every later paint an id the
/// earlier rule would not have minted, and reseeding an id-less archive with it re-keys published
/// ids. The publisher runs under <c>InvariantGlobalization</c>, where <c>Normalize(FormD)</c> did
/// not decompose, so every id it published was slugged WITHOUT decomposition. These cases pin that
/// rule on every host. This test project runs with ICU, where FormD does decompose, so putting
/// <c>Normalize(FormD)</c> back fails them.
/// </summary>
public sealed class SlugTests
{
    [Theory]
    [InlineData("Olivgrün Base", "olivgr-n-base")]                 // ak-interactive/olivgr-n-base
    [InlineData("RAL 6007 Grün", "ral-6007-gr-n")]                 // ak-interactive/ral-6007-gr-n
    [InlineData("French Army Desert Sand (sable Désert Ir)", "french-army-desert-sand-sable-d-sert-ir")]
    [InlineData("ü", "unknown")]
    public void A_precomposed_accented_letter_is_a_separator_not_its_base_letter(string value, string expected)
    {
        Assert.Equal(expected, Slug.Make(value));
    }

    [Fact]
    public void A_combining_mark_that_is_already_separate_is_still_dropped()
    {
        // "u" followed by U+0308 COMBINING DIAERESIS: the decomposed spelling of the same name.
        Assert.Equal("olivgrun-base", Slug.Make("Olivgrün Base"));
    }

    [Theory]
    [InlineData("Abaddon Black", "abaddon-black")]
    [InlineData("  --Foundation (discontinued)--  ", "foundation-discontinued")]
    [InlineData("72.483", "72-483")]
    [InlineData("", "unknown")]
    [InlineData("!!!", "unknown")]
    public void Everything_but_lowercase_ascii_letters_and_digits_collapses_to_one_hyphen(string value, string expected)
    {
        Assert.Equal(expected, Slug.Make(value));
    }
}
