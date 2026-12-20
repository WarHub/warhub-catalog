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
    /// in isolation — because the precedence is not a rule any one enricher states, it is the order
    /// PaintCatalogApp calls them in (VolumeEnricher → BarcodeEnricher → OverrideApplier). A
    /// reordering that broke it would leave every unit test green.
    ///
    /// Black:       table 18 → bridge 33            → 33 (manufacturer beats the hardcoded table)
    /// Flat Red:    table 18 → bridge 33 → over 44  → 44 (a hand override beats the manufacturer)
    /// Sand Yellow: table 18, no bridge entry       → 18 (absent volume changes nothing)
    /// </summary>
    [Fact]
    public async Task RunAsync_VolumePrecedence_TableThenManufacturerThenOverride()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-vol-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        Directory.CreateDirectory(srcDir);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Vallejo.md"), VallejoSample, TestContext.Current.CancellationToken);

            string barcodesPath = Path.Combine(root, "barcodes.yaml");
            await File.WriteAllTextAsync(barcodesPath, """
                vallejo:
                  "Black|Model Color":
                    ean: "8429551709507"
                    volumeMl: 33
                  "Flat Red|Model Color":
                    ean: "8429551709576"
                    volumeMl: 33
                """, TestContext.Current.CancellationToken);

            string overridesPath = Path.Combine(root, "overrides.yaml");
            await File.WriteAllTextAsync(overridesPath, """
                vallejo:
                  "Flat Red|Model Color":
                    volumeMl: 44
                """, TestContext.Current.CancellationToken);

            int exit = await PaintCatalogApp.RunAsync([
                "--source", srcDir, "--output", outDir,
                "--barcodes", barcodesPath, "--overrides", overridesPath]);

            Assert.Equal(0, exit);

            string brandYaml = await File.ReadAllTextAsync(Path.Combine(outDir, "brands", "vallejo.yaml"), TestContext.Current.CancellationToken);
            Assert.Equal(33, VolumeOf(brandYaml, "Black"));
            Assert.Equal(44, VolumeOf(brandYaml, "Flat Red"));
            Assert.Equal(18, VolumeOf(brandYaml, "Sand Yellow"));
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
    /// not produce (two-thin-coats without --scrape, a brand whose source is down) is backfilled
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

    // Citadel's Arcturus shape (no code column). The two Hexwraith Flame rows are the releases the
    // committed overrides.yaml links: the Technical pot, superseded by its Contrast reformulation.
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
    /// THE LINEAGE INVARIANT FAILS THE RUN AND WRITES NOTHING. The paint tool does not yet keep the
    /// two lineage directions in agreement on its own: LinkSupersessions links the records a source
    /// produced in the run. Run 1 has both Hexwraith Flame rows, so the pair is linked both ways.
    /// Run 2's upstream file has lost the Technical row: the unseen Technical pot keeps its
    /// supersededBy, and the fresh Contrast pot would lose its supersedes. Until 2026-12-20 that run
    /// wrote the one-sided pair and exited 0, and only the publish after the merge refused it. The
    /// lineage linker of a later layer is meant to link over the whole finished brand, which turns
    /// run 2 into a success with both directions kept; this test then changes with it.
    /// </summary>
    [Fact]
    public async Task RunAsync_APredecessorWhoseUpstreamRowIsGone_FailsTheLineageInvariant_AndWritesNothing()
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-lineage-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string outDir = Path.Combine(root, "out");
        string overridesPath = Path.Combine(root, "overrides.yaml");
        string brandFile = Path.Combine(outDir, "brands", "citadel-colour.yaml");
        string ledgerFile = Path.Combine(outDir, "_liveness.yaml");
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
            Assert.Equal("Hexwraith Flame|Contrast", linked.Paints.Single(p => p.Details.Set == "Technical").SupersededBy);
            Assert.Equal(["Hexwraith Flame|Technical"], linked.Paints.Single(p => p.Details.Set == "Contrast").Supersedes);

            string brandBefore = await File.ReadAllTextAsync(brandFile, TestContext.Current.CancellationToken);
            string ledgerBefore = await File.ReadAllTextAsync(ledgerFile, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(srcDir, "Citadel_Colour.md"),
                CitadelSample + HexwraithContrastRow, TestContext.Current.CancellationToken);

            Assert.Equal(1, await PaintCatalogApp.RunAsync(run));
            Assert.Equal(brandBefore, await File.ReadAllTextAsync(brandFile, TestContext.Current.CancellationToken));
            Assert.Equal(ledgerBefore, await File.ReadAllTextAsync(ledgerFile, TestContext.Current.CancellationToken));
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
