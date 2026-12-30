using System.Security.Cryptography;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>Colours from a chart of many paints, and from the rows of a source that states them.</summary>
internal static class ChartColours
{
    private const string Stated = "stated";
    public const string Estimate = "estimate";

    /// <summary>The file in the repository that is read in place of the chart's address.</summary>
    public static string? CopyOf(Chart chart) => chart switch
    {
        PdfChart pdf => pdf.Copy,
        GridImage grid => grid.Copy,
        _ => null,
    };

    public static async Task Read(BrandReading brand, Chart chart, CancellationToken stop)
    {
        var (url, set, method) = chart switch
        {
            PdfChart pdf => (pdf.Url, pdf.Set, "pdf-chart"),
            PdfCells cells => (cells.Url, null, "pdf-cells"),
            GridImage grid => (grid.Url, grid.Set, "grid-image"),
            _ => throw new ArgumentException($"{chart.Id} is no chart of many paints", nameof(chart)),
        };
        var printsNames = chart is PdfChart { AnchorNames: true } or GridImage { Codes: null, Places.Count: 0 };
        Paint? Named(string label) => brand.Paints.Named(label, set);
        // Some charts print the maker's item number, where the code is the number on the label.
        Paint? Shown(string label) => printsNames ? Named(label) : brand.Paints.WithCode(label).FirstOrDefault() ?? brand.Paints.WithSku(label).FirstOrDefault();

        var file = CopyOf(chart) is { } copy ? brand.Data.ChartCopy(copy) : await brand.Downloads.Chart(url, stop);
        var readings = chart switch
        {
            PdfChart pdf => PdfChartReader.Read(file, pdf, label => Named(label)?.Name),
            PdfCells cells => PdfCellsReader.Read(file, cells, brand.Paints.Paints.Select(paint => paint.ProductCode).OfType<string>()),
            _ => GridImageReader.Read(file, (GridImage)chart),
        };

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(file));
        var (filled, compared) = (0, 0);
        readings = [.. readings.Select(reading => Shown(reading.Label) is { } paint ? RunOf(reading, paint, chart) : reading)];
        foreach (var reading in readings)
        {
            var paint = Shown(reading.Label);
            if (paint is null || (set is not null && paint.Details.Set != set))
            {
                brand.Refuse(chart, $"{reading.Label} {reading.Colour.Hex} is no paint of this set");
                continue;
            }
            if (paint.Colourless == true) continue; // the chip of a clear coat shows the paper under it
            var entry = new SwatchEntry
            {
                Hex = reading.Colour.Hex,
                Code = paint.ProductCode,
                Method = method,
                Chart = chart.Id,
                Source = url,
                SourceSha256 = sha256,
                Page = reading.Page,
                Confidence = reading.Confidence,
                Gradient = Sheen.GradientOf(reading, paint, chart),
            };
            if (paint.Details.WantsColour)
            {
                filled++;
                brand.Add(PaintKey.Of(paint), entry);
                continue;
            }
            compared++;
            if (Rgb.Parse(paint.Details.Hex) != reading.Colour) brand.Differ(chart, paint, reading.Colour);
            if (chart.ShowsSheen) brand.AddSheen(paint, reading, entry);
            if (Shift.IsOn(paint)) brand.AddShift(paint, entry);
        }
        // A maker's whole list repeats hundreds of paints that have their colour from elsewhere. They would hide the others.
        bool HasItsColourFromElsewhere(Reading reading) =>
            Shown(reading.Label) is { Details.WantsColour: false } paint && !brand.Committed.ContainsKey(PaintKey.Of(paint).ToString());
        var shown = readings.Where(reading => chart is not PdfCells || !HasItsColourFromElsewhere(reading)).ToList();
        if (shown.Count > 0) brand.AddSheet(chart, ContactSheet.Of(shown, fullSize: chart is GridImage));
        brand.Log($"/{chart.Id}: {readings.Count} readings, {filled} for paints without a colour, {compared} compared");
    }

    /// <summary>The sheen of a metal or pearl, the hues of a paint that shifts, or what the chart's reader found.</summary>
    private static Reading RunOf(Reading reading, Paint paint, Chart chart) => chart is GridImage { GradientStops: { } hues } && Shift.IsOn(paint)
        ? Shift.Of(reading with { Stops = [] }, hues) : Sheen.Of(reading, paint, chart);

    /// <summary>Such a colour is written also for a paint that has one: nothing was measured, so nothing can have gone wrong.</summary>
    public static void TakeStated(BrandReading brand, StatedColours chart)
    {
        if (brand.Data.MakerLists.GetValueOrDefault(brand.Slug) is { } list && list.Source == chart.Source)
        {
            TakeListed(brand, chart, list);
            return;
        }
        var rows = brand.Data.Evidence(chart.Source).Select(row => (Row: row, Hex: row.Hints["hex"].Text)).Where(stated => stated.Hex is not null).ToList();
        foreach (var (row, hex) in rows)
        {
            var paint = row.Sku is null ? brand.OnPage(row.Url) : brand.Paints.WithCode(row.Sku).FirstOrDefault();
            if (paint is null) brand.Refuse(chart, $"{row.Sku ?? row.Name} is no paint of the catalog");
            else if (paint.Colourless != true && (chart.Sets.Count == 0 || chart.Sets.Contains(paint.Details.Set, StringComparer.Ordinal)))
                brand.AddStated(PaintKey.Of(paint), new SwatchEntry
                {
                    Hex = Rgb.Parse(hex!).Hex,
                    Code = row.Sku,
                    Method = Stated,
                    Chart = chart.Id,
                });
        }
        brand.Log($"/{chart.Id}: {rows.Count} colours stated");
    }

    private static void TakeListed(BrandReading brand, StatedColours chart, MakerList list)
    {
        var stated = (from range in list.Ranges from paint in range.Paints where paint.Hex is not null select (Range: range, Paint: paint)).ToList();
        foreach (var (range, paint) in stated)
        {
            var method = MethodOf(paint.HexStatedBy ?? range.HexStatedBy ?? paint.StatedBy ?? range.StatedBy);
            var key = new PaintKey(paint.Name, range.Set, paint.Number ?? paint.Code);
            if (brand.Paints.Meant(key) is not { } held) brand.Refuse(chart, $"{key} is no paint of the catalog");
            else if (method != Stated && !IsOneColour(held)) brand.Refuse(chart, $"{key} is a mirror, shifts or has flakes: only its maker can say how it looks");
            else if (held.Colourless != true) brand.AddStated(PaintKey.Of(held), new SwatchEntry
            {
                Hex = Rgb.Parse(paint.Hex!).Hex,
                Code = paint.Code,
                Method = method,
                Chart = chart.Id,
            });
        }
        brand.Log($"/{chart.Id}: {stated.Count} colours stated");
    }

    public static void TakeSame(BrandReading brand, SameColours chart)
    {
        foreach (var (label, like) in chart.Colours)
        {
            var (paint, other) = (Labelled(brand, label), Labelled(brand, like));
            if (paint is null || other is null) brand.Refuse(chart, $"{(paint is null ? label : like)} is no paint of the catalog");
            else if (other.Details.Hex.Length == 0) brand.Refuse(chart, $"{like} has no colour to give to {label}");
            else if (paint.Details.WantsColour && paint.Colourless != true)
                brand.AddStated(PaintKey.Of(paint), new SwatchEntry { Hex = other.Details.Hex, Code = paint.ProductCode, Method = Estimate, Chart = chart.Id });
        }
        brand.Log($"/{chart.Id}: {chart.Colours.Count} colours taken from others");
    }

    private static Paint? Labelled(BrandReading brand, string label) =>
        label.Contains('|', StringComparison.Ordinal) ? brand.Paints.Meant(PaintKey.Parse(label)) : brand.Paints.WithCode(label).FirstOrDefault();

    private static string MethodOf(StatedBy? who) => who switch
    {
        StatedBy.Shop => "stated-by-shop",
        StatedBy.Community or StatedBy.Unconfirmed => "stated-by-community",
        _ => Stated,
    };

    private static bool IsOneColour(Paint paint) => !paint.Details.Effects.Any(effect => effect is Effect.Chrome or Effect.ColourShift or Effect.Glitter);
}
