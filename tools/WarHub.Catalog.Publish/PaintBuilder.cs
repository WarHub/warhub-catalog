using System.Text.RegularExpressions;
using WarHub.CatalogStore;

namespace WarHub.Catalog.Publish;

/// <summary>
/// Turns per-brand paint YAML + the cross-brand equivalences file into consolidated +
/// per-brand JSON. Publishes each paint under the <c>brand-slug/paint-slug</c> id the paint tool
/// stored on it, folds the (bidirectional) Delta-E equivalents into each paint, resolves lineage
/// across brands, and publishes each brand's lifecycle beside its paints.
/// </summary>
internal static partial class PaintBuilder
{
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex IsoDate();

    [GeneratedRegex("^[a-z0-9-]+$")]
    private static partial Regex BrandSlugGrammar();

    private sealed record Entry(string BrandSlug, string Brand, PaintYaml Paint);

    // Hex is part of the key because it is part of a paint's IDENTITY upstream
    // (PaintRecordAdapter.IdentityKey = set|name|productCode|hex). Without it, two records that
    // share brand|name|set|code but are DIFFERENT COLOURS -- a reformulation, or a colour
    // correction -- would be one key, and the equivalences file names its paints by this key
    // (measured: 2 real pairs, Kommando Khaki and Vallejo Viking Grey).
    // This needs NO regeneration of equivalences.yaml: every ref in that file already carries a
    // hex, it was just parsed and discarded (see EquivRef.Hex). Both sides normalize identically
    // via NormalizeHex so '#9B8C7B' and '#9b8c7b' are the same key.
    private static string NaturalKey(string brandSlug, string name, string set, string? code, string? hex) =>
        $"{brandSlug}|{name}|{set}|{code ?? ""}|{NormalizeHex(hex ?? "") ?? ""}";

    /// <summary>
    /// Assemble + write in one step, with no cross-catalog links. Kept for callers that publish
    /// paints on their own; <see cref="Publisher"/> uses the two phases separately so the barcode
    /// link pass can run between them.
    /// </summary>
    public static int Build(
        IReadOnlyList<BrandFile> brands,
        EquivFile? equivalences,
        Provenance prov,
        CatalogWriter writer) => Write(Assemble(brands, equivalences), prov, writer);

