using WarHub.CatalogStore;
using WarHub.CatalogStore.Ledger;
using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Output;

namespace WarHub.PaintCatalog.Tool.Tests.Integration;

/// <summary>
/// Tests that read what the CLI prints. The console is one per process, so they run alone, after
/// every parallel test has finished: a line another test printed meanwhile would land in the
/// capture, or be written to a capture already given back.
/// </summary>
[CollectionDefinition(nameof(ConsoleCapture), DisableParallelization = true)]
public sealed class ConsoleCapture;

/// <summary>
/// The GW brands of spec #252 through the real CLI: two rosters, a pre-roster Citadel archive and
/// everything around them (<see cref="GwRosterFixture"/>). Each test asserts what the archive
/// holds after the run, the way a reviewer of the paint PR would read the diff.
/// </summary>
[Collection(nameof(ConsoleCapture))]
public class RosterCliTests
{
    private const string VallejoSample = """
        # Vallejo

        |Name|Code|Set|R|G|B|Hex|
        |---|---|---|---|---|---|---|
        |Black|70.950|Model Color|0|0|0|![#000000](https://placehold.co/15x15/000000/000000.png) `#000000`|
        """;

    private static async Task<BrandArchive> Archive(GwRosterFixture.Layout layout, string slug) =>
        (await BrandArchiveWriter.LoadArchiveAsync(layout.BrandFile(slug), TestContext.Current.CancellationToken))!;

    private static PaintRecord ByRelease(BrandArchive archive, string releaseKey) =>
        Assert.Single(archive.Paints, p => p.ReleaseKey == releaseKey);

