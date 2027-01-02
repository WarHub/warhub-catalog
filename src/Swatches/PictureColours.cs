using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>Colours from pictures that show one paint each.</summary>
internal static partial class PictureColours
{
    private const int Compared = 40; // paints with a colour whose pictures are read too: enough to judge whether the region is right
    private const double Near = 40; // plain distance; a picture under studio light is seldom nearer than half of it

    public static async Task Read(BrandReading brand, ItemImage chart, CancellationToken stop)
    {
        // One code may name a pot, a spray and a set of both. In the sets of the chart its first paint is meant.
        var paints = brand.Paints.Paints
            .Where(paint => (chart.Set is null || paint.Details.Set == chart.Set) && paint.Details.Set.StartsWith(chart.SetPrefix ?? "", StringComparison.Ordinal))
            .Where(paint => chart.GradientStops is null || Shift.IsOn(paint))
            .DistinctBy(LabelOf, StringComparer.Ordinal)
            .Where(paint => chart.OnlyCodes.Count == 0 || chart.OnlyCodes.Contains(LabelOf(paint), StringComparer.Ordinal))
            .Where(paint => paint.Colourless != true && AddressOf(paint, chart) is not null) // the picture of a clear coat shows what is behind it
            .ToLookup(paint => brand.Wants(paint, chart) || (chart.ShowsSheen && brand.WantsSheen(paint)) || (chart.GradientStops is not null && paint.Details.Gradient is null) || chart.SkipCodes.Contains(LabelOf(paint), StringComparer.Ordinal));
        var readings = new List<Reading>();
        var distances = new List<double>();
        var filled = 0;
        var coloured = paints[false].OrderBy(LabelOf, StringComparer.Ordinal).Take(Compared);
        foreach (var paint in paints[true].Concat(coloured).OrderBy(LabelOf, StringComparer.Ordinal))
        {
            var (code, url) = (LabelOf(paint), AddressOf(paint, chart)!);
            if (await TryRead(brand, chart, paint, url, stop) is not { } picture) continue;
            var reading = Shift.Of(Sheen.Of(picture, paint, chart), chart.GradientStops);
            readings.Add(reading);
            if (chart.SkipCodes.Contains(code, StringComparer.Ordinal))
            {
                brand.Refuse(chart, $"{code} is {reading.Colour.Hex}, but stands in skipCodes");
                continue;
            }
            var entry = new SwatchEntry
            {
                Hex = reading.Colour.Hex,
                Code = paint.ProductCode,
                Method = chart.IsEstimate ? ChartColours.Estimate : "item-image",
                Chart = chart.Id,
                Source = chart.UrlTemplate is null ? null : url,
                Confidence = reading.Confidence,
                Gradient = Sheen.GradientOf(reading, paint, chart),
                HasSheen = chart.ShowsSheen && Sheen.IsOn(paint) && reading.Stops.Count == 0 ? false : null,
            };
            if (brand.Wants(paint, chart))
            {
                filled++;
                brand.Add(PaintKey.Of(paint), entry);
            }
            else
            {
                if (chart.ShowsSheen) brand.AddSheen(paint, reading, entry);
                if (chart.GradientStops is not null) brand.AddShift(paint, entry);
                distances.Add(reading.Colour.DistanceTo(Rgb.Parse(paint.Details.Hex)));
                if (distances[^1] > Near) brand.Differ(chart, paint, reading.Colour);
            }
        }
        if (readings.Count > 0) brand.AddSheet(chart, ContactSheet.Of(readings));
        brand.Log($"/{chart.Id}: {readings.Count} pictures read, {filled} for paints without a colour, {distances.Count} compared{Agreement(distances)}");
    }

    private static async Task<Reading?> TryRead(BrandReading brand, ItemImage chart, Paint paint, string url, CancellationToken stop)
    {
        var code = LabelOf(paint);
        try
        {
            var picture = await brand.Downloads.Get(url, stop);
            try
            {
                return ItemImageReader.Read(picture, code, chart);
            }
            catch (InvalidDataException) when (chart.RejectBackdrop && IsCalledWhite().IsMatch(paint.Name))
            {
                // A paint that is called white may be as white as what is behind it, but only where no region shows another colour.
                return ItemImageReader.Read(picture, code, chart with { RejectBackdrop = false });
            }
        }
        catch (FetchException error)
        {
            brand.Refuse(chart, $"{code}: {error.Message}");
        }
        catch (InvalidDataException error)
        {
            brand.Refuse(chart, $"{code}: {error.Message} ({url})");
        }
        return null;
    }

    /// <summary>A maker that prints no codes knows its paints by their names.</summary>
    private static string LabelOf(Paint paint) => paint.ProductCode ?? paint.Name;

    /// <summary>A template that is nothing but the name has a whole address for each paint it knows, and none for the others.</summary>
    private static string? AddressOf(Paint paint, ItemImage chart)
    {
        var spelling = chart.Spellings.GetValueOrDefault(paint.Name);
        var url = chart.UrlTemplate switch
        {
            null => paint.ImageUrl,
            "{name}" => spelling,
            _ when IsWhole(spelling) => spelling,
            var template => template.Replace("{name}", spelling ?? Slug.Paint(paint.Name), StringComparison.Ordinal)
                .Replace("{Name}", spelling ?? Hyphenated(paint.Name), StringComparison.Ordinal)
                .Replace("{code}", paint.ProductCode, StringComparison.Ordinal),
        };
        return url?.StartsWith(chart.UrlPrefix ?? "", StringComparison.Ordinal) == true ? url : null;
    }

    /// <summary>An address of the Internet Archive without its beginning has another one in it, and is none itself.</summary>
    private static bool IsWhole(string? address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    /// <summary>The words of a name in the letters it is written in, but without accents and apostrophes.</summary>
    private static string Hyphenated(string name) => NotInWord().Replace(Mark().Replace(name.Normalize(NormalizationForm.FormD), ""), "-").Trim('-');

    private static string Agreement(List<double> distances) => distances.Count == 0 ? "" : string.Create(CultureInfo.InvariantCulture,
        $": half of them within {distances.Order().ElementAt(distances.Count / 2):F1}, {100.0 * distances.Count(distance => distance <= Near) / distances.Count:F0} % within {Near}");

    [GeneratedRegex(@"(?<![\p{L}\p{N}]|\bfor )white(?: [0-9]+ ?(?:g|gr|ml|oz))?\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex IsCalledWhite();
    [GeneratedRegex(@"[\p{Mn}'‘’]", RegexOptions.CultureInvariant)] private static partial Regex Mark();
    [GeneratedRegex(@"[^\p{L}\p{N}]+", RegexOptions.CultureInvariant)] private static partial Regex NotInWord();
}
