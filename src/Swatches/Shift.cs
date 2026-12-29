using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>The hues of a paint that shifts, where its picture shows them side by side.</summary>
public static class Shift
{
    private const double OneHue = 8; // in a and b of CIELAB: a region that changes less shows one hue

    private static readonly Func<double, double, double>[] Ways = [(across, _) => across, (_, down) => down, (across, down) => (across + down) / 2, (across, down) => (across + 1 - down) / 2];

    public static bool IsOn(Paint paint) => paint.Details.Effects.Contains(Effect.ColourShift);

    /// <summary>The hues of the region and the middle one as the colour. A region with one hue stays as it was read.</summary>
    /// <remarks>Makers draw the hues across, down or from corner to corner, and on pictures of one range in several ways: they are read the way they change most.</remarks>
    public static Reading Of(Reading reading, int? count)
    {
        if (count is not { } hues) return reading;
        var stops = Ways.Select(way => Gradients.Along(reading.Measured, hues, way)).MaxBy(ChangeOf)!;
        return ChangeOf(stops) < OneHue ? reading : reading with { Stops = stops, Colour = Rgb.Parse(stops[hues / 2].Hex) };
    }

    /// <summary>How far the hues go. Brightness does not count, because a round bottle is dark at its side whatever is in it.</summary>
    private static double ChangeOf(IReadOnlyList<GradientStop> stops)
    {
        var tones = stops.Select(stop => Rgb.Parse(stop.Hex).Lab).ToList();
        return Math.Round(tones.Max(tone => Math.Sqrt(Math.Pow(tone.A - tones[0].A, 2) + Math.Pow(tone.B - tones[0].B, 2))), 9); // rounded, so that every machine chooses the same way
    }
}
