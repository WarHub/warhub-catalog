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

            // A resized pot keeps its chart colour, and the relabel of the new size takes it from there.
            Assert.All([nuln24, nuln18, nulnRelabel], r => Assert.Equal((nuln24.Details.Hex, null), (r.Details.Hex, r.Details.HexBasis)));
            Assert.NotEqual("", nuln24.Details.Hex);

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
    /// The same refusal for a roster brand with no Arcturus file. Warhammer Colour is produced only
    /// from its roster, so a full run without that roster never produces it, and carrying its
    /// archive as it stands would freeze every status unseen: the run fails and writes nothing.
    /// </summary>
    [Fact]
    public async Task RunAsync_ARosterBrandWithNoArcturusFileWithoutItsRoster_FailsAndWritesNothing()
    {
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            Assert.Equal(0, (await Run(layout.Args())).Exit);
            string citadelYaml = await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), TestContext.Current.CancellationToken);
            string warhammerYaml = await File.ReadAllTextAsync(layout.BrandFile("warhammer-colour"), TestContext.Current.CancellationToken);
            int keyed = (await Archive(layout, "warhammer-colour")).Paints.Count(p => !string.IsNullOrWhiteSpace(p.ReleaseKey));
            Assert.True(keyed > 0);
            File.Delete(Path.Combine(layout.Rosters, "warhammer-colour.yaml"));

            (int exit, _, string stderr) = await Run(layout.Args());

            Assert.Equal(1, exit);
            Assert.Contains($"warhammer-colour: {keyed} archived record(s) carry a release key, so the brand is built from a roster, and this run has none for it; pass --rosters", stderr);
            Assert.Equal(citadelYaml, await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), TestContext.Current.CancellationToken));
            Assert.Equal(warhammerYaml, await File.ReadAllTextAsync(layout.BrandFile("warhammer-colour"), TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }

    /// <summary>
    /// The same refusal for a roster brand whose Arcturus file the run does not parse: with
    /// Citadel_Colour.md gone from --source and no Citadel roster, nothing produces citadel-colour,
    /// so its archive reaches the archive-only pass, which refuses it as it does Warhammer Colour's.
    /// </summary>
    [Fact]
    public async Task RunAsync_ARosterBrandWhoseArcturusFileTheRunLacksWithoutItsRoster_FailsAndWritesNothing()
    {
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            Assert.Equal(0, (await Run(layout.Args())).Exit);
            string citadelYaml = await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), TestContext.Current.CancellationToken);
            string warhammerYaml = await File.ReadAllTextAsync(layout.BrandFile("warhammer-colour"), TestContext.Current.CancellationToken);
            int keyed = (await Archive(layout, "citadel-colour")).Paints.Count(p => !string.IsNullOrWhiteSpace(p.ReleaseKey));
            Assert.True(keyed > 0);
            File.Delete(Path.Combine(layout.Source, "Citadel_Colour.md"));
            File.Delete(Path.Combine(layout.Rosters, "citadel-colour.yaml"));

            (int exit, _, string stderr) = await Run(layout.Args());

            Assert.Equal(1, exit);
            Assert.Contains($"citadel-colour: {keyed} archived record(s) carry a release key, so the brand is built from a roster, and this run has none for it; pass --rosters", stderr);
            Assert.Equal(citadelYaml, await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), TestContext.Current.CancellationToken));
            Assert.Equal(warhammerYaml, await File.ReadAllTextAsync(layout.BrandFile("warhammer-colour"), TestContext.Current.CancellationToken));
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

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task WriteRoster(GwRosterFixture.Layout layout, string slug, string roster) =>
        File.WriteAllTextAsync(Path.Combine(layout.Rosters, $"{slug}.yaml"), roster, Ct);

    /// <summary>
    /// The generator re-keys a release when its pot size becomes attested. The record holding the
    /// old key is tied to the new one by its product code and keeps its id, instead of staying
    /// behind with its last status while the release is inserted beside it as a second record.
    /// </summary>
    [Fact]
    public async Task RunAsync_ARosterThatReKeysARelease_KeepsOneRecordForIt()
    {
        string unsized = GwRosterFixture.CitadelRoster.Replace("releaseKey: gw:27-08/technical/24ml", "releaseKey: gw:27-08/technical");
        Assert.NotEqual(GwRosterFixture.CitadelRoster, unsized);
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            await WriteRoster(layout, "citadel-colour", unsized);
            Assert.Equal(0, (await Run(layout.Args())).Exit);
            Assert.Equal("citadel-colour/lahmian-medium", ByRelease(await Archive(layout, "citadel-colour"), "gw:27-08/technical").Id);

            await WriteRoster(layout, "citadel-colour", GwRosterFixture.CitadelRoster);
            (int exit, string stdout, string stderr) = await Run(layout.Args());

            Assert.True(exit == 0, stderr);
            Assert.Contains("citadel-colour: 'Lahmian Medium' [Technical] (citadel-colour/lahmian-medium) re-keyed from 'gw:27-08/technical', "
                + "which the roster no longer carries, to 'gw:27-08/technical/24ml' (2)", stdout);
            BrandArchive citadel = await Archive(layout, "citadel-colour");
            PaintRecord lahmian = Assert.Single(citadel.Paints, p => p.Name == "Lahmian Medium");
            Assert.Equal(("citadel-colour/lahmian-medium", "gw:27-08/technical/24ml"), (lahmian.Id, lahmian.ReleaseKey));
            Assert.Equal(8, citadel.Paints.Count);
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }

    /// <summary>
    /// A release folded into another: the 24 ml Nuln Oil's code and barcode become a SKU of the
    /// 18 ml release. Nothing can tie the record holding the old key to a release, so the run is
    /// refused, naming the record, the key and the 18 ml record its evidence fits, and writes
    /// nothing; once overrides.yaml retracts
    /// the record (by its release identity), its barcode lives on in the release it was folded
    /// into and its id is retired.
    /// </summary>
    [Fact]
    public async Task RunAsync_ARosterThatFoldsAReleaseIntoAnother_IsRefused_UntilTheRecordIsRetracted()
    {
        string folded = GwRosterFixture.CitadelRoster.Replace(
            "  ean: '5011921400029'\n  skus:\n  - {code: '99189953012', ean: '5011921400029', introduced: '2022-06-11', withdrawn: '2026-03-06'}\n"
                + "  supersedes:\n  - {brandSlug: citadel-colour, releaseKey: gw:24-12/shade/24ml, reason: resize}\n",
            "  ean: '5011921400029'\n  additionalEans: ['5011921400012']\n  skus:\n"
                + "  - {code: '99189953012', ean: '5011921400029', introduced: '2022-06-11', withdrawn: '2026-03-06'}\n"
                + "  - {code: '99189953112', ean: '5011921400012', withdrawn: '2022-06-11'}\n");
        int start = folded.IndexOf("- releaseKey: gw:24-12/shade/24ml\n", StringComparison.Ordinal);
        int end = folded.IndexOf("- releaseKey: gw:27-08/technical/24ml\n", StringComparison.Ordinal);
        folded = folded[..start] + folded[end..];
        Assert.DoesNotContain("gw:24-12/shade/24ml", folded);
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            Assert.Equal(0, (await Run(layout.Args())).Exit);
            string citadelYaml = await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), Ct);
            string nuln18Id = ByRelease(await Archive(layout, "citadel-colour"), "gw:24-12/shade/18ml").Id!;
            await WriteRoster(layout, "citadel-colour", folded);

            (int exit, _, string stderr) = await Run(layout.Args());

            Assert.Equal(1, exit);
            Assert.Contains("citadel-colour: 'Nuln Oil' [Shade] (citadel-colour/nuln-oil) holds release 'gw:24-12/shade/24ml', which the roster "
                + "no longer carries, and no barcode, code or name ties it to a release no other record holds (its barcode, code or name fits "
                + $"'gw:24-12/shade/18ml', which 'Nuln Oil' [Shade] ({nuln18Id}) holds); re-key it with overrides.yaml `adopt:` (by its id), "
                + "retract it (`retract:` 'release:gw:24-12/shade/24ml') if its release was folded into another, or correct the evidence", stderr);
            Assert.Equal(citadelYaml, await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), Ct));

            await File.WriteAllTextAsync(layout.OverridesPath,
                GwRosterFixture.Overrides + "\nretract:\n  citadel-colour:\n  - 'release:gw:24-12/shade/24ml'\n", Ct);
            (exit, _, stderr) = await Run(layout.Args());

            Assert.True(exit == 0, stderr);
            BrandArchive citadel = await Archive(layout, "citadel-colour");
            Assert.DoesNotContain(citadel.Paints, p => p.Id == "citadel-colour/nuln-oil");
            Assert.Contains("citadel-colour/nuln-oil", citadel.RetiredIds!);
            PaintRecord nuln18 = ByRelease(citadel, "gw:24-12/shade/18ml");
            Assert.Equal(["5011921400012"], nuln18.AdditionalEans);
            Assert.Null(nuln18.Supersedes);
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }

    /// <summary>
    /// An `adopt:` entry names its record by the name and set it had when the entry was written.
    /// Adoption then gives the record its release's set (Layer, out of "Layer (discontinued)") and
    /// GW's storefront spelling; the entry has done its work, and every later run says so instead
    /// of failing on an entry that "names no archived record".
    /// </summary>
    [Fact]
    public async Task RunAsync_AnAdoptEntryStaysDone_AfterAdoptionMovedTheRecordsSet()
    {
        string discontinuedSet = GwRosterFixture.CitadelArchive.Replace("  details:\n    set: Layer\n", "  details:\n    set: Layer (discontinued)\n");
        Assert.NotEqual(GwRosterFixture.CitadelArchive, discontinuedSet);
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            await File.WriteAllTextAsync(layout.BrandFile("citadel-colour"), discontinuedSet, Ct);
            await File.WriteAllTextAsync(layout.OverridesPath, GwRosterFixture.Overrides.Replace(
                "\"Troll Slayer Orange|Layer\":", "\"Troll Slayer Orange|Layer (discontinued)\":"), Ct);
            (int exit, string stdout, string stderr) = await Run(layout.Args());
            Assert.True(exit == 0, stderr);
            Assert.Contains("adopt: 1)", stdout);
            PaintRecord trollslayer = ByRelease(await Archive(layout, "citadel-colour"), "gw:22-04/layer/12ml");
            Assert.Equal(("Trollslayer Orange", "Layer", "citadel-colour/troll-slayer-orange"), (trollslayer.Name, trollslayer.Details.Set, trollslayer.Id));
            string citadelYaml = await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), Ct);

            (exit, _, stderr) = await Run(layout.Args());

            Assert.True(exit == 0, stderr);
            Assert.Equal(citadelYaml, await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), Ct));
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }

    /// <summary>
    /// Records no release covers. The roster carries storefront evidence, and lists them under no
    /// release, so a current one becomes suspected-discontinued (absent from GW's storefront); a
    /// discontinued one, and one whose status overrides.yaml states, keep theirs. Their overrides
    /// name them by any name they have had, and count as keys that named a record. Every run reports
    /// them, and lists them with --verbose; the second run changes nothing.
    /// </summary>
    [Fact]
    public async Task RunAsync_RecordsNoReleaseCovers_TakeTheStorefrontsSilence_AndAreReported()
    {
        string glazes = GwRosterFixture.CitadelArchive + """
            - name: Guilliman Blue
              id: citadel-colour/guilliman-blue
              category: paint
              status: current
              availability: unknown
              role: colour
              firstSeen: '2026-07-10'
              details:
                set: Glaze
                r: 20
                g: 60
                b: 160
                hex: '#143CA0'
            - name: Waywatcher Green
              id: citadel-colour/waywatcher-green
              category: paint
              status: current
              availability: unknown
              role: colour
              firstSeen: '2026-07-10'
              formerNames:
              - Waywatcher Glaze
              details:
                set: Glaze
                r: 60
                g: 160
                b: 40
                hex: '#3CA028'

            """;
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            await File.WriteAllTextAsync(layout.BrandFile("citadel-colour"), glazes, Ct);
            await File.WriteAllTextAsync(layout.OverridesPath,
                GwRosterFixture.Overrides + "\n  \"Guilliman Blue|Glaze\":\n    isDiscontinued: false\n"
                + "  \"Waywatcher Glaze|Glaze\":\n    volumeMl: 12\n", Ct);

            (int exit, string stdout, string stderr) = await Run(layout.Args());

            Assert.True(exit == 0, stderr);
            BrandArchive citadel = await Archive(layout, "citadel-colour");
            PaintRecord waywatcher = citadel.Paints.Single(p => p.Id == "citadel-colour/waywatcher-green");
            Assert.Equal(("suspected-discontinued", "absent-from-gw-storefront", null, "unknown"),
                (waywatcher.Status, waywatcher.StatusBasis, waywatcher.StatusDate, waywatcher.Availability));
            Assert.Equal(12, waywatcher.Details.VolumeMl);
            Assert.DoesNotContain("key 'Waywatcher Glaze|Glaze' names no record", stdout);
            Assert.DoesNotContain("key 'Guilliman Blue|Glaze' names no record", stdout);
            PaintRecord guilliman = citadel.Paints.Single(p => p.Id == "citadel-colour/guilliman-blue");
            Assert.Equal(("current", null), (guilliman.Status, guilliman.StatusBasis));
            Assert.Equal(("discontinued", null), (citadel.Paints.Single(p => p.Id == "citadel-colour/old-foundation").Status,
                citadel.Paints.Single(p => p.Id == "citadel-colour/old-foundation").StatusBasis));
            Assert.Contains("citadel-colour: 'Waywatcher Green' [Glaze] (citadel-colour/waywatcher-green) is covered by no roster release and "
                + "listed by none of the storefront evidence the roster carries: current -> suspected-discontinued (absent-from-gw-storefront)", stdout);
            Assert.Contains("citadel-colour: 3 record(s) are covered by no roster release, so GW evidence states none of their statuses "
                + "(current: 1, discontinued: 1, suspected-discontinued, absent-from-gw-storefront: 1); --verbose lists them", stdout);
            string citadelYaml = await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), Ct);

            (exit, stdout, stderr) = await Run(layout.Args("--verbose"));

            Assert.True(exit == 0, stderr);
            Assert.Equal(citadelYaml, await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), Ct));
            Assert.DoesNotContain("is covered by no roster release and listed by", stdout);
            Assert.Contains("    citadel-colour/waywatcher-green 'Waywatcher Green' [Glaze] suspected-discontinued", stdout);
            Assert.Contains("    citadel-colour/old-foundation 'Old Foundation' [Foundation (discontinued)] discontinued", stdout);
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }

    /// <summary>
    /// A field override written for the archived spelling keeps applying once GW's storefront
    /// spelling replaces it (the old one kept as a former name), on the first run and every run
    /// after; a key that names no record of the brand is reported, because it applies to nothing.
    /// </summary>
    [Fact]
    public async Task RunAsync_AnOverrideKeyedByTheArchivedName_KeepsApplying_AndADeadKeyIsReported()
    {
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            await File.WriteAllTextAsync(layout.OverridesPath, GwRosterFixture.Overrides
                + "\n  \"Troll Slayer Orange|Layer\":\n    hex: '#F06415'\n  \"Nonexistent Paint|Base\":\n    volumeMl: 12\n", Ct);

            (int exit, string stdout, string stderr) = await Run(layout.Args());

            Assert.True(exit == 0, stderr);
            PaintRecord trollslayer = ByRelease(await Archive(layout, "citadel-colour"), "gw:22-04/layer/12ml");
            Assert.Equal(("Trollslayer Orange", "#F06415", "override"), (trollslayer.Name, trollslayer.Details.Hex, trollslayer.Details.HexBasis));
            Assert.Contains("citadel-colour: overrides.yaml key 'Nonexistent Paint|Base' names no record of the brand, by its name or a name "
                + "it has had, so it applies to nothing", stdout);
            Assert.DoesNotContain("key 'Troll Slayer Orange|Layer' names no record", stdout);
            Assert.DoesNotContain("key 'Mephiston Red|Base' names no record", stdout);
            string citadelYaml = await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), Ct);

            (exit, _, stderr) = await Run(layout.Args());

            Assert.True(exit == 0, stderr);
            Assert.Equal(citadelYaml, await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), Ct));
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }

    /// <summary>Two keys naming one roster record (its GW spelling and its archived one) are a mistake in the file: the run is refused.</summary>
    [Fact]
    public async Task RunAsync_TwoOverrideKeysNamingOneRosterRecord_AreRefused()
    {
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            await File.WriteAllTextAsync(layout.OverridesPath, GwRosterFixture.Overrides
                + "\n  \"Troll Slayer Orange|Layer\":\n    hex: '#F06415'\n  \"Trollslayer Orange|Layer\":\n    hex: '#F06416'\n", Ct);

            (int exit, _, string stderr) = await Run(layout.Args());

            Assert.Equal(1, exit);
            Assert.Contains("citadel-colour: overrides.yaml names 'Trollslayer Orange' [Layer] (gw:22-04/layer/12ml) by 2 keys "
                + "('Trollslayer Orange|Layer', 'Troll Slayer Orange|Layer'); keep one", stderr);
            Assert.Equal(GwRosterFixture.CitadelArchive, await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), Ct));
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }

    /// <summary>
    /// A roster that stops listing a record's primary barcode, with no other release taking it,
    /// would drop a published barcode from the archive: MergeRelease takes the roster's barcodes
    /// (they may shrink), and barcode conservation refuses the run.
    /// </summary>
    [Fact]
    public async Task RunAsync_ARosterThatDropsAPrimaryBarcode_IsRefused()
    {
        string withoutEan = GwRosterFixture.CitadelRoster
            .Replace("  productCode: '99189950025'\n  ean: '5011921026814'\n", "  productCode: '99189950025'\n")
            .Replace("{code: '99189950025', ean: '5011921026814', ", "{code: '99189950025', ");
        Assert.DoesNotContain("5011921026814", withoutEan);
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            Assert.Equal(0, (await Run(layout.Args())).Exit);
            string citadelYaml = await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), Ct);
            await WriteRoster(layout, "citadel-colour", withoutEan);

            (int exit, _, string stderr) = await Run(layout.Args());

            Assert.Equal(1, exit);
            Assert.Contains("citadel-colour: barcode 5011921026814, held by 'Abaddon Black' [Base] (citadel-colour/abaddon-black) when the run "
                + "loaded it, is held by no record after it", stderr);
            Assert.Equal(citadelYaml, await File.ReadAllTextAsync(layout.BrandFile("citadel-colour"), Ct));
        }
        finally
        {
            Directory.Delete(layout.Root, recursive: true);
        }
    }

    /// <summary>
    /// A --brand run of Citadel Colour whose record loses a barcode that the Warhammer Colour file
    /// (read, not written, by this run) holds: the barcode moved, it did not leave the archive, so
    /// the run goes on and leaves the Warhammer file as it was.
    /// </summary>
    [Fact]
    public async Task RunAsync_ABrandFilteredRun_CountsTheBarcodesItsReadOnlyBrandsHold()
    {
        GwRosterFixture.Layout layout = GwRosterFixture.Create(VallejoSample);
        try
        {
            Assert.Equal(0, (await Run(layout.Args())).Exit);
            BrandArchive citadel = await Archive(layout, "citadel-colour");
            int black = citadel.Paints.FindIndex(p => p.Id == "citadel-colour/abaddon-black");
            citadel.Paints[black] = citadel.Paints[black] with { AdditionalEans = ["5011921100011"] };
            await BrandArchiveWriter.WriteAsync(citadel, layout.Output, Ct);
            string warhammerYaml = await File.ReadAllTextAsync(layout.BrandFile("warhammer-colour"), Ct);

            (int exit, _, string stderr) = await Run(layout.Args("--brand", "Citadel Colour"));

            Assert.True(exit == 0, stderr);
            Assert.Null(ByRelease(await Archive(layout, "citadel-colour"), "gw:21-25/base/12ml").AdditionalEans);
            Assert.Equal("5011921100011", ByRelease(await Archive(layout, "warhammer-colour"), "gw:21-25/base/12ml").Ean);
            Assert.Equal(warhammerYaml, await File.ReadAllTextAsync(layout.BrandFile("warhammer-colour"), Ct));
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
