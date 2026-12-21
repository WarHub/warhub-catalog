namespace WarHub.PaintCatalog.Tool.Tests.Integration;

/// <summary>
/// A miniature of the 2026 GW relabel, in the formats the real run reads: a Citadel Colour archive
/// as it stood before rosters (stored ids and barcodes, no release keys), the two rosters of spec
/// #252 section 1.6, a gw-tiles swatch file, overrides and a liveness ledger. The records are
/// invented, though several of their codes and barcodes are GW's own, not always on the paint GW
/// gives them; the tests rely only on the fixture agreeing with itself.
///
/// What it holds, and which test leans on it:
/// <list type="bullet">
/// <item>Abaddon Black: archived with the relabel's ROW and JUC barcodes, which the Warhammer Colour
/// roster now holds -- the barcodes MOVE (adoption tier 1a).</item>
/// <item>Baal Red: a Contrast relabel pair; the Citadel record has the hex, the Warhammer one a
/// gw-tile gradient and a colour family, and each takes what the other has (tier 1a).</item>
/// <item>Nuln Oil: the 2022 Shade resize, 24 ml (adopted by an additional ean, tier 1b) superseded by
/// a fresh 18 ml release, itself superseded by its relabel.</item>
/// <item>Lahmian Medium: adopted by its product code (tier 2), colourless.</item>
/// <item>Mephiston Red: adopted by name and set (tier 3); suspected discontinued by GW evidence, and
/// an override says current.</item>
/// <item>Troll Slayer Orange: GW now spells it Trollslayer Orange, so only overrides.yaml `adopt:`
/// can tie the two.</item>
/// <item>Old Foundation: no release covers it; it is carried as archived.</item>
/// <item>Tone Pro: two tones of the Gnarlwood group (one with a gw-tile hex), an upcoming tone, and
/// the two Tech Pro mediums.</item>
/// </list>
/// </summary>
internal static class GwRosterFixture
{
    public const string CitadelArchive = """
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
          role: colour
          firstSeen: '2026-07-10'
          ean: '5011921026814'
          additionalEans:
          - '5011921100011'
          - '5011921200018'
          details:
            set: Base
            r: 35
            g: 31
            b: 32
            hex: '#231F20'
            volumeMl: 12
            container: pot
            type: Base
            finish: Matte
        - name: Baal Red
          id: citadel-colour/baal-red
          category: paint
          status: current
          availability: unknown
          role: colour
          firstSeen: '2026-07-10'
          ean: '5011921300015'
          details:
            set: Contrast
            r: 156
            g: 27
            b: 33
            hex: '#9C1B21'
            volumeMl: 18
            container: pot
            type: Contrast
            finish: Matte
        - name: Lahmian Medium
          id: citadel-colour/lahmian-medium
          category: paint
          status: current
          availability: unknown
          colourless: true
          role: medium
          firstSeen: '2026-07-10'
          productCode: '99189956099'
          details:
            set: Technical
            r: 0
            g: 0
            b: 0
            hex: ''
            volumeMl: 24
            container: pot
            type: Technical
            finish: Matte
        - name: Mephiston Red
          id: citadel-colour/mephiston-red
          category: paint
          status: current
          availability: unknown
          role: colour
          firstSeen: '2026-07-10'
          details:
            set: Base
            r: 150
            g: 12
            b: 9
            hex: '#960C09'
            volumeMl: 12
            container: pot
            type: Base
            finish: Matte
        - name: Nuln Oil
          id: citadel-colour/nuln-oil
          category: paint
          status: current
          availability: unknown
          role: colour
          firstSeen: '2026-07-10'
          additionalEans:
          - '5011921400012'
          details:
            set: Shade
            r: 20
            g: 20
            b: 20
            hex: '#141414'
            volumeMl: 24
            container: pot
            type: Shade
            finish: Matte
        - name: Old Foundation
          id: citadel-colour/old-foundation
          category: paint
          status: discontinued
          availability: out_of_stock
          role: colour
          firstSeen: '2026-07-10'
          details:
            set: Foundation (discontinued)
            r: 90
            g: 90
            b: 90
            hex: '#5A5A5A'
            volumeMl: 12
            container: pot
            type: Base
            finish: Matte
        - name: Troll Slayer Orange
          id: citadel-colour/troll-slayer-orange
          category: paint
          status: current
          availability: unknown
          role: colour
          firstSeen: '2026-07-10'
          details:
            set: Layer
            r: 240
            g: 100
            b: 20
            hex: '#F06414'
            volumeMl: 12
            container: pot
            type: Layer
            finish: Matte

        """;

