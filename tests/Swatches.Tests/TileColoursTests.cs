using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using WarHub.Catalog.Core;
using static WarHub.Catalog.Swatches.Tests.Shop;
using static WarHub.Catalog.Swatches.Tests.TestPictures;

namespace WarHub.Catalog.Swatches.Tests;

public sealed class TileColoursTests : IDisposable
{
    private const string Swatches = "paints/swatches/acme.yaml", Report = "review/swatches/acme-tiles-calibration.yaml";
    private static readonly byte[] RedTile = Fill(Red), GreenTile = Fill(Green);
    private readonly Shop shop = new();

    public TileColoursTests() => Configure();

    public void Dispose() => shop.Dispose();

    /// <summary>A is known and measures as it should, so the set can be trusted. B is the tile in question.</summary>
    private void Offer(string paintB, string releaseB = "", string set = "Dry")
    {
        shop.WriteBrand("acme", Known("a", "Dry", Red), paintB);
        Roster("acme", Release("a", "Dry"), Release("b", set, releaseB));
        shop.Files["http://gw.test/a"] = RedTile;
        shop.Files["http://gw.test/b"] = GreenTile;
    }

    [Fact]
    public async Task A_tile_gives_its_colour_to_a_release_without_one_and_is_kept_for_the_others()
    {
        Offer(Unknown("b", "Spray Can"), set: "Spray Can");
        Assert.Equal(0, await shop.Run());
        var (known, filled) = (Entry("a"), Entry("b"));
        Assert.Equal((null, Red.Hex, "svg-fill", "http://gw.test/a"), (known.Hex, known.Sample, known.Method, known.ImageUrl));
        Assert.Equal((Green.Hex, Green.Hex, Convert.ToHexStringLower(SHA256.HashData(GreenTile)), null), (filled.Hex, filled.Sample, filled.SourceSha256, filled.Gradient));
        Assert.NotNull(shop.Read("review/swatches/acme-tiles-dry.jpg"));
        Assert.NotNull(shop.Read("review/swatches/acme-tiles-spray-can.jpg"));
    }

