using WarHub.Catalog.Core;
using static WarHub.Catalog.Swatches.Tests.Shop;
using static WarHub.Catalog.Swatches.Tests.TestPictures;

namespace WarHub.Catalog.Swatches.Tests;

public sealed class SheenTests : IDisposable
{
    private const string Picture = "http://maker.test/1.png";
    private const string Pictures = "{id: chips, type: item-image, showsSheen: true, urlTemplate: 'http://maker.test/{code}.png', region: {}}";

    private const string Hues = "{id: chips, type: item-image, gradientStops: 3, maxSpread: 255, urlTemplate: 'http://maker.test/{code}.png', region: {}}";

    private readonly Shop shop = new();

    public void Dispose() => shop.Dispose();

    /// <summary>Ten bands of grey, 20 apart and out of order, as light falls on brushed metal.</summary>
    private static readonly RgbImage Brushed = Draw(100, 20, (x, _) => Grey(20 * (x / 10 * 7 % 10)));

    private static readonly Rgb Blue = new(20, 60, 180);

    private static Rgb Grey(int tone) => new((byte)tone, (byte)tone, (byte)tone);

    [Fact]
    public void The_run_goes_from_dark_to_bright_wherever_the_light_came_from()
    {
        var stops = Sheen.StopsOf(Brushed);
        Assert.Equal([0.1m, 0.3m, 0.5m, 0.7m, 0.9m], stops.Select(stop => stop.Pos));
        var tones = stops.Select(stop => (int)Rgb.Parse(stop.Hex).Red).ToList();
        Assert.Equal(tones.Order(), tones);
        Assert.InRange(tones[0], 0, 40);
        Assert.InRange(tones[2], 80, 100);
        Assert.InRange(tones[4], 140, 180);
    }

    [Theory]
    [InlineData("metallic", true)]
    [InlineData("pearl", true)]
    [InlineData("", false)]
    [InlineData("glitter", false)]
    public async Task Only_a_metal_or_a_pearl_gets_a_run_from_its_picture(string effects, bool hasRun)
    {
        shop.WriteBrand("acme", $"name: One, productCode: '1', {Details("Base", "", $", effects: [{effects}]")}");
        shop.Files[Picture] = Brushed.ToPng();
        await Read();
        var entry = shop.Swatches("acme")["One|Base|1"];
        Assert.Equal(hasRun ? Shows.Sheen : null, entry.Gradient?.Shows);
        if (hasRun) Assert.Equal(entry.Gradient!.Stops[2].Hex, entry.Hex);
    }

    [Fact]
    public async Task An_even_picture_gives_a_metal_its_colour_and_no_run()
    {
        shop.WriteBrand("acme", $"name: One, productCode: '1', {Details("Base", "", ", effects: [metallic]")}");
        shop.Files[Picture] = Draw(100, 20, (_, _) => Red).ToPng();
        await Read();
        Assert.Equal((Red.Hex, null, false), (shop.Swatches("acme")["One|Base|1"].Hex, shop.Swatches("acme")["One|Base|1"].Gradient, shop.Swatches("acme")["One|Base|1"].HasSheen));
    }

