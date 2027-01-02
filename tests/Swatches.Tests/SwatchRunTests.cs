using System.Net;
using System.Security.Cryptography;
using WarHub.Catalog.Core;
using static WarHub.Catalog.Swatches.Tests.Shop;
using static WarHub.Catalog.Swatches.Tests.TestPictures;

namespace WarHub.Catalog.Swatches.Tests;

public sealed class SwatchRunTests : IDisposable
{
    private const string Chart = "http://maker.test/chart.png";
    private const string TwoCells = $"type: grid-image, url: '{Chart}', grid: {{cellWidth: 20, cellHeight: 20, cols: 2, rows: 1}}, sample: {{x0: 0, y0: 0.5, x1: 1, y1: 1}}";
    private const string ByPicture = "type: item-image, region: {}";
    private readonly Shop shop = new();

    public SwatchRunTests() => shop.Files[Chart] = Draw(40, 20, (x, y) => y < 5 ? Black : x < 20 ? Red : Green).ToPng();

    public void Dispose() => shop.Dispose();

    [Fact]
    public async Task A_chart_colours_only_the_paints_that_have_none()
    {
        shop.WriteBrand("acme", $"name: One, productCode: A1, {Details("Base", "")}", $"name: Two, productCode: A2, {Details("Base", "#123456")}", $"name: Other, productCode: A1, {Details("Spray", "")}");
        Charts($"{{id: cells, {TwoCells}, codes: {{prefix: A, start: 1, maxCount: 2}}}}");

        Assert.Equal(0, await shop.Run());

        var (key, entry) = Assert.Single(shop.Swatches("acme"));
        Assert.Equal(("One|Base|A1", Red.Hex, "A1", "grid-image", "cells", Chart, 0, (Confidence?)null), (key, entry.Hex, entry.Code, entry.Method, entry.Chart, entry.Source, entry.Page, entry.Confidence));
        Assert.Equal((Convert.ToHexStringLower(SHA256.HashData(shop.Files[Chart])), null), (entry.SourceSha256, entry.Gradient));
        Assert.Contains("Two|Base|A2 is #00783C here and #123456 in the catalog", shop.Log, StringComparison.Ordinal);
        Assert.NotNull(shop.Read("review/swatches/acme-cells.jpg"));
    }

    [Fact]
    public async Task A_chart_may_print_the_makers_item_numbers()
    {
        shop.WriteBrand("acme", $"name: One, productCode: '1', skus: [{{code: A1}}], {Details("Tins", "")}", $"name: One, productCode: '1', skus: [{{code: A2}}], {Details("Pots", "")}");
        Charts($"{{id: cells, {TwoCells}, codes: {{prefix: A, start: 1, maxCount: 2}}}}");
        Assert.Equal(0, await shop.Run());
        Assert.Equal([("One|Pots|1", "#00783C"), ("One|Tins|1", Red.Hex)], shop.Swatches("acme").Select(swatch => (swatch.Key, swatch.Value.Hex)));
    }

    [Fact]
    public async Task A_clear_coat_and_a_paint_of_another_set_take_no_colour()
    {
        shop.WriteBrand("acme", $"name: Varnish, productCode: A1, colourless: true, {Details("Base", "")}", $"name: Two, productCode: A2, {Details("Spray", "")}");
        Charts($"{{id: cells, {TwoCells}, set: Base, codes: {{prefix: A, start: 1, maxCount: 2}}}}");
        await shop.Run();
        Assert.Empty(shop.Swatches("acme"));
        Assert.Contains("cells: A2 #00783C is no paint of this set", shop.Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_chart_that_shows_nothing_brings_nothing()
    {
        shop.WriteBrand("acme", $"name: One, productCode: A1, {Details("Base", "")}");
        shop.Files[Chart] = Draw(40, 20, (_, _) => White).ToPng();
        Charts($"{{id: cells, {TwoCells}, codes: {{prefix: A, start: 1, maxCount: 2}}}}");
        Assert.Equal(0, await shop.Run());
        Assert.Null(shop.Read("paints/swatches/acme.yaml"));
        Assert.Contains("0 readings", shop.Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_run_of_tones_becomes_a_gradient_and_the_sheet_shows_the_whole_cell()
    {
        shop.WriteBrand("acme", $"name: One, productCode: A1, {Details("Base", "")}", $"name: Two, productCode: A2, {Details("Base", Green.Hex)}");
        shop.Files[Chart] = Draw(400, 100, (x, y) => y < 20 ? White : x < 100 ? Red : Green).ToPng();
        Charts($"{{id: cells, type: grid-image, url: '{Chart}', grid: {{cellWidth: 200, cellHeight: 100, cols: 2, rows: 1}}, sample: {{x0: 0, y0: 0.5, x1: 1, y1: 1}}, gradientStops: 2, codes: {{prefix: A, start: 1, maxCount: 2}}}}");
        await shop.Run();
        var gradient = shop.Swatches("acme")["One|Base|A1"].Gradient!;
        Assert.Equal(Axis.Horizontal, gradient.Axis);
        Assert.Equal([new(0.25m, Red.Hex), new(0.75m, Green.Hex)], gradient.Stops);
        Assert.True(shop.Sheet("acme-cells").Height > 200);
        Assert.DoesNotContain("other colours", shop.Log, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1", "#123456", false, false)]
    [InlineData("1", "#123456", true, true)]
    [InlineData("1", "", false, true)]
    [InlineData("2", "#123456", false, true)] // what the chart shows is no paint of ours
    public async Task The_sheet_of_a_whole_list_leaves_out_what_has_its_colour_from_elsewhere(string code, string hex, bool isOurs, bool isShown)
    {
        shop.WriteBrand("acme", $"name: One, productCode: '{code}', {Details("Base", hex)}");
        if (isOurs) Earlier("'One|Base|1': {hex: '#123456', code: '1', method: pdf-cells, chart: list}");
        shop.Files[Chart] = new TestPdf().Page().Box(Red, 40, 20, 36, 24).Text("1", 30, 20).ToBytes();
        Charts($"{{id: list, type: pdf-cells, url: '{Chart}', pages: [0], badge: '#EE1D23', barePrefix: {{}}, chip: {{minWidth: 28, maxWidth: 46, minHeight: 18, maxHeight: 30}}}}");
        await shop.Run();
        Assert.Contains("1 readings", shop.Log, StringComparison.Ordinal);
        Assert.Equal(isShown, shop.Read("review/swatches/acme-list.jpg") is not null);
        if (hex == "") Assert.Equal("pdf-cells", Assert.Single(shop.Swatches("acme")).Value.Method);
    }

    [Fact]
    public async Task A_name_counts_only_when_one_paint_of_the_set_has_it()
    {
        shop.WriteBrand("acme", $"name: One, {Details("Old", "")}", $"name: One, {Details("New", "")}", $"name: Two, productCode: A1, {Details("New", "")}", $"name: Two, productCode: A2, {Details("New", "")}");
        Charts($"{{id: cells, {TwoCells}, set: New, names: [One, Two]}}");
        await shop.Run();
        Assert.Equal("One|New|", Assert.Single(shop.Swatches("acme")).Key);
    }

    [Fact]
    public async Task The_first_of_two_charts_wins_and_their_file_is_fetched_once()
    {
        shop.WriteBrand("acme", $"name: One, productCode: A1, {Details("Base", "")}");
        Charts($"{{id: first, {TwoCells}, codes: {{prefix: '', list: [X, A1]}}}}", $"{{id: second, {TwoCells}, codes: {{prefix: '', list: [A1]}}}}");
        await shop.Run();
        Assert.Equal(("first", Green.Hex), (shop.Swatches("acme")["One|Base|A1"].Chart, shop.Swatches("acme")["One|Base|A1"].Hex));
        Assert.Single(shop.Asked);
    }

    [Theory]
    [InlineData("set: Enamel Flat")]
    [InlineData("setPrefix: Enamel")]
    public async Task A_picture_is_read_for_the_first_paint_of_its_code_in_the_sets_of_the_chart(string sets)
    {
        shop.WriteBrand("acme",
            $"name: Jar, productCode: A1, imageUrl: 'http://maker.test/red', {Details("Acrylic Flat", "")}",
            $"name: Tin, productCode: A1, imageUrl: 'http://maker.test/green', {Details("Enamel Flat", "")}",
            $"name: Set, productCode: A1, imageUrl: 'http://maker.test/red', {Details("Enamel Gloss", "")}",
            $"name: Thinner, productCode: A2, imageUrl: 'http://maker.test/green', {Details("Enamel Flat", "")}",
            $"name: Gone, productCode: A3, imageUrl: 'http://maker.test/gone', {Details("Enamel Flat", "")}",
            $"name: Page, productCode: A4, imageUrl: 'http://maker.test/page', {Details("Enamel Flat", "")}",
            $"name: Clear, productCode: A5, colourless: true, imageUrl: 'http://maker.test/red', {Details("Enamel Flat", "")}",
            $"name: Unseen, productCode: A6, {Details("Enamel Flat", "")}");
        AddPictures();
        shop.Files["http://maker.test/page"] = "<html>"u8.ToArray();
        Charts($"{{id: tins, {ByPicture}, {sets}, skipCodes: [A2]}}");

        Assert.Equal(0, await shop.Run());

        var (key, entry) = Assert.Single(shop.Swatches("acme"));
        Assert.Equal(("Tin|Enamel Flat|A1", Green.Hex, null, null), (key, entry.Hex, entry.Source, entry.Confidence));
        Assert.Equal("green green gone page", string.Join(" ", shop.Asked.Select(url => url.Split('/')[^1])));
        Assert.Contains("/tins: 2 pictures read, 1 for paints without a colour, 0 compared", shop.Log, StringComparison.Ordinal);
        Assert.Contains("tins: A4: not a picture (http://maker.test/page)", shop.Log, StringComparison.Ordinal);
        Assert.Contains("tins: A3: failed to fetch http://maker.test/gone", shop.Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_paint_without_a_code_goes_by_its_name()
    {
        shop.WriteBrand("acme", $"name: Rust, imageUrl: 'http://maker.test/red', {Details("Base", "")}", $"name: Moss, imageUrl: 'http://maker.test/green', {Details("Base", "")}");
        AddPictures();
        Charts($"{{id: strokes, {ByPicture}, skipCodes: [Moss]}}");
        await shop.Run();
        var (key, entry) = Assert.Single(shop.Swatches("acme"));
        Assert.Equal(("Rust|Base|", Red.Hex, null), (key, entry.Hex, entry.Code));
        Assert.Contains("strokes: Moss is #00783C, but stands in skipCodes", shop.Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_chart_may_name_the_paints_whose_pictures_it_reads()
    {
        shop.WriteBrand("acme", $"name: Rust, imageUrl: 'http://maker.test/red', {Details("Base", "")}", $"name: Moss, productCode: A2, imageUrl: 'http://maker.test/green', {Details("Base", "")}");
        AddPictures();
        Charts($"{{id: balls, {ByPicture}, onlyCodes: [A2]}}");
        await shop.Run();
        Assert.Equal("Moss|Base|A2", Assert.Single(shop.Swatches("acme")).Key);
        Assert.Equal(["http://maker.test/green"], shop.Asked);
    }

    [Fact]
    public async Task A_picture_may_be_found_by_the_paints_name()
    {
        shop.WriteBrand("acme", $"name: Blood Red!, productCode: A1, {Details("Base", "")}", $"name: Dissenter, productCode: A2, {Details("Base", "")}");
        AddPictures();
        shop.Files["http://maker.test/blood-red.png"] = shop.Files["http://maker.test/red"];
        shop.Files["http://maker.test/disseneter.png"] = shop.Files["http://maker.test/green"];
        Charts("{id: chips, type: item-image, urlTemplate: 'http://maker.test/{name}.png', region: {}, spellings: {Dissenter: disseneter}}");
        await shop.Run();
        Assert.Equal([(Red.Hex, "http://maker.test/blood-red.png"), (Green.Hex, "http://maker.test/disseneter.png")], shop.Swatches("acme").Values.Select(entry => (entry.Hex!, entry.Source!)));
    }

    [Theory]
    [InlineData("2001id_/http://maker.test/a1", "http://archive.test/web/2001id_/http://maker.test/a1.png")]
    [InlineData("http-red", "http://archive.test/web/http-red.png")]
    [InlineData("HTTP://maker.test/red", "HTTP://maker.test/red")]
    public async Task A_spelling_is_a_whole_address_only_when_it_begins_as_one(string spelling, string address)
    {
        shop.WriteBrand("acme", $"name: Rust, productCode: A1, {Details("Base", "")}");
        shop.Files[address] = Draw(20, 20, (_, _) => Red).ToPng();
        Charts($"{{id: chips, type: item-image, urlTemplate: 'http://archive.test/web/{{name}}.png', region: {{}}, spellings: {{Rust: '{spelling}'}}}}");
        await shop.Run();
        Assert.Equal((Red.Hex, address), (Assert.Single(shop.Swatches("acme")).Value.Hex, shop.Swatches("acme").Values.Single().Source));
    }

    [Fact]
    public async Task The_colours_of_a_gradient_are_in_the_light_of_the_chart_too()
    {
        shop.WriteBrand("acme", $"name: Shift, productCode: A1, imageUrl: 'http://maker.test/shift', {Details("Base", "", ", effects: [colour-shift]")}");
        shop.Files["http://maker.test/shift"] = Draw(90, 20, (x, _) => x < 30 ? new(100, 20, 20) : x < 60 ? new(60, 60, 20) : new(20, 100, 20)).ToPng();
        Charts("{id: tiles, type: item-image, region: {}, maxSpread: 255, gradientStops: 3, brightness: 2}");
        await shop.Run();
        var swatch = Assert.Single(shop.Swatches("acme")).Value;
        Assert.Equal("#787828", swatch.Hex);
        Assert.Equal("#C82828 #787828 #28C828", string.Join(' ', swatch.Gradient!.Stops.Select(stop => stop.Hex)));
    }

    [Fact]
    public async Task What_is_true_of_a_whole_chart_stands_once_and_a_colour_from_another_file_or_an_unknown_one_keeps_its_word()
    {
        shop.WriteBrand("acme", $"name: One, productCode: A1, {Details("Base", "")}", $"name: Two, productCode: A2, {Details("Base", "")}", $"name: Old, productCode: A7, {Details("Base", "#111111")}", $"name: Shop, {Details("Base", "#222222")}",
            $"name: Half, productCode: A8, {Details("Base", "#333333")}", $"name: Mute, {Details("Base", "#444444")}", $"name: Told, {Details("Base", "#555555")}");
        Earlier("Old|Base|A7: {hex: '#111111', method: grid-image, chart: cells, page: 3, confidence: medium}", "Half|Base|A8: {hex: '#333333', method: grid-image, chart: cells, source: 'http://maker.test/2024'}",
            "Mute|Base|: {hex: '#444444', method: item-image, chart: mixed}", "Told|Base|: {hex: '#555555', method: item-image, chart: mixed, source: 'http://maker.test/told', sourceSha256: def}", "Shop|Base|: {hex: '#222222', code: S1, method: stated, chart: list}");
        shop.Write("paints/swatches/acme.yaml", shop.Read("paints/swatches/acme.yaml") + "  charts: {cells: {source: 'http://maker.test/2025', sourceSha256: abc}}\n");
        Charts($"{{id: cells, {TwoCells}, codes: {{prefix: A, start: 1, maxCount: 2}}}}");
        foreach (var _ in (int[])[1, 2])
        {
            await shop.Run();
            var file = shop.Read("paints/swatches/acme.yaml")!;
            Assert.Equal($$"""
                acme:
                  charts:
                    cells: {source: {{Chart}}, sourceSha256: {{Convert.ToHexStringLower(SHA256.HashData(shop.Files[Chart]))}}}
                  colours:
                    Half|Base|A8: {hex: '#333333', method: grid-image, chart: cells, source: http://maker.test/2024}
                    Mute|Base|: {hex: '#444444', method: item-image, chart: mixed}
                    Old|Base|A7:
                      hex: '#111111'
                      method: grid-image
                      chart: cells
                      source: http://maker.test/2025
                      sourceSha256: abc
                      page: 3
                      confidence: medium
                    One|Base|A1: {hex: '{{Red.Hex}}', method: grid-image, chart: cells, page: 0}
                    Shop|Base|: {hex: '#222222', code: S1, method: stated, chart: list}
                    Told|Base|: {hex: '#555555', method: item-image, chart: mixed, source: http://maker.test/told, sourceSha256: def}
                    Two|Base|A2: {hex: '#00783C', method: grid-image, chart: cells, page: 0}

                """.ReplaceLineEndings("\n"), file[file.IndexOf("acme:", StringComparison.Ordinal)..]);
        }
    }

    [Fact]
    public async Task Pictures_that_count_before_the_list_are_read_for_the_paints_that_it_colours()
    {
        shop.WriteBrand("acme", $"name: Red, productCode: A1, imageUrl: 'http://maker.test/red', {Details("Base", "#880000")}", $"name: Green, productCode: A2, imageUrl: 'http://maker.test/green', {Details("Base", "#008800", ", hexBasis: chart")}");
        shop.Write("paints/makers/acme.yaml", "name: Acme\nmaker: acme\nchartsBeforeList: [tins]\n");
        AddPictures();
        Charts($"{{id: tins, {ByPicture}}}");
        await shop.Run();
        Assert.Equal(("Red|Base|A1", Red.Hex), (Assert.Single(shop.Swatches("acme")).Key, shop.Swatches("acme").Values.Single().Hex));
    }

    [Fact]
    public async Task A_picture_may_be_found_by_the_paints_number()
    {
        shop.WriteBrand("acme", $"name: Red, productCode: A1, imageUrl: 'http://maker.test/bottle', {Details("Base", "")}");
        AddPictures();
        shop.Files["http://maker.test/A1.jpg"] = shop.Files["http://maker.test/red"];
        Charts("{id: chips, type: item-image, urlTemplate: 'http://maker.test/{code}.jpg', region: {}}");
        await shop.Run();
        Assert.Equal((Red.Hex, "http://maker.test/A1.jpg"), (Assert.Single(shop.Swatches("acme")).Value.Hex, shop.Swatches("acme").Values.Single().Source));
    }

    [Fact]
    public async Task A_picture_may_be_found_by_the_name_as_it_is_written()
    {
        shop.WriteBrand("acme", $"name: Citroën Cox’s Red/Rouge, productCode: A1, {Details("Base", "")}", $"name: Dark Green, productCode: A2, {Details("Base", "")}", $"name: Odd One, productCode: A3, {Details("Base", "")}");
        AddPictures();
        shop.Files["http://maker.test/A1-Citroen-Coxs-Red-Rouge.jpg"] = shop.Files["http://maker.test/red"];
        shop.Files["http://maker.test/A2-Green.jpg"] = shop.Files["http://maker.test/green"];
        Charts("{id: labels, type: item-image, urlTemplate: 'http://maker.test/{code}-{Name}.jpg', region: {}, spellings: {Dark Green: Green, Odd One: 'http://maker.test/red'}}");
        await shop.Run();
        Assert.Equal([("A1", Red.Hex), ("A2", Green.Hex), ("A3", Red.Hex)], shop.Swatches("acme").Values.Select(swatch => (swatch.Code!, swatch.Hex)).Order());
    }

    [Fact]
    public async Task Only_a_paint_that_is_called_white_may_be_as_white_as_the_backdrop()
    {
        shop.WriteBrand("acme", $"name: Off-White 30 ml, productCode: A1, imageUrl: 'http://maker.test/paper', {Details("Base", "")}", $"name: White Gold, productCode: A2, imageUrl: 'http://maker.test/paper', {Details("Base", "")}", $"name: Snowwhite, productCode: A3, imageUrl: 'http://maker.test/paper', {Details("Base", "")}",
            $"name: Brown for White, productCode: A4, imageUrl: 'http://maker.test/paper', {Details("Base", "")}");
        shop.Files["http://maker.test/paper"] = Draw(20, 20, (_, _) => new(250, 250, 250)).ToPng();
        Charts($"{{id: tins, {ByPicture}}}");
        await shop.Run();
        Assert.Equal(("Off-White 30 ml|Base|A1", "#FAFAFA"), (Assert.Single(shop.Swatches("acme")).Key, shop.Swatches("acme").Values.Single().Hex));
        Assert.Contains("backdrop-white", shop.Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_white_paint_is_read_where_the_picture_shows_it_before_the_backdrop_is_taken_for_it()
    {
        shop.WriteBrand("acme", $"name: Old White, productCode: A1, imageUrl: 'http://maker.test/half', {Details("Base", "")}");
        shop.Files["http://maker.test/half"] = Draw(40, 20, (x, _) => x < 20 ? new(250, 250, 250) : new(225, 220, 200)).ToPng();
        Charts("{id: tins, type: item-image, regions: [{x0: 0, y0: 0, x1: 0.4, y1: 1}, {x0: 0.6, y0: 0, x1: 1, y1: 1}]}");
        await shop.Run();
        Assert.Equal("#E1DCC8", Assert.Single(shop.Swatches("acme")).Value.Hex);
    }

    [Fact]
    public async Task A_picture_at_another_address_than_the_chart_allows_is_not_asked_for()
    {
        shop.WriteBrand("acme", $"name: Old, productCode: A1, imageUrl: 'http://maker.test/red', {Details("Base", "")}", $"name: New, productCode: A2, imageUrl: 'http://refuses.test/green', {Details("Base", "")}");
        AddPictures();
        Charts($"{{id: tins, {ByPicture}, urlPrefix: 'http://maker.test/'}}");
        await shop.Run();
        Assert.Equal(["http://maker.test/red"], shop.Asked);
        Assert.Equal("Old|Base|A1", Assert.Single(shop.Swatches("acme")).Key);
    }

    [Fact]
    public async Task A_picture_of_which_the_whole_address_is_given_is_only_looked_for_with_the_paints_that_have_one()
    {
        shop.WriteBrand("acme", $"name: Red, productCode: A1, {Details("Air", "")}", $"name: Red, productCode: B1, {Details("Base", "")}", $"name: Green, productCode: A2, {Details("Air", "")}");
        AddPictures();
        Charts("{id: chips, type: item-image, urlTemplate: '{name}', region: {}, spellings: {Red: 'http://maker.test/red'}}");
        await shop.Run();
        Assert.Equal([("Red|Air|A1", Red.Hex), ("Red|Base|B1", Red.Hex)], shop.Swatches("acme").Select(entry => (entry.Key, entry.Value.Hex!)));
        Assert.All(shop.Asked, url => Assert.Equal("http://maker.test/red", url));
    }

    [Fact]
    public async Task Of_the_pictures_of_coloured_paints_only_some_are_read_and_those_of_skipped_codes()
    {
        shop.WriteBrand("acme", [.. Enumerable.Range(0, 60).Reverse().Select(i => $"name: P{i}, productCode: A{i:00}, imageUrl: 'http://maker.test/{i:00}', {Details("Base", "#000000")}")]);
        Charts($"{{id: tins, {ByPicture}, skipCodes: [A59]}}");
        await shop.Run();
        Assert.Equal(Enumerable.Range(0, 40).Append(59).Select(i => $"http://maker.test/{i:00}"), shop.Asked, StringComparer.Ordinal);
    }

    [Fact]
    public async Task The_pictures_of_coloured_paints_say_how_far_the_chart_can_be_trusted()
    {
        shop.WriteBrand("acme", $"name: Near, productCode: A1, imageUrl: 'http://maker.test/red', {Details("Base", Red.Hex)}", $"name: Far, productCode: A2, imageUrl: 'http://maker.test/green', {Details("Base", "#000000")}");
        AddPictures();
        Charts($"{{id: tins, {ByPicture}}}");
        await shop.Run();
        Assert.Contains("2 compared: half of them within 134.2, 50 % within 40", shop.Log, StringComparison.Ordinal);
        Assert.Contains("1 other colours than in the catalog" + Environment.NewLine + "  tins: Far|Base|A2 is", shop.Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stated_colour_is_written_also_for_a_coloured_paint()
    {
        shop.WriteBrand("acme", $"name: One, productCode: A1, {Details("Base", "#123456")}", $"name: Varnish, productCode: A2, colourless: true, {Details("Base", "")}");
        shop.Write("evidence/products/mfr-acme/observations.jsonl", """
            {"source":"mfr-acme","lastRead":"2026-01-01","extractor":"x"}
            {"id":"1","name":"One","sku":"A1","url":"http://maker.test/1","hints":{"hex":"#aabbcc"},"firstSeen":"2026-01-01"}
            {"id":"2","name":"Varnish","sku":"A2","hints":{"hex":"#aabbcc"},"firstSeen":"2026-01-01"}
            {"id":"3","name":"Set","sku":"A3","hints":{"hex":"#aabbcc"},"firstSeen":"2026-01-01"}
            {"id":"4","name":"Tin","sku":"A4","hints":{},"firstSeen":"2026-01-01"}

            """);
        Charts("{id: list, type: stated, source: mfr-acme}");
        Assert.Equal(0, await shop.Run(offline: true));
        var (key, entry) = Assert.Single(shop.Swatches("acme"));
        Assert.Equal(("One|Base|A1", "#AABBCC", null, "stated"), (key, entry.Hex, entry.Source, entry.Method));
        Assert.Contains("1 readings not usable" + Environment.NewLine + "  list: A3 is no paint of the catalog", shop.Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_list_of_the_maker_can_state_the_colours()
    {
        shop.WriteBrand("acme", $"name: One, productCode: '1', {Details("Tins", "")}", $"name: One, productCode: '1', {Details("Pots", "")}", $"name: Varnish, productCode: '2', colourless: true, {Details("Tins", "")}");
        shop.Write("paints/lists/acme.yaml", """
            acme:
              source: acme-list
              lists: [{title: List, url: 'http://maker.test/list', read: 2026-01-01}]
              ranges:
                - {set: Tins, paints: {T1: {name: One, number: '1', hex: '#aabbcc'}, T2: {name: Varnish, number: '2', hex: '#aabbcc'}, T3: {name: Gone, hex: '#aabbcc'}}}
                - {set: Pots, paints: {P1: {name: One, number: '1'}}}

            """);
        Charts("{id: list, type: stated, source: acme-list}");
        Assert.Equal(0, await shop.Run(offline: true));
        var (key, entry) = Assert.Single(shop.Swatches("acme"));
        Assert.Equal(("One|Tins|1", "#AABBCC", "T1", null, "stated"), (key, entry.Hex, entry.Code, entry.Source, entry.Method));
        Assert.Contains("  list: Gone|Tins|T3 is no paint of the catalog", shop.Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_colour_that_only_a_shop_states_says_so_and_a_paint_that_shifts_takes_none()
    {
        shop.WriteBrand("acme", $"name: One, productCode: '1', {Details("Tins", "")}", $"name: Two, productCode: '2', {Details("Tins", "")}", $"name: Shift, productCode: '3', {Details("Tins", "", ", effects: [colour-shift]")}", $"name: Gold, productCode: '4', {Details("Tins", "", ", effects: [metallic]")}");
        shop.Write("paints/lists/acme.yaml", """
            acme:
              source: acme-list
              lists: [{title: List, url: 'http://maker.test/list', read: 2026-01-01}]
              ranges: [{set: Tins, hexStatedBy: shop, paints: {'1': {name: One, hex: '#aabbcc'}, '2': {name: Two, hex: '#aabbcc', hexStatedBy: community}, '3': {name: Shift, hex: '#aabbcc'}, '4': {name: Gold, hex: '#aabbcc'}}}]

            """);
        Charts("{id: list, type: stated, source: acme-list}");
        Assert.Equal(0, await shop.Run(offline: true));
        Assert.Equal([("Gold|Tins|4", "stated-by-shop"), ("One|Tins|1", "stated-by-shop"), ("Two|Tins|2", "stated-by-community")], shop.Swatches("acme").Select(entry => (entry.Key, entry.Value.Method)).ToList());
        Assert.Contains("  list: Shift|Tins|3 is a mirror, shifts or has flakes", shop.Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_paint_that_nobody_shows_takes_the_colour_of_another_and_says_so()
    {
        shop.WriteBrand("acme", $"name: White, productCode: A1, {Details("Base", "#FAFAFA")}", $"name: White Primer, {Details("Primers", "")}", $"name: Snow, productCode: A3, {Details("Base", "#EEEEEE")}",
            $"name: Grey Primer, productCode: A4, {Details("Primers", "")}", $"name: Clear Primer, productCode: A5, colourless: true, {Details("Primers", "")}");
        Charts("{id: like, type: same-colour, colours: {White Primer|Primers: A1, A3: A1, A4: Grey|Base, A5: A1, A9: A1, White|Base: A4}}");
        Assert.Equal(0, await shop.Run(offline: true));
        var (key, entry) = Assert.Single(shop.Swatches("acme"));
        Assert.Equal(("White Primer|Primers|", "#FAFAFA", null, "estimate", "like"), (key, entry.Hex, entry.Source, entry.Method, entry.Chart));
        foreach (var fault in (string[])["Grey|Base is no paint of the catalog", "A9 is no paint of the catalog", "A4 has no colour to give to White|Base"])
            Assert.Contains($"  like: {fault}", shop.Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_is_read_off_a_cap_is_an_estimate()
    {
        shop.WriteBrand("acme", $"name: One, productCode: A1, imageUrl: '{Chart}', {Details("Base", "")}");
        Charts("{id: caps, type: item-image, isEstimate: true, region: {x0: 0, y0: 0.5, x1: 0.4, y1: 1}}");
        Assert.Equal(0, await shop.Run());
        Assert.Equal((Red.Hex, "estimate"), (shop.Swatches("acme")["One|Base|A1"].Hex, shop.Swatches("acme")["One|Base|A1"].Method));
    }

    [Fact]
    public async Task A_colour_stated_without_a_code_is_that_of_the_paint_which_the_harvest_found_on_the_page()
    {
        shop.WriteBrand("acme", $"name: One, {Details("Base", "")}", $"name: Two, {Details("Inks", "")}", $"name: Three, {Details("Base", "")}", $"name: Four, {Details("Base", "")}");
        static string Row(int id, string name) => $$"""{"id":"{{id}}","name":"{{name}}","url":"http://maker.test/{{id}}","hints":{"hex":"#aabbcc"},"firstSeen":"2026-01-01"}""" + "\n";
        shop.Write("evidence/products/mfr-acme/observations.jsonl", """{"source":"mfr-acme","lastRead":"2026-01-01","extractor":"x"}""" + "\n" + Row(1, "RANGE: ONE") + Row(2, "RANGE: TWO") + Row(3, "RANGE: BOTH") + Row(4, "SET"));
        shop.Write("paints/harvest/acme.yaml", """
            acme:
              enrich: {One|Base: {sourceUrl: 'http://maker.test/1'}, Two|Inks: {sourceUrl: 'http://maker.test/2'}}
              additions: [{name: Three, set: Base, sourceUrl: 'http://maker.test/3', source: mfr-acme}, {name: Four, set: Base, sourceUrl: 'http://maker.test/3', source: mfr-acme}]
            """);
        Charts("{id: list, type: stated, source: mfr-acme, sets: [Base]}");
        await shop.Run(offline: true);
        Assert.Equal(("One|Base|", "#AABBCC"), (Assert.Single(shop.Swatches("acme")).Key, shop.Swatches("acme")["One|Base|"].Hex));
        Assert.Contains("  list: RANGE: BOTH is no paint of the catalog", shop.Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_earlier_colour_stays_for_as_long_as_its_paint_does()
    {
        shop.WriteBrand("acme", $"name: Renamed, productCode: A1, {Details("Base", "#111111")}", $"name: No Code, {Details("Base", "#222222")}");
        Earlier("'Old Name|Base|A1': {hex: '#111111', code: A1, method: grid-image, chart: a-chart-of-long-ago}", "'No Code|Base|': {hex: '#222222', method: grid-image, chart: cells}",
            "'Gone|Base|A9': {hex: '#333333', code: A9, method: grid-image, chart: cells}", "'Gone|Base|': {hex: '#444444', method: grid-image, chart: cells}");
        Charts($"{{id: cells, {TwoCells}, codes: {{prefix: A, start: 1, maxCount: 2}}}}");
        await shop.Run(offline: true);
        Assert.Equal("No Code|Base|, Old Name|Base|A1", string.Join(", ", shop.Swatches("acme").Keys));
        Assert.Empty(shop.Asked);
    }

    [Theory]
    [InlineData("codePattern: 'A\\d', sample: {dx: -30, dy: 0, width: 20, height: 20}")]
    [InlineData("type: grid-image, page: 0, grid: {cellWidth: 60, cellHeight: 20}, places: {A1: {x: 20, y: 20}}, sample: {x0: 0.05, y0: 0.1, x1: 0.25, y1: 0.9}")]
    public async Task A_chart_that_we_keep_is_read_without_asking_the_site(string chart)
    {
        shop.WriteBrand("acme", $"name: One, productCode: A1, {Details("Base", "")}");
        Charts($"{{id: sheet, url: '{Chart}', copy: sheet.pdf, {chart}}}");
        Assert.Equal("data/paints/charts/sheet.pdf: the file is missing", (await Assert.ThrowsAsync<DataException>(() => shop.Run())).Message);

        shop.Write("paints/charts/sheet.pdf", new TestPdf().Page().Box(Red, 20, 20, 20, 20).Text("A1", 50, 20).ToBytes());
        Assert.Equal(0, await shop.Run(offline: true));
        Assert.Equal((Red.Hex, Chart), (shop.Swatches("acme")["One|Base|A1"].Hex, shop.Swatches("acme")["One|Base|A1"].Source));
        Assert.Equal(0, await shop.Run());
        Assert.Empty(shop.Asked);
    }

    [Fact]
    public async Task A_brand_whose_chart_is_gone_is_not_written_and_the_next_one_is()
    {
        shop.WriteBrand("acme", $"name: One, productCode: A1, {Details("Base", "")}");
        shop.WriteBrand("other", $"name: One, productCode: A1, {Details("Base", "")}");
        var cells = $"{{id: cells, {TwoCells}, codes: {{prefix: A, start: 1, maxCount: 2}}}}";
        shop.Write("paints/swatch-sources.yaml", $"acme: {{charts: [{cells}, {cells.Replace("chart.png", "gone.png", StringComparison.Ordinal)}]}}\nother: {{charts: [{cells}]}}\n");

        Assert.Equal(1, await shop.Run());

        Assert.Null(shop.Read("paints/swatches/acme.yaml"));
        Assert.Null(shop.Read("review/swatches/acme-cells.jpg"));
        Assert.NotNull(shop.Read("paints/swatches/other.yaml"));
        Assert.Contains("gone.png (status=404)", shop.Log, StringComparison.Ordinal);
        Assert.Equal(0, await shop.Run(brands: "other"));
    }

    [Fact]
    public async Task The_brands_share_the_time_and_one_that_failed_says_how_the_run_ended()
    {
        foreach (var brand in new[] { "acme", "other" }) shop.WriteBrand(brand, $"name: One, productCode: A1, imageUrl: 'http://maker.test/red', {Details("Base", "")}");
        shop.Write("paints/swatch-sources.yaml", $"acme: {{charts: [{{id: cells, {TwoCells.Replace("chart.png", "gone.png", StringComparison.Ordinal)}, codes: {{prefix: A, start: 1, maxCount: 2}}}}]}}\nother: {{charts: [{{id: tins, {ByPicture}}}]}}\n");
        shop.TimeOfARequest = TimeSpan.FromMinutes(10);
        Assert.Equal(1, await shop.Run(limit: TimeSpan.FromMinutes(5)));
        Assert.Single(shop.Asked);
        Assert.Contains("other", shop.Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_site_that_refuses_us_is_asked_no_more_and_what_was_read_is_kept()
    {
        shop.WriteBrand("acme", [.. new[] { "red", "slow", "green" }.Select((name, i) => $"name: {name}, productCode: A{i}, imageUrl: 'http://maker.test/{name}', {Details("Base", "")}")]);
        AddPictures();
        shop.Refusals["http://maker.test/slow"] = HttpStatusCode.TooManyRequests;
        Charts($"{{id: tins, {ByPicture}}}");
        Assert.Equal(3, await shop.Run());
        Assert.Equal("red|Base|A0", Assert.Single(shop.Swatches("acme")).Key);
        Assert.EndsWith("/slow", shop.Asked[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task When_the_time_is_up_nothing_is_asked()
    {
        shop.WriteBrand("acme", $"name: red, productCode: A1, imageUrl: 'http://maker.test/red', {Details("Base", "")}");
        Charts($"{{id: tins, {ByPicture}}}");
        Assert.Equal(3, await shop.Run(limit: TimeSpan.Zero));
        Assert.Empty(shop.Asked);
    }

    [Theory]
    [InlineData("{id: c, type: grid-image, url: x, grid: {cellWidth: 1, cellHeight: 1, cols: 1, rows: 1}, sample: {}, names: [A]}", "acme/c: a chart that prints names needs a set")]
    [InlineData("{id: c, type: grid-image, url: x, grid: {cellWidth: 1, cellHeight: 1, cols: 1, rows: 1}, sample: {}, codes: {prefix: A, start: 1}}", "acme/c: codes need a list or a maxCount")]
    [InlineData("{id: c, type: item-image, region: {}, brightness: 0}", "acme/c: brightness and gamma are above 0")]
    [InlineData("{id: c, type: item-image, region: {}, gamma: -1}", "acme/c: brightness and gamma are above 0")]
    [InlineData("{id: c, url: x, sample: {dx: 1, dy: 1, width: 1, height: 1}}", "acme/c: needs codePattern or anchorNames")]
    [InlineData("{id: c, url: x, sample: {dx: 1, dy: 1, width: 1, height: 1}, anchorNames: true}", "acme/c: a chart that prints names needs a set")]
    [InlineData("{id: c, type: gw-tiles, gate: {median: 1, p90: 1, minN: 1}, layouts: {Dry: svg}, calibrateWith: {Dry: [Dry]}}", "acme/c: calibrateWith: Dry is an svg set")]
    public async Task A_wrong_chart_stops_the_run_before_it_begins(string chart, string fault)
    {
        Charts(chart);
        Assert.Contains(fault, (await Assert.ThrowsAsync<DataException>(() => shop.Run())).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_brand_without_charts_cannot_be_asked_for() =>
        Assert.Contains("other has no charts", (await Assert.ThrowsAsync<DataException>(() =>
        {
            Charts();
            return shop.Run(brands: "other");
        })).Message, StringComparison.Ordinal);

    private void Charts(params string[] charts) => shop.Write("paints/swatch-sources.yaml", $"acme: {{charts: [{string.Join(", ", charts)}]}}\n");

    private void Earlier(params string[] entries) => shop.Write("paints/swatches/acme.yaml", "acme:\n  colours:\n" + string.Concat(entries.Select(entry => $"    {entry}\n")));

    private void AddPictures()
    {
        shop.Files["http://maker.test/red"] = Draw(20, 20, (_, _) => Red).ToPng();
        shop.Files["http://maker.test/green"] = Draw(20, 20, (_, _) => Green).ToPng();
    }
}
