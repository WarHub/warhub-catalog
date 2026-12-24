using WarHub.PaintCatalog.Tool;
using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Output;

namespace WarHub.PaintCatalog.Tool.Tests.Integration;

/// <summary>
/// Drives the real CLI entrypoint (<see cref="PaintCatalogApp.RunAsync"/>) end to end against a
/// temp fixture: parse -> enrich -> finalize (reconcile + ledger) -> write. This is the only test
/// that exercises the two-phase accumulation + finalization path the way the real CLI does; all
/// other tests exercise the pipeline stages individually.
/// </summary>
public class CliEndToEndTests
{
    // Same minimal shape SampleModeTests relies on: a "# Vallejo" heading + the pipe-table
    // MarkdownPaintParser expects. "Vallejo.md" is a filename BrandRegistry.IsMiniatureBrand
    // recognizes and BrandRegistry.GetByFileName maps to the "vallejo" slug.
    private const string VallejoSample = """
        # Vallejo

        |Name|Code|Set|R|G|B|Hex|
        |---|---|---|---|---|---|---|
        |Black|70.950|Model Color|0|0|0|![#000000](https://placehold.co/15x15/000000/000000.png) `#000000`|
        |Flat Red|70.957|Model Color|180|30|20|![#B41E14](https://placehold.co/15x15/B41E14/B41E14.png) `#B41E14`|
        |Sand Yellow|70.916|Model Color|171|148|93|![#AB945D](https://placehold.co/15x15/AB945D/AB945D.png) `#AB945D`|
        """;

