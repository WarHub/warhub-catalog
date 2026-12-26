using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches.Tests;

public class GradientsTests
{
    [Fact]
    public void A_run_of_one_colour_gets_even_stops() =>
        Assert.Equal([0.02m, 0.26m, 0.50m, 0.74m, 0.98m], Gradients.ChooseStops(Run(_ => 100)).Select(stop => stop.Pos));

    [Theory]
    [InlineData(0.34, new[] { 0.02, 0.18, 0.34, 0.66, 0.98 })] // of gaps of one width the lowest is halved
    [InlineData(0.36, new[] { 0.02, 0.18, 0.36, 0.66, 0.98 })] // and an odd one below its middle
    public void A_stop_stands_where_the_flat_part_ends_and_the_others_halve_the_widest_gaps(double end, double[] stops) =>
        Assert.Equal(stops, Gradients.ChooseStops(Run(position => position <= end ? 40 : Math.Round(40 + (position - end) * 300))).Select(stop => (double)stop.Pos));

    [Fact]
    public void Of_two_points_that_are_shown_equally_badly_the_first_becomes_a_stop()
    {
        // Rises to the middle and falls again, with one dark line on each side. The last digits of the two errors differ.
        var run = Run(position => Math.Round(24 - 50 * Math.Abs(position - 0.5)) is var step && step == 5 ? 10 : Math.Floor(200 * step / 24));
        Assert.Equal([0.02m, 0.12m, 0.14m, 0.50m, 0.98m], Gradients.ChooseStops(run).Select(stop => stop.Pos));
    }

    [Theory]
    [InlineData(0.1, 10)] // before the first stop
    [InlineData(0.3, 11)] // 10.5 is rounded up
    [InlineData(0.4, 11)]
    [InlineData(0.5, 111)] // 110.5 is rounded up, not to even
    [InlineData(0.9, 210)]
    public void A_colour_between_stops_lies_on_the_line_between_them(double position, byte expected)
    {
        GradientStop[] stops = [new(0.2m, "#0A0A0A"), new(0.4m, "#0B0B0B"), new(0.6m, "#D2D2D2")];
        Assert.Equal(new Rgb(expected, expected, expected), Gradients.ColourAt(stops, (decimal)position));
    }

    private static List<(decimal, Rgb)> Run(Func<double, double> greyAt) =>
        [.. GwTile.Positions.Select(position => (position, new Rgb((byte)greyAt((double)position), (byte)greyAt((double)position), (byte)greyAt((double)position))))];
}