    /// <summary>
    /// Runs steps 0-5 (check the brands, flatten, check ids, fold equivalences, resolve and check
    /// lineage, materialize) and stops before serialization, so the cross-catalog link pass
    /// can stamp <c>productIds</c> on. The ids
    /// checked in step 2 are what the product side links AGAINST, so they have to be in hand
    /// before any link can be computed.
    /// </summary>
    public static PaintAssembly Assemble(IReadOnlyList<BrandFile> brands, EquivFile? equivalences)
    {
        // 0. The brands themselves: one file per slug, and a lifecycle that holds together.
        IReadOnlyList<BrandRecord> brandRecords = BrandRecords(brands);

        // 1. Flatten. A natural-key repeat is REFUSED: it used to be dropped silently, which
        // cost nothing while ids were recomputed every build, but with stored ids the dropped
        // record's id would vanish from the catalog. The paint tool cannot write one (its identity
        // key is a normalized form of the same fields), so a repeat means a hand-edited archive.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<Entry>();
        foreach (BrandFile brand in brands)
        {
            foreach (PaintYaml p in brand.Paints)
            {
                if (!seen.Add(NaturalKey(brand.BrandSlug, p.Name, p.Details.Set, p.ProductCode, p.Details.Hex)))
                {
                    throw new InvalidOperationException(
                        $"{Describe(brand.BrandSlug, p)} appears twice (same name, set, product code and hex)");
                }
                entries.Add(new Entry(brand.BrandSlug, brand.Brand, p));
            }
        }

        // 2. Ids are STORED, published verbatim, and never computed here. The paint tool seeds
        // them, mints one for each record it inserts and checks them before writing (see
        // WarHub.CatalogStore.PaintIds for the rule). Until 2026-12 this step recomputed every id
        // from the whole brand file on every build, so an id was a statement about the brand's
        // membership as much as about the paint: adding a second release of a bare-named paint
        // re-qualified the published bare id so that nobody kept it, and renaming a range moved
        // every id qualified by it. Minting here as a fallback would bring that back -- an id that
        // exists in no archive can be handed to a different paint by the next build -- so a record
        // without a valid id fails the build instead, as does an id that is malformed, filed under
        // another brand's prefix, or held by two records.
        var idByNaturalKey = new Dictionary<string, string>(StringComparer.Ordinal);
        var recordById = new Dictionary<string, PaintRecord>(StringComparer.Ordinal);
        var equivById = new Dictionary<string, Dictionary<string, (double DeltaE, string? Tier)>>(StringComparer.Ordinal);
        // Each record's lineage exactly as archived, for step 4; in the order records are met.
        var lineageSubjects = new List<PaintLineageSubject>(entries.Count);

        foreach (Entry e in entries)
        {
            if (PaintIds.Problem(e.Paint.Id, e.BrandSlug) is { } problem)
            {
                throw new InvalidOperationException($"{Describe(e.BrandSlug, e.Paint)}: {problem}");
            }
            string id = e.Paint.Id!;
            // A duplicate id here would SILENTLY DROP a paint via the dictionary write below.
            if (recordById.ContainsKey(id))
            {
                throw new InvalidOperationException(
                    $"duplicate paint id '{id}' -- two paints would publish under one id");
            }
            idByNaturalKey[NaturalKey(e.BrandSlug, e.Paint.Name, e.Paint.Details.Set, e.Paint.ProductCode, e.Paint.Details.Hex)] = id;
            lineageSubjects.Add(new PaintLineageSubject(
                e.BrandSlug, id, e.Paint.Name, e.Paint.Details.Set,
                e.Paint.Supersedes, e.Paint.SupersededBy, Describe(e.BrandSlug, e.Paint)));
            equivById[id] = new Dictionary<string, (double, string?)>(StringComparer.Ordinal);
            recordById[id] = new PaintRecord(
                Id: id,
                Brand: e.Brand,
                Category: e.Paint.Category,
                Role: Trimmed(e.Paint.Role),
                Range: string.IsNullOrWhiteSpace(e.Paint.Details.Set) ? null : e.Paint.Details.Set,
                Name: e.Paint.Name,
                Hex: NormalizeHex(e.Paint.Details.Hex),
                Type: e.Paint.Details.Type,
                Finish: e.Paint.Details.Finish,
                VolumeMl: e.Paint.Details.VolumeMl,
                WeightG: e.Paint.Details.WeightG,
                Container: e.Paint.Details.Container,
                ProductCode: e.Paint.ProductCode,
                Ean: e.Paint.Ean,
                AdditionalEans: e.Paint.AdditionalEans is { Count: > 0 } extra ? extra : null,
                ImageUrl: Trimmed(e.Paint.ImageUrl),
                PriceGbp: e.Paint.PriceGbp,
                PriceUsd: e.Paint.PriceUsd,
                PriceEur: e.Paint.PriceEur,
                PriceCad: e.Paint.PriceCad,
                Status: e.Paint.Status,
                Availability: e.Paint.Availability,
                SoldSeparately: e.Paint.SoldSeparately,
                Colourless: e.Paint.Colourless,
                // Still the archive's values here (ids, or transitional `{Name}|{Set}` keys);
                // resolved and checked in step 4, rewritten to ids in step 5.
                Supersedes: e.Paint.Supersedes is { Count: > 0 } prior ? prior : null,
                SupersededBy: Trimmed(e.Paint.SupersededBy),
                Equivalents: [], // filled below
                FormerNames: e.Paint.FormerNames is { Count: > 0 } former ? former : null,
                HexBasis: HexBasis(e),
                Gradient: Gradient(e),
                ColourFamily: Trimmed(e.Paint.Details.ColourFamily),
                ColourGroup: Trimmed(e.Paint.Details.ColourGroup),
                Tone: e.Paint.Details.Tone,
                Skus: Skus(e),
                StatusBasis: Trimmed(e.Paint.StatusBasis),
                StatusDate: Trimmed(e.Paint.StatusDate),
                Introduced: Trimmed(e.Paint.Introduced),
                Lineage: Trimmed(e.Paint.Lineage));
        }

        // 3. Fold equivalences in, bidirectionally (keep the smallest Delta-E per pair).
        if (equivalences is not null)
        {
            foreach (EquivEntry entry in equivalences.Equivalences)
            {
                if (!TryResolve(idByNaturalKey, entry.Source, out string sourceId))
                {
                    continue;
                }

                foreach (EquivMatch match in entry.Matches)
                {
                    if (!TryResolve(idByNaturalKey, match.Paint, out string matchId) || matchId == sourceId)
                    {
                        continue;
                    }

                    Link(equivById, sourceId, matchId, match.DeltaE, match.Tier);
                    Link(equivById, matchId, sourceId, match.DeltaE, match.Tier);
                }
            }
        }

        // 4. Lineage, resolved to ids across ALL brands and checked (WarHub.CatalogStore.PaintLineage).
        // Every link must name exactly one other paint, of any brand -- a Citadel Colour pot is
        // superseded by its Warhammer Colour relabel -- and the two directions must agree: A
        // supersededBy B exactly when B supersedes A. A link that names nothing, several paints or
        // the record itself, and a pair whose halves disagree, FAIL THE BUILD: consumers dereference
        // these ids, dropping a link silently (what this step did until 2026-12) hid the fault, and
        // publishing either half of a disagreeing pair would be a guess.
        //
        // Agreement is not guaranteed by the one overrides.yaml declaration a pair comes from. It
        // holds only once lineage is linked over the whole finished brand, and the paint tool links
        // only the records a source produced in that run: a full, clean run whose predecessor lost
        // its upstream row leaves that predecessor's supersededBy without the successor's back-link
        // (measured 2026-12-20). The tool refuses to write such an archive, by checking this same
        // rule beside its role and id invariants (LineageInvariant), so a failure here means the
        // archive was edited by hand or written by a tool without that check.
        PaintLineageResult lineage = PaintLineage.Resolve(lineageSubjects);
        if (lineage.Problems.Count > 0)
            throw new InvalidOperationException(string.Join(Environment.NewLine, lineage.Problems));

        // 5. Materialize records with sorted equivalents and the lineage as ids.
        for (int i = 0; i < lineageSubjects.Count; i++)
        {
            string id = lineageSubjects[i].Id;
            var eq = equivById[id]
                .Select(kv => new PaintEquivalent(kv.Key, kv.Value.DeltaE, kv.Value.Tier))
                .OrderBy(x => x.DeltaE)
                .ThenBy(x => x.Id, StringComparer.Ordinal)
                .ToList();

            recordById[id] = recordById[id] with
            {
                Equivalents = eq,
                Supersedes = lineage.Links[i].Supersedes,
                SupersededBy = lineage.Links[i].SupersededBy,
            };
        }

        return new PaintAssembly(recordById, brandRecords);
    }

