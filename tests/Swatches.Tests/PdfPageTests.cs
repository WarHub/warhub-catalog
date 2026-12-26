using System.Text;

namespace WarHub.Catalog.Swatches.Tests;

public class PdfPageTests
{
    [Fact]
    public void Characters_beside_each_other_are_a_word_and_the_lines_go_from_top_to_bottom()
    {
        // Each is 5 points wide and 6 high. A line may slant: it ends where the next top is more than 3 points below the last.
        (char Character, double Left, double Top)[] printed =
        [
            ('z', 0, 20), ('0', 5, 2), ('A', 0, 0), // out of order, as many programs write them
            ('1', 18, 0), // too far to the right
            ('\u0002', 23, 0), ('b', 24, 0), // a control character parts words
            ('c', 29, 5), // too low, but of the line through 0 and 2
        ];
        var words = PdfPage.ToWords(printed.Select(p => (new Rune(p.Character), new PointBox(p.Left, p.Top, p.Left + 5, p.Top + 6))));
        Assert.Equal([("A0", 0), ("1", 0), ("b", 0), ("c", 0), ("z", 1)], words.Select(word => (word.Text, word.Line)));
        Assert.Equal(new PointBox(0, 0, 10, 8), words[0].Box);
    }
}