    public const string CitadelRoster = """
        # Generated by tools/acquisition/scripts/gen_gw_paint_roster.py from GW evidence. Do not edit:
        # correct the evidence or data/paints/overrides.yaml instead.
        brand: Citadel Colour
        brandSlug: citadel-colour
        releases:
        - releaseKey: gw:21-03/base/12ml
          lineage: gw:21-03
          name: Mephiston Red
          nameSource: trade
          set: Base
          volumeMl: 12
          status: suspected-discontinued
          statusBasis: absent-from-gw-storefront
          statusDate: '2026-11-01'
          productCode: '99189950003'
          skus:
          - {code: '99189950003'}
        - releaseKey: gw:21-25/base/12ml
          lineage: gw:21-25
          name: Abaddon Black
          nameSource: storefront
          set: Base
          volumeMl: 12
          status: discontinued
          statusBasis: superseded
          statusDate: '2026-03-06'
          introduced: '2019-06-01'
          productCode: '99189950025'
          ean: '5011921026814'
          skus:
          - {code: '99189950025', ean: '5011921026814', introduced: '2019-06-01', withdrawn: '2026-03-06'}
          supersededBy: {brandSlug: warhammer-colour, releaseKey: gw:21-25/base/12ml, reason: relabel}
        - releaseKey: gw:22-04/layer/12ml
          lineage: gw:22-04
          name: Trollslayer Orange
          nameSource: storefront
          set: Layer
          volumeMl: 12
          status: current
          statusBasis: gw-storefront
          productCode: '99189951004'
          skus:
          - {code: '99189951004', listed: true}
        - releaseKey: gw:24-12/shade/18ml
          lineage: gw:24-12
          name: Nuln Oil
          nameSource: storefront
          set: Shade
          volumeMl: 18
          status: discontinued
          statusBasis: superseded
          statusDate: '2026-03-06'
          introduced: '2022-06-11'
          productCode: '99189953012'
          ean: '5011921400029'
          skus:
          - {code: '99189953012', ean: '5011921400029', introduced: '2022-06-11', withdrawn: '2026-03-06'}
          supersedes:
          - {brandSlug: citadel-colour, releaseKey: gw:24-12/shade/24ml, reason: resize}
          supersededBy: {brandSlug: warhammer-colour, releaseKey: gw:24-12/shade/18ml, reason: relabel}
        - releaseKey: gw:24-12/shade/24ml
          lineage: gw:24-12
          name: Nuln Oil
          nameSource: storefront
          set: Shade
          volumeMl: 24
          status: discontinued
          statusBasis: superseded
          statusDate: '2022-06-11'
          productCode: '99189953112'
          ean: '5011921400012'
          skus:
          - {code: '99189953112', ean: '5011921400012', withdrawn: '2022-06-11'}
          supersededBy: {brandSlug: citadel-colour, releaseKey: gw:24-12/shade/18ml, reason: resize}
        - releaseKey: gw:27-08/technical/24ml
          lineage: gw:27-08
          name: Lahmian Medium
          nameSource: storefront
          set: Technical
          volumeMl: 24
          status: current
          statusBasis: gw-trade
          productCode: '99189956099'
          skus:
          - {code: '99189956099'}
          colourless: true
        - releaseKey: gw:29-67/contrast/18ml
          lineage: gw:29-67
          name: Baal Red
          nameSource: storefront
          set: Contrast
          volumeMl: 18
          status: discontinued
          statusBasis: superseded
          statusDate: '2026-03-06'
          productCode: '99100092967'
          ean: '5011921300015'
          skus:
          - {code: '99100092967', ean: '5011921300015', withdrawn: '2026-03-06'}
          supersededBy: {brandSlug: warhammer-colour, releaseKey: gw:29-67/contrast/18ml, reason: relabel}

        """;

