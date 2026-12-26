using System.Text;

namespace WarHub.Catalog.Swatches.Tests;

public class SvgTileTests
{
    [Theory]
    [InlineData("""<g fill="" clip-path="url(#pot)"><rect fill="#FFF55A"/></g><g fill="#292929"><path/></g>""")] // the letters outside do not count
    [InlineData("""<g fill="#292929"><g fill="#FFF55A"><g fill="" clip-path="url('#spray')"><path/><path/><path fill="none"/></g></g></g>""")] // from the nearest ancestor that has one
    [InlineData("""<g style="CLIP-PATH: url(#pot)"><rect fill="#292929" style="fill:#292929; fill:#fff55a"/></g>""")] // the style wins, and in it the last word
    [InlineData("""<style> </style><defs><g clip-path="url(#pot)"><rect fill="#292929"/></g></defs><rect clip-path="url(#pot)" fill="#FFF55A" opacity="1" filter="none"/>""")]
    public void The_fill_of_the_pot_is_read(string content) => Assert.Equal("#FFF55A", SvgTile.ReadFill(Drawing(content)).Hex);

    [Theory]
    [InlineData("""<rect fill="#FFF55A"/>""", "no pot fill")]
    [InlineData("""<g clip-path="url(#pot)"><rect/></g>""", "no explicit fill")]
    [InlineData("""<g clip-path="url(#pot)"><rect fill="#FFF55A"/><rect fill="#292929"/></g>""", "ambiguous pot fills: #292929, #FFF55A")]
    [InlineData("""<g clip-path="url(#pot)"><rect fill="url(#a)"/></g>""", "paint server")]
    [InlineData("""<g clip-path="url(#pot)"><rect fill="gold"/></g>""", "unsupported pot fill 'gold'")]
    [InlineData("""<g clip-path="url(#pot)"><rect fill="#FFF55A"/><use/></g>""", "<use>")]
    [InlineData("""<style>rect { fill: red }</style><g clip-path="url(#pot)"><rect fill="#FFF55A"/></g>""", "<style> sheet")]
    [InlineData("""<g opacity="50%"><g clip-path="url(#pot)"><rect fill="#FFF55A"/></g></g>""", "opacity")]
    [InlineData("""<g clip-path="url(#pot)"><rect fill="#FFF55A" fill-opacity="0.9"/></g>""", "fill-opacity")]
    [InlineData("""<g clip-path="url(#pot)" style="display:none"><rect fill="#FFF55A"/></g>""", "display")]
    [InlineData("""<g clip-path="url(#pot)"><rect fill="#FFF55A" visibility="hidden"/></g>""", "visibility")]
    [InlineData("""<g clip-path="url(#pot)"><rect fill="#FFF55A" visibility="collapse"/></g>""", "visibility")]
    [InlineData("""<g clip-path="url(#pot)" filter="url(#a)"><rect fill="#FFF55A"/></g>""", "filter")]
    [InlineData("""<g clip-path="url(#pot)" mask="url(#a)"><rect fill="#FFF55A"/></g>""", "mask")]
    [InlineData("""<g clip-path="url(#pot)" style="mix-blend-mode: multiply"><rect fill="#FFF55A"/></g>""", "mix-blend-mode")]
    [InlineData("""<g>""", "unparseable svg")]
    public void A_drawing_that_shows_another_colour_or_none_is_refused(string content, string reason) =>
        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => SvgTile.ReadFill(Drawing(content))).Message, StringComparison.Ordinal);

    [Fact]
    public void A_drawing_with_a_document_type_is_refused() =>
        Assert.Throws<InvalidDataException>(() => SvgTile.ReadFill([.. "<!DOCTYPE svg [<!ENTITY colour '#FFF55A'>]>"u8, .. Drawing("""<rect clip-path="url(#pot)" fill="&colour;"/>""")]));

    private static byte[] Drawing(string content) => Encoding.UTF8.GetBytes($"""<svg xmlns="http://www.w3.org/2000/svg">{content}</svg>""");
}
