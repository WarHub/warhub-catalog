using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>A run of tones, kept as five stops with straight lines between them.</summary>
public static class Gradients
{
    private const int StopCount = 5;
    private const double VisibleError = 0.5; // CIEDE2000; below it another stop shows nothing new

    /// <summary>The tones of a picture cut into so many equal slices from left to right.</summary>
    public static IReadOnlyList<GradientStop> Across(RgbImage picture, int count) => Along(picture, count, (across, _) => across);

    /// <param name="place">How far along the run a pixel lies, from its places across and down the picture. All three go from 0 to 1.</param>
    public static IReadOnlyList<GradientStop> Along(RgbImage picture, int count, Func<double, double, double> place) => [.. picture.Pixels
        .Select((pixel, i) => (Pixel: pixel, Slice: (int)(count * place((i % picture.Width + 0.5) / picture.Width, (i / picture.Width + 0.5) / picture.Height))))
        .GroupBy(pixel => pixel.Slice, pixel => pixel.Pixel).OrderBy(slice => slice.Key)
        .Select(slice => new GradientStop(Math.Round((slice.Key + 0.5m) / count, 3), Rgb.Median([.. slice]).Hex))];

    /// <summary>
    /// The stops that represent a measured run best: both ends, then each time the point that the stops so far represent worst.
    /// So a stop lands where a flat stretch begins to fade, not halfway down.
    /// </summary>
    public static IReadOnlyList<GradientStop> ChooseStops(IReadOnlyList<(decimal Position, Rgb Colour)> run)
    {
        var chosen = new SortedSet<int> { 0, run.Count - 1 };
        while (chosen.Count < StopCount)
        {
            // Rounded, so that of two equal errors the first wins on every machine.
            var (worst, error) = Enumerable.Range(0, run.Count).Where(i => !chosen.Contains(i))
                .Select(i => (i, Math.Round(ErrorAt(i), 9))).MaxBy(candidate => candidate.Item2);
            chosen.Add(error < VisibleError ? MiddleOfWidestGap() : worst);
        }
        return [.. chosen.Select(i => new GradientStop(run[i].Position, run[i].Colour.Hex))];

        double ErrorAt(int i)
        {
            var (before, after) = (run[chosen.Last(c => c < i)], run[chosen.First(c => c > i)]);
            var (red, green, blue) = Between(before.Colour, after.Colour, (double)((run[i].Position - before.Position) / (after.Position - before.Position)));
            return Colour.DeltaE2000(run[i].Colour.Lab, Colour.ToLab(red, green, blue));
        }

        int MiddleOfWidestGap()
        {
            var (from, to) = chosen.Zip(chosen.Skip(1)).MaxBy(gap => gap.Second - gap.First);
            return from + (to - from) / 2;
        }
    }

    /// <summary>The colour at a position; before the first and after the last stop, that stop's.</summary>
    public static Rgb ColourAt(IReadOnlyList<GradientStop> stops, decimal position)
    {
        if (position <= stops[0].Pos) return Rgb.Parse(stops[0].Hex);
        var next = stops.Skip(1).FirstOrDefault(stop => position <= stop.Pos);
        if (next is null) return Rgb.Parse(stops[^1].Hex);
        var last = stops.Last(stop => stop.Pos < position);
        var (red, green, blue) = Between(Rgb.Parse(last.Hex), Rgb.Parse(next.Hex), (double)((position - last.Pos) / (next.Pos - last.Pos)));
        return new Rgb(HalfUp(red), HalfUp(green), HalfUp(blue));

        // As a browser draws it. Everywhere else in this project halves go to the even number.
        static byte HalfUp(double channel) => (byte)Math.Floor(channel + 0.5);
    }

    private static (double Red, double Green, double Blue) Between(Rgb from, Rgb to, double share) =>
        (from.Red + (to.Red - from.Red) * share, from.Green + (to.Green - from.Green) * share, from.Blue + (to.Blue - from.Blue) * share);
}