    [Fact]
    public async Task A_chart_that_nobody_has_judged_gives_a_metal_its_colour_alone()
    {
        shop.WriteBrand("acme", $"name: One, productCode: '1', {Details("Base", "", ", effects: [metallic]")}", $"name: Two, productCode: '2', {Details("Base", "#5A5A5A", ", effects: [metallic]")}");
        shop.Files[Picture] = shop.Files[Picture.Replace('1', '2')] = Brushed.ToPng();
        await Read(Pictures.Replace("showsSheen: true, ", "", StringComparison.Ordinal));
        var (key, entry) = Assert.Single(shop.Swatches("acme"));
        Assert.Equal(("One|Base|1", null, null), (key, entry.Gradient, entry.HasSheen));
    }

    [Theory]
    [InlineData("#5A5A5A", true)] // a tone of the run
    [InlineData("#C81E28", false)] // the picture shows another colour
    public async Task Of_a_metal_that_has_its_colour_the_run_is_noted_and_the_middle_of_it_when_the_colour_is_not_in_it(string hex, bool isIn)
    {
        shop.WriteBrand("acme", $"name: One, productCode: '1', {Details("Base", hex, ", effects: [metallic]")}");
        shop.Files[Picture] = Brushed.ToPng();
        await Read();
        var entry = shop.Swatches("acme")["One|Base|1"];
        Assert.Equal((Shows.Sheen, null), (entry.Gradient!.Shows, entry.HasSheen));
        Assert.Equal(isIn ? null : entry.Gradient.Stops[2].Hex, entry.Hex);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_picture_that_was_read_for_a_sheen_is_not_asked_for_again(bool shines)
    {
        // The chart reads forty pictures of coloured paints to be compared. Those are the first ones by code.
        shop.WriteBrand("acme", [.. Enumerable.Range(0, 40).Select(i => $"name: N{i}, productCode: '0{i:D2}', {Details("Base", "#FFFFFF")}"), $"name: One, productCode: '1', {Details("Base", "#C81E28", ", effects: [metallic]")}"]);
        shop.Files[Picture] = (shines ? Brushed : Draw(100, 20, (_, _) => Red)).ToPng();
        await Read();
        Assert.Contains(Picture, shop.Asked, StringComparer.Ordinal);
        shop.Asked.Clear();
        await Read();
        Assert.DoesNotContain(Picture, shop.Asked, StringComparer.Ordinal);
        Assert.Equal((shines ? null : false, shines), (shop.Swatches("acme")["One|Base|1"].HasSheen, shop.Swatches("acme")["One|Base|1"].Gradient is not null));
    }

    [Fact]
    public async Task A_run_added_later_leaves_the_rest_of_the_entry_as_it_was()
    {
        shop.WriteBrand("acme", $"name: One, productCode: '1', {Details("Base", "#5A5A5A", ", effects: [metallic]")}");
        shop.Write("paints/swatches/acme.yaml", "acme:\n  colours:\n    'One|Base|1': {hex: '#5A5A5A', code: '1', method: stated, chart: list}\n");
        shop.Files[Picture] = Brushed.ToPng();
        await Read();
        var entry = shop.Swatches("acme")["One|Base|1"];
        Assert.Equal(("#5A5A5A", "stated", "list", 5), (entry.Hex, entry.Method, entry.Chart, entry.Gradient!.Stops.Count));
    }

    [Fact]
    public async Task A_metal_whose_colour_is_stated_takes_the_run_of_its_picture_and_keeps_it()
    {
        shop.WriteBrand("acme", $"name: One, productCode: '1', {Details("Base", "#5A5A5A", ", effects: [metallic]")}");
        shop.Write("evidence/products/mfr-acme/observations.jsonl", """
            {"source":"mfr-acme","lastRead":"2026-01-01","extractor":"x"}
            {"id":"1","name":"One","sku":"1","hints":{"hex":"#5A5A5A"},"firstSeen":"2026-01-01"}

            """);
        shop.Files[Picture] = Brushed.ToPng();
        var charts = $"acme: {{charts: [{{id: list, type: stated, source: mfr-acme}}, {Pictures}]}}\n";
        shop.Write("paints/swatch-sources.yaml", charts);
        await shop.Run();
        var run = shop.Swatches("acme")["One|Base|1"].Gradient!;
        Assert.Equal(5, run.Stops.Count);

        // The build has given the catalog the run by now.
        shop.WriteBrand("acme", $"name: One, productCode: '1', {Details("Base", "#5A5A5A", ", effects: [metallic], gradient: {axis: horizontal, shows: sheen, stops: [{pos: 0, hex: '#000000'}, {pos: 1, hex: '#FFFFFF'}]}")}");
        await shop.Run();
        var entry = shop.Swatches("acme")["One|Base|1"];
        Assert.Equal(("#5A5A5A", "stated", "list"), (entry.Hex, entry.Method, entry.Chart));
        Assert.Equal(run.Stops, entry.Gradient!.Stops);
    }

    [Fact]
    public async Task A_metal_that_has_its_run_keeps_it()
    {
        shop.WriteBrand("acme", $"name: One, productCode: '1', {Details("Base", "#5A5A5A", ", effects: [metallic], gradient: {axis: horizontal, shows: sheen, stops: [{pos: 0, hex: '#000000'}, {pos: 1, hex: '#FFFFFF'}]}")}");
        shop.Files[Picture] = Brushed.ToPng();
        await Read();
        Assert.Empty(shop.Swatches("acme"));
    }

    [Theory]
    [InlineData(1, 0, "")]
    [InlineData(0, 1, "")] // a painted ball has the hue of the light on top
    [InlineData(0, 1, "#C81E28")] // it has its colour and keeps it
    public async Task The_tones_that_a_chart_draws_of_a_shifting_paint_are_its_hues(int across, int down, string hex)
    {
        shop.WriteBrand("acme", $"name: One, productCode: A1, {Details("Base", hex, ", effects: [colour-shift]")}");
        shop.Files[Picture] = Draw(90, 90, (x, y) => HueAt((across * x + down * y) / 89.0)).ToPng();
        shop.Write("paints/swatch-sources.yaml", $"acme: {{charts: [{{id: cells, type: grid-image, url: '{Picture}', grid: {{cellWidth: 90, cellHeight: 90, cols: 1, rows: 1}}, sample: {{x0: 0, y0: 0, x1: 1, y1: 1}}, gradientStops: 3, codes: {{prefix: A, start: 1, maxCount: 1}}}}]}}\n");
        await shop.Run();
        var entry = shop.Swatches("acme")["One|Base|A1"];
        Assert.Equal((hex.Length > 0 ? null : Blue.Hex, Shows.Shift), (entry.Hex, entry.Gradient!.Shows));
        Assert.Equal([Red.Hex, Blue.Hex, Green.Hex], entry.Gradient.Stops.Select(stop => stop.Hex), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(1, 0, "")]
    [InlineData(0, 1, "")] // the maker draws some ranges from top to bottom
    [InlineData(1, 1, "")] // or from corner to corner
    [InlineData(1, -1, "")]
    [InlineData(1, 0, "#C81E28")] // it has its colour and keeps it
    public async Task The_hues_that_lie_side_by_side_on_a_picture_are_those_of_a_shifting_paint(int across, int down, string hex)
    {
        shop.WriteBrand("acme", $"name: One, productCode: '1', {Details("Base", hex, ", effects: [colour-shift]")}", $"name: Two, productCode: '2', {Details("Base", "", ", effects: [metallic]")}");
        shop.Files[Picture] = shop.Files[Picture.Replace('1', '2')] = Draw(90, 90, (x, y) => HueAt((double)(across * x + down * (down < 0 ? y - 89 : y)) / (89 * (across + Math.Abs(down))))).ToPng();
        await Read(Hues);
        var entry = shop.Swatches("acme")["One|Base|1"];
        Assert.Equal((hex.Length > 0 ? null : Blue.Hex, Shows.Shift), (entry.Hex, entry.Gradient!.Shows));
        Assert.Equal([Red.Hex, Blue.Hex, Green.Hex], entry.Gradient.Stops.Select(stop => stop.Hex), StringComparer.Ordinal);
        Assert.DoesNotContain(Picture.Replace('1', '2'), shop.Asked, StringComparer.Ordinal); // it is for the paints that shift
    }

    private static Rgb HueAt(double place) => place < 1 / 3.0 ? Red : place < 2 / 3.0 ? Blue : Green;

    [Fact]
    public async Task The_shadow_at_the_side_of_a_bottle_is_no_hue()
    {
        shop.WriteBrand("acme", $"name: One, productCode: '1', {Details("Base", "", ", effects: [colour-shift]")}", $"name: Two, productCode: '2', {Details("Base", "", ", effects: [colour-shift]")}");
        shop.Files[Picture] = Draw(90, 90, (x, _) => Grey(240 - 2 * x)).ToPng();
        shop.Files[Picture.Replace('1', '2')] = Draw(90, 90, (x, y) => x > 60 ? Grey(10) : y < 45 ? new(200, 160, 170) : new(160, 200, 170)).ToPng();
        await Read(Hues.Replace("gradientStops: 3", "gradientStops: 2", StringComparison.Ordinal));
        Assert.Null(shop.Swatches("acme")["One|Base|1"].Gradient);
        Assert.Equal(["#C8A0AA", "#A0C8AA"], shop.Swatches("acme")["Two|Base|2"].Gradient!.Stops.Select(stop => stop.Hex), StringComparer.Ordinal);
    }

    private Task<int> Read(string chart = Pictures)
    {
        shop.Write("paints/swatch-sources.yaml", $"acme: {{charts: [{chart}]}}\n");
        return shop.Run();
    }
}