    /// <summary>
    /// The volume precedence chain, asserted through the REAL CLI rather than against the enrichers
    /// in isolation -- because the precedence is not a rule any one enricher states, it is the order
    /// PaintCatalogApp calls them in. A reordering that broke it would leave every unit test green.
    ///
    /// An Arcturus brand takes the hardcoded table, and a hand override beats it:
    /// Black: table 18 -> 18; Flat Red: table 18 -> override 44 -> 44.
    /// A roster brand takes the pot size GW states, never the table (spec #252 section 3), and a
    /// hand override still beats it:
    /// Blood For The Blood God: table 24, roster 12 -> 12; Typhus Corrosion: roster 12 -> override 13 -> 13;
    /// a release whose roster states no size has none, whatever the table says.
    /// </summary>
    [Fact]
    public async Task RunAsync_VolumePrecedence_TableOrRosterThenOverride()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-vol-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string rosterDir = Path.Combine(root, "rosters");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(rosterDir);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(rosterDir, "warhammer-colour.yaml"), """
                brand: Warhammer Colour
                brandSlug: warhammer-colour
                releases:
                - releaseKey: gw:27-05/technical/12ml
                  name: Blood For The Blood God
                  nameSource: storefront
                  set: Technical
                  volumeMl: 12
                  status: current
                  statusBasis: gw-storefront
                - releaseKey: gw:27-10/technical/12ml
                  name: Typhus Corrosion
                  nameSource: storefront
                  set: Technical
                  volumeMl: 12
                  status: current
                  statusBasis: gw-storefront
                - releaseKey: gw:27-99/technical
                  name: Unsized Technical
                  nameSource: trade
                  set: Technical
                  status: upcoming
                  statusBasis: gw-code-map
                """, TestContext.Current.CancellationToken);

            string overridesPath = Path.Combine(root, "overrides.yaml");
            await File.WriteAllTextAsync(overridesPath, """
                vallejo:
                  "Flat Red|Model Color":
                    volumeMl: 44
                warhammer-colour:
                  "Typhus Corrosion|Technical":
                    volumeMl: 13
                """, TestContext.Current.CancellationToken);

            int exit = await PaintCatalogApp.RunAsync([
                "--source", srcDir, "--output", outDir, "--rosters", rosterDir, "--overrides", overridesPath]);

            Assert.Equal(0, exit);

            string vallejo = await File.ReadAllTextAsync(Path.Combine(outDir, "brands", "vallejo.yaml"), TestContext.Current.CancellationToken);
            Assert.Equal(18, VolumeOf(vallejo, "Black"));
            Assert.Equal(44, VolumeOf(vallejo, "Flat Red"));

            BrandArchive warhammer = await Archive(outDir, "warhammer-colour");
            Assert.Equal(12, warhammer.Paints.Single(p => p.Name == "Blood For The Blood God").Details.VolumeMl);
            Assert.Equal(13, warhammer.Paints.Single(p => p.Name == "Typhus Corrosion").Details.VolumeMl);
            PaintRecord unsized = warhammer.Paints.Single(p => p.Name == "Unsized Technical");
            Assert.Equal((null, "pot"), (unsized.Details.VolumeMl, unsized.Details.Container));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>The <c>details.volumeMl</c> of the named paint in a written brand archive.</summary>
    private static int VolumeOf(string brandYaml, string paintName)
    {
        string[] lines = brandYaml.Split('\n');
        int start = Array.FindIndex(lines, l => l.TrimEnd('\r').EndsWith($"name: {paintName}", StringComparison.Ordinal));
        Assert.True(start >= 0, $"No record named '{paintName}' in:\n{brandYaml}");
        for (int i = start + 1; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd('\r').Trim();
            if (line.StartsWith("- name:", StringComparison.Ordinal)) break; // next record
            if (line.StartsWith("volumeMl:", StringComparison.Ordinal))
                return int.Parse(line["volumeMl:".Length..].Trim());
        }
        Assert.Fail($"No volumeMl for '{paintName}' in:\n{brandYaml}");
        return -1;
    }

    [Fact]
    public async Task RunAsync_SourceToOutput_WritesArchivalBrandFileAndLedger()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-e2e-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        Directory.CreateDirectory(srcDir);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, TestContext.Current.CancellationToken);

            int exit = await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]);

            Assert.Equal(0, exit);

            string brandFile = Path.Combine(outDir, "brands", "vallejo.yaml");
            Assert.True(File.Exists(brandFile), $"Expected brand archive at {brandFile}");
            string brandYaml = await File.ReadAllTextAsync(brandFile, TestContext.Current.CancellationToken);
            Assert.Contains("category: paint", brandYaml);
            Assert.Contains("details:", brandYaml);
            Assert.Contains("name: Black", brandYaml);

            string ledgerFile = Path.Combine(outDir, "_liveness.yaml");
            Assert.True(File.Exists(ledgerFile), $"Expected liveness ledger at {ledgerFile}");
            string ledgerYaml = await File.ReadAllTextAsync(ledgerFile, TestContext.Current.CancellationToken);
            Assert.Contains("vallejo/", ledgerYaml);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// A brand upstream does not list is built from its harvest alone, through the same chain. An
    /// archived paint gains the code and barcode the maker states and keeps the colour it does not,
    /// also when the maker spells its name another way and an alias says so.
    /// </summary>
    [Fact]
    public async Task RunAsync_ABrandUpstreamDoesNotList_IsBuiltFromItsHarvest()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-harvest-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string harvestDir = Path.Combine(root, "harvest");
        string brandFile = Path.Combine(outDir, "brands", "two-thin-coats.yaml");
        string overridesFile = Path.Combine(root, "overrides.yaml");
        foreach (string dir in new[] { srcDir, harvestDir, Path.GetDirectoryName(brandFile)! })
            Directory.CreateDirectory(dir);

        try
        {
            CancellationToken token = TestContext.Current.CancellationToken;
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, token);
            await File.WriteAllTextAsync(brandFile, """
                brand: Two Thin Coats
                brandSlug: two-thin-coats
                source: Somewhere else
                license: Scraped
                paints:
                - name: Abyss Blue
                  id: two-thin-coats/abyss-blue
                  category: paint
                  status: current
                  availability: unknown
                  role: colour
                  firstSeen: '2026-07-23'
                  details: {set: Acrylic, r: 52, g: 76, b: 104, hex: '#344C68', type: Standard, finish: Matte}
                - name: Flash Wash
                  id: two-thin-coats/flash-wash
                  category: paint
                  status: current
                  availability: unknown
                  role: colour
                  firstSeen: '2026-07-23'
                  details: {set: Acrylic, r: 145, g: 111, b: 89, hex: '#916F59', type: Wash, finish: Matte}
                """, token);
            await File.WriteAllTextAsync(Path.Combine(harvestDir, "two-thin-coats.yaml"), """
                two-thin-coats:
                  additions:
                  - {name: Abyss Blue, set: Acrylic, productCode: '10001', ean: '5060951920005', source: mfr-x}
                  - {name: Flesh Wash, set: Acrylic, productCode: '10057', type: Wash, source: mfr-x}
                  - {name: Blood Red Sky, set: Dark Arts, source: mfr-x}
                """, token);
            await File.WriteAllTextAsync(overridesFile, """
                aliases:
                  two-thin-coats:
                    'Acrylic|Flesh Wash|10057|#916F59': Acrylic|Flash Wash||#916F59
                """, token);

            string[] args = ["--source", srcDir, "--output", outDir, "--harvest", harvestDir, "--overrides", overridesFile];
            Assert.Equal(0, await PaintCatalogApp.RunAsync(args));
            string yaml = await File.ReadAllTextAsync(brandFile, token);
            Assert.Contains($"source: {PaintCatalogApp.HarvestSource}", yaml);
            Assert.Equal(("two-thin-coats/abyss-blue", "10001", "5060951920005"),
                (FieldOf(yaml, "Abyss Blue", "id"), FieldOf(yaml, "Abyss Blue", "productCode"), FieldOf(yaml, "Abyss Blue", "ean")));
            Assert.Contains("hex: '#344C68'", yaml);
            Assert.Equal(("two-thin-coats/flash-wash", "10057"), (FieldOf(yaml, "Flesh Wash", "id"), FieldOf(yaml, "Flesh Wash", "productCode")));
            Assert.Contains("hex: '#916F59'", yaml);
            Assert.DoesNotContain("name: Flash Wash", yaml);
            Assert.Equal("two-thin-coats/blood-red-sky", FieldOf(yaml, "Blood Red Sky", "id"));

            // The next run finds the paints it wrote.
            Assert.Equal(0, await PaintCatalogApp.RunAsync(args));
            Assert.Equal(yaml, await File.ReadAllTextAsync(brandFile, token));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// A harvest that finds a paint nowhere at its maker's decides its status, though upstream goes on
    /// listing it. The suspicion ends with the first run whose harvest no longer states it.
    /// </summary>
    [Fact]
    public async Task RunAsync_AHarvestsSuspicion_HoldsWhileItIsStated()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-suspected-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string harvestDir = Path.Combine(root, "harvest");
        string harvestFile = Path.Combine(harvestDir, "vallejo.yaml");
        foreach (string dir in new[] { srcDir, harvestDir })
            Directory.CreateDirectory(dir);

        try
        {
            CancellationToken token = TestContext.Current.CancellationToken;
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, token);
            string[] args = ["--source", srcDir, "--output", outDir, "--harvest", harvestDir];
            async Task<(string?, string?)> RunAsync(string harvest)
            {
                await File.WriteAllTextAsync(harvestFile, harvest, token);
                Assert.Equal(0, await PaintCatalogApp.RunAsync(args));
                string yaml = await File.ReadAllTextAsync(Path.Combine(outDir, "brands", "vallejo.yaml"), token);
                return (FieldOf(yaml, "Flat Red", "status"), FieldOf(yaml, "Flat Red", "availability"));
            }

            const string Stated = """
                vallejo:
                  enrich:
                    Flat Red|Model Color: {status: suspected-discontinued, source: mfr-x}
                """;
            Assert.Equal(("current", "unknown"), await RunAsync("vallejo: {}"));
            Assert.Equal(("suspected-discontinued", "unknown"), await RunAsync(Stated));
            Assert.Equal(("suspected-discontinued", "unknown"), await RunAsync(Stated));
            Assert.Equal(("current", "unknown"), await RunAsync("vallejo: {}"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The ledger is per-run operational state and warhub-catalog commits it OUTSIDE data/paints/,
    /// because catalog-publish.yml triggers on that tree and the ledger churns ~8.4k lines a week
    /// with no catalog change behind it. --liveness is what makes that possible, so it is asserted
    /// here on both halves: the ledger appears where the flag points, and NOT at the default
    /// sidecar path -- a silently-ignored flag would still leave a passing "it exists" check on
    /// the default location.
    /// </summary>
    [Fact]
    public async Task RunAsync_LivenessOption_WritesLedgerOutsideTheOutputDirectory()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-liveness-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string ledgerFile = Path.Combine(root, "state", "paint-liveness.yaml");
        Directory.CreateDirectory(srcDir);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, TestContext.Current.CancellationToken);

            int exit = await PaintCatalogApp.RunAsync(
                ["--source", srcDir, "--output", outDir, "--liveness", ledgerFile]);

            Assert.Equal(0, exit);
            Assert.True(File.Exists(Path.Combine(outDir, "brands", "vallejo.yaml")));

            // Written where the flag points, directory and all -- the committed layout relies on
            // that for a fresh checkout, and for any run whose state/ dir does not exist yet.
            Assert.True(File.Exists(ledgerFile), $"Expected liveness ledger at {ledgerFile}");
            Assert.Contains("vallejo/", await File.ReadAllTextAsync(ledgerFile, TestContext.Current.CancellationToken));

            // ...and NOT at the default, which in this repository is the path under the trigger.
            Assert.False(
                File.Exists(Path.Combine(outDir, "_liveness.yaml")),
                "--liveness was ignored: the ledger was still written beside --output.");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    // The three colours plus one varnish, which the RoleClassifier files as `varnish` from the
    // name alone -- and which therefore needs `colourless: true` before the archive may be written.
    private const string VallejoWithVarnish = VallejoSample + """

        |Gloss Varnish|70.510|Auxiliaries|255|255|255|![#FFFFFF](https://placehold.co/15x15/FFFFFF/FFFFFF.png) `#FFFFFF`|
        """;

    /// <summary>
    /// The role invariant, both directions, through the real CLI: a varnish without the flag, and
    /// a flagged colour. The run must FAIL and must write NOTHING -- not the brand file, not the
    /// manifest, not the ledger -- because the archive is the only place the two facts meet, and
    /// a half-written one is worse than a refusal.
    /// </summary>
    [Fact]
    public async Task RunAsync_RoleInvariant_FailsTheRunAndWritesNothing()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-role-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        Directory.CreateDirectory(srcDir);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoWithVarnish, TestContext.Current.CancellationToken);

            // Forward direction: `Gloss Varnish` classifies as varnish and carries no flag.
            int exit = await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]);
            Assert.Equal(1, exit);
            Assert.False(File.Exists(Path.Combine(outDir, "brands", "vallejo.yaml")), "the brand file was written despite the violation");
            Assert.False(File.Exists(Path.Combine(outDir, "manifest.yaml")), "the manifest was written despite the violation");
            Assert.False(File.Exists(Path.Combine(outDir, "_liveness.yaml")), "the ledger was written despite the violation");

            // Reverse direction: the varnish is flagged now, but so is a colour.
            string overridesPath = Path.Combine(root, "overrides.yaml");
            await File.WriteAllTextAsync(overridesPath, """
                vallejo:
                  "Gloss Varnish|Auxiliaries":
                    colourless: true
                  "Flat Red|Model Color":
                    colourless: true
                """, TestContext.Current.CancellationToken);
            exit = await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir, "--overrides", overridesPath]);
            Assert.Equal(1, exit);
            Assert.False(File.Exists(Path.Combine(outDir, "brands", "vallejo.yaml")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The same fixture with the flag declared: the run passes, and every record carries a role
    /// beside its flag, in the archive's key order.
    /// </summary>
    [Fact]
    public async Task RunAsync_StampsARoleOnEveryRecord()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-role-ok-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        Directory.CreateDirectory(srcDir);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoWithVarnish, TestContext.Current.CancellationToken);
            string overridesPath = Path.Combine(root, "overrides.yaml");
            await File.WriteAllTextAsync(overridesPath, """
                vallejo:
                  "Gloss Varnish|Auxiliaries":
                    colourless: true
                  "Sand Yellow|Model Color":
                    role: pigment
                """, TestContext.Current.CancellationToken);

            int exit = await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir, "--overrides", overridesPath]);

            Assert.Equal(0, exit);
            string brandYaml = await File.ReadAllTextAsync(Path.Combine(outDir, "brands", "vallejo.yaml"), TestContext.Current.CancellationToken);
            Assert.Equal("colour", FieldOf(brandYaml, "Black", "role"));
            Assert.Equal("colour", FieldOf(brandYaml, "Flat Red", "role"));
            Assert.Equal("pigment", FieldOf(brandYaml, "Sand Yellow", "role"));   // the override outranks the classifier
            Assert.Equal("varnish", FieldOf(brandYaml, "Gloss Varnish", "role"));
            Assert.Equal("true", FieldOf(brandYaml, "Gloss Varnish", "colourless"));
            Assert.Contains("  colourless: true\n  role: varnish\n", brandYaml.Replace("\r\n", "\n"));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    // An archive file for a brand the run's --source does not contain, in the shape the tool
    // writes, with no `role` keys: what every committed brand file looked like before the facet.
    private static string TamiyaArchive(bool clearIsFlagged) => $"""
        brand: Tamiya
        brandSlug: tamiya
        source: Arcturus5404/miniature-paints
        license: MIT
        paints:
        - name: Clear
          category: paint
          status: current
          availability: unknown
        {(clearIsFlagged ? "  colourless: true\n" : "")}  firstSeen: '2026-07-10'
          productCode: X-22
          details:
            set: Acrylics Mini Gloss
            r: 0
            g: 0
            b: 0
            hex: '{(clearIsFlagged ? "" : "#FFFFFF")}'
            volumeMl: 10
            container: jar
            type: Standard
            finish: Gloss
        - name: Flat red
          category: paint
          status: current
          availability: unknown
          firstSeen: '2026-07-10'
          productCode: XF-7
          details:
            set: Acrylics Mini Flat
            r: 180
            g: 30
            b: 20
            hex: '#B41E14'
            volumeMl: 10
            container: jar
            type: Standard
            finish: Matte

        """;

    /// <summary>
    /// The facet is a property of the ARCHIVE, not of which sources ran: a brand file the run did
    /// not produce (one built from its maker's list, on a run without --harvest) is backfilled
    /// and held to the same invariant. Here the source has only Vallejo; the pre-existing Tamiya
    /// file gains its roles, and a violation inside it stops the whole run.
    /// </summary>
    [Fact]
    public async Task RunAsync_ArchiveOnlyBrands_AreBackfilledAndHeldToTheInvariant()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-role-archive-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string tamiyaFile = Path.Combine(outDir, "brands", "tamiya.yaml");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(Path.Combine(outDir, "brands"));

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, TestContext.Current.CancellationToken);

            // The archived `Clear` is a varnish by name and carries no flag: the run must refuse,
            // and refuse for BOTH brands -- Vallejo's clean file must not be written either.
            await File.WriteAllTextAsync(tamiyaFile, TamiyaArchive(clearIsFlagged: false), TestContext.Current.CancellationToken);
            int exit = await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]);
            Assert.Equal(1, exit);
            Assert.False(File.Exists(Path.Combine(outDir, "brands", "vallejo.yaml")));
            Assert.DoesNotContain("role:", await File.ReadAllTextAsync(tamiyaFile, TestContext.Current.CancellationToken));

            // Flagged, the run passes and the archive-only file is stamped in place.
            await File.WriteAllTextAsync(tamiyaFile, TamiyaArchive(clearIsFlagged: true), TestContext.Current.CancellationToken);
            exit = await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]);
            Assert.Equal(0, exit);
            string tamiyaYaml = await File.ReadAllTextAsync(tamiyaFile, TestContext.Current.CancellationToken);
            Assert.Equal("varnish", FieldOf(tamiyaYaml, "Clear", "role"));
            Assert.Equal("colour", FieldOf(tamiyaYaml, "Flat red", "role"));
            Assert.Equal("X-22", FieldOf(tamiyaYaml, "Clear", "productCode"));   // nothing else touched
            Assert.True(File.Exists(Path.Combine(outDir, "brands", "vallejo.yaml")));

            // A second run finds nothing to backfill and leaves the file byte-identical.
            exit = await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]);
            Assert.Equal(0, exit);
            Assert.Equal(tamiyaYaml, await File.ReadAllTextAsync(tamiyaFile, TestContext.Current.CancellationToken));

            // ...but a --brand run never touches a brand it was not asked for.
            await File.WriteAllTextAsync(tamiyaFile, TamiyaArchive(clearIsFlagged: false), TestContext.Current.CancellationToken);
            exit = await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir, "--brand", "Vallejo"]);
            Assert.Equal(0, exit);
            Assert.DoesNotContain("role:", await File.ReadAllTextAsync(tamiyaFile, TestContext.Current.CancellationToken));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The invariant's advice -- declare the flag in overrides.yaml -- has to work for the
    /// records it is most likely to name: those no source asserts. An archive-only brand's
    /// `colourless:` and `role:` overrides land, the flag clears the stand-in hex in place, and
    /// the archived history (firstSeen, code) survives the round trip.
    /// </summary>
    [Fact]
    public async Task RunAsync_ArchiveOnlyBrands_TakeTheirOverrides()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-role-archive-ovr-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string tamiyaFile = Path.Combine(outDir, "brands", "tamiya.yaml");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(Path.Combine(outDir, "brands"));

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(tamiyaFile, TamiyaArchive(clearIsFlagged: false), TestContext.Current.CancellationToken);
            string overridesPath = Path.Combine(root, "overrides.yaml");
            await File.WriteAllTextAsync(overridesPath, """
                tamiya:
                  "Clear|Acrylics Mini Gloss":
                    colourless: true
                  "Flat red|Acrylics Mini Flat":
                    role: primer
                """, TestContext.Current.CancellationToken);

            int exit = await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir, "--overrides", overridesPath]);

            Assert.Equal(0, exit);
            string tamiyaYaml = await File.ReadAllTextAsync(tamiyaFile, TestContext.Current.CancellationToken);
            Assert.Equal("true", FieldOf(tamiyaYaml, "Clear", "colourless"));
            Assert.Equal("varnish", FieldOf(tamiyaYaml, "Clear", "role"));
            Assert.Equal("", FieldOf(tamiyaYaml, "Clear", "hex"));            // the stand-in cleared in place
            Assert.Equal("2026-07-10", FieldOf(tamiyaYaml, "Clear", "firstSeen"));
            Assert.Equal("X-22", FieldOf(tamiyaYaml, "Clear", "productCode"));
            Assert.Equal("primer", FieldOf(tamiyaYaml, "Flat red", "role"));  // the override outranks the classifier
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The same reach inside a PRODUCED brand: a pot the source stopped listing is carried forward
    /// by the reconciler without ever meeting the fresh-path override pass, so its overrides must
    /// land on the archived side. Run 1 archives the varnish; run 2's source no longer lists it,
    /// and the override written between the runs still reaches it, history intact.
    /// </summary>
    [Fact]
    public async Task RunAsync_ARecordTheSourceStoppedListing_StillTakesItsOverrides()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-role-unseen-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string overridesPath = Path.Combine(root, "overrides.yaml");
        Directory.CreateDirectory(srcDir);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoWithVarnish, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(overridesPath, """
                vallejo:
                  "Gloss Varnish|Auxiliaries":
                    colourless: true
                """, TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir, "--overrides", overridesPath]));
            string brandFile = Path.Combine(outDir, "brands", "vallejo.yaml");
            string firstSeen = FieldOf(await File.ReadAllTextAsync(brandFile, TestContext.Current.CancellationToken), "Gloss Varnish", "firstSeen")!;

            // The source drops the varnish; the maintainer reclassifies it meanwhile.
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(overridesPath, """
                vallejo:
                  "Gloss Varnish|Auxiliaries":
                    colourless: true
                    role: cleaner
                """, TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir, "--overrides", overridesPath]));

            string brandYaml = await File.ReadAllTextAsync(brandFile, TestContext.Current.CancellationToken);
            Assert.Equal("cleaner", FieldOf(brandYaml, "Gloss Varnish", "role"));
            Assert.Equal("true", FieldOf(brandYaml, "Gloss Varnish", "colourless"));
            Assert.Equal(firstSeen, FieldOf(brandYaml, "Gloss Varnish", "firstSeen"));   // append-only: history kept
            Assert.Equal("colour", FieldOf(brandYaml, "Black", "role"));                   // the live records are untouched
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private const string VallejoWithGameColorBlack = VallejoSample + """

        |Black|72.051|Game Color|0|0|0|![#000000](https://placehold.co/15x15/000000/000000.png) `#000000`|
        """;

    private static async Task<BrandArchive> Archive(string outDir, string slug) =>
        (await BrandArchiveWriter.LoadArchiveAsync(
            Path.Combine(outDir, "brands", $"{slug}.yaml"), TestContext.Current.CancellationToken))!;

    /// <summary>
    /// Stored ids through the real CLI. Run 1 seeds one on every record -- the publisher's rule,
    /// so a uniquely named paint gets the bare id. Run 2's source adds a second "Black": the stored
    /// record keeps `vallejo/black` (recomputed ids would have re-qualified it so that nobody kept
    /// it) and only the newcomer is qualified. Run 3 changes nothing, byte for byte.
    /// </summary>
    [Fact]
    public async Task RunAsync_SeedsIds_KeepsThemAcrossRuns_AndQualifiesOnlyTheNewcomer()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-ids-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        Directory.CreateDirectory(srcDir);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]));
            Assert.Equal(
                ["vallejo/black", "vallejo/flat-red", "vallejo/sand-yellow"],
                (await Archive(outDir, "vallejo")).Paints.Select(p => p.Id!).Order(StringComparer.Ordinal));

            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoWithGameColorBlack, TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]));
            BrandArchive second = await Archive(outDir, "vallejo");
            Assert.Equal("vallejo/black", second.Paints.Single(p => p.Name == "Black" && p.Details.Set == "Model Color").Id);
            Assert.Equal("vallejo/black-game-color", second.Paints.Single(p => p.Name == "Black" && p.Details.Set == "Game Color").Id);
            Assert.Null(second.RetiredIds);

            string brandFile = Path.Combine(outDir, "brands", "vallejo.yaml");
            string before = await File.ReadAllTextAsync(brandFile, TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]));
            Assert.Equal(before, await File.ReadAllTextAsync(brandFile, TestContext.Current.CancellationToken));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// A PRODUCED brand's archive is seeded AS LOADED, before reconcile. The archive here has no
    /// `id` on any record: every archive had that shape before ids were stored, and a stale bot
    /// paint PR or a hand-added record brings it back. In the same run the source adds a second
    /// "Black". Seeded as loaded, the archived Model Color pot gets `vallejo/black`, the id the
    /// publisher has always published for it, and only the newcomer is qualified. Seeded after
    /// reconcile, the newcomer would already share the name, and the published bare id would be
    /// re-qualified to `vallejo/black-model-color` so that nobody kept it.
    /// </summary>
    [Fact]
    public async Task RunAsync_AnIdlessArchive_IsSeededAsLoaded_SoANewcomerCannotRequalifyAPublishedId()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-ids-seed-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string brandFile = Path.Combine(outDir, "brands", "vallejo.yaml");
        Directory.CreateDirectory(srcDir);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]));

            // The same archive as it was before ids were stored: every `id:` line removed.
            string[] lines = await File.ReadAllLinesAsync(brandFile, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(brandFile,
                string.Join('\n', lines.Where(l => !l.StartsWith("  id: ", StringComparison.Ordinal))) + "\n",
                TestContext.Current.CancellationToken);
            Assert.All((await Archive(outDir, "vallejo")).Paints, p => Assert.Null(p.Id));

            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoWithGameColorBlack, TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]));

            BrandArchive archive = await Archive(outDir, "vallejo");
            Assert.Equal("vallejo/black", archive.Paints.Single(p => p.Name == "Black" && p.Details.Set == "Model Color").Id);
            Assert.Equal("vallejo/black-game-color", archive.Paints.Single(p => p.Name == "Black" && p.Details.Set == "Game Color").Id);
            Assert.Equal("vallejo/flat-red", archive.Paints.Single(p => p.Name == "Flat Red").Id);
            Assert.Null(archive.RetiredIds);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// A retracted record takes its id into `retiredIds`, and a later paint of the same name --
    /// alone in its name group now, so the rule would hand it the bare id -- is qualified instead:
    /// a published id that 404s must never come back naming a different colour.
    /// </summary>
    [Fact]
    public async Task RunAsync_ARetractedRecord_RetiresItsId_AndNoNewcomerInheritsIt()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-ids-retire-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string overridesPath = Path.Combine(root, "overrides.yaml");
        Directory.CreateDirectory(srcDir);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]));
            Assert.Equal("vallejo/flat-red", (await Archive(outDir, "vallejo")).Paints.Single(p => p.Name == "Flat Red").Id);

            // The Model Color pot is retracted; the source now also lists a Game Color one.
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample + """

                |Flat Red|72.010|Game Color|180|30|20|![#B41E14](https://placehold.co/15x15/B41E14/B41E14.png) `#B41E14`|
                """, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(overridesPath, """
                retract:
                  vallejo:
                    - "model color|flat red|70.957|#b41e14"
                """, TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir, "--overrides", overridesPath]));

            BrandArchive archive = await Archive(outDir, "vallejo");
            Assert.Equal(["vallejo/flat-red"], archive.RetiredIds);
            Assert.Equal("vallejo/flat-red-game-color", archive.Paints.Single(p => p.Name == "Flat Red").Id);

            // Once the file says which paint the retired id was, that paint lists it, and a paint the
            // brand does not hold fails the run.
            string retraction = await File.ReadAllTextAsync(overridesPath, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(overridesPath, retraction + """

                formerIds:
                  vallejo:
                    vallejo/flat-red: vallejo/flat-red-game-color
                """, TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir, "--overrides", overridesPath]));
            archive = await Archive(outDir, "vallejo");
            Assert.Equal(["vallejo/flat-red"], archive.Paints.Single(p => p.Name == "Flat Red").FormerIds);

            await File.WriteAllTextAsync(overridesPath, retraction + """

                formerIds:
                  vallejo:
                    vallejo/flat-red: vallejo/no-such-paint
                """, TestContext.Current.CancellationToken);
            Assert.NotEqual(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir, "--overrides", overridesPath]));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The id invariant fails the run and writes nothing, exactly as the role invariant does --
    /// here through an archive-only brand whose file was edited by hand to give two records one
    /// id. Corrected, the same file passes, keeps both stored ids and is otherwise left alone.
    /// </summary>
    [Fact]
    public async Task RunAsync_IdInvariant_FailsTheRunAndWritesNothing()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-ids-invariant-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string tamiyaFile = Path.Combine(outDir, "brands", "tamiya.yaml");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(Path.Combine(outDir, "brands"));

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, TestContext.Current.CancellationToken);
            string withIds(string secondId) => TamiyaArchive(clearIsFlagged: true)
                .Replace("- name: Clear\n", "- name: Clear\n  id: tamiya/clear\n")
                .Replace("- name: Flat red\n", $"- name: Flat red\n  id: {secondId}\n");

            string broken = withIds("tamiya/clear");
            await File.WriteAllTextAsync(tamiyaFile, broken, TestContext.Current.CancellationToken);
            Assert.Equal(1, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]));
            Assert.False(File.Exists(Path.Combine(outDir, "brands", "vallejo.yaml")), "the brand file was written despite the violation");
            Assert.False(File.Exists(Path.Combine(outDir, "_liveness.yaml")), "the ledger was written despite the violation");
            Assert.Equal(broken, await File.ReadAllTextAsync(tamiyaFile, TestContext.Current.CancellationToken));

            await File.WriteAllTextAsync(tamiyaFile, withIds("tamiya/flat-red-kept"), TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]));
            BrandArchive tamiya = await Archive(outDir, "tamiya");
            Assert.Equal("tamiya/clear", tamiya.Paints.Single(p => p.Name == "Clear").Id);
            Assert.Equal("tamiya/flat-red-kept", tamiya.Paints.Single(p => p.Name == "Flat red").Id);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// A brand no source produced this run is seeded too: ids belong to the archive, not to
    /// whichever sources happened to run.
    /// </summary>
    [Fact]
    public async Task RunAsync_ArchiveOnlyBrands_AreSeededWithIds()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-ids-archive-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(Path.Combine(outDir, "brands"));

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(outDir, "brands", "tamiya.yaml"), TamiyaArchive(clearIsFlagged: true), TestContext.Current.CancellationToken);

            Assert.Equal(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]));

            Assert.Equal(["tamiya/clear", "tamiya/flat-red"],
                (await Archive(outDir, "tamiya")).Paints.Select(p => p.Id!).Order(StringComparer.Ordinal));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// A brand's own lifecycle (former, renamed on, succeeded by) survives a run, both for a brand
    /// a source produced -- whose envelope the run rebuilds -- and for an archive-only brand. No
    /// source states it, so a run that dropped it would erase it for good.
    /// </summary>
    [Fact]
    public async Task RunAsync_KeepsTheBrandLifecycle_OnProducedAndArchiveOnlyBrands()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-brand-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(Path.Combine(outDir, "brands"));
        const string Lifecycle = "status: former\nrenamedOn: '2026-03-06'\nsucceededBy: warhammer-colour\n";

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]));

            string vallejoFile = Path.Combine(outDir, "brands", "vallejo.yaml");
            string vallejo = (await File.ReadAllTextAsync(vallejoFile, TestContext.Current.CancellationToken)).Replace("\r\n", "\n");
            await File.WriteAllTextAsync(vallejoFile, vallejo.Replace("brandSlug: vallejo\n", "brandSlug: vallejo\n" + Lifecycle), TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(outDir, "brands", "tamiya.yaml"),
                TamiyaArchive(clearIsFlagged: true).Replace("brandSlug: tamiya\n", "brandSlug: tamiya\n" + Lifecycle), TestContext.Current.CancellationToken);

            Assert.Equal(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]));

            foreach (string slug in new[] { "vallejo", "tamiya" })
            {
                BrandArchive archive = await Archive(outDir, slug);
                Assert.Equal(("former", "2026-03-06", "warhammer-colour"), (archive.Status, archive.RenamedOn, archive.SucceededBy));
            }
            Assert.Contains("brandSlug: vallejo\n" + Lifecycle,
                (await File.ReadAllTextAsync(vallejoFile, TestContext.Current.CancellationToken)).Replace("\r\n", "\n"));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Citadel Colour's lifecycle comes from the registry (former, renamed 2026-03-06, succeeded
    /// by warhammer-colour), but only once the archive holds its successor: the publisher refuses
    /// a successor brand it cannot load, so a run without a Warhammer Colour archive keeps the
    /// Citadel envelope as loaded.
    /// </summary>
    [Fact]
    public async Task RunAsync_CitadelTakesItsRegistryLifecycle_OnlyOnceItsSuccessorIsHeld()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-lifecycle-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(Path.Combine(outDir, "brands"));
        string[] run = ["--source", srcDir, "--output", outDir];

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Citadel_Colour.md"), CitadelSample, TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(run));
            BrandArchive alone = await Archive(outDir, "citadel-colour");
            Assert.Equal((null, null, null), (alone.Status, alone.RenamedOn, alone.SucceededBy));

            await File.WriteAllTextAsync(Path.Combine(outDir, "brands", "warhammer-colour.yaml"),
                WarhammerArchive(listsItsPredecessor: false), TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(run));
            BrandArchive succeeded = await Archive(outDir, "citadel-colour");
            Assert.Equal(("former", "2026-03-06", "warhammer-colour"), (succeeded.Status, succeeded.RenamedOn, succeeded.SucceededBy));
            Assert.Null((await Archive(outDir, "warhammer-colour")).Status);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The strict loader through the CLI: an archive key the model does not know stops the run
    /// before anything is written, instead of being erased by the rewrite.
    /// </summary>
    [Fact]
    public async Task RunAsync_AnUnknownArchiveKey_FailsTheRunAndWritesNothing()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-strict-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string tamiyaFile = Path.Combine(outDir, "brands", "tamiya.yaml");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(Path.Combine(outDir, "brands"));

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, TestContext.Current.CancellationToken);
            string tamiya = TamiyaArchive(clearIsFlagged: true).Replace("- name: Clear\n", "- name: Clear\n  shade: glossy\n");
            await File.WriteAllTextAsync(tamiyaFile, tamiya, TestContext.Current.CancellationToken);

            Assert.NotEqual(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir]));

            Assert.False(File.Exists(Path.Combine(outDir, "brands", "vallejo.yaml")), "a brand file was written despite the failed load");
            Assert.Equal(tamiya, await File.ReadAllTextAsync(tamiyaFile, TestContext.Current.CancellationToken));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    // Citadel's Arcturus shape (no code column). The two Hexwraith Flame rows are two releases of one
    // colour: the Technical pot, superseded by its Contrast reformulation.
    private const string CitadelSample = """
        # Citadel Colour

        |Name|Set|R|G|B|Hex|
        |---|---|---|---|---|---|
        |Abaddon Black|Base|0|0|0|![#000000](https://placehold.co/15x15/000000/000000.png) `#000000`|
        """;

    private const string HexwraithTechnicalRow =
        "\n|Hexwraith Flame|Technical|41|162|54|![#29A236](https://placehold.co/15x15/29A236/29A236.png) `#29A236`|";

    private const string HexwraithContrastRow =
        "\n|Hexwraith Flame|Contrast|42|163|55|![#2AA337](https://placehold.co/15x15/2AA337/2AA337.png) `#2AA337`|";

    /// <summary>
    /// LINEAGE IS LINKED OVER THE WHOLE FINISHED ARCHIVE (LineageLinker), so a record no source
    /// listed this run keeps both directions. Run 1 has both Hexwraith Flame rows, and the override
    /// links the pair, by id, both ways. Run 2's upstream file has lost the Technical row: the
    /// unseen Technical pot keeps its successor, and the fresh Contrast pot keeps its predecessor,
    /// because the back-link is derived from the forward one over every record the run writes.
    /// Until 2026-12-20 the tool linked only the records a source produced in the run: run 2 failed
    /// the lineage invariant, and before that check existed it wrote the one-sided pair.
    /// </summary>
    [Fact]
    public async Task RunAsync_APredecessorWhoseUpstreamRowIsGone_KeepsBothDirections()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-lineage-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string overridesPath = Path.Combine(root, "overrides.yaml");
        string brandFile = Path.Combine(outDir, "brands", "citadel-colour.yaml");
        Directory.CreateDirectory(srcDir);

        try
        {
            await File.WriteAllTextAsync(overridesPath, """
                citadel-colour:
                  "Hexwraith Flame|Technical":
                    supersededBy: Hexwraith Flame|Contrast
                """, TestContext.Current.CancellationToken);
            string[] run = ["--source", srcDir, "--output", outDir, "--overrides", overridesPath];

            await File.WriteAllTextAsync(Path.Combine(srcDir, "Citadel_Colour.md"),
                CitadelSample + HexwraithTechnicalRow + HexwraithContrastRow, TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(run));
            BrandArchive linked = await Archive(outDir, "citadel-colour");
            PaintRecord technical = linked.Paints.Single(p => p.Details.Set == "Technical");
            PaintRecord contrast = linked.Paints.Single(p => p.Details.Set == "Contrast");
            Assert.Equal(contrast.Id, technical.SupersededBy);
            Assert.Equal([technical.Id!], contrast.Supersedes);
            string brandBefore = await File.ReadAllTextAsync(brandFile, TestContext.Current.CancellationToken);

            await File.WriteAllTextAsync(Path.Combine(srcDir, "Citadel_Colour.md"),
                CitadelSample + HexwraithContrastRow, TestContext.Current.CancellationToken);

            // The unseen pot is carried as it was, link included, and so is its partner's back-link.
            Assert.Equal(0, await PaintCatalogApp.RunAsync(run));
            Assert.Equal(brandBefore, await File.ReadAllTextAsync(brandFile, TestContext.Current.CancellationToken));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The two overrides.yaml successors no field-override key names by the time lineage is linked:
    /// a minted addition's, and that of an entry that also renames its paint. Each reaches the
    /// linker on the record, as the <c>{Name}|{Set}</c> it was declared by, and is written as an id,
    /// both ways. A second run over the written archive changes nothing.
    /// </summary>
    [Fact]
    public async Task RunAsync_ASuccessorDeclaredOnAnAdditionOrARename_IsWrittenAsAnId()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-lineage-carried-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string overridesPath = Path.Combine(root, "overrides.yaml");
        string brandFile = Path.Combine(outDir, "brands", "citadel-colour.yaml");
        Directory.CreateDirectory(srcDir);

        try
        {
            await File.WriteAllTextAsync(overridesPath, """
                additions:
                  citadel-colour:
                    - name: Hexwraith Flame
                      set: Technical
                      supersededBy: Hexwraith Flame|Contrast
                citadel-colour:
                  "Abaddon Black|Base":
                    name: Chaos Black
                    supersededBy: Hexwraith Flame|Contrast
                """, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Citadel_Colour.md"),
                CitadelSample + HexwraithContrastRow, TestContext.Current.CancellationToken);
            string[] run = ["--source", srcDir, "--output", outDir, "--overrides", overridesPath];

            Assert.Equal(0, await PaintCatalogApp.RunAsync(run));
            BrandArchive linked = await Archive(outDir, "citadel-colour");
            PaintRecord minted = linked.Paints.Single(p => p.Details.Set == "Technical");
            PaintRecord renamed = linked.Paints.Single(p => p.Name == "Chaos Black");
            PaintRecord contrast = linked.Paints.Single(p => p.Details.Set == "Contrast");
            Assert.Equal((contrast.Id, contrast.Id), (minted.SupersededBy, renamed.SupersededBy));
            Assert.Equal(new[] { minted.Id!, renamed.Id! }.Order(StringComparer.Ordinal), contrast.Supersedes);

            string brandBefore = await File.ReadAllTextAsync(brandFile, TestContext.Current.CancellationToken);
            Assert.Equal(0, await PaintCatalogApp.RunAsync(run));
            Assert.Equal(brandBefore, await File.ReadAllTextAsync(brandFile, TestContext.Current.CancellationToken));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private const string CitadelArchiveWithACrossBrandSuccessor = """
        brand: Citadel Colour
        brandSlug: citadel-colour
        source: Arcturus5404/miniature-paints
        license: MIT
        paints:
        - name: Abaddon Black
          id: citadel-colour/abaddon-black
          category: paint
          status: current
          availability: unknown
          firstSeen: '2026-07-10'
          details:
            set: Base
            r: 0
            g: 0
            b: 0
            hex: '#000000'
        - name: Hexwraith Flame
          id: citadel-colour/hexwraith-flame-contrast
          category: paint
          status: current
          availability: unknown
          firstSeen: '2026-07-10'
          supersededBy: warhammer-colour/hexwraith-flame
          details:
            set: Contrast
            r: 42
            g: 163
            b: 55
            hex: '#2AA337'

        """;

    private static string WarhammerArchive(bool listsItsPredecessor) => $"""
        brand: Warhammer Colour
        brandSlug: warhammer-colour
        source: Arcturus5404/miniature-paints
        license: MIT
        paints:
        - name: Hexwraith Flame
          id: warhammer-colour/hexwraith-flame
          category: paint
          status: current
          availability: unknown
          role: colour
          firstSeen: '2026-12-20'
        {(listsItsPredecessor ? "  supersedes:\n  - citadel-colour/hexwraith-flame-contrast\n" : "")}  details:
            set: Contrast
            r: 42
            g: 163
            b: 55
            hex: '#2AA337'

        """;

    /// <summary>
    /// A --brand run checks lineage against every brand file, not only the one it writes: a link
    /// may name a paint of another brand, and the publish reads them all. Here the Citadel Contrast
    /// pot (not in this run's source, so carried forward as archived) is superseded by a Warhammer
    /// Colour record, and the run only writes Citadel Colour. With the Warhammer file listing the
    /// pot back, the run passes and leaves that file alone. Without the back-link it fails and
    /// writes nothing.
    /// </summary>
    [Fact]
    public async Task RunAsync_ABrandFilteredRun_ChecksLineageAgainstTheBrandsItDoesNotWrite()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-lineage-brand-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string citadelFile = Path.Combine(outDir, "brands", "citadel-colour.yaml");
        string warhammerFile = Path.Combine(outDir, "brands", "warhammer-colour.yaml");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(Path.Combine(outDir, "brands"));
        string[] run = ["--source", srcDir, "--output", outDir, "--brand", "Citadel Colour"];

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Citadel_Colour.md"), CitadelSample, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(citadelFile, CitadelArchiveWithACrossBrandSuccessor, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(warhammerFile, WarhammerArchive(listsItsPredecessor: true), TestContext.Current.CancellationToken);

            Assert.Equal(0, await PaintCatalogApp.RunAsync(run));
            Assert.Equal("warhammer-colour/hexwraith-flame",
                (await Archive(outDir, "citadel-colour")).Paints.Single(p => p.Name == "Hexwraith Flame").SupersededBy);
            Assert.Equal(WarhammerArchive(listsItsPredecessor: true),
                await File.ReadAllTextAsync(warhammerFile, TestContext.Current.CancellationToken));

            string citadelBefore = await File.ReadAllTextAsync(citadelFile, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(warhammerFile, WarhammerArchive(listsItsPredecessor: false), TestContext.Current.CancellationToken);

            Assert.Equal(1, await PaintCatalogApp.RunAsync(run));
            Assert.Equal(citadelBefore, await File.ReadAllTextAsync(citadelFile, TestContext.Current.CancellationToken));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The cost of reading the brand files a --brand run does not write: one the strict loader
    /// refuses now fails that run too, before anything is written, as it already failed a full
    /// run. Its lineage could not be checked otherwise, and the publish reads it all the same.
    /// </summary>
    [Fact]
    public async Task RunAsync_ABrandFilteredRun_FailsOnABrandFileItCannotRead_AndWritesNothing()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-lineage-unreadable-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string tamiyaFile = Path.Combine(outDir, "brands", "tamiya.yaml");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(Path.Combine(outDir, "brands"));

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Citadel_Colour.md"), CitadelSample, TestContext.Current.CancellationToken);
            string tamiya = TamiyaArchive(clearIsFlagged: true).Replace("- name: Clear\n", "- name: Clear\n  shade: glossy\n");
            await File.WriteAllTextAsync(tamiyaFile, tamiya, TestContext.Current.CancellationToken);

            Assert.NotEqual(0, await PaintCatalogApp.RunAsync(["--source", srcDir, "--output", outDir, "--brand", "Citadel Colour"]));

            Assert.False(File.Exists(Path.Combine(outDir, "brands", "citadel-colour.yaml")), "a brand file was written despite the failed load");
            Assert.Equal(tamiya, await File.ReadAllTextAsync(tamiyaFile, TestContext.Current.CancellationToken));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>The value of a top-level or details key of the named paint in a written brand archive.</summary>
    private static string? FieldOf(string brandYaml, string paintName, string key)
    {
        string[] lines = brandYaml.Split('\n');
        int start = Array.FindIndex(lines, l => l.TrimEnd('\r').EndsWith($"name: {paintName}", StringComparison.Ordinal));
        Assert.True(start >= 0, $"No record named '{paintName}' in:\n{brandYaml}");
        for (int i = start + 1; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd('\r').Trim();
            if (line.StartsWith("- name:", StringComparison.Ordinal)) break; // next record
            if (line.StartsWith($"{key}:", StringComparison.Ordinal))
                return line[(key.Length + 1)..].Trim().Trim('\'');
        }
        return null;
    }
}
