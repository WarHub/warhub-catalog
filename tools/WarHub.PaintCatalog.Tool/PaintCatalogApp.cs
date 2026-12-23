using System.CommandLine;
using System.CommandLine.Parsing;
using System.Reflection;
using WarHub.CatalogStore.Ledger;
using WarHub.CatalogStore.Reconcile;
using WarHub.PaintCatalog.Tool.Configuration;
using WarHub.PaintCatalog.Tool.Enrichment;
using WarHub.PaintCatalog.Tool.Equivalence;
using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Output;
using WarHub.PaintCatalog.Tool.Parsing;
using WarHub.PaintCatalog.Tool.Reconcile;
using WarHub.PaintCatalog.Tool.Roster;
using WarHub.PaintCatalog.Tool.Scraping;

namespace WarHub.PaintCatalog.Tool;

/// <summary>
/// The paint catalog tool's CLI entrypoint, extracted from <c>Program.cs</c> so it can be
/// invoked in-process from tests (see CliEndToEndTests) as well as from the real CLI.
/// </summary>
internal static class PaintCatalogApp
{
    /// <summary>The archive's <c>source</c> for a brand built from its roster.</summary>
    internal const string RosterSource = "Games Workshop trade and storefront evidence (data/paints/rosters)";

    /// <summary>
    /// The archive's <c>license</c> for a brand built from its roster: facts read from GW's public
    /// files, which is what <c>Scraped</c> already says for the Scalemates brands.
    /// </summary>
    internal const string RosterLicense = "Scraped";

    /// <summary>
    /// One brand's final working paints, waiting for the finalization pass, plus whether its source
    /// succeeded and, for a brand built from a roster, the roster. A roster brand's paints are not
    /// final yet: its field overrides apply in the finalization pass, after adoption, because they
    /// name a record by any name it has had (<see cref="ApplyRosterOverrides"/>).
    /// </summary>
    private sealed record PendingBrand(
        string Brand, string BrandSlug, string Source, string License, List<Paint> Paints, bool Succeeded,
        PaintRoster? Roster = null);