    public const string WarhammerRoster = """
        # Generated by tools/acquisition/scripts/gen_gw_paint_roster.py from GW evidence. Do not edit:
        # correct the evidence or data/paints/overrides.yaml instead.
        brand: Warhammer Colour
        brandSlug: warhammer-colour
        releases:
        - releaseKey: gw:20-021/tone-pro/12ml
          lineage: gw:20-021
          name: Gnarlwood 1
          nameSource: storefront
          set: Tone Pro
          volumeMl: 12
          status: current
          statusBasis: gw-storefront
          introduced: '2026-10-24'
          productCode: '99189961216'
          ean: '5011921275571'
          skus:
          - {code: '99189961216', ean: '5011921275571', region: ROW, introduced: '2026-10-24', listed: true}
          colourFamily: Brown
          colourGroup: Gnarlwood
          tone: 1
        - releaseKey: gw:20-022/tone-pro/12ml
          lineage: gw:20-022
          name: Gnarlwood 2
          nameSource: storefront
          set: Tone Pro
          volumeMl: 12
          status: current
          statusBasis: gw-storefront
          introduced: '2026-10-24'
          productCode: '99189961217'
          ean: '5011921275588'
          skus:
          - {code: '99189961217', ean: '5011921275588', region: ROW, introduced: '2026-10-24', listed: true}
          colourFamily: Brown
          colourGroup: Gnarlwood
          tone: 2
        - releaseKey: gw:20-031/tone-pro/12ml
          lineage: gw:20-031
          name: Carmine Blades 1
          nameSource: trade
          set: Tone Pro
          volumeMl: 12
          status: upcoming
          statusBasis: gw-code-map
          productCode: '99189961226'
          skus:
          - {code: '99189961226', region: ROW}
        - releaseKey: gw:20-151/tone-pro/12ml
          lineage: gw:20-151
          name: Blending Medium
          nameSource: storefront
          set: Tone Pro
          volumeMl: 12
          status: current
          statusBasis: gw-storefront
          productCode: '99189961366'
          skus:
          - {code: '99189961366', region: ROW, listed: true}
          colourless: true
        - releaseKey: gw:20-152/tone-pro/12ml
          lineage: gw:20-152
          name: Shading Medium
          nameSource: storefront
          set: Tone Pro
          volumeMl: 12
          status: current
          statusBasis: gw-storefront
          productCode: '99189961367'
          skus:
          - {code: '99189961367', region: ROW, listed: true}
          colourless: true
        - releaseKey: gw:21-25/base/12ml
          lineage: gw:21-25
          name: Abaddon Black
          nameSource: storefront
          set: Base
          volumeMl: 12
          status: current
          statusBasis: gw-storefront
          introduced: '2026-03-06'
          productCode: '99189960025'
          ean: '5011921100011'
          additionalEans: ['5011921200018']
          skus:
          - {code: '56189960025', ean: '5011921200018', region: JUC}
          - {code: '99189960025', ean: '5011921100011', region: ROW, introduced: '2026-03-06', listed: true}
          colourFamily: Black
          supersedes:
          - {brandSlug: citadel-colour, releaseKey: gw:21-25/base/12ml, reason: relabel}
        - releaseKey: gw:24-12/shade/18ml
          lineage: gw:24-12
          name: Nuln Oil
          nameSource: storefront
          set: Shade
          volumeMl: 18
          status: current
          statusBasis: gw-storefront
          introduced: '2026-03-06'
          productCode: '99189963012'
          ean: '5011921400036'
          skus:
          - {code: '99189963012', ean: '5011921400036', region: ROW, listed: true}
          colourFamily: Black
          supersedes:
          - {brandSlug: citadel-colour, releaseKey: gw:24-12/shade/18ml, reason: relabel}
        - releaseKey: gw:29-67/contrast/18ml
          lineage: gw:29-67
          name: Baal Red
          nameSource: storefront
          set: Contrast
          volumeMl: 18
          status: current
          statusBasis: gw-storefront
          introduced: '2026-09-25'
          productCode: '99189960259'
          ean: '5011921262489'
          skus:
          - {code: '99189960259', ean: '5011921262489', region: ROW, introduced: '2026-09-25', listed: true}
          colourFamily: Red
          imageUrl: https://example.invalid/99189960259_CONTRAST_BAAL_RED_18ML.jpg
          supersedes:
          - {brandSlug: citadel-colour, releaseKey: gw:29-67/contrast/18ml, reason: relabel}

        """;