    /// <summary>
    /// Step 6: partition by brand, write consolidated + partitions + index. A partition is the
    /// brand whose slug prefixes its paints' ids -- not the display name, which two brand files
    /// could share -- and every brand file gets one, with its lifecycle record beside the paints.
    /// </summary>
    public static int Write(PaintAssembly assembly, Provenance prov, CatalogWriter writer)
    {
        ILookup<string, PaintRecord> recordsByBrand = assembly.Records
            .ToLookup(r => r.Id[..r.Id.IndexOf('/')], StringComparer.Ordinal);
        var byBrand = assembly.Brands
            .Select(b => (Brand: b, Paints: recordsByBrand[b.Key].OrderBy(r => r.Id, StringComparer.Ordinal).ToList()))
            .ToList();

        var allPaints = byBrand.SelectMany(b => b.Paints)
            .OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        int total = allPaints.Count;

        writer.Write("paints.json", "paint-catalog", "paint-catalog", null, total,
            new PaintCatalogDocument
            {
                Version = prov.Version,
                GeneratedAt = prov.GeneratedAt,
                GitCommit = prov.GitCommit,
                Counts = new Dictionary<string, int> { ["paints"] = total, ["brands"] = byBrand.Count },
                Source = prov.SourceFor("paints.json"),
                Brands = assembly.Brands is { Count: > 0 } brandList ? brandList : null, // never []
                Paints = allPaints,
            });

        var indexEntries = new List<IndexEntry>();
        foreach ((BrandRecord brand, List<PaintRecord> paints) in byBrand)
        {
            string relPath = $"paints/by-brand/{brand.Key}.json";
            writer.Write(relPath, "paint-catalog", "paint-catalog-partition", brand.Key, paints.Count,
                new PaintCatalogDocument
                {
                    Kind = "paint-catalog-partition",
                    Version = prov.Version,
                    GeneratedAt = prov.GeneratedAt,
                    GitCommit = prov.GitCommit,
                    Partition = new Partition("brand", brand.Key, brand.Label),
                    Brand = brand,
                    Counts = new Dictionary<string, int> { ["paints"] = paints.Count },
                    Source = prov.SourceFor(relPath),
                    Paints = paints,
                });
            indexEntries.Add(new IndexEntry(brand.Key, brand.Label, paints.Count, relPath,
                Status: brand.Status, RenamedOn: brand.RenamedOn, SucceededBy: brand.SucceededBy,
                Predecessors: brand.Predecessors));
        }

        writer.Write("paints/index.json", "index", "paint-index", null, total,
            new IndexDocument
            {
                Kind = "paint-index",
                Version = prov.Version,
                GeneratedAt = prov.GeneratedAt,
                PartitionType = "brand",
                Total = total,
                Partitions = indexEntries,
            });

        return total;
    }

