using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class BoxContentsTests
{
    private static Source Read(string yaml) => Yaml.Parse<Source>(yaml, "f");

    private static readonly Source Shop = Read("""
        id: shop
        kind: retailer
        strategy: s
        catalog: paints
        scope: {contents: names, contentsAfter: contents, contentsNot: ^free}
        crossoverToProducts:
          reason: r
          category: paint-set
          anyOf:
            - {nameMatches: brush, category: hobby-supply}
            - {nameMatches: set}
        """);

    [Fact]
    public void The_contents_of_a_box_are_kept_as_they_stand()
    {
        const string Page = "<p>The best box.</p><p>Contents</p><ul><li>Red</li><li>Free brush</li><li>Blue”</li></ul><p>Enjoy!</p><p>Green</p>";
        Assert.Equal(["Red", "Blue”"], Contents(Shop, "Red set", Page)["contentNames"].Texts);
        Assert.Empty(Contents(Shop, "Red", Page).Names);
        Assert.Empty(Contents(Shop, "Brush set", Page).Names); // a box, but not of paints
        Assert.Empty(Contents(Shop, "Red set", "<p>Contents</p><p>Red</p>").Names); // one line is no list
        Assert.Empty(Contents(Shop, "Red set", null).Names);
    }

    [Theory]
    [InlineData("contents: codes, contentsCode: '^(\\d{3})\\b|no\\. (\\d{3})'", "contentCodes", "101,102,103")]
    [InlineData("contents: codes, contentsCode: '\\d{3}'", "contentCodes", "101,102,103")]
    [InlineData("contents: codes, contentsCode: '(1)0([1-3])'", "contentCodes", "11,12,13")]
    [InlineData("contents: lines", "contentLines", "101 Red,102.,no. 103,101 again")]
    [InlineData("contents: names", "contentNames", "101 Red,no. 103,101 again")]
    [InlineData("contents: names, contentsCode: '101 (\\w+)'", "contentNames", "Red,again")] // a line says more than the name
    public void Codes_names_and_lines_are_kept_apart(string scope, string hint, string found)
    {
        var shop = Read($"{{id: a, kind: retailer, strategy: s, scope: {{{scope}, contentsOf: box}}}}");
        Assert.Equal(found, string.Join(',', Contents(shop, "A Box", "101 Red<br>102.<br>no. 103<br>101 again")[hint].Texts));
    }

    [Theory]
    [InlineData("contents: names", "Contents,<80>,Red,Blue")]
    [InlineData("contents: names, contentsAfter: contents", "<80>,Red")] // a list that has a heading ends where the prose begins
    public void A_name_is_short_and_no_sentence(string scope, string found)
    {
        var (longest, tooLong) = (new string('a', 80), new string('b', 81));
        var shop = Read($"{{id: a, kind: retailer, strategy: s, scope: {{{scope}, contentsOf: box}}}}");
        var names = Contents(shop, "A box", $"Contents<br>{longest}<br>“No box!”<br>Red<br>{tooLong}<br>Blue<br>Free:<br>Why?")["contentNames"].Texts;
        Assert.Equal(found.Replace("<80>", longest, StringComparison.Ordinal), string.Join(',', names));
    }

    private static Hints Contents(Source shop, string name, string? html)
    {
        var hints = new Hints();
        BoxContents.AddTo(hints, shop, name, null, html);
        return hints;
    }
}
