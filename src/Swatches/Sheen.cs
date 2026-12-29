using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>
/// How a metal or a pearl looks: not one colour, but a run from its shadow to its light. The pixels of a chip or picture are put
/// in order from dark to bright, so grain, brush strokes and the side that the light comes from do not count.
/// </summary>
public static class Sheen
{
    private static readonly decimal[] Places = [0.1m, 0.3m, 0.5m, 0.7m, 0.9m]; // the outer tenths are an edge or a glare
    private const double Around = 0.05;
    private const double Flat = 5; // CIEDE2000 from end to end: a chip this even is printed in one colour and shows no sheen
    private const double Near = 10; // CIEDE2000, up to which one paint may still stand in for another

    public static bool IsOn(Paint paint) => paint.Details.Effects.Any(effect => effect is Effect.Metallic or Effect.Pearl);

    /// <summary>For a paint with a sheen, its run and the middle of it as the colour. Any other paint, a chip without a sheen and a chart that draws its metals stay as they were read.</summary>
    public static Reading Of(Reading reading, Paint paint, Chart chart)
    {
        if (!IsOn(paint) || !chart.ShowsSheen) return reading;
        var stops = StopsOf(reading.Measured);
        return Rgb.Parse(stops[0].Hex).DeltaE(Rgb.Parse(stops[^1].Hex)) < Flat ? reading with { Stops = [] }
            : reading with { Stops = stops, Colour = Rgb.Parse(stops[Places.Length / 2].Hex) };
    }

    /// <summary>What a gradient of this paint runs through.</summary>
    public static Gradient? GradientOf(Reading reading, Paint paint, Chart chart) => reading.Stops.Count == 0 ? null : new Gradient(Axis.Horizontal,
        IsOn(paint) && chart.ShowsSheen ? Shows.Sheen : paint.Details.Effects.Contains(Effect.ColourShift) ? Shows.Shift : Shows.Thickness, reading.Stops);

    /// <summary>Whether a paint that has its colour may take its run from here: the colour has to be in it.</summary>
    public static bool Fits(Reading reading, Paint paint) =>
        reading.Stops.Count > 0 && reading.Stops.Min(stop => Rgb.Parse(stop.Hex).DeltaE(Rgb.Parse(paint.Details.Hex))) <= Near;

    public static IReadOnlyList<GradientStop> StopsOf(RgbImage picture)
    {
        // Of two equally bright pixels the numbers decide, so that every machine puts them in one order.
        var pixels = picture.Pixels.OrderBy(pixel => 299 * pixel.Red + 587 * pixel.Green + 114 * pixel.Blue).ThenBy(pixel => (pixel.Red << 8) + pixel.Green).ToArray();
        return [.. Places.Select(place =>
        {
            var from = (int)(((double)place - Around) * pixels.Length);
            return new GradientStop(place, Rgb.Median(pixels[from..Math.Max(from + 1, (int)(((double)place + Around) * pixels.Length))]).Hex);
        })];
    }
}