    /// <summary>
    /// Step 0: one <see cref="BrandRecord"/> per brand file, ordered by key, after checking what
    /// the lifecycle claims: a slug no other file uses; a status that is <c>former</c> or absent;
    /// <c>renamedOn</c> and <c>succeededBy</c> both present exactly when the brand is former; a
    /// successor that is another loaded brand; and no succession loop. Predecessors are derived.
    /// </summary>
    private static IReadOnlyList<BrandRecord> BrandRecords(IReadOnlyList<BrandFile> brands)
    {
        var bySlug = new Dictionary<string, BrandFile>(StringComparer.Ordinal);
        foreach (BrandFile b in brands)
        {
            if (!BrandSlugGrammar().IsMatch(b.BrandSlug))
                throw new InvalidOperationException($"brand '{b.Brand}': brandSlug '{b.BrandSlug}' does not match ^[a-z0-9-]+$");
            if (!bySlug.TryAdd(b.BrandSlug, b))
                throw new InvalidOperationException($"two brand files declare brandSlug '{b.BrandSlug}'");
        }

        foreach (BrandFile b in brands)
        {
            string where = $"paints/brands/{b.BrandSlug}.yaml";
            string? status = Trimmed(b.Status), renamedOn = Trimmed(b.RenamedOn), successor = Trimmed(b.SucceededBy);
            if (status is not (null or "former"))
                throw new InvalidOperationException($"{where}: brand status '{status}' is neither 'former' nor absent");
            bool former = status is "former";
            if (former != (renamedOn is not null) || former != (successor is not null))
            {
                throw new InvalidOperationException(
                    $"{where}: a former brand states both renamedOn and succeededBy and a current brand neither "
                    + $"(status '{status ?? "current"}', renamedOn '{renamedOn}', succeededBy '{successor}')");
            }
            if (renamedOn is not null && !IsoDate().IsMatch(renamedOn))
                throw new InvalidOperationException($"{where}: renamedOn '{renamedOn}' is not a YYYY-MM-DD date");
            if (successor == b.BrandSlug)
                throw new InvalidOperationException($"{where}: the brand is succeeded by itself");
            if (successor is not null && !bySlug.ContainsKey(successor))
                throw new InvalidOperationException($"{where}: succeeded by '{successor}', which is not a loaded brand");
        }

        foreach (BrandFile b in brands)
        {
            var chain = new List<string> { b.BrandSlug };
            for (string? next = Trimmed(b.SucceededBy); next is not null; next = Trimmed(bySlug[next].SucceededBy))
            {
                if (chain.Contains(next, StringComparer.Ordinal))
                    throw new InvalidOperationException($"brand succession loops: {string.Join(" -> ", chain)} -> {next}");
                chain.Add(next);
            }
        }

        ILookup<string, string> predecessors = brands
            .Where(b => Trimmed(b.SucceededBy) is not null)
            .ToLookup(b => Trimmed(b.SucceededBy)!, b => b.BrandSlug, StringComparer.Ordinal);
        return [.. bySlug.Values
            .OrderBy(b => b.BrandSlug, StringComparer.Ordinal)
            .Select(b => new BrandRecord(
                b.BrandSlug, b.Brand, Trimmed(b.Status) ?? "current", Trimmed(b.RenamedOn), Trimmed(b.SucceededBy),
                predecessors[b.BrandSlug].Order(StringComparer.Ordinal).ToList() is { Count: > 0 } prior ? prior : null))];
    }