    private static async Task<(int Exit, string Out, string Err)> Run(string[] args)
    {
        TextWriter stdout = Console.Out, stderr = Console.Error;
        var o = new StringWriter();
        var e = new StringWriter();
        Console.SetOut(o);
        Console.SetError(e);
        try
        {
            int exit = await PaintCatalogApp.RunAsync(args);
            return (exit, o.ToString(), e.ToString());
        }
        finally
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
        }
    }

    /// <summary>
    /// First contact, end to end. Every archived Citadel record a release covers is adopted (by
    /// barcode, additional barcode, code, name and set, or the `adopt:` escape hatch) and keeps
    /// its id; the relabelled pots become Warhammer Colour records linked to them by id in both
    /// directions; the regional barcodes MOVE to the relabel; status, basis and date come from
    /// the roster, except where an override flips one (reported); relabel pairs share their colour;
    /// Tone Pro and the Tech Pro mediums classify; the Arcturus file and the `additions:` of a
    /// roster brand mint nothing; and the brand leaves the liveness ledger.
    /// </summary>
    [Fact]
    public async Task RunAsync_BuildsBothGwBrandsFromTheirRosters()
    {
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            (int exit, string stdout, string stderr) = await Run(layout.Args());
            Assert.True(exit == 0, stderr);

            BrandArchive citadel = await Archive(layout, "citadel-colour");
            BrandArchive warhammer = await Archive(layout, "warhammer-colour");

            // The brands: Citadel is the former label, and both say where their records come from.
            Assert.Equal(("former", "2026-03-06", "warhammer-colour"), (citadel.Status, citadel.RenamedOn, citadel.SucceededBy));
            Assert.Equal((null, PaintCatalogApp.RosterSource), (warhammer.Status, warhammer.Source));
            Assert.Equal(PaintCatalogApp.RosterSource, citadel.Source);

            // Every archived id kept; the adopted records carry their release; nothing from Arcturus
            // or `additions:`; the uncovered record carried as it was.
            string[] archivedIds =
            [
                "citadel-colour/abaddon-black", "citadel-colour/baal-red", "citadel-colour/lahmian-medium", "citadel-colour/mephiston-red",
                "citadel-colour/nuln-oil", "citadel-colour/old-foundation", "citadel-colour/troll-slayer-orange",
            ];
            Assert.All(archivedIds, id => Assert.Contains(citadel.Paints, p => p.Id == id));
            Assert.Equal(8, citadel.Paints.Count);   // + the fresh 18 ml Nuln Oil
            Assert.DoesNotContain(citadel.Paints, p => p.Name is "Arcturus Only" or "Hexwraith Flame");
            Assert.Contains("adopted 6 archived record(s) into roster releases (1a: 2, 1b: 1, 2: 1, 3: 1, adopt: 1)", stdout);
            Assert.Contains("citadel-colour: 1 overrides.yaml addition(s) not minted", stdout);
            PaintRecord oldFoundation = citadel.Paints.Single(p => p.Name == "Old Foundation");
            Assert.Null(oldFoundation.ReleaseKey);
            Assert.Equal(("discontinued", null), (oldFoundation.Status, oldFoundation.StatusBasis));

            // Abaddon Black: the regional barcodes moved to the relabel, with its ROW/JUC SKUs.
            PaintRecord citadelBlack = ByRelease(citadel, "gw:21-25/base/12ml");
            PaintRecord warhammerBlack = ByRelease(warhammer, "gw:21-25/base/12ml");
            Assert.Equal(("citadel-colour/abaddon-black", "5011921026814", null), (citadelBlack.Id, citadelBlack.Ean, citadelBlack.AdditionalEans));
            Assert.Equal(("discontinued", "superseded", "2026-03-06"), (citadelBlack.Status, citadelBlack.StatusBasis, citadelBlack.StatusDate));
            Assert.Equal(("2019-06-01", "gw:21-25"), (citadelBlack.Introduced, citadelBlack.Lineage));
            Assert.Equal("warhammer-colour/abaddon-black", warhammerBlack.Id);
            Assert.Equal("5011921100011", warhammerBlack.Ean);
            Assert.Equal(["5011921200018"], warhammerBlack.AdditionalEans);
            Assert.Equal([("56189960025", "JUC"), ("99189960025", "ROW")], warhammerBlack.Skus!.Select(s => (s.Code, s.Region!)));
            Assert.Equal(("current", "gw-storefront", "unknown"), (warhammerBlack.Status, warhammerBlack.StatusBasis, warhammerBlack.Availability));

            // Lineage, by id and across brands, both directions.
            Assert.Equal("warhammer-colour/abaddon-black", citadelBlack.SupersededBy);
            Assert.Equal(["citadel-colour/abaddon-black"], warhammerBlack.Supersedes);
            PaintRecord nuln24 = ByRelease(citadel, "gw:24-12/shade/24ml");
            PaintRecord nuln18 = ByRelease(citadel, "gw:24-12/shade/18ml");
            PaintRecord nulnRelabel = ByRelease(warhammer, "gw:24-12/shade/18ml");
            Assert.Equal(("citadel-colour/nuln-oil", nuln18.Id), (nuln24.Id, nuln24.SupersededBy));
            Assert.Equal([nuln24.Id!], nuln18.Supersedes);
            Assert.Equal(nulnRelabel.Id, nuln18.SupersededBy);
            Assert.Equal([nuln18.Id!], nulnRelabel.Supersedes);
            Assert.Equal(24, nuln24.Details.VolumeMl);
            Assert.Equal(18, nuln18.Details.VolumeMl);

            // Relabel pairs share colour: Citadel's hex reaches Warhammer (its basis, unknown,
            // with it); Warhammer's gw-tile gradient and colour family reach Citadel.
            PaintRecord citadelBaal = ByRelease(citadel, "gw:29-67/contrast/18ml");
            PaintRecord warhammerBaal = ByRelease(warhammer, "gw:29-67/contrast/18ml");
            Assert.Equal(("#9C1B21", 156, null), (warhammerBaal.Details.Hex, warhammerBaal.Details.R, warhammerBaal.Details.HexBasis));
            Assert.Equal("vertical", warhammerBaal.Details.Gradient!.Axis);
            Assert.Equal(warhammerBaal.Details.Gradient.Stops, citadelBaal.Details.Gradient!.Stops);
            Assert.Equal(("Red", "Black"), (citadelBaal.Details.ColourFamily, citadelBlack.Details.ColourFamily));
            Assert.Equal("#231F20", warhammerBlack.Details.Hex);

            // Tone Pro: groups and tones, a gw-tile hex by release key, the Tech Pro mediums.
            PaintRecord gnarlwood1 = ByRelease(warhammer, "gw:20-021/tone-pro/12ml");
            Assert.Equal(("Gnarlwood 1", "Tone Pro", "Gnarlwood", 1), (gnarlwood1.Name, gnarlwood1.Details.Set, gnarlwood1.Details.ColourGroup, gnarlwood1.Details.Tone));
            Assert.Equal(("#5A3A22", "gw-tile"), (gnarlwood1.Details.Hex, gnarlwood1.Details.HexBasis));
            Assert.Equal(("colour", "Standard", "Matte", 12), (gnarlwood1.Role, gnarlwood1.Details.Type, gnarlwood1.Details.Finish, gnarlwood1.Details.VolumeMl));
            Assert.Equal(2, ByRelease(warhammer, "gw:20-022/tone-pro/12ml").Details.Tone);
            Assert.Equal(("upcoming", "gw-code-map"), (ByRelease(warhammer, "gw:20-031/tone-pro/12ml").Status, ByRelease(warhammer, "gw:20-031/tone-pro/12ml").StatusBasis));
            foreach (string medium in new[] { "gw:20-151/tone-pro/12ml", "gw:20-152/tone-pro/12ml" })
            {
                PaintRecord r = ByRelease(warhammer, medium);
                Assert.Equal((true, "medium", "", "Tone Pro"), (r.Colourless, r.Role, r.Details.Hex, r.Details.Set));
            }

            // Adoption by code keeps the colourless medium; by name and set, the trade name keeps
            // the archived one; through `adopt:`, GW's storefront spelling wins and the old one is kept.
            Assert.Equal((true, "citadel-colour/lahmian-medium"), (ByRelease(citadel, "gw:27-08/technical/24ml").Colourless, ByRelease(citadel, "gw:27-08/technical/24ml").Id));
            PaintRecord trollslayer = ByRelease(citadel, "gw:22-04/layer/12ml");
            Assert.Equal(("Trollslayer Orange", "citadel-colour/troll-slayer-orange"), (trollslayer.Name, trollslayer.Id));
            Assert.Equal(["Troll Slayer Orange"], trollslayer.FormerNames);

            // The override flips Mephiston Red back to current, says so, and the run reports it.
            PaintRecord mephiston = ByRelease(citadel, "gw:21-03/base/12ml");
            Assert.Equal(("current", "override", null), (mephiston.Status, mephiston.StatusBasis, mephiston.StatusDate));
            Assert.Contains("Override disagrees with the citadel-colour roster: 'Mephiston Red' [Base] (gw:21-03/base/12ml) is suspected-discontinued (absent-from-gw-storefront)", stdout);

            // The ledger: Citadel's entries and source are gone, Vallejo's stay.
            LivenessLedger ledger = await LedgerStore.LoadAsync(layout.LedgerPath, TestContext.Current.CancellationToken);
            Assert.DoesNotContain(ledger.Records.Keys, k => k.StartsWith("citadel-colour/", StringComparison.Ordinal));
            Assert.DoesNotContain(ledger.Records.Keys, k => k.StartsWith("warhammer-colour/", StringComparison.Ordinal));
            Assert.False(ledger.Sources.ContainsKey("citadel-colour"));
            Assert.Contains("vallejo/model color|black|70.950|#000000", ledger.Records.Keys);

            // A second run changes nothing.
            string citadelYaml = await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), TestContext.Current.CancellationToken);
            string warhammerYaml = await File.ReadAllTextAsync(layout.BrandFile("warhammer-colour"), TestContext.Current.CancellationToken);
            (exit, stdout, stderr) = await Run(layout.Args());
            Assert.True(exit == 0, stderr);
            Assert.Equal(citadelYaml, await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), TestContext.Current.CancellationToken));
            Assert.Equal(warhammerYaml, await File.ReadAllTextAsync(layout.BrandFile("warhammer-colour"), TestContext.Current.CancellationToken));
            Assert.DoesNotContain("adopted", stdout);
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }

    /// <summary>
    /// A roster brand takes its Arcturus file's place in the run's brand order, which the manifest
    /// lists by and the equivalences break deltaE ties by, so building Citadel from its roster
    /// moves neither. Warhammer Colour has no Arcturus file and comes after the Arcturus brands.
    /// </summary>
    [Fact]
    public async Task RunAsync_ARosterBrandKeepsItsArcturusFilesPlaceInTheBrandOrder()
    {
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            (int exit, _, string stderr) = await Run(layout.Args());
            Assert.True(exit == 0, stderr);

            string[] slugs = [.. (await File.ReadAllLinesAsync(Path.Combine(layout.Output, "manifest.yaml"), TestContext.Current.CancellationToken))
                .Where(l => l.TrimStart().StartsWith("slug: ", StringComparison.Ordinal))
                .Select(l => l.Trim()["slug: ".Length..])];
            Assert.Equal(["citadel-colour", "vallejo", "warhammer-colour"], slugs);
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }

    /// <summary>
    /// A barcode may move to another record, never leave the archive: a Warhammer roster that has
    /// lost the JUC barcode Citadel's Abaddon Black held would drop it from both brands, so the run
    /// fails and writes nothing.
    /// </summary>
    [Fact]
    public async Task RunAsync_ARunThatWouldLoseABarcode_FailsAndWritesNothing()
    {
        string withoutJuc = GwRosterFixture.WarhammerRoster
            .Replace("  additionalEans: ['5011921200018']\n", "")
            .Replace("  - {code: '56189960025', ean: '5011921200018', region: JUC}\n", "");
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample, withoutJuc);
        try
        {
            (int exit, _, string stderr) = await Run(layout.Args());

            Assert.Equal(1, exit);
            Assert.Contains("citadel-colour: barcode 5011921200018, held by 'Abaddon Black' [Base] (citadel-colour/abaddon-black) when the run loaded it, is held by no record after it", stderr);
            Assert.Equal(GwRosterFixture.CitadelArchive, await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), TestContext.Current.CancellationToken));
            Assert.False(File.Exists(layout.BrandFile("warhammer-colour")));
            Assert.Equal(GwRosterFixture.Ledger, await File.ReadAllTextAsync(layout.LedgerPath, TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }

    /// <summary>
    /// A --brand run of a roster brand writes only that brand, and resolves its cross-brand lineage
    /// against the other GW brand's file as it is on disk, which it leaves byte for byte.
    /// </summary>
    [Fact]
    public async Task RunAsync_ABrandFilteredRunOfARosterBrand_WritesOnlyThatBrand()
    {
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            Assert.Equal(0, (await Run(layout.Args())).Exit);
            string citadelYaml = await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), TestContext.Current.CancellationToken);
            string warhammerYaml = await File.ReadAllTextAsync(layout.BrandFile("warhammer-colour"), TestContext.Current.CancellationToken);
            File.Delete(layout.BrandFile("vallejo"));

            (int exit, _, string stderr) = await Run(layout.Args("--brand", "Warhammer Colour"));

            Assert.True(exit == 0, stderr);
            Assert.Equal(citadelYaml, await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), TestContext.Current.CancellationToken));
            Assert.Equal(warhammerYaml, await File.ReadAllTextAsync(layout.BrandFile("warhammer-colour"), TestContext.Current.CancellationToken));
            Assert.False(File.Exists(layout.BrandFile("vallejo")));
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }

    /// <summary>
    /// Once a roster has built a brand, rebuilding it from anything else would mint every record a
    /// second time (the fresh records have no release key to match): a run without its roster
    /// fails and writes nothing.
    /// </summary>
    [Fact]
    public async Task RunAsync_ARosterBuiltBrandWithoutItsRoster_FailsAndWritesNothing()
    {
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            Assert.Equal(0, (await Run(layout.Args())).Exit);
            string citadelYaml = await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), TestContext.Current.CancellationToken);
            Directory.Delete(layout.Rosters, recursive: true);

            (int exit, _, string stderr) = await Run(layout.Args());

            Assert.Equal(1, exit);
            Assert.Contains("citadel-colour: 7 archived record(s) carry a release key, so the brand is built from a roster, and this run has none for it; pass --rosters", stderr);
            Assert.Equal(citadelYaml, await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }

    /// <summary>
    /// The twin refusal through the CLI: without its `adopt:` entry, Trollslayer Orange matches no
    /// archived record (GW's spelling differs), and nothing ties it to Troll Slayer Orange -- but
    /// a roster release whose name and set equal an unadopted record's would be one paint twice,
    /// so a roster spelling the archive's name refuses the run until an `adopt:` entry decides.
    /// </summary>
    [Fact]
    public async Task RunAsync_AnUnadoptedReleaseWithAnArchivedTwin_IsRefused()
    {
        // Two archived Troll Slayer Orange records (a Layer and an Edge pot, say) leave the
        // name-and-set tier ambiguous, so neither is adopted and the release has a twin.
        const string original = "- name: Troll Slayer Orange\n  id: citadel-colour/troll-slayer-orange\n";
        string twinArchive = GwRosterFixture.CitadelArchive.Replace(original, """
            - name: Troll Slayer Orange
              id: citadel-colour/troll-slayer-orange-layer-2
              category: paint
              status: current
              availability: unknown
              role: colour
              firstSeen: '2026-07-10'
              productCode: TSO-2
              details:
                set: Layer
                r: 241
                g: 100
                b: 20
                hex: '#F16414'

            """ + original);
        Assert.NotEqual(GwRosterFixture.CitadelArchive, twinArchive);
        string spelledAsArchived = GwRosterFixture.CitadelRoster.Replace("name: Trollslayer Orange", "name: Troll Slayer Orange");
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            await File.WriteAllTextAsync(layout.BrandFile("citadel-colour"), twinArchive, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(layout.Rosters, "citadel-colour.yaml"), spelledAsArchived, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(layout.OverridesPath, "citadel-colour:\n  \"Mephiston Red|Base\":\n    isDiscontinued: false\n", TestContext.Current.CancellationToken);

            (int exit, _, string stderr) = await Run(layout.Args());

            Assert.Equal(1, exit);
            Assert.Contains("citadel-colour: release 'gw:22-04/layer/12ml' 'Troll Slayer Orange' [Layer] matched no archived record, but 'Troll Slayer Orange' [Layer] (citadel-colour/troll-slayer-orange-layer-2) has no release key and the same name and set", stderr);
            Assert.Equal(twinArchive, await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }

    /// <summary>A roster that breaks its contract stops the run before anything is read or written.</summary>
    [Fact]
    public async Task RunAsync_AMalformedRoster_FailsBeforeAnythingIsWritten()
    {
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample,
            GwRosterFixture.WarhammerRoster.Replace("  colourFamily: Red\n", "  colourFamily: Red\n  shelf: 3\n"));
        try
        {
            (int exit, _, string stderr) = await Run(layout.Args());

            Assert.Equal(1, exit);
            Assert.Contains("roster", stderr);
            Assert.Contains("warhammer-colour.yaml", stderr);
            Assert.False(File.Exists(layout.BrandFile("vallejo")));
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }
}