    /// <summary>The gw-tiles chart's output: a measured gradient for Baal Red, a calibrated hex for Gnarlwood 1.</summary>
    public const string WarhammerSwatches = """
        warhammer-colour:
          release:gw:29-67/contrast/18ml:
            code: '99189960259'
            method: gw-tile
            chart: gw-tiles
            layout: vertical
            sample: '#A01C22'
            gradient:
              axis: vertical
              stops:
              - {pos: 0.0, hex: '#D23A3A'}
              - {pos: 0.5, hex: '#A01C22'}
              - {pos: 1.0, hex: '#5A0A10'}
          release:gw:20-021/tone-pro/12ml:
            code: '99189961216'
            hex: '#5A3A22'
            method: gw-tile
            chart: gw-tiles
            layout: flat
        """;

    public const string Overrides = """
        adopt:
          citadel-colour:
            "Troll Slayer Orange|Layer": gw:22-04/layer/12ml
        additions:
          citadel-colour:
          - name: Hexwraith Flame
            set: Contrast
            productCode: '99189960060'
        citadel-colour:
          "Mephiston Red|Base":
            isDiscontinued: false
        """;

    public const string Ledger = """
        schemaVersion: 1
        sources:
          citadel-colour:
            lastRun: '2026-12-13'
            lastGoodRun: '2026-12-13'
            lastRunSucceeded: true
            productCount: 7
          vallejo:
            lastRun: '2026-12-13'
            lastGoodRun: '2026-12-13'
            lastRunSucceeded: true
            productCount: 3
        records:
          citadel-colour/base|abaddon black||#231f20:
            lastSeen: '2026-12-13'
            missStreak: 0
          citadel-colour/layer|troll slayer orange||#f06414:
            lastSeen: '2026-11-01'
            missStreak: 2
          vallejo/model color|black|70.950|#000000:
            lastSeen: '2026-12-13'
            missStreak: 0
        """;

    // Arcturus still lists Citadel Colour; a roster brand's Arcturus file must be skipped whole.
    public const string CitadelArcturus = """
        # Citadel Colour

        |Name|Set|R|G|B|Hex|
        |---|---|---|---|---|---|
        |Arcturus Only|Base|1|2|3|![#010203](https://placehold.co/15x15/010203/010203.png) `#010203`|
        """;

    /// <summary>A temp tree with every input laid out; delete <see cref="Root"/> afterwards.</summary>
    public sealed record Layout(string Root, string Source, string Output, string Rosters, string Swatches, string OverridesPath, string LedgerPath)
    {
        public string BrandFile(string slug) => Path.Combine(Output, "brands", $"{slug}.yaml");

        public string[] Args(params string[] extra) =>
        [
            "--source", Source, "--output", Output, "--rosters", Rosters, "--swatches", Swatches,
            "--overrides", OverridesPath, "--liveness", LedgerPath, .. extra,
        ];
    }

    public static Layout Create(string vallejoSample, string? warhammerRoster = null)
    {
        string root = Path.Combine(Path.GetTempPath(), $"paint-cli-roster-{Guid.NewGuid():N}");
        var layout = new Layout(root, Path.Combine(root, "src"), Path.Combine(root, "out"), Path.Combine(root, "rosters"),
            Path.Combine(root, "swatches"), Path.Combine(root, "overrides.yaml"), Path.Combine(root, "state", "paint-liveness.yaml"));
        foreach (string dir in new[] { layout.Source, Path.Combine(layout.Output, "brands"), layout.Rosters, layout.Swatches, Path.GetDirectoryName(layout.LedgerPath)! })
            Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(layout.Source, "Vallejo.md"), vallejoSample);
        File.WriteAllText(Path.Combine(layout.Source, "Citadel_Colour.md"), CitadelArcturus);
        File.WriteAllText(layout.BrandFile("citadel-colour"), CitadelArchive);
        File.WriteAllText(Path.Combine(layout.Rosters, "citadel-colour.yaml"), CitadelRoster);
        File.WriteAllText(Path.Combine(layout.Rosters, "warhammer-colour.yaml"), warhammerRoster ?? WarhammerRoster);
        File.WriteAllText(Path.Combine(layout.Swatches, "warhammer-colour.yaml"), WarhammerSwatches);
        File.WriteAllText(layout.OverridesPath, Overrides);
        File.WriteAllText(layout.LedgerPath, Ledger);
        return layout;
    }
}