    /// <summary>
    /// The record's SKUs, ordered by code, refusing any whose barcode is not also the record's
    /// <c>ean</c> or one of its <c>additionalEans</c>: the barcode index and every barcode consumer
    /// read only those two fields, so a barcode published only inside a SKU would be one no scan
    /// resolves.
    /// </summary>
    private static List<PaintSku>? Skus(Entry e)
    {
        if (e.Paint.Skus is not { Count: > 0 } skus)
            return null;

        var barcodes = new HashSet<string>(StringComparer.Ordinal);
        if (Trimmed(e.Paint.Ean) is { } primary)
            barcodes.Add(primary);
        foreach (string extra in e.Paint.AdditionalEans ?? [])
            barcodes.Add(extra.Trim());

        var codes = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<PaintSku>(skus.Count);
        foreach (PaintSkuYaml s in skus)
        {
            string where = Describe(e.BrandSlug, e.Paint);
            string code = Trimmed(s.Code) ?? throw new InvalidOperationException($"{where}: a SKU without a code");
            if (!codes.Add(code))
                throw new InvalidOperationException($"{where}: SKU {code} is listed twice");
            string? ean = Trimmed(s.Ean);
            if (ean is not null && !barcodes.Contains(ean))
            {
                throw new InvalidOperationException(
                    $"{where}: SKU {code}'s barcode {ean} is in neither ean nor additionalEans, so no barcode lookup would find it");
            }
            result.Add(new PaintSku(code, ean, Trimmed(s.Region), Trimmed(s.Introduced), Trimmed(s.Withdrawn)));
        }
        return [.. result.OrderBy(s => s.Code, StringComparer.Ordinal)];
    }

    /// <summary>
    /// The record's gradient with each stop's hex normalized like <c>hex</c>, refusing one that is
    /// not a gradient: an axis other than horizontal/vertical, fewer than two stops, a stop
    /// without a colour, or positions outside 0..1 or out of order.
    /// </summary>
    private static PaintGradient? Gradient(Entry e)
    {
        if (e.Paint.Details.Gradient is not { } g)
            return null;

        string where = Describe(e.BrandSlug, e.Paint);
        if (g.Axis is not ("horizontal" or "vertical"))
            throw new InvalidOperationException($"{where}: gradient axis '{g.Axis}' is neither horizontal nor vertical");
        if (g.Stops is not { Count: >= 2 })
            throw new InvalidOperationException($"{where}: a gradient needs at least two stops");

        var stops = new List<GradientStop>(g.Stops.Count);
        double previous = 0;
        foreach (GradientStopYaml s in g.Stops)
        {
            if (s.Pos < previous || s.Pos > 1)
                throw new InvalidOperationException($"{where}: gradient stop at {s.Pos} is outside 0..1 or out of order");
            string hex = NormalizeHex(s.Hex ?? "")
                ?? throw new InvalidOperationException($"{where}: gradient stop at {s.Pos} has no colour");
            stops.Add(new GradientStop(s.Pos, hex));
            previous = s.Pos;
        }
        return new PaintGradient(g.Axis, stops);
    }

