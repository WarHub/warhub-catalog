namespace WarHub.Catalog.Core.Tests;

public class TextTests
{
    [Theory]
    [InlineData("Tom &amp; Jerry", "Tom & Jerry")]
    [InlineData("&amp;lt;", "&lt;")]
    [InlineData("&eacute;t&eacute", "été")]
    [InlineData("&notit;", "¬it;")]
    [InlineData("&nosuch; & &;", "&nosuch; & &;")]
    [InlineData("1&#150;2 &#x80; &#8482", "1–2 € ™")]
    [InlineData("&#0;&#xD800;&#x110000;&#99999999999;", "\uFFFD\uFFFD\uFFFD\uFFFD")]
    [InlineData("a&#1;b", "ab")]
    public void Entities_are_read_as_browsers_read_them(string html, string text) => Assert.Equal(text, Html.Decode(html));

    [Theory]
    [InlineData(null, null)]
    [InlineData(" &nbsp; ", null)]
    [InlineData(" a &amp; b\n", "a & b")]
    [InlineData("\u001fa\u001c \u001d", "a")]
    public void Trimmed_text_is_never_empty(string? html, string? text) => Assert.Equal(text, Html.Trimmed(html));

    [Fact]
    public void Tags_part_words_only_where_the_reader_says_so()
    {
        Assert.Equal("Dark Red", Html.Collapsed("<b>Dark</b><i>Red</i>\n", " "));
        Assert.Equal("DarkRed", Html.Collapsed("<b>Dark</b><i>Red</i>\n", ""));
        Assert.Equal("Dark Red", Html.Spaced("\u001eDark\u001f \u00a0Red"));
    }

    [Fact]
    public void Lines_end_where_a_browser_ends_them() =>
        Assert.Equal(["Contents:", "", "1 x Red", "", "2 x Blue & Green", "", "end", "a", "b", "<5 ml>", ""],
            Html.Lines("Contents:<ul><li>1 x <b>Red</b></li><li>2 x Blue &amp;  Green</li></ul>end<BR/>a\nb<P>&lt;5 ml&gt;</P>"));

    [Theory]
    [InlineData("Nº1", "no1", "n-1")]
    [InlineData("Élan Red", "elan-red", "lan-red")]
    [InlineData("E\u0301lan", "elan", "elan")]
    [InlineData("Titan® INK™ d’Or", "titan-inktm-d-or", "titan-ink-d-or")]
    [InlineData("Rock‘n’Roll", "rock-n-roll", "rock-n-roll")]
    [InlineData("★", "", "unknown")]
    public void Products_and_paints_have_slugs_of_their_own(string name, string product, string paint) =>
        Assert.Equal((product, paint), (Slug.Product(name), Slug.Paint(name)));

    [Fact]
    public void A_name_key_finds_by_letters_and_tells_apart_by_punctuation()
    {
        Assert.Equal("ironredbrown2", NameKey.Letters("IRON Red-Brown (2)"));
        Assert.Equal("izmir", NameKey.Letters("İzmir"));
        Assert.Equal("iron red-brown", NameKey.Identity(" 'IRON\u00a0 Red-Brown' "));
        Assert.Equal("red", NameKey.Identity("\"Red \""));
        Assert.Equal("fi 1", NameKey.Identity("ﬁ １"));
        Assert.Equal((0.8, 1, 0), (NameKey.Likeness("ochre", "ocher"), NameKey.Likeness("red", "red"), NameKey.Likeness("red", "sky")));
    }

    [Fact]
    public void Pots_are_found_and_taken_out()
    {
        Assert.Equal([12, 24], Sizes.PotsMl("BASE: SOME RED (12ML) or 24 ml, 5mls"));
        Assert.Equal("BASE: SOME RED ( )", Sizes.WithoutPots("BASE: SOME RED (12ML)"));
    }

    [Fact]
    public void Patterns_of_our_files_are_written_as_Python_writes_them()
    {
        Assert.Equal("7", DataPattern.Whole("(?P<code>[0-9])|x").Match("7").Groups["code"].Value);
        Assert.DoesNotMatch(DataPattern.Whole("a|b"), "ab");
        Assert.Equal("12-34$", DataPattern.Whole("(..)(..)").Replace("1234", DataPattern.Replacement(@"\1-\2$")));
        Assert.Throws<System.Text.RegularExpressions.RegexParseException>(() => DataPattern.Find("("));
    }

    [Theory]
    [InlineData("a wh40k. box", true)]
    [InlineData("WH40K.", true)]
    [InlineData("wh40kx", false)]
    [InlineData("xwh40k. ", false)]
    [InlineData("é wh40k.é", false)] // letters of all languages
    public void A_name_is_found_as_whole_words(string text, bool found) => Assert.Equal(found, DataPattern.Words("WH40K.").IsMatch(text));

    [Fact]
    public void What_NET_would_silently_read_otherwise_is_refused()
    {
        Assert.Throws<ArgumentException>(() => DataPattern.Find("a{,3}"));
        Assert.Matches(DataPattern.Find(@"a\{,3}"), "a{,3}");
        Assert.Throws<System.Text.Json.JsonException>(() => DataPattern.Check("(a)", @"\g<1>0"));
        DataPattern.Check("(a)", @"\10");
    }

    [Fact]
    public void Headings_and_cells_are_lines_and_other_tags_part_no_word() => Assert.Equal(["", "Size", "", "17 ml", ""], Html.Lines("<h2>Size</h2><td><b>1</b>7 ml</td>"));

    [Fact]
    public void A_line_break_can_be_written_as_a_closing_tag() => Assert.Equal(["a", "b"], Html.Lines("a</br>b"));
}
