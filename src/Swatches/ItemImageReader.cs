using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>Reads the picture of one paint: a colour tile, a label or the bottle itself, where the configuration says it is.</summary>
public static class ItemImageReader
{
    private const int SmallestSample = 3; // pixels
    private static readonly Rgb Backdrop = new(247, 247, 247); // a studio's white, which a misplaced region reads
    private const double BackdropDistance = 18;

    /// <summary>Reads the first region that shows an even colour. If none does, an <see cref="InvalidDataException"/> says why.</summary>
    public static Reading Read(byte[] file, string code, ItemImage chart)
    {
        var image = RgbImage.Decode(file);
        var refusals = new List<string>();
        foreach (var region in chart.Region is { } only ? [only] : chart.Regions)
        {
            var box = PixelBox.Of(region, image);
            if (Math.Min(box.Width, box.Height) < SmallestSample)
            {
                refusals.Add("region too small");
                continue;
            }
            var sample = image.Crop(box);
            if (chart.RejectBackdrop && sample.Median.DistanceTo(Backdrop) < BackdropDistance) refusals.Add("backdrop-white");
            else if (sample.Spread > (chart.MaxSpread ?? 60)) refusals.Add(string.Create(CultureInfo.InvariantCulture, $"busy (spread {sample.Spread:F0})"));
            else
            {
                var measured = sample.InLight(chart.Brightness, chart.Gamma);
                return new Reading(code, 0, measured.Median, Reading.ConfidenceOf(sample), sample) { Measured = measured };
            }
        }
        throw new InvalidDataException(string.Join("; ", refusals));
    }
}
