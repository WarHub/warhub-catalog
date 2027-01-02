using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>A colour that a chart shows beside a label.</summary>
/// <param name="Label">The code, or the name on a chart that prints names.</param>
/// <param name="Page">Counted from 0; 0 for a picture.</param>
/// <param name="Crop">What was read, for a person to check.</param>
public sealed record Reading(string Label, int Page, Rgb Colour, Confidence Confidence, RgbImage Crop)
{
    /// <summary>The tones from left to right, when the chart draws the paint as a run of them; of a sheen, from dark to bright.</summary>
    public IReadOnlyList<GradientStop> Stops { get; init; } = [];

    /// <summary>What the colour was read off, where that is only a part of <see cref="Crop"/>, or the same in another light.</summary>
    public RgbImage Measured { get => field ?? Crop; init; }

    /// <summary>JPEG noise and grain stay below 18; a brushed metal or a gradient does not.</summary>
    public static Confidence ConfidenceOf(RgbImage sample) => sample.Spread < 18 ? Confidence.High : Confidence.Medium;
}