    [Theory]
    [InlineData("supersedes: [{brandSlug: old, releaseKey: b0, reason: resize}, {brandSlug: old, releaseKey: b1, reason: relabel}]")]
    [InlineData("supersededBy: {brandSlug: old, releaseKey: b1, reason: relabel}")]
    public async Task The_same_paint_under_its_other_label_says_the_colour_before_our_own_measurement_does(string links)
    {
        Offer($"name: B, releaseKey: b, {Details("Dry", "#00783C", ", hexBasis: gw-tile")}", links);
        shop.WriteBrand("old", $"name: B, releaseKey: b1, {Details("Dry", "#445566")}", $"name: B, releaseKey: b0, {Details("Dry", "#778899")}");
        await shop.Run();
        Assert.Contains("(relabel:old)", shop.Read(Report), StringComparison.Ordinal);
        Assert.Contains("#445566", shop.Read(Report), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_set_whose_tiles_show_other_colours_than_we_know_gives_none()
    {
        Offer(Unknown("b", "Dry"));
        shop.WriteBrand("acme", Known("a", "Dry", Green), Unknown("b", "Dry"));
        await shop.Run();
        Assert.Null(Entry("b").Hex);
        Assert.Contains("not filled: calibration fails (median ", shop.Read(Report), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_given_colour_stays_when_the_tile_changes_until_another_colour_is_known()
    {
        Offer(Unknown("b", "Dry"));
        await shop.Run();
        shop.Files["http://gw.test/b"] = RedTile;
        await shop.Run(refetch: true);
        Assert.Equal((Green.Hex, Red.Hex), (Entry("b").Hex, Entry("b").Sample));

        Offer(Known("b", "Dry", Black));
        await shop.Run();
        Assert.Null(Entry("b").Hex);
    }

    [Fact]
    public async Task Nothing_is_asked_twice_and_a_run_without_a_network_writes_the_same_files()
    {
        Offer(Unknown("b", "Flat"), set: "Flat"); // a drawing, though the set has pictures
        await shop.Run();
        var (swatches, report) = (shop.Read(Swatches), shop.Read(Report));
        shop.Remove("review/swatches/acme-tiles-dry.jpg");
        shop.Asked.Clear();
        await shop.Run();
        await shop.Run(offline: true);
        Assert.Empty(shop.Asked);
        Assert.Equal((swatches, report), (shop.Read(Swatches), shop.Read(Report)));
        Assert.Null(shop.Read("review/swatches/acme-tiles-dry.jpg")); // a sheet is for what was measured now
    }

    [Fact]
    public async Task A_tile_at_a_new_address_is_asked_for_and_one_without_an_address_stays()
    {
        Offer(Unknown("b", "Dry"));
        await shop.Run();
        Roster("acme", Release("a", "Dry"), Release("b", "Dry").Replace("gw.test/b", "gw.test/b2", StringComparison.Ordinal));
        shop.Files["http://gw.test/b2"] = RedTile;
        shop.Asked.Clear();
        await shop.Run();
        Assert.Equal("http://gw.test/b2", Assert.Single(shop.Asked));
        Assert.Equal(("http://gw.test/b2", Red.Hex), (Entry("b").ImageUrl, Entry("b").Sample));

        Roster("acme", Release("a", "Dry"), WithoutImage(Release("b", "Dry")));
        await shop.Run();
        Assert.Contains("measured: 2\ncolourless: 0\nwithoutImage: 0\n", shop.Read(Report), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(404, "b: tile unavailable")]
    [InlineData(200, "b: tile refused -- ")]
    public async Task A_tile_that_cannot_be_had_or_read_keeps_what_was_measured(int status, string line)
    {
        Offer(Unknown("b", "Dry"));
        await shop.Run();
        Roster("acme", Release("a", "Dry"), Release("b", "Dry").Replace("gw.test/b", "gw.test/b2", StringComparison.Ordinal));
        if (status == 200) shop.Files["http://gw.test/b2"] = "<html>"u8.ToArray();
        else shop.Refusals["http://gw.test/b2"] = (HttpStatusCode)status;
        Assert.Equal(0, await shop.Run());
        Assert.Equal((Green.Hex, Green.Hex, "http://gw.test/b"), (Entry("b").Hex, Entry("b").Sample, Entry("b").ImageUrl));
        Assert.Contains(line, shop.Read(Report), StringComparison.Ordinal);
        Assert.Contains("measured: 2", shop.Read(Report), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_measurement_from_another_layout_waits_for_the_next_run_with_a_network()
    {
        shop.WriteBrand("acme", Known("a", "Flat", Red), Unknown("b", "Flat"));
        Roster("acme", Release("a", "Flat"), Release("b", "Flat"));
        foreach (var name in new[] { "a", "b" }) shop.Files[$"http://gw.test/{name}"] = GwTileTests.Picture((_, _) => Red);
        await shop.Run();
        Configure(flat: "vertical");
        await shop.Run(offline: true);
        Assert.Equal((TileLayout.Flat, Red.Hex), (Entry("b").Layout, Entry("b").Hex)); // the given colour stays
        Assert.Contains("a: not fetched (--offline) http://gw.test/a", shop.Read(Report), StringComparison.Ordinal);
        Assert.Contains("n=0 < 1", shop.Read(Report), StringComparison.Ordinal);
        shop.Files["http://gw.test/b"] = GwTileTests.Picture((_, y) => new Rgb((byte)(220 * y), 90, 60));
        await shop.Run();
        Assert.Equal((TileLayout.Vertical, 5), (Entry("b").Layout, Entry("b").Gradient!.Stops.Count));
        Assert.Equal(Axis.Vertical, Entry("b").Gradient!.Axis);
    }

    [Fact]
    public async Task A_gradient_gives_the_colour_of_the_place_where_the_known_ones_are_nearest()
    {
        static Rgb Tone(double share) => new((byte)(220 * share), 90, 60);
        Configure(flat: "horizontal");
        shop.WriteBrand("acme", Known("a", "Flat", Tone(0.7)), Unknown("b", "Flat"));
        Roster("acme", Release("a", "Flat"), Release("b", "Flat"), Release("drawn", "Flat"));
        foreach (var name in new[] { "a", "b" }) shop.Files[$"http://gw.test/{name}"] = GwTileTests.Picture((x, _) => Tone(x));
        shop.Files["http://gw.test/drawn"] = GreenTile;
        await shop.Run();
        var (entry, drawn) = (Entry("b"), Entry("drawn"));
        Assert.InRange(entry.Position!.Value, 0.65m, 0.75m);
        Assert.InRange(Rgb.Parse(entry.Hex!).DistanceTo(Tone(0.7)), 0, 3);
        Assert.Equal((entry.Hex, Axis.Horizontal), (entry.Sample, entry.Gradient!.Axis));
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"position: {entry.Position}"), shop.Read(Report), StringComparison.Ordinal);
        Assert.Contains("- pos: 0.98", shop.Read(Report), StringComparison.Ordinal);
        Assert.Equal((null, Green.Hex, null), (drawn.Hex, drawn.Sample, drawn.Position));

        // The set turns out to run from top to bottom, and b cannot be measured again: its stops do not say what is where on that axis.
        Configure(flat: "vertical");
        shop.Files["http://gw.test/a"] = GwTileTests.Picture((_, y) => Tone(y));
        shop.Files.Remove("http://gw.test/b");
        await shop.Run();
        Assert.Equal((entry.Hex, null), (Entry("b").Hex, Entry("b").Sample));
    }

    [Fact]
    public async Task The_report_says_what_became_of_every_release_the_worst_first()
    {
        shop.WriteBrand("acme", Unknown("new", "Dry"), Unknown("drawn", "Flat"),
            $"name: near, releaseKey: near, {Details("Dry", "#C8242C", ", hexBasis: chart")}", $"name: ours, releaseKey: ours, {Details("Dry", Red.Hex, ", hexBasis: svg-fill")}");
        Roster("acme", [Release("drawn", "Flat"), .. new[] { "ours", "new", "near" }.Select(key => Release(key, "Dry")), Release("clear", "Dry", "colourless: true"),
            WithoutImage(Release("unseen", "Dry")), Release("gone", "Flat"), Release("old", "Edge"), Release("older", "Air")]);
        foreach (var name in new[] { "near", "new", "ours", "drawn" }) shop.Files[$"http://gw.test/{name}"] = RedTile;
        await shop.Run();
        var report = shop.Read(Report)!; // n is 1: a colour that an earlier run of ours gave proves nothing
        Assert.Equal("""
            releases: 9
            measured: 4
            colourless: 1
            withoutImage: 1
            sets:
              Dry:
                layout: svg
                calibratedOn:
                  - Dry
                  - Spray Can
                tiles: 3
                n: 1
                median: 0.79
                p90: 0.79
                max: 0.79
                own:
                  n: 1
                  median: 0.79
                  p90: 0.79
                  max: 0.79
                passed: true
                hexFilled: 1
                rows:
                  - releaseKey: near
                    name: near
                    code: '99100000001'
                    method: svg-fill
                    sample: '#C81E28'
                    reference: '#C8242C'
                    referenceFrom: archive, hexBasis chart
                    dE00: 0.79
                    hex: 'not filled: reference hex present (archive)'
                  - releaseKey: ours
                    name: ours
                    code: '99100000001'
                    method: svg-fill
                    sample: '#C81E28'
                    reference: '#C81E28'
                    referenceFrom: 'archive, hexBasis svg-fill (own fill: not a reference)'
                    dE00: 0.0
                    hex: 'not filled: the archive already holds our earlier fill (archive)'
                  - releaseKey: new
                    name: new
                    code: '99100000001'
                    method: svg-fill
                    sample: '#C81E28'
                    hex: filled
              Flat:
                layout: flat
                calibratedOn:
                  - Flat
                tiles: 1
                n: 0
                passed: false
                reason: n=0 < 1
                hexFilled: 0
                rows:
                  - releaseKey: drawn
                    name: drawn
                    code: '99100000001'
                    method: svg-fill
                    sample: '#C81E28'
                    hex: 'not filled: measured as svg, set layout is flat'
            unconfiguredSets:
              Air: 1
              Edge: 1
            unusable:
              - 'gone: tile unavailable (failed to fetch http://gw.test/gone (status=404))'

            """, report[report.IndexOf("releases:", StringComparison.Ordinal)..]);
    }

    [Fact]
    public async Task The_entry_of_a_release_that_is_gone_or_a_clear_coat_goes_and_one_that_is_measured_no_more_stays()
    {
        Offer(Unknown("b", "Dry"));
        Roster("acme", Release("a", "Dry"), Release("b", "Dry"), Release("moved", "Dry"));
        shop.Files["http://gw.test/moved"] = RedTile;
        await shop.Run();
        Roster("acme", Release("a", "Dry", "colourless: true"), Release("moved", "A set without a layout"));
        shop.WriteBrand("acme", Known("a", "Dry", Red));
        shop.Write(Swatches, shop.Read(Swatches) + "    'Name|Set|C1': {hex: '#000000', code: C1, method: x, chart: x}\n");
        shop.WriteBrand("acme", $"name: Name, productCode: C1, {Details("Set", "")}", $"name: The code of b, productCode: '99100000001', {Details("Set", "")}");
        await shop.Run();
        Assert.Equal("Name|Set|C1, release:moved", string.Join(", ", shop.Swatches("acme").Keys));
    }

    [Fact]
    public async Task Without_its_roster_a_brand_fails_and_keeps_its_file()
    {
        Offer(Unknown("b", "Dry"));
        await shop.Run();
        var before = shop.Read(Swatches);
        shop.Remove("paints/rosters/acme.yaml");
        Assert.Equal(1, await shop.Run());
        Assert.Equal(before, shop.Read(Swatches));
    }

    [Fact]
    public async Task An_entry_has_the_article_number_that_is_sold_now()
    {
        Offer(Unknown("b", "Dry"));
        Roster("acme", Release("a", "Dry"), Release("b", "Dry").Replace("skus: []", "skus: [{code: '3'}, {code: '4', listed: true}, {code: '2', listed: true}, {code: '1', listed: false}]", StringComparison.Ordinal));
        await shop.Run();
        Assert.Equal(("99100000001", "2"), (Entry("a").Code, Entry("b").Code));
    }

    private SwatchEntry Entry(string release) => shop.Swatches("acme")[$"release:{release}"];

    private void Configure(string flat = "flat") => shop.Write("paints/swatch-sources.yaml",
        $"acme: {{charts: [{{id: tiles, type: gw-tiles, gate: {{median: 2.5, p90: 5, minN: 1}}, calibrateWith: {{}}, layouts: {{Dry: svg, Spray Can: svg, Flat: {flat}}}}}]}}\n");

    private void Roster(string brand, params string[] releases) =>
        shop.Write($"paints/rosters/{brand}.yaml", $"brand: X\nbrandSlug: {brand}\nreleases:\n" + string.Concat(releases.Select(release => $"- {{{release}}}\n")));

    internal static string Release(string key, string set, string more = "") =>
        $"releaseKey: {key}, lineage: {key}, name: {key}, nameSource: storefront, set: {set}, status: current, statusBasis: gw-storefront, productCode: '99100000001', skus: [], imageUrl: 'http://gw.test/{key}'{(more == "" ? "" : ", " + more)}";

    private static string WithoutImage(string release) => release[..release.IndexOf(", imageUrl", StringComparison.Ordinal)];

    private static string Known(string release, string set, Rgb colour) => $"name: {release}, releaseKey: {release}, {Details(set, colour.Hex)}";
    private static string Unknown(string release, string set) => $"name: {release}, releaseKey: {release}, {Details(set, "")}";
    private static byte[] Fill(Rgb colour) => Encoding.UTF8.GetBytes($"""<svg xmlns="http://www.w3.org/2000/svg"><rect clip-path="url(#pot)" fill="{colour.Hex}"/></svg>""");
}
