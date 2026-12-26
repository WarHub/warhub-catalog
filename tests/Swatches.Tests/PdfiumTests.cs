using static WarHub.Catalog.Swatches.Tests.TestPictures;

namespace WarHub.Catalog.Swatches.Tests;

public class PdfiumTests
{
    [Fact]
    public void A_page_is_rendered_without_smoothing()
    {
        var pdf = new TestPdf().Page().Box(Red, 20.3, 20.3, 30.4, 30.4).RoundedBox(Green, 60.3, 20.3, 30.4, 30.4).Picture(Red, 100.3, 20.3, 30.4, 30.4, right: Green).Text("smooth", 200.3, 20.3);
        var page = Pdfium.ReadPage(pdf.ToBytes(), 0);
        Assert.Equal((834, 417), (page.Image.Width, page.Image.Height)); // 400 by 200 points at 150 to the inch, rounded up
        Assert.Equal([Black, Green, Red, White], page.Image.Pixels.Distinct().OrderBy(colour => colour.Hex, StringComparer.Ordinal));
    }

    [Fact]
    public void Only_upright_characters_are_read_and_none_that_pdfium_adds()
    {
        // It takes a gap of two points for a space.
        var pdf = new TestPdf().Page().Text("A", 100, 20, size: 5).Text("1", 105.3, 20, size: 5).TurnedText("www.maker.test", 112, 24);
        Assert.Equal("A1", Assert.Single(Pdfium.ReadPage(pdf.ToBytes(), 0).Words).Text);
    }

    [Fact]
    public void A_word_is_as_high_as_its_font_is_large_and_begins_where_it_was_placed()
    {
        var page = Pdfium.ReadPage(new TestPdf().Page().Text("A1", 100, 20, size: 5, scale: 2).ToBytes(), 0);
        var box = Assert.Single(page.Words).Box;
        Assert.Equal((100, 10), (Math.Round(box.Left, 3), Math.Round(box.Height, 3)));
    }

    [Fact]
    public void What_is_no_pdf_or_lacks_the_page_is_refused()
    {
        Assert.Throws<InvalidDataException>(() => Pdfium.ReadPage("<html>gone</html>"u8.ToArray(), 0));
        Assert.Throws<InvalidDataException>(() => Pdfium.ReadPage(new TestPdf().Page().ToBytes(), 1));
    }
}