    /// <summary>The basis of the record's hex, refusing a value outside the vocabulary the schema
    /// declares; absent whenever the hex is, because a basis of no colour describes nothing.</summary>
    private static string? HexBasis(Entry e)
    {
        string? basis = Trimmed(e.Paint.Details.HexBasis);
        if (basis is null || NormalizeHex(e.Paint.Details.Hex) is null)
            return null;
        return HexBases.Contains(basis)
            ? basis
            : throw new InvalidOperationException(
                $"{Describe(e.BrandSlug, e.Paint)}: hexBasis '{basis}' is not one of {string.Join(", ", HexBases.Order(StringComparer.Ordinal))}");
    }

    private static readonly HashSet<string> HexBases =
        new(StringComparer.Ordinal) { "gw-tile", "svg-fill", "chart", "override" };

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Names one archive record in an error: brand file, name and set.</summary>
    private static string Describe(string brandSlug, PaintYaml p) =>
        $"paints/brands/{brandSlug}.yaml: '{p.Name}' [{p.Details.Set}]"
        + (string.IsNullOrEmpty(p.ProductCode) ? "" : $" {p.ProductCode}");

    private static bool TryResolve(Dictionary<string, string> map, EquivRef refr, out string id) =>
        map.TryGetValue(NaturalKey(refr.BrandSlug, refr.Name, refr.Set, refr.ProductCode, refr.Hex), out id!);

    private static void Link(
        Dictionary<string, Dictionary<string, (double, string?)>> adjacency,
        string from, string to, double deltaE, string? tier)
    {
        Dictionary<string, (double, string?)> neighbors = adjacency[from];
        if (!neighbors.TryGetValue(to, out (double DeltaE, string? Tier) existing) || deltaE < existing.DeltaE)
        {
            neighbors[to] = (deltaE, tier);
        }
    }

    private static string? NormalizeHex(string hex)
    {
        string h = hex.Trim().ToLowerInvariant();
        // Harvested additions can carry no colour yet (hex unknown until an override or a
        // swatch-extraction pass fills it) -- publish them with NO hex property at all
        // (null serializes as omitted), never "" or a bare "#": the schema pattern applies
        // only when the property is present.
        if (h.Length == 0)
            return null;
        return h.StartsWith('#') ? h : $"#{h}";
    }
}

/// <summary>
/// Paints built and keyed by their stored id, but not yet serialized -- the handoff between
/// <see cref="PaintBuilder.Assemble"/> and <see cref="PaintBuilder.Write"/> -- with the brands they
/// belong to. Brand partitions and the consolidated order are derived at write time.
/// </summary>
internal sealed class PaintAssembly(Dictionary<string, PaintRecord> recordById, IReadOnlyList<BrandRecord> brands)
{
    public IEnumerable<PaintRecord> Records => recordById.Values;

    /// <summary>Every brand file's lifecycle record, ordered by key.</summary>
    public IReadOnlyList<BrandRecord> Brands => brands;

    /// <summary>
    /// Rewrites every record. Records are immutable, so a link pass replaces them rather than
    /// mutating them; keys are snapshotted first so the dictionary is not enumerated while written.
    /// </summary>
    public void MapRecords(Func<PaintRecord, PaintRecord> map)
    {
        foreach (string id in recordById.Keys.ToList())
        {
            recordById[id] = map(recordById[id]);
        }
    }
}