    public static async Task<int> RunAsync(string[] args)
    {
        Option<DirectoryInfo?> sourceOption = new("--source")
        {
            Description = "Path to Arcturus5404/miniature-paints/paints/ directory"
        };

        Option<DirectoryInfo> outputOption = new("--output")
        {
            Description = "Output directory for YAML files",
            DefaultValueFactory = _ => new DirectoryInfo("output")
        };

        Option<FileInfo?> overridesOption = new("--overrides")
        {
            Description = "Path to overrides.yaml file"
        };

        Option<DirectoryInfo?> rostersOption = new("--rosters")
        {
            Description = "Directory of manufacturer paint rosters (data/paints/rosters): a brand with a "
                + "<slug>.yaml there is built from it instead of its Arcturus file"
        };

        Option<DirectoryInfo?> harvestOption = new("--harvest")
        {
            Description = "Directory of generated manufacturer harvest files (data/paints/harvest)"
        };

        // The liveness ledger is OPERATIONAL STATE, not catalog data: ~25.7k lines of per-source and
        // per-record lastSeen/missStreak that a weekly run rewrites wholesale (measured on the last
        // full run, 5de6ee5: 8,383 lines replaced by 8,383 lines, and nothing else in the tree
        // changed at all). Where it LANDS is therefore a property of the repository consuming this
        // tool, not of the tool -- in warhub-catalog it must sit outside the paths catalog-publish.yml
        // watches, or that churn alone cuts an immutable Release. The tool itself keeps its
        // self-contained default of a sidecar beside its own --output.
        Option<FileInfo?> livenessOption = new("--liveness")
        {
            Description = "Path to the liveness ledger file (default: <output>/_liveness.yaml)"
        };

        Option<DirectoryInfo?> swatchesOption = new("--swatches")
        {
            Description = "Directory of generated swatch-extraction files (data/paints/swatches)"
        };

        Option<int> sampleOption = new("--sample")
        {
            Description = "Sample N paints per brand (0 = all)",
            DefaultValueFactory = _ => 0
        };

        Option<string?> brandOption = new("--brand")
        {
            Description = "Process specific brand only (empty = all)"
        };

        Option<bool> equivalencesOption = new("--equivalences")
        {
            Description = "Generate paint equivalences (cross-brand matches via Delta E)"
        };

        Option<bool> scrapeOption = new("--scrape")
        {
            Description = "Enable web scraping for additional brands (Scalemates, Shopify)"
        };

        Option<bool> verboseOption = new("--verbose")
        {
            Description = "Verbose logging"
        };

        RootCommand rootCommand = new("WarHub Paint Catalog Tool — parses Arcturus5404/miniature-paints into structured YAML")
        {
            sourceOption,
            outputOption,
            overridesOption,
            rostersOption,
            harvestOption,
            swatchesOption,
            livenessOption,
            sampleOption,
            brandOption,
            equivalencesOption,
            scrapeOption,
            verboseOption
        };

        rootCommand.SetAction(async (parseResult, cancellationToken) =>
        {
            DirectoryInfo? source = parseResult.GetValue(sourceOption);
            DirectoryInfo output = parseResult.GetValue(outputOption)!;
            FileInfo? overrides = parseResult.GetValue(overridesOption);
            DirectoryInfo? rostersDir = parseResult.GetValue(rostersOption);
            DirectoryInfo? harvest = parseResult.GetValue(harvestOption);
            DirectoryInfo? swatchesDir = parseResult.GetValue(swatchesOption);
            FileInfo? livenessFile = parseResult.GetValue(livenessOption);
            int sample = parseResult.GetValue(sampleOption);
            string? brandFilter = parseResult.GetValue(brandOption);
            bool generateEquivalences = parseResult.GetValue(equivalencesOption);
            bool enableScraping = parseResult.GetValue(scrapeOption);
            bool verbose = parseResult.GetValue(verboseOption);

            if (source is null || !source.Exists)
            {
                if (!enableScraping)
                {
                    Console.Error.WriteLine("Error: --source directory is required and must exist.");
                    Console.Error.WriteLine("Provide the path to the Arcturus5404/miniature-paints/paints/ directory.");
                    Console.Error.WriteLine("Or use --scrape to only scrape web sources.");
                    return 1;
                }
                // Scraping-only mode: skip Arcturus5404 parsing
                if (verbose) Console.WriteLine("Running in scrape-only mode (no --source provided).");
            }

            string[] mdFiles = source is not null && source.Exists
                ? Directory.GetFiles(source.FullName, "*.md")
                : [];
            if (mdFiles.Length == 0 && !enableScraping)
            {
                Console.Error.WriteLine($"Error: No .md files found in {source?.FullName}");
                return 1;
            }

            string outputDir = output.FullName;
            string? overridesPath = overrides?.FullName;

            // A roster that breaks its contract stops the run before anything is read or written:
            // building records from half a row is guessing.
            IReadOnlyDictionary<string, PaintRoster> rosters;
            try
            {
                rosters = RosterLoader.Load(rostersDir?.FullName);
            }
            catch (InvalidDataException ex)
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
                return 1;
            }
            if (verbose && rosters.Count > 0)
                Console.WriteLine($"Rosters loaded for {rosters.Count} brand(s): {string.Join(", ", rosters.Keys)}.");
            IReadOnlyDictionary<string, HarvestApplier.BrandHarvest> harvestData =
                HarvestApplier.Load(harvest?.FullName);
            if (verbose && harvestData.Count > 0)
                Console.WriteLine($"Harvest files loaded for {harvestData.Count} brand(s).");
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, SwatchApplier.SwatchEntry>> swatchData =
                SwatchApplier.Load(swatchesDir?.FullName);
            if (verbose && swatchData.Count > 0)
                Console.WriteLine($"Swatch files loaded for {swatchData.Count} brand(s).");
            string toolVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0";
            var brandSummaries = new List<BrandSummary>();
            var allCatalogs = new List<BrandCatalog>();

            // Every brand's final flat Paints (post all enrichment, including Shopify) plus whether its
            // source succeeded this run. A single finalization pass below maps -> loads -> reconciles ->
            // ledgers -> writes each brand exactly once, after both phases below have contributed to it.
            var pendingBrands = new Dictionary<string, PendingBrand>(StringComparer.OrdinalIgnoreCase);

            string today = DateTime.UtcNow.ToString("yyyy-MM-dd");
            string ledgerPath = livenessFile?.FullName ?? Path.Combine(outputDir, "_liveness.yaml");
            LivenessLedger ledger = await LedgerStore.LoadAsync(ledgerPath, cancellationToken);

            // Only a full, unsampled run may drive the liveness ledger. A --sample run is not
            // representative — miss-counting its absent records would spuriously flag real paints as
            // discontinued in the archive. A --brand run only touches its own source, so it is safe.
            bool authoritativeRun = sample == 0;

            if (verbose) Console.WriteLine($"Source: {source?.FullName ?? "(none)"}");
            if (verbose) Console.WriteLine($"Output: {outputDir}");
            if (verbose) Console.WriteLine($"Sample: {(sample > 0 ? sample.ToString() : "all")}");
            if (verbose) Console.WriteLine($"Brand: {brandFilter ?? "all"}");
            if (verbose) Console.WriteLine($"Equivalences: {generateEquivalences}");
            if (verbose) Console.WriteLine($"Scraping: {enableScraping}");

            foreach (string mdFile in mdFiles.OrderBy(f => f))
            {
                string fileName = Path.GetFileName(mdFile);

                // Filter to miniature-relevant brands
                if (!BrandRegistry.IsMiniatureBrand(fileName))
                {
                    if (verbose) Console.WriteLine($"  Skipping {fileName} (not a miniature brand)");
                    continue;
                }

                BrandInfo? brandInfo = BrandRegistry.GetByFileName(fileName);
                if (brandInfo is null) continue;

                // Apply brand filter
                if (!string.IsNullOrEmpty(brandFilter) &&
                    !brandInfo.DisplayName.Equals(brandFilter, StringComparison.OrdinalIgnoreCase))
                {
                    if (verbose) Console.WriteLine($"  Skipping {fileName} (brand filter: {brandFilter})");
                    continue;
                }

                // A brand with a roster is built from it, and from nothing else. It is built HERE,
                // in its Arcturus file's place, so the brand order every later pass reads (the
                // equivalences break deltaE ties by it, the manifest lists by it) does not depend
                // on what a brand was built from.
                if (rosters.TryGetValue(brandInfo.Slug, out PaintRoster? brandRoster))
                {
                    if (verbose) Console.WriteLine($"  Skipping {fileName} ({brandInfo.Slug} is built from its roster)");
                    ProduceRosterBrand(brandInfo.Slug, brandRoster);
                    continue;
                }

                if (verbose) Console.Write($"  Parsing {fileName}...");

                string content = await File.ReadAllTextAsync(mdFile, cancellationToken);
                IReadOnlyList<Paint> paints = MarkdownPaintParser.Parse(content);

                // Apply sampling
                if (sample > 0)
                {
                    paints = paints.Take(sample).ToList();
                }

                // Merge harvested additions (committed manufacturer snapshots) BEFORE the
                // enrichment chain, so volume/type/finish/EAN enrichment treats them like
                // native paints. Skipped on sampled runs: a sample is a smoke test of the
                // Arcturus parse, not a place to grow the catalog.
                //
                // The names, sets and codes overrides.yaml corrects are settled first, so that an
                // addition finds the paint it would duplicate, and again for what was added.
                paints = OverrideApplier.CorrectIdentities(paints, brandInfo.Slug, overridesPath);
                if (sample == 0)
                {
                    int before = paints.Count;
                    paints = HarvestApplier.AppendAdditions(paints, brandInfo.Slug, harvestData);
                    if (verbose && paints.Count > before)
                        Console.Write($" +{paints.Count - before} harvested");

                    // Hand-minted records (overrides.yaml `additions:`) join here too, so the
                    // enrichment chain below treats them exactly like a native paint.
                    before = paints.Count;
                    paints = OverrideApplier.AppendAdditions(paints, brandInfo.Slug, overridesPath);
                    if (verbose && paints.Count > before)
                        Console.Write($" +{paints.Count - before} minted");
                    paints = OverrideApplier.CorrectIdentities(paints, brandInfo.Slug, overridesPath);
                }

                // Enrich with volume/packaging
                paints = paints.Select(p => VolumeEnricher.Enrich(p, brandInfo.Slug)).ToList();

                // Enrich with role. Type and finish are set on the finished archive (PaintKinds).
                paints = paints.Select(p => RoleClassifier.Enrich(p, brandInfo.Slug)).ToList();

                // Enrich with Vallejo EAN
                if (brandInfo.Slug == "vallejo")
                {
                    paints = paints.Select(p => p with
                    {
                        Ean = EanComputer.ComputeVallejoEan(p.ProductCode) ?? p.Ean
                    }).ToList();
                }

                // Fill blank Ean/ImageUrl from the committed manufacturer harvest (exact
                // {Name}|{Set} lookups resolved at generation time; overrides below still win).
                paints = HarvestApplier.ApplyEnrichment(paints, brandInfo.Slug, harvestData);

                // Fill EMPTY hex from the committed chart-swatch extraction (exact
                // {Name}|{Set}|{ProductCode} lookups; overrides below still win).
                paints = SwatchApplier.Apply(paints, brandInfo.Slug, swatchData);

                // Apply overrides. Lineage is linked later, across every brand (LineageLinker).
                paints = OverrideApplier.Apply(paints, brandInfo.Slug, overridesPath);

                bool hasProductCodes = paints.Any(p => p.ProductCode is not null);

                var catalog = new BrandCatalog
                {
                    Brand = brandInfo.DisplayName,
                    BrandSlug = brandInfo.Slug,
                    PaintCount = paints.Count,
                    Paints = paints.ToList()
                };

                allCatalogs.Add(catalog);
                pendingBrands[brandInfo.Slug] = new PendingBrand(
                    catalog.Brand, catalog.BrandSlug, catalog.Source, catalog.License,
                    paints.ToList(), Succeeded: paints.Count > 0);

                brandSummaries.Add(new BrandSummary
                {
                    Name = brandInfo.DisplayName,
                    Slug = brandInfo.Slug,
                    HasProductCodes = hasProductCodes
                });

                if (verbose) Console.WriteLine($" {paints.Count} paints");
            }

            // A roster brand whose Arcturus file is absent (warhammer-colour has none) is built
            // after the Arcturus brands, in slug order.
            foreach ((string rosterSlug, PaintRoster roster) in rosters.OrderBy(r => r.Key, StringComparer.Ordinal))
            {
                if (!pendingBrands.ContainsKey(rosterSlug))
                    ProduceRosterBrand(rosterSlug, roster);
            }

            // ROSTER BRANDS. The roster is the manufacturer's own evidence (spec #252: GW evidence
            // decides status), so a brand with one takes its fresh records from it and from nothing
            // else: no Arcturus file (skipped above), no VolumeEnricher (the roster's pot size is
            // authoritative; the VolumeTable gives only the container), no Vallejo EAN, no harvest.
            // The classifiers and the swatch extraction apply as they do to any brand, and the field
            // overrides in the finalization pass (ApplyRosterOverrides). `additions:` do not: a
            // minted record would be a twin of the release the roster already has, so they are
            // reported instead.
            void ProduceRosterBrand(string rosterSlug, PaintRoster roster)
            {
                BrandInfo rosterBrand = BrandRegistry.GetBySlug(rosterSlug)!;
                if (!string.IsNullOrEmpty(brandFilter) &&
                    !rosterBrand.DisplayName.Equals(brandFilter, StringComparison.OrdinalIgnoreCase))
                {
                    if (verbose) Console.WriteLine($"  Skipping the {rosterSlug} roster (brand filter: {brandFilter})");
                    return;
                }

                IEnumerable<RosterRelease> releases = sample > 0 ? roster.Releases.Take(sample) : roster.Releases;
                List<Paint> rosterPaints = releases
                    .Select(r => RosterPaints.ToPaint(r, rosterSlug))
                    .Select(p => RoleClassifier.Enrich(p, rosterSlug))
                    .ToList();
                List<Paint> swatched = [.. SwatchApplier.Apply(rosterPaints, rosterSlug, swatchData)];

                int additions = OverrideApplier.AdditionCount(overridesPath, rosterSlug);
                if (additions > 0)
                {
                    Console.WriteLine($"  {rosterSlug}: {additions} overrides.yaml addition(s) not minted: the brand's "
                        + "records come from its roster (correct the evidence, or `adopt:` an archived record)");
                }

                var rosterCatalog = new BrandCatalog
                {
                    Brand = rosterBrand.DisplayName,
                    BrandSlug = rosterSlug,
                    Source = RosterSource,
                    License = RosterLicense,
                    PaintCount = swatched.Count,
                    Paints = swatched,
                };
                allCatalogs.Add(rosterCatalog);
                pendingBrands[rosterSlug] = new PendingBrand(
                    rosterBrand.DisplayName, rosterSlug, RosterSource, RosterLicense, swatched,
                    Succeeded: swatched.Count > 0, Roster: roster);
                brandSummaries.Add(new BrandSummary
                {
                    Name = rosterBrand.DisplayName,
                    Slug = rosterSlug,
                    HasProductCodes = swatched.Any(p => p.ProductCode is not null),
                });

                if (verbose) Console.WriteLine($"  {rosterSlug}: {swatched.Count} releases from its roster");
            }

            // Phase 2: Scrape additional brands from web sources
            if (enableScraping)
            {
                if (verbose) Console.WriteLine("\n--- Web Scraping Phase ---");

                // Scrape brands from Scalemates
                foreach (var (slug, scrapedBrand) in ScrapedBrandRegistry.ScalematesBrands)
                {
                    // Apply brand filter
                    if (!string.IsNullOrEmpty(brandFilter) &&
                        !scrapedBrand.DisplayName.Equals(brandFilter, StringComparison.OrdinalIgnoreCase))
                    {
                        if (verbose) Console.WriteLine($"  Skipping {scrapedBrand.DisplayName} (brand filter: {brandFilter})");
                        continue;
                    }

                    if (verbose) Console.Write($"  Scraping {scrapedBrand.DisplayName} from Scalemates...");

                    using var scraper = new ScalematesPaintSource(verbose: verbose);
                    IReadOnlyList<Paint> scrapedPaints = await scraper.FetchBrandPaintsAsync(
                        scrapedBrand.ScalematesPath, scrapedBrand.DisplayName, cancellationToken);

                    if (scrapedPaints.Count == 0)
                    {
                        if (verbose) Console.WriteLine(" no paints found");
                        continue;
                    }

                    // Apply sampling
                    if (sample > 0)
                        scrapedPaints = scrapedPaints.Take(sample).ToList();

                    // Hand-minted records join BEFORE enrichment, as on the Arcturus path.
                    if (sample == 0)
                        scrapedPaints = OverrideApplier.AppendAdditions(scrapedPaints, slug, overridesPath);

                    // Enrich with volume/packaging (use defaults if scraper didn't provide).
                    // Through NetContents like the other four write sites: this one was left
                    // open-coding the same triple, and it is inert only by accident today --
                    // ScalematesPaintSource parses `ml` only, so a scraped paint never carries a
                    // mass. The moment one does, or a scraped brand's default is a weight, the
                    // bare `??` would stamp a volume and a container beside it, which is exactly
                    // what this rule exists to stop. The scraped default is the INCOMING claim
                    // only where the paint itself said nothing, so it is passed as `current`.
                    scrapedPaints = scrapedPaints.Select(p =>
                    {
                        var merged = NetContents.Merge(
                            new NetContents.Claim(p.VolumeMl, p.WeightG, p.Packaging),
                            new NetContents.Claim(
                                scrapedBrand.DefaultVolumeMl, null, scrapedBrand.DefaultPackaging));
                        return p with
                        {
                            VolumeMl = merged.VolumeMl,
                            WeightG = merged.WeightG,
                            Packaging = merged.Container,
                        };
                    }).ToList();

                    // Enrich with role
                    scrapedPaints = scrapedPaints.Select(p => RoleClassifier.Enrich(p, slug)).ToList();

                    // Apply overrides. Lineage is linked later, across every brand (LineageLinker).
                    scrapedPaints = OverrideApplier.Apply(scrapedPaints, slug, overridesPath);

                    bool hasProductCodes = scrapedPaints.Any(p => p.ProductCode is not null);

                    var catalog = new BrandCatalog
                    {
                        Brand = scrapedBrand.DisplayName,
                        BrandSlug = slug,
                        Source = "Scalemates.com",
                        License = "Scraped",
                        PaintCount = scrapedPaints.Count,
                        Paints = scrapedPaints.ToList()
                    };

                    allCatalogs.Add(catalog);
                    pendingBrands[slug] = new PendingBrand(
                        catalog.Brand, catalog.BrandSlug, catalog.Source, catalog.License,
                        scrapedPaints.ToList(), Succeeded: true);

                    brandSummaries.Add(new BrandSummary
                    {
                        Name = scrapedBrand.DisplayName,
                        Slug = slug,
                        HasProductCodes = hasProductCodes
                    });

                    if (verbose) Console.WriteLine($" {scrapedPaints.Count} paints");
                }

                // Enrich existing catalogs with Shopify data (swatch images, SKUs)
                foreach (var (storeSlug, storeInfo) in ScrapedBrandRegistry.ShopifyStores)
                {
                    // Find matching catalog
                    BrandCatalog? matchingCatalog = allCatalogs.FirstOrDefault(c =>
                        c.BrandSlug.Equals(storeSlug, StringComparison.OrdinalIgnoreCase));

                    if (matchingCatalog is null)
                    {
                        if (verbose) Console.WriteLine($"  Skipping Shopify enrichment for {storeSlug} (no matching catalog)");
                        continue;
                    }

                    if (verbose) Console.Write($"  Enriching {matchingCatalog.Brand} from Shopify ({storeInfo.BaseUrl})...");

                    using var shopifySource = new ShopifyPaintSource(storeInfo.BaseUrl, verbose: verbose);

                    var allEnrichment = new Dictionary<string, PaintEnrichmentData>(StringComparer.OrdinalIgnoreCase);
                    foreach (string collection in storeInfo.Collections)
                    {
                        var enrichment = await shopifySource.FetchPaintEnrichmentAsync(collection, cancellationToken);
                        foreach (var (key, value) in enrichment)
                        {
                            allEnrichment.TryAdd(key, value);
                        }
                    }

                    if (allEnrichment.Count == 0)
                    {
                        if (verbose) Console.WriteLine(" no enrichment data found");
                        continue;
                    }

                    // Apply enrichment: match by paint name
                    int enriched = 0;
                    List<Paint> enrichedPaints = matchingCatalog.Paints.Select(p =>
                    {
                        if (allEnrichment.TryGetValue(p.Name, out PaintEnrichmentData? data))
                        {
                            enriched++;
                            return p with
                            {
                                ImageUrl = data.ImageUrl ?? p.ImageUrl,
                                Ean = data.Barcode ?? p.Ean,
                                ProductCode = data.Sku ?? p.ProductCode,
                            };
                        }
                        return p;
                    }).ToList();

                    // Update the catalog with enriched paints
                    var updatedCatalog = matchingCatalog with
                    {
                        Paints = enrichedPaints
                    };

                    // Replace in allCatalogs
                    int idx = allCatalogs.IndexOf(matchingCatalog);
                    if (idx >= 0) allCatalogs[idx] = updatedCatalog;

                    // Carry the enrichment into the pending write: the brand's file is written exactly
                    // once, in the finalization pass below, after all enrichment for it is complete.
                    if (pendingBrands.TryGetValue(storeSlug, out PendingBrand? pendingEntry))
                        pendingBrands[storeSlug] = pendingEntry with { Paints = enrichedPaints };

                    if (verbose) Console.WriteLine($" enriched {enriched}/{matchingCatalog.PaintCount} paints");
                }
            }

            // Finalization: for each brand (after all working-model enrichment, including Shopify, is
            // complete), map its final flat Paints to archival PaintRecords, reconcile them against the
            // existing archive (append-only), update the shared liveness ledger, apply auto-flag /
            // reactivation transitions, and write the brand file exactly once.
            if (verbose) Console.WriteLine("\n--- Finalizing brands (reconcile + ledger + write) ---");

            int totalPaints = 0;

            // Each roster brand's records AS LOADED, for the barcode conservation check below.
            var loadedRosterRecords = new Dictionary<string, IReadOnlyList<PaintRecord>>(StringComparer.Ordinal);
            var producedRosters = new Dictionary<string, PaintRoster>(StringComparer.Ordinal);

            // Every brand is finalized in memory first and written only once ALL of them have
            // passed the role, id and lineage invariants (see RoleInvariant, IdInvariant,
            // LineageInvariant): a run that fails on the ninth brand must not leave the first eight
            // rewritten behind it.
            var violations = new List<string>();
            var archives = new List<BrandArchive>();
            // Lineage is stated in ids, so it is checked only if every id passed (see below).
            bool idsValid = true;

            // A "full" run additionally requires no --brand filter — a filtered run only
            // touches one brand's source, so orphan GC under it would wrongly conclude that
            // every other, untouched brand's records are gone.
            bool fullRun = authoritativeRun && string.IsNullOrEmpty(brandFilter);

            var liveLedgerKeys = new HashSet<string>(StringComparer.Ordinal);
            var prunableSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Snapshot each brand's last-good ProductCount BEFORE the loop, because
            // LivenessUpdater.Apply mutates ledger.Sources in place — reading the prior count
            // mid-loop could let an earlier brand's write leak into a later brand's "prior".
            // Each brand is its own source and is processed exactly once below, so this is
            // technically safe either way, but snapshotting is the robust pattern (mirrors the
            // product tool's mfgPriorCounts).
            var priorCounts = ledger.Sources.ToDictionary(
                kvp => kvp.Key, kvp => kvp.Value.ProductCount, StringComparer.OrdinalIgnoreCase);

            foreach (var (brandSlug, pending) in pendingBrands.OrderBy(kvp => kvp.Key, StringComparer.Ordinal))
            {
                string brandFilePath = Path.Combine(outputDir, "brands", $"{brandSlug}.yaml");
                BrandArchive? loaded = await BrandArchiveWriter.LoadArchiveAsync(brandFilePath, cancellationToken);

                // SEED THE STORED IDS ON THE ARCHIVE AS LOADED, before this run's fresh records can
                // change which names collide (see PaintIdAssigner). A no-op once every record
                // carries an id; on an archive that never stored one it writes exactly the ids the
                // publisher has been publishing.
                List<PaintRecord> existing = PaintIdAssigner.AssignMissing(brandSlug, loaded?.Paints ?? [], loaded?.RetiredIds);

                (IReadOnlyDictionary<string, string> aliases, ISet<string> retracted) =
                    PaintOverrideAliases.Load(overridesPath, brandSlug);

                List<Paint> freshPaints = pending.Paints;
                IReadOnlyDictionary<string, string>? nameSources = null;
                RosterOverrideKeys? rosterKeys = null;
                if (pending.Roster is { } roster)
                {
                    // FIRST CONTACT: archived records without a release key, or with one the
                    // roster no longer carries, are matched to the roster's releases before
                    // reconciliation (RosterAdoption), so they merge.
                    AdoptionResult adoption = RosterAdoption.Adopt(
                        brandSlug, existing, roster, OverrideApplier.Adoptions(overridesPath, brandSlug), retracted);
                    existing = adoption.Records;
                    violations.AddRange(adoption.Violations);
                    loadedRosterRecords[brandSlug] = loaded?.Paints ?? [];
                    producedRosters[brandSlug] = roster;
                    int adoptedNow = adoption.Adopted.Values.Sum();
                    if (adoptedNow > 0 || verbose)
                    {
                        Console.WriteLine($"  {brandSlug}: adopted {adoptedNow} archived record(s) into roster releases ("
                            + string.Join(", ", adoption.Adopted.Select(t => $"{t.Key}: {t.Value}")) + ")");
                    }
                    foreach (Rekey rekey in adoption.Rekeyed)
                    {
                        Console.WriteLine($"  {brandSlug}: {rekey.Record} re-keyed from '{rekey.From}', which the roster "
                            + $"no longer carries, to '{rekey.To}' ({rekey.Tier})");
                    }

                    // The field overrides, now that each release's archived record is known: a key
                    // names a release by its fresh name, or by any name its record has had.
                    rosterKeys = new RosterOverrideKeys(OverrideKeys.OwnedByAnother(pending.Paints, existing));
                    (freshPaints, nameSources) = ApplyRosterOverrides(
                        brandSlug, pending.Paints, existing, roster, overridesPath, rosterKeys, violations);
                }
                else if (existing.Count(r => !string.IsNullOrWhiteSpace(r.ReleaseKey)) is > 0 and int keyed)
                {
                    // A roster-built archive rebuilt from anything else would mint every one of its
                    // records a second time: the fresh records have no release key to match.
                    violations.Add(NoRosterViolation(brandSlug, keyed));
                }

                List<PaintRecord> fresh = freshPaints.Select(PaintRecordMapper.ToRecord).ToList();

                // A roster brand's records merge by release (PaintRecordAdapter); every other
                // brand keeps the composite identity.
                var adapter = new PaintRecordAdapter(nameSources);
                var reconciler = new CatalogReconciler<PaintRecord>(adapter);

                // Auto-alias every hex-carrying fresh identity to its empty-hex twin key.
                // Harvest additions are born colour-less (hex is part of the identity key);
                // the moment a colour source lands (chart swatches, an override), the fresh
                // record's identity moves — this alias makes the archived colour-less record
                // MERGE into it (keeping FirstSeen/history) instead of splitting into a
                // stale twin. An alias only fires when the old key actually exists in the
                // archive, so blanket generation is harmless; explicit overrides-file aliases
                // keep priority via TryAdd.
                var mergedAliases = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (newKey, oldKey) in aliases)
                    mergedAliases[newKey] = oldKey;
                foreach (PaintRecord rec in fresh)
                {
                    if (string.IsNullOrEmpty(rec.Details.Hex))
                        continue;
                    string hexKey = adapter.IdentityKey(rec);
                    string hexlessKey = adapter.IdentityKey(
                        rec with { Details = rec.Details with { Hex = "" } });
                    if (hexKey != hexlessKey)
                        mergedAliases.TryAdd(hexKey, hexlessKey);
                }

                ReconcileResult<PaintRecord> reconciled = reconciler.Reconcile(existing, fresh, mergedAliases, retracted, today);

                // RECORDS NO SOURCE ASSERTED THIS RUN never passed the enrichment chain or the
                // override pass -- both run on the fresh list -- and the reconciler carries them
                // forward untouched. They are still part of the archive this run writes, so they
                // get here what the archive can give them from what they say about themselves:
                // a role from the classifier and the field overrides. Done BEFORE the ledger
                // reads their identity keys, because an override that clears a stand-in hex
                // moves the key, and the ledger must see the key that is actually written.
                Func<IReadOnlyList<PaintRecord>, List<PaintRecord>>? applyOverrides = null;
                if (rosterKeys is not null)
                {
                    applyOverrides = unseen =>
                    {
                        (List<PaintRecord> finished, RosterOverrides applied) = OverrideApplier.ApplyToArchivedByAnyName(
                            unseen, brandSlug, overridesPath, rosterKeys.NamesAnother);
                        rosterKeys.Matched.UnionWith(applied.Matched);
                        violations.AddRange(applied.Violations);
                        return finished;
                    };
                }
                reconciled = reconciled with
                {
                    Records = FinishUnseen(reconciled, adapter, brandSlug, overridesPath, applyOverrides),
                };

                // A roster decides the barcodes of its own releases. Elsewhere one that was first
                // published on the wrong paint is taken off it once the right paint has it.
                if (pending.Roster is null)
                    reconciled = reconciled with { Records = MisplacedBarcodes.Remove(reconciled.Records) };

                if (pending.Roster is { } coveringRoster && rosterKeys is not null)
                {
                    // A KEY THAT NAMES NO RECORD applies to nothing, and nothing else would say so.
                    foreach (string key in OverrideApplier.Keys(overridesPath, brandSlug)
                        .Where(k => !rosterKeys.Matched.Contains(k)).Order(StringComparer.Ordinal))
                    {
                        Console.WriteLine($"  {brandSlug}: overrides.yaml key '{key}' names no record of the brand, "
                            + "by its name or a name it has had, so it applies to nothing");
                    }

                    // RECORDS NO RELEASE COVERS take their status from the roster's storefront
                    // evidence (UncoveredRecords), and are reported every run.
                    UncoveredResult uncovered = UncoveredRecords.Apply(
                        brandSlug, reconciled.Records, coveringRoster,
                        OverrideApplier.DiscontinuationKeys(overridesPath, brandSlug), rosterKeys.NamesAnother);
                    reconciled = reconciled with { Records = uncovered.Records };
                    foreach (string change in uncovered.Changes)
                        Console.WriteLine($"  {change}");
                    if (uncovered.Uncovered.Count > 0)
                    {
                        Console.WriteLine($"  {brandSlug}: {uncovered.Uncovered.Count} record(s) are covered by no roster release, so "
                            + "GW evidence states none of their statuses ("
                            + string.Join(", ", uncovered.Uncovered.GroupBy(r => r.Status
                                    + (string.IsNullOrWhiteSpace(r.StatusBasis) ? "" : $", {r.StatusBasis}"))
                                .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}: {g.Count()}"))
                            + ")" + (verbose ? ":" : "; --verbose lists them"));
                        if (verbose)
                        {
                            foreach (PaintRecord r in uncovered.Uncovered)
                                Console.WriteLine($"    {r.Id} '{r.Name}' [{r.Details.Set}] {r.Status}");
                        }
                    }
                }

                List<PaintRecord> finalRecords;
                if (authoritativeRun && pending.Roster is not null)
                {
                    // ROSTER BRANDS ARE OUTSIDE THE LIVENESS LEDGER: their status is the roster's,
                    // decided from GW evidence with a basis and a date, so nothing here may flag or
                    // reactivate them, and the entries an earlier run left are taken out whole
                    // (PruneOrphans would keep them: it prunes only what a healthy run did not see).
                    IReadOnlyList<string> removed = LedgerMaintenance.RemoveSource(ledger, brandSlug);
                    if (removed.Count > 0)
                        Console.WriteLine($"  {brandSlug}: {removed.Count} liveness ledger record(s) removed (status comes from its roster)");
                    finalRecords = reconciled.Records.ToList();
                }
                else if (authoritativeRun)
                {
                    var seenLedgerKeys = reconciled.SeenKeys
                        .Select(k => $"{brandSlug}/{k}").ToHashSet(StringComparer.Ordinal);
                    var knownLedgerKeys = reconciled.Records
                        .Select(p => $"{brandSlug}/{adapter.IdentityKey(p)}").ToList();
                    var currentlyFlagged = reconciled.Records
                        .Where(p => p.Status == "suspected-discontinued")
                        .Select(p => $"{brandSlug}/{adapter.IdentityKey(p)}")
                        .ToHashSet(StringComparer.Ordinal);

                    // A brand whose fresh scrape came back implausibly smaller than its
                    // last-good count (per the ledger) is treated as unhealthy: it must not
                    // drive miss-flagging this run, and it is excluded from orphan GC below.
                    int priorCount = priorCounts.GetValueOrDefault(brandSlug);
                    bool healthy = pending.Succeeded && !LedgerMaintenance.IsImplausibleDrop(priorCount, pending.Paints.Count);

                    // Orphan-GC bookkeeping: every reconciled record's ledger key is "live"
                    // regardless of this brand's health (pruning is separately gated per-source
                    // via prunableSources below).
                    foreach (string key in knownLedgerKeys)
                        liveLedgerKeys.Add(key);
                    if (healthy)
                        prunableSources.Add(brandSlug);
                    else
                        prunableSources.Remove(brandSlug);

                    LivenessUpdate live = LivenessUpdater.Apply(
                        ledger, brandSlug, sourceSucceeded: healthy, scrapedCount: pending.Paints.Count,
                        seenKeys: seenLedgerKeys, knownKeysForSource: knownLedgerKeys,
                        today: today, currentlyFlaggedKeys: currentlyFlagged);
                    ledger = live.Ledger;

                    // Apply auto-flag / reactivation status transitions onto the records.
                    finalRecords = reconciled.Records.Select(p =>
                    {
                        string lk = $"{brandSlug}/{adapter.IdentityKey(p)}";
                        if (live.Flagged.Contains(lk) && p.Status == "current")
                            // A paint that vanished from the source has genuinely-unknown availability,
                            // not whatever it last reported.
                            return p with { Status = "suspected-discontinued", Availability = "unknown" };
                        if (live.Reactivated.Contains(lk) && p.Status == "suspected-discontinued")
                            return p with { Status = "current" };
                        return p;
                    }).ToList();
                }
                else
                {
                    finalRecords = reconciled.Records.ToList();
                }

                // Ids that left with their records are retired BEFORE anything is minted, so a
                // record inserted this run can never be handed the id of one retracted this run.
                List<string>? retiredIds = PaintIdAssigner.Retire(loaded?.RetiredIds, existing, finalRecords);
                finalRecords = PaintIdAssigner.AssignMissing(brandSlug, finalRecords, retiredIds);

                IReadOnlyList<string> idViolations = IdInvariant.Violations(brandSlug, finalRecords, retiredIds);
                violations.AddRange(idViolations);
                idsValid &= idViolations.Count == 0;

                var archive = new BrandArchive
                {
                    Brand = pending.Brand,
                    BrandSlug = brandSlug,
                    // No source states a brand's own lifecycle, so it is carried from the archive
                    // as loaded (the archive-only pass below keeps the whole envelope anyway).
                    Status = loaded?.Status,
                    RenamedOn = loaded?.RenamedOn,
                    SucceededBy = loaded?.SucceededBy,
                    Source = pending.Source,
                    License = pending.License,
                    RetiredIds = retiredIds,
                    Paints = finalRecords,
                };

                // Not written yet -- see `archives` above.
                archives.Add(archive);
                totalPaints += finalRecords.Count;

                // EQUIVALENCES MUST SEE THE ARCHIVE, NOT THE WORKING LIST. `allCatalogs` was built
                // from the pre-reconciliation `paints` earlier in this run, so it still holds every
                // record `retract:` removes -- and the equivalence pass ran on it. Re-measured
                // 2026-08-11 on (brandSlug, name, set, productCode) against the archive AK's 194
                // category-duplicate retraction left: 204 sources and 933 match rows named a paint
                // that no longer exists. The 405 and 1,855 quoted here before read the same join
                // through the unquoted `productCode` scalars 3539f4e later fixed, where PyYAML
                // takes '040' for 32 -- a surplus of exactly the 201 false sources
                // YamlCatalogWriter.cs already names. A second full run agreeing could never have
                // caught that, because a systematic mis-read reproduces perfectly. Rebuilding from
                // `finalRecords` here is what makes the equivalence file a statement about the
                // published archive rather than about an intermediate: 0 dangling on both sides of
                // today's 8,461 records.
                var archivedCatalog = new BrandCatalog
                {
                    Brand = pending.Brand,
                    BrandSlug = brandSlug,
                    PaintCount = finalRecords.Count,
                    Paints = finalRecords.Select(PaintRecordMapper.ToPaint).ToList(),
                };
                int archivedIdx = allCatalogs.FindIndex(c => c.BrandSlug == brandSlug);
                if (archivedIdx >= 0) allCatalogs[archivedIdx] = archivedCatalog;
                else allCatalogs.Add(archivedCatalog);

                if (verbose) Console.WriteLine($"  {brandSlug}: {finalRecords.Count} archived records ({fresh.Count} fresh this run)");
            }

            // ARCHIVE-ONLY BRANDS. A brand no source produced this run -- two-thin-coats on any
            // run without --scrape, any brand whose source is down -- still has an archive file,
            // and the role facet, the field overrides and the invariant are properties of the
            // ARCHIVE, not of which sources happened to run. So every brand file this run did not
            // produce is loaded, given its roles and its overrides exactly as the unseen records
            // of a produced brand are (FinishArchived), checked, rewritten (byte-identical when
            // nothing changed, so no churn), and handed to the equivalence pass -- which then
            // sees the whole archive, as the comment above demands, rather than the subset this
            // run scraped. What it does NOT get is anything that needs the fresh path: minted
            // `additions:`, and the `aliases:`/`retract:` the reconciler applies. A --brand run
            // touches only its own file and skips this.
            if (string.IsNullOrEmpty(brandFilter))
            {
                string brandsDir = Path.Combine(outputDir, "brands");
                IEnumerable<string> brandFiles = Directory.Exists(brandsDir)
                    ? Directory.GetFiles(brandsDir, "*.yaml").OrderBy(f => f, StringComparer.Ordinal)
                    : [];
                foreach (string file in brandFiles)
                {
                    string slug = Path.GetFileNameWithoutExtension(file);
                    if (pendingBrands.ContainsKey(slug))
                        continue;
                    BrandArchive? archived = await BrandArchiveWriter.LoadArchiveAsync(file, cancellationToken);
                    if (archived is null)
                        continue;

                    // A roster-built archive is built from its roster and from nothing else. A brand
                    // whose Arcturus file the run parsed is refused in the finalization pass when
                    // the run has no roster for it. One no source produced lands here, where
                    // carrying it would freeze its statuses unseen: warhammer-colour, which has no
                    // Arcturus file, and citadel-colour on a run that parsed none for it (a --scrape
                    // run with no --source, or a --source without Citadel_Colour.md).
                    if (archived.Paints.Count(r => !string.IsNullOrWhiteSpace(r.ReleaseKey)) is > 0 and int keyed)
                        violations.Add(NoRosterViolation(slug, keyed));

                    // Seeded as loaded, like a produced brand. Nothing is inserted or retracted on
                    // this path, so there is nothing to mint or retire afterwards.
                    List<PaintRecord> seeded = PaintIdAssigner.AssignMissing(slug, archived.Paints, archived.RetiredIds);
                    List<PaintRecord> records = FinishArchived(seeded, slug, overridesPath);
                    IReadOnlyList<string> idViolations = IdInvariant.Violations(slug, records, archived.RetiredIds);
                    violations.AddRange(idViolations);
                    idsValid &= idViolations.Count == 0;
                    archives.Add(archived with { Paints = records });

                    allCatalogs.Add(new BrandCatalog
                    {
                        Brand = archived.Brand,
                        BrandSlug = slug,
                        PaintCount = records.Count,
                        Paints = records.Select(PaintRecordMapper.ToPaint).ToList(),
                    });

                    if (verbose)
                        Console.WriteLine($"  {slug}: {records.Count} archived records (not produced this run; roles and overrides applied)");
                }
            }

            // A full run holds every brand file in `archives` by now. A --brand run holds only its
            // own, so the other brand files are read as they are on disk, seeded as loaded the way a
            // full run would seed them, and used to resolve links and lifecycles only: this run
            // writes none of them.
            List<BrandArchive> unwritten = string.IsNullOrEmpty(brandFilter)
                ? []
                : await LoadUnwrittenBrandsAsync(outputDir, archives, cancellationToken);

            // THE BRAND'S OWN LIFECYCLE (former, renamed on, succeeded by) is the registry's, but
            // only once its successor is a brand the archive holds: the publisher refuses a
            // successor it cannot load, so before then the archive keeps what it had.
            var heldSlugs = archives.Concat(unwritten).Select(a => a.BrandSlug).ToHashSet(StringComparer.Ordinal);
            archives = [.. archives.Select(a => WithLifecycle(a, heldSlugs))];

            // WHAT KIND OF PAINT EACH RECORD IS, read off the finished record (PaintKinds).
            archives = [.. archives.Select(a => PaintKinds.Apply(a, harvestData))];
            violations.AddRange(archives.SelectMany(a => RoleInvariant.Violations(a.BrandSlug, a.Paints)));
            foreach (string note in archives.SelectMany(PaintKinds.UnnamedRanges))
                Console.WriteLine($"  {note}");

            // A RELABELLED POT IS THE SAME PAINT, and a resized one keeps its chart colour: such
            // records share it (RelabelColours).
            (archives, int relabelFills) = RelabelColours.Share(archives, unwritten);
            if (verbose && relabelFills > 0)
                Console.WriteLine($"Relabels and resizes: {relabelFills} record(s) took colour from another release of the same paint.");

            // LINEAGE IS LINKED, THEN CHECKED, ACROSS EVERY BRAND THE ARCHIVE WILL HOLD, because a
            // link may name a paint of another brand. Lineage is stated in ids, so both wait for
            // every id to pass.
            if (idsValid)
            {
                LineageLinkResult linked = LineageLinker.Link(
                    archives, unwritten, producedRosters, slug => OverrideApplier.DeclaredSuccessors(overridesPath, slug));
                archives = linked.Archives;
                violations.AddRange(linked.Violations);
                foreach (string note in linked.Notes)
                    Console.WriteLine($"  {note}");
                violations.AddRange(LineageInvariant.Violations([.. archives, .. unwritten]));
            }

            // A BARCODE MAY MOVE BETWEEN RECORDS, NEVER LEAVE THE ARCHIVE (BarcodeConservation).
            violations.AddRange(BarcodeConservation.Violations(loadedRosterRecords, [.. archives, .. unwritten]));

            // THE INVARIANTS FAIL THE RUN, before a single file is written.
            if (violations.Count > 0)
            {
                Console.Error.WriteLine($"Error: {violations.Count} violation(s) of the role, id, lineage, adoption or barcode invariant; nothing was written.");
                foreach (string violation in violations)
                    Console.Error.WriteLine($"  {violation}");
                return 1;
            }

            foreach (BrandArchive archive in archives)
                await BrandArchiveWriter.WriteAsync(archive, outputDir, cancellationToken);

            // Write manifest
            var manifest = new Manifest
            {
                ToolVersion = toolVersion,
                SourceRepo = "Arcturus5404/miniature-paints",
                Brands = brandSummaries
            };

            await YamlCatalogWriter.WriteManifestAsync(manifest, outputDir);

            // Orphan GC: only a full, authoritative run (no --sample, no --brand filter) may
            // prune the ledger — a sampled or brand-filtered run only observed a subset of
            // records/sources, so it must not conclude that anything unseen is gone.
            if (fullRun)
            {
                IReadOnlyList<string> pruned = LedgerMaintenance.PruneOrphans(ledger, liveLedgerKeys, prunableSources);
                if (verbose && pruned.Count > 0)
                    Console.WriteLine($"Ledger GC: pruned {pruned.Count} orphaned records.");
            }

            if (authoritativeRun)
                await LedgerStore.SaveAsync(ledgerPath, ledger, cancellationToken);

            Console.WriteLine($"Done! Generated catalog: {totalPaints} paints across {brandSummaries.Count} brands → {outputDir}");

            // Generate equivalences if requested
            if (generateEquivalences)
            {
                // The equivalence pass reads the archive exactly as written (relabel colours and
                // linked lineage included), brand by brand in the order the run met them.
                Dictionary<string, BrandArchive> written = archives.ToDictionary(a => a.BrandSlug, StringComparer.Ordinal);
                for (int i = 0; i < allCatalogs.Count; i++)
                {
                    if (written.TryGetValue(allCatalogs[i].BrandSlug, out BrandArchive? final))
                    {
                        allCatalogs[i] = allCatalogs[i] with
                        {
                            PaintCount = final.Paints.Count,
                            Paints = final.Paints.Select(PaintRecordMapper.ToPaint).ToList(),
                        };
                    }
                }

                if (verbose) Console.WriteLine("Computing paint equivalences (CIEDE2000 Delta E)...");

                var sw = System.Diagnostics.Stopwatch.StartNew();
                var finder = new EquivalenceFinder();
                EquivalencesFile equivalences = finder.FindEquivalences(allCatalogs);
                sw.Stop();

                await YamlCatalogWriter.WriteEquivalencesAsync(equivalences, outputDir);

                Console.WriteLine($"Equivalences: {equivalences.TotalEntries} entries computed in {sw.Elapsed.TotalSeconds:F1}s → equivalences.yaml");
            }

            return 0;
        });

        return await rootCommand.Parse(args).InvokeAsync();
    }

    /// <summary>
    /// The archive's own enrichment for records no source asserted this run: the role the
    /// classifier derives from what each record says about itself, then the field overrides
    /// (<see cref="OverrideApplier.ApplyToArchived"/>) -- the two steps the fresh path runs on a
    /// produced record, in the same order. The role is RECOMPUTED rather than backfilled where
    /// missing, so a rule change reaches these records exactly as it reaches live ones; an
    /// overridden role does not need the stored value to survive, because the override itself is
    /// re-applied right after.
    /// </summary>
    private static List<PaintRecord> FinishArchived(
        IReadOnlyList<PaintRecord> records, string brandSlug, string? overridesPath,
        Func<IReadOnlyList<PaintRecord>, List<PaintRecord>>? applyOverrides = null)
    {
        List<PaintRecord> classified = records
            .Select(r => r with { Role = RoleClassifier.Classify(brandSlug, r.Details.Set, r.Name, r.ProductCode) })
            .ToList();
        return applyOverrides?.Invoke(classified) ?? OverrideApplier.ApplyToArchived(classified, brandSlug, overridesPath).ToList();
    }

    /// <summary>
    /// The refusal for an archive whose records carry release keys -- one a roster built -- when
    /// the run has no roster for its brand.
    /// </summary>
    private static string NoRosterViolation(string brandSlug, int keyed) =>
        $"{brandSlug}: {keyed} archived record(s) carry a release key, so the brand is built from a roster, "
        + "and this run has none for it; pass --rosters";

    /// <summary>
    /// <see cref="FinishArchived"/> for the records of a produced brand that the reconciler
    /// carried forward without a fresh match -- everything whose identity key is not in
    /// <see cref="ReconcileResult{T}.SeenKeys"/> -- leaving the matched records, which already
    /// passed the fresh path, exactly as reconciled. Order is preserved. A roster brand passes its
    /// own override pass (<paramref name="applyOverrides"/>), which names a record by any name it
    /// has had.
    /// </summary>
    private static List<PaintRecord> FinishUnseen(
        ReconcileResult<PaintRecord> reconciled, PaintRecordAdapter adapter,
        string brandSlug, string? overridesPath, Func<IReadOnlyList<PaintRecord>, List<PaintRecord>>? applyOverrides = null)
    {
        List<PaintRecord> unseen = reconciled.Records
            .Where(r => !reconciled.SeenKeys.Contains(adapter.IdentityKey(r)))
            .ToList();
        if (unseen.Count == 0)
            return reconciled.Records.ToList();

        List<PaintRecord> finished = FinishArchived(unseen, brandSlug, overridesPath, applyOverrides);
        var result = new List<PaintRecord>(reconciled.Records.Count);
        int next = 0;
        foreach (PaintRecord r in reconciled.Records)
            result.Add(reconciled.SeenKeys.Contains(adapter.IdentityKey(r)) ? r : finished[next++]);
        return result;
    }

    /// <summary>
    /// One roster brand's override keys across its two passes (its fresh records, then the archived
    /// records no release matched): which key is another record's own name and set, and every key
    /// that named a record, for the report of the keys that named none.
    /// </summary>
    internal sealed class RosterOverrideKeys(Func<Paint, string, bool> namesAnother)
    {
        public Func<Paint, string, bool> NamesAnother { get; } = namesAnother;
        public HashSet<string> Matched { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// A roster brand's field overrides, applied to its fresh records once adoption has tied each
    /// release to its archived record. A key names a release by its fresh name and set, by a former
    /// name the roster gives it, or by the archived record's name or one of its former names (with
    /// either record's set), as <see cref="OverrideKeys"/> compares them: GW's spelling replaces
    /// the archive's, and adoption moves a record's set, so a key written for the record keeps
    /// naming it. Returns the paints and where each fresh name came from, for MergeRelease: the
    /// roster's nameSource, or <c>override</c> when an override renamed it.
    ///
    /// AN OVERRIDE THAT DISAGREES WITH THE ROSTER ABOUT STATUS is reported every run: the override
    /// wins (its record's basis becomes <c>override</c>), but GW's evidence said otherwise, and
    /// someone should look at why.
    /// </summary>
    internal static (List<Paint> Paints, IReadOnlyDictionary<string, string> NameSources) ApplyRosterOverrides(
        string brandSlug, IReadOnlyList<Paint> paints, IReadOnlyList<PaintRecord> archived, PaintRoster roster,
        string? overridesPath, RosterOverrideKeys keys, List<string> violations)
    {
        Dictionary<string, PaintRecord> holders = archived
            .Where(r => !string.IsNullOrWhiteSpace(r.ReleaseKey))
            .GroupBy(r => r.ReleaseKey!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        IEnumerable<(string Name, string Set)> AlsoKnownAs(Paint p)
        {
            foreach (string former in p.FormerNames ?? [])
                yield return (former, p.Set);
            if (p.ReleaseKey is null || !holders.TryGetValue(p.ReleaseKey, out PaintRecord? held))
                yield break;
            foreach (string name in (held.FormerNames ?? []).Prepend(held.Name))
            {
                yield return (name, held.Details.Set);
                yield return (name, p.Set);
            }
        }

        RosterOverrides applied = OverrideApplier.ApplyByAnyName(paints, brandSlug, overridesPath, AlsoKnownAs, keys.NamesAnother);
        keys.Matched.UnionWith(applied.Matched);
        violations.AddRange(applied.Violations);

        Dictionary<string, RosterRelease> byKey = roster.Releases.ToDictionary(r => r.ReleaseKey, StringComparer.Ordinal);
        var nameSources = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < applied.Paints.Count; i++)
        {
            Paint before = paints[i];
            Paint after = applied.Paints[i];
            nameSources[after.ReleaseKey!] = after.Name != before.Name
                ? NameSources.Override
                : byKey[after.ReleaseKey!].NameSource;
            if (PaintRecordMapper.CountsAsDiscontinued(after.Status) != after.IsDiscontinued)
            {
                Console.WriteLine($"  Override disagrees with the {brandSlug} roster: '{after.Name}' [{after.Set}] "
                    + $"({after.ReleaseKey}) is {after.Status} ({after.StatusBasis}) by GW evidence; overrides.yaml makes it "
                    + $"{(after.IsDiscontinued ? "discontinued" : "current")} (basis override)");
            }
        }
        return (applied.Paints, nameSources);
    }

    /// <summary>
    /// <paramref name="archive"/> with the lifecycle <see cref="BrandRegistry"/> states for its
    /// brand, when the registry states one and the successor is in <paramref name="heldSlugs"/>
    /// (a brand this run writes, or on a --brand run one it reads); otherwise unchanged, so a
    /// lifecycle no registry entry states (or one whose successor is not held yet) is carried as
    /// loaded.
    /// </summary>
    internal static BrandArchive WithLifecycle(BrandArchive archive, IReadOnlySet<string> heldSlugs)
    {
        BrandInfo? brand = BrandRegistry.GetBySlug(archive.BrandSlug);
        if (brand?.Status is null || brand.SucceededBy is null || !heldSlugs.Contains(brand.SucceededBy))
            return archive;
        return archive with { Status = brand.Status, RenamedOn = brand.RenamedOn, SucceededBy = brand.SucceededBy };
    }

    /// <summary>
    /// Every brand file under <paramref name="outputDir"/> that <paramref name="written"/> does not
    /// hold, loaded and seeded as loaded, in memory only. A --brand run passes them to
    /// <see cref="LineageInvariant"/> so that a link into a brand it did not produce still resolves;
    /// they are never written.
    /// </summary>
    private static async Task<List<BrandArchive>> LoadUnwrittenBrandsAsync(
        string outputDir, IReadOnlyCollection<BrandArchive> written, CancellationToken cancellationToken)
    {
        var writtenSlugs = written.Select(a => a.BrandSlug).ToHashSet(StringComparer.Ordinal);
        string brandsDir = Path.Combine(outputDir, "brands");
        var others = new List<BrandArchive>();
        if (!Directory.Exists(brandsDir))
            return others;

        foreach (string file in Directory.GetFiles(brandsDir, "*.yaml").OrderBy(f => f, StringComparer.Ordinal))
        {
            string slug = Path.GetFileNameWithoutExtension(file);
            if (writtenSlugs.Contains(slug))
                continue;
            BrandArchive? archived = await BrandArchiveWriter.LoadArchiveAsync(file, cancellationToken);
            if (archived is not null)
                others.Add(archived with { Paints = PaintIdAssigner.AssignMissing(slug, archived.Paints, archived.RetiredIds) });
        }
        return others;
    }
}
