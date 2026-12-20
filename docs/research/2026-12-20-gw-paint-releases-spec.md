# Spec #252: GW paint brands, releases and the evidence that decides them

Date: 2026-12-20, written against `main` at `9180c0b` (2026-12-17), before the code. This is the
design the issue #252 stack implements: the maintainer's decisions (section 0), the files GW's
evidence is kept in and the rosters built from it (section 1), the paint archive model (2), the GW
brands in the paint tool (3), the publisher (4), colour (5), and CI and docs (6). Code comments cite
it as "spec #252 section N" and "decision 0.N".

It records what was decided and specified on that date. Where the code departs from it, measurement
said so: the code states the rule it follows, and the commit that made the change says why. The main
departures are listed in section 7. The current rules are stated in data/paints/README.md,
docs/adjudication.md and docs/OBJECTIVES.md.

## 0. What the maintainer decided

1. **Two GW paint brands.** `citadel-colour` ("Citadel Colour") keeps its slug and every published
   id; it is a *former* brand renamed on 2026-03-06, succeeded by `warhammer-colour` ("Warhammer
   Colour"), which holds the 2026 relabelled pots (new ROW `99…` and JUC `56…` codes and barcodes)
   and everything GW released under the new label since. Old barcodes keep resolving to the Citadel
   record; a consumer can see that it is the same paint as the newer Warhammer Colour record through
   a shared `lineage` and `supersedes`/`supersededBy` ids that cross brands.
2. **Tone Pro is a set inside `warhammer-colour`** (`set: Tone Pro`), 150 pots = 30 colour groups x
   tones 1-5 (tone 1 darkest, 5 lightest, per GW's announcement), plus the two Tech Pro mediums
   (colourless, role medium, set `Tone Pro`, names `Blending Medium` / `Shading Medium`).
3. **One record per release.** A new record when the brand label changes (Citadel -> Warhammer), the
   pot size changes (2022 Shades 24 -> 18 ml) or the range changes (Technical -> Contrast). A
   code-only change (the 2022 mass re-code, regional ROW/JUC variants) stays on the same record, as
   SKU history. Name-only renames become `formerNames`.
4. **GW evidence decides status**, reversibly, with a basis and a date.
5. **Colour**: GW storefront tiles (flat -> hex; SVG -> exact hex; Contrast/Shade gradients -> a
   gradient field, and a hex only when a per-set calibration against archive hexes passes), GW's
   `colourFamily` (paintColourRange) on every coloured record. Relabelled Warhammer records share
   the colour of their Citadel predecessor.
6. No backwards compatibility is owed (no external consumers), but OBJECTIVES binds: never drop
   evidence or a published barcode; refuse rather than guess. Paint ids become stored and stable
   from this work on.
7. **Read everything, publish carefully** (maintainer, 2026-12-20). Download and read every public
   file GW lists (price lists, planograms and packaging included) and use everything the catalog can
   use. What is not published: wholesale/dealer prices, rows dated after the run (unreleased
   products or prices), and undated codes no other GW source attests. Say it as a publication policy
   ("not published", "takes no value from"), never as a ban ("never read/download/request"); no list
   of titles or names decides what may be fetched. Price lists are read for retail prices only
   (section 1.4).

## 1. Data contracts

### 1.1 GW trade register sidecar (written by the trade strategy)

`data/evidence/products/mfr-gw-trade/register.jsonl` — every dated row of every GW InsertDelete
register (Insertions, Deletions, Code Changes), for ALL products (not only paint), INCLUDING the
13-digit pack-code / 14-digit case-GTIN rows that `_clean_ean` drops from observations today. One
JSON object per line, keys sorted, LF, file sorted by `(unitCode, date, event, oldUnitCode or "",
packSuffix or "")`.

```json
{"caseGtin":"99189953017069","date":"2022-06-13","description":"SHADE: NULN OIL (24ML) (6-PACK)","event":"delete","module":"BS:F","packCode":"9918995301706","packSuffix":"06","ssc":"24-14","unitCode":"99189953017","workbook":"InsertDelete18.05.2026.xlsx"}
{"date":"2026-03-09","description":"L: TROLLSLAYER ORANGE 12ML ROW X6","event":"recode","oldCaseGtin":"99189951208063","oldPackCode":"9918995120806","oldSsc":"22-03","oldUnitCode":"99189951208","packCode":"9918995130106","caseGtin":"99189951301061","packSuffix":"06","ssc":"22-03","unitCode":"99189951301","workbook":"…"}
{"date":"2026-05-18","description":"…","ean":"9781836092940","event":"delete","ssc":"…","unitCode":"…","workbook":"…"}
```
Rules: `event` in insert|delete|recode|recode-from|recode-to. 13-digit code -> `unitCode = d[:11]`,
`packCode = d`, `packSuffix = d[11:]`; 10/11-digit code -> `unitCode = _code(v, known)`, no pack
fields. 14-digit barcode -> `caseGtin` only if its GS1 check digit is valid and `gtin[:13] ==
packCode`; 13-digit barcode -> `ean` via `_clean_ean`. Dates via `_as_date` (day-first), future
dates dropped exactly as the strategy does now. Identity recodes (old == new) are dropped. Half-rows
(blank old OR blank new code) are paired when `(date, ssc)` matches exactly one opposite half; a
half that pairs with nothing is KEPT as a one-sided event, `recode-to` (only the new side:
`unitCode` = the code that starts) or `recode-from` (only the old side: `unitCode` = the code that
stops), counted in a stat. Never drop a dated GW fact. Keys with null values are omitted.
**Append-only union**: dedupe key `(event, unitCode, packSuffix, date, oldUnitCode)`; `workbook` =
the first register that stated the fact (first written wins), so an existing line is never rewritten
when GW restates it; a row GW stops restating is kept forever. Written by the runner only after the
contract passes (see 1.3). Resolve/categorize never read it (`EvidenceStore.load_all` reads only
`observations.jsonl`).

### 1.2 GW trade inventory sidecar

`data/evidence/products/mfr-gw-trade/inventory.yaml` — overwritten each live run: every spreadsheet
in the media listing, sorted by `file_url`: `{fileName, title?, fileUrl, date, status, reason?,
sheets?: {<sheet>: {kind, state, header?}}}`. `kind` is a recognised kind or `unrecognised`; `state`
is the sheet state (visible | hidden | veryHidden); `header` (the detected header cells, strings
only) is listed for unrecognised sheets so a person can see what the file holds. Status in `parsed |
unrecognised | duplicate | deferred | error`: `deferred` = beyond `--budget` this run;
`unrecognised` = no sheet matches a known layout, including formats openpyxl cannot open. The
tripwire test (`tests/test_repo_data.py`) fails only on what needs a person: an unrecognised sheet
whose header names a barcode column (Barcode / EAN / GTIN / 条码 / 条形码: a barcode file we do not
read), an `error` whose reason is a parse failure (a download failure is retried by the next run and
only reported), a `parsed` file with no recognised sheet, or a malformed entry. Measured 2026-12-20:
the three planograms and Product packaging have no barcode column (packaging holds material weights;
T150's hidden `Retail` sheet lists undated codes no other GW source attests), so they list as
unrecognised without tripping and nothing from them is published.

### 1.3 Runner sidecar mechanism

`StrategyResult` gains `sidecars: dict[str, Sidecar]` (name -> rows + mode `union-jsonl` |
`replace-yaml`). `run_source` writes them under `data/evidence/products/<id>/` after
`_check_contract` and beside `store.save`. CI already ships whole evidence directories, so no
workflow staging change is needed.

### 1.4 Trade observations (unchanged shape, more rows)

Workbooks are chosen by **sheet signature**, not file name: every spreadsheet in the listing is
downloaded (no list of titles or names decides that; `scope.filePatterns` and
`scope.excludeTitlePatterns` are both retired); byte-identical payloads (sha256) are skipped as
`duplicate`; each sheet is routed by its header to a known kind (register insert/delete, code
changes, unit barcodes, rebrand map, rebrand hobby, trade range, China order form, **tone pro**:
`{SKU, Individual Barcode}` + `Product Description`, `SSC`, and the four **price-list** layouts,
read for retail prices only, with the 12-digit EAN check-digit rebuild and the rule for the month a
price change takes effect, both stated in `gw_trade_sheets.py`). Excel float cells
(`5.011921270095E12`) are read as integers in `_clean_ean` and `_code`. New columns: `Module` (was
`Trade range`), `Old SS Code` (was `Old SSC Code`). `Module` / `Trade range` / `Trade Range` are
shelf-fixture codes (BS:F, E:P210, ...): they go to the hint `tradeModule`, never `tradeCategory`,
which comes only from category columns (China Order Form `Category (ENG)`, price-list `Race`). Pack
columns (`Pack SKU`, `Pack Barcode`, `Pack Code`, `Barcode (6-Pack)`, `New Pack SKU`, `New pack
barcode`) become hints `packCode` / `caseGtin` on the unit's observation (`caseGtin` only when it
equals packCode + a valid GS1 check digit); `Type` becomes `tradeType`. The snapshot extract stores
identifier cells (codes, barcodes) as digit strings, never floats. Tone Pro workbook rows become
ordinary observations (the Hobby sheet's brushes/tools too):

```json
{"key":"mfr-gw-trade:99189961266","sku":"99189961266","ean":"5011921275878","name":"TN: BLACKSTONE VOID 1 12ML ROW","hints":{"sheets":["Paint"],"sscCode":"20-121","volumeMl":12}}
```

`filePatterns` is removed from the descriptor.

### 1.5 Storefront observations (`mfr-gw-webstore-paints`)

`key mfr-gw-webstore-paints:<pimKey>`, `sku <pimKey>` (11 digits), `name` = storefront name with
whitespace collapsed (e.g. `Contrast: Baal Red`, `Tone Pro: Blackstone Void 1`, `Etherium Blue`),
`url`, `imageUrl` (first image, absolute), `priceGbp`, `availability`. Hints:
- `category: paint`; `line` = paintType[0] (kept); `lines` = sorted paintType (ALWAYS present).
- `colourFamily` = paintColourRange (absent exactly on the colourless items). (Renamed from
  `colourRange`.)
- `volumeMl` + `volumeSource` (`features` | `description` | `image`), description parsed (`in a 12ml
  pot`).
- `toneGroup` (str) and `tone` (int 1-5) for `^Tone Pro:\s+(?P<group>.+?)\s+(?P<tone>[1-5])$` names.
- `imageCodes: {row, juc}` only when the image file name starts `99\d{9}_56\d{9}_` with equal last 9
  digits.
- `listingKey` = sku with the trailing `-<pimKey>` removed (stable across GW re-codes).
- `launchDate`, `lastChanceToBuy`, `availableWhileStocksLast`, `statusCode` as today. `full_sweep =
  bool(entries) and not capped and reported_nbhits == products_seen` (details no longer gate it), so
  `missStreak` counts weeks a listing has been absent. Review fixes (2026-12-20): `full_sweep` also
  requires every hit to be attributable (`skipped_no_product_code == 0`, a deliberate tightening); a
  failed refresh (404, server error, parse miss) of a slug whose detail is cached keeps the cached
  detail and counts `refreshMisses` (capped: stop refreshing, keep the record); the first 404 of a
  run re-probes the buildId and retries once if it changed; a given-up slug keeps its listing
  snapshot and is queued again when the listing changes; cached details of slugs absent from a
  partial roster are carried forward (pruned only on a full sweep); `requiredFieldRates.imageUrl` is
  0.98 with an `image_missing` stat; when GW's own size statements disagree (features vs description
  vs tile) no `volumeMl` is emitted, a `volumeClaims` hint lists each statement, and
  `volume_sources_disagree` counts it.

### 1.6 GW paint roster (written by `tools/acquisition/scripts/gen_gw_paint_roster.py`)

`data/paints/rosters/<brandSlug>.yaml`, one file per GW brand (`citadel-colour`,
`warhammer-colour`). A **pure, deterministic function of committed GW evidence**
(`mfr-gw-trade/observations.jsonl`, `mfr-gw-trade/register.jsonl`,
`mfr-gw-webstore-paints/observations.jsonl`); it never reads `data/paints/brands/**` (data-ci.yml's
rule: no test may require the paint and product pipelines to agree). Absent inputs degrade (e.g. no
storefront evidence -> status rule 5). The script declares `EVIDENCE_SOURCES = ("mfr-gw-trade",
"mfr-gw-webstore-paints")`. It runs in catalog-acquire's integrate job (after carry-over) and by
hand: `uv run --with pyyaml python tools/acquisition/scripts/gen_gw_paint_roster.py`.

```yaml
# Generated by tools/acquisition/scripts/gen_gw_paint_roster.py from GW evidence. Do not edit:
# correct the evidence or data/paints/overrides.yaml instead.
brand: Warhammer Colour
brandSlug: warhammer-colour
releases:
- releaseKey: gw:29-67/contrast/18ml
  lineage: gw:29-67
  name: Baal Red
  nameSource: storefront          # storefront | trade
  set: Contrast
  volumeMl: 18
  status: current                 # current | upcoming | suspected-discontinued | discontinued
  statusBasis: gw-storefront
  introduced: '2026-09-25'        # omitted when unknown
  productCode: '99189960259'
  ean: '5011921262489'
  additionalEans: ['5011921263196']
  skus:
  - {code: '56189960259', ean: '5011921263196', region: JUC}
  - {code: '99189960259', ean: '5011921262489', region: ROW, introduced: '2026-09-25', listed: true}
  colourFamily: Red
  imageUrl: https://www.warhammer.com/app/resources/catalog/product/920x950/99189960259_56189960259_CONTRAST_BAAL_RED_18ML.jpg
  supersedes:
  - {brandSlug: citadel-colour, releaseKey: gw:29-67/contrast/18ml, reason: relabel}
```
Optional per-release keys: `statusDate`, `colourless: true`, `colourGroup`, `tone`, `supersededBy`,
`formerNames`. Null/empty keys are omitted. Releases sorted by `releaseKey`; `skus` by code; lists
never empty. LF, written with the repo's YAML dumper conventions (see `gen_paint_harvest.py`).

**SKU universe.** Every 11-digit unit code with a paint SSC prefix that appears in any GW trade
observation, register event, or storefront observation. Paint SSC prefixes (a map in the script,
measured on the evidence): `20` Tone Pro, `21` Base, `22` Layer, `23` Dry, `24` Shade, `27`
Technical, `28` Air, `29` Contrast, `62` Spray. Set from the prefix, except a SKU in the Tone Pro
workbook or whose storefront `lines` contains `Tone Pro` -> `Tone Pro`.

**Brand.** `warhammer-colour` when the code is a `New SKU` of the Warhammer Colour code map (the
rebrand map sheet), is in the Tone Pro workbook, or its trade/register description carries a
`ROW`/`JUC` region token; otherwise `citadel-colour`. The rule is measured against the storefront
and tile evidence, every code it classifies differently is reported, and the rule is fixed rather
than special-casing codes.

**Release grouping.** `(brand, ssc, set, volumeMl)`; `releaseKey = gw:<ssc>/<slug(set)>/<volume>ml`;
`lineage = gw:<ssc>`. Volume from hints (`volumeMl`), the description (`(24ML)`, `18ML`), the
storefront; a SKU with no attested volume joins the only release of its `(brand, ssc, set)`, else it
is refused (stat + report line). Region: description token `ROW`/`JUC`, or code prefix `56` -> JUC,
`80` -> ROE; omitted for pre-2026 single-region codes. `productCode` = the listed ROW SKU, else the
newest ROW/unsplit SKU, else the lowest code; `ean` = that SKU's EAN; `additionalEans` = the other
SKUs' EANs (sorted). A barcode belongs to exactly one release (refuse and report a barcode claimed
by two).

**Names.** (1) storefront name of a listed SKU in the release, with a leading range prefix stripped
(`Base:`, `Layer:`, `Shade:`, `Contrast:`, `Air:`, `Dry:`, `Spray:`, `Technical:`, `Technical
Crackle:`, `Technical Texture:`, `Tone Pro:`, `Tech Pro:`; measured 2026-12-19: Dry, Spray and `Air
Caste Thinner` carry none) -> `nameSource: storefront`; (2) else the storefront name of the newest
listed release in the same lineage -> storefront; (3) else the trade/register description with range
prefix, size, pack and region tokens removed, title-cased without breaking apostrophes (`Garaghak's
Sewer`) -> `nameSource: trade`. Other distinct storefront names seen for the release ->
`formerNames`.

**Dates.** SKU `introduced` = earliest register `insert`, recode-in (the new side of a `recode`) or
`recode-to` date; else the trade observation's release-date hint (price lists' `Global Release Date`
/ `Release Date`, the China Order Form's `Release Date (Global)`; Tone Pro: 2026-10-24 on all 152).
SKU `withdrawn` = latest register `delete`, recode-away (the old side of a `recode`) or
`recode-from` date when later than its latest start. Release `introduced` = earliest SKU introduced;
else, for the first release of a lineage only, the storefront `launchDate`.

**Listed SKU.** A storefront observation lists its pimKey, EXCEPT when `imageCodes.row` differs from
the pimKey and GW evidence links the two (a register recode, a rebrand-map row): then it lists the
`imageCodes` pair, because the tile shows the pot GW now sells under a listing it never re-keyed
(measured 2026-12-19: 55 of 477, Air 45, Technical 6, Base 2, Contrast 2). Report every disagreement
without such a link instead of guessing.

**Status** (first rule that applies):
1. any SKU listed in the latest storefront sweep (`missStreak == 0`) -> `current`, basis
   `gw-storefront`.
2. every SKU withdrawn (delete/recode-away after its last insert) or every SKU's trade observation
   `archived` -> `discontinued`; basis `superseded` when the release has a successor, else
   `gw-register` (or `gw-trade` when only `archived` says so); `statusDate` = latest withdrawal date
   (omit if unknown).
3. no SKU ever on sale (no register insert, no storefront observation, no current-role trade list)
   but assigned in a GW code map (rebrand map New SKU, Tone Pro workbook) -> `upcoming`, basis
   `gw-code-map`.
4. storefront evidence exists and the release is not listed (absent >= 3 sweeps, or never listed) ->
   `suspected-discontinued`, basis `absent-from-gw-storefront`, `statusDate` = last storefront
   sighting, else the earliest storefront `firstSeen` in evidence.
5. otherwise -> `current`, basis `gw-trade`. (missStreak 1-2 = still current: a grace period, like
   the paint ledger's threshold of 3.)

**Supersession.** (a) code level: register recodes and trade `hints.supersedes` mapped through SKU
-> release; when the two releases differ, link them with `reason` = `relabel` (brands differ) |
`resize` (volume differs) | `range` (set differs). (b) within one `(brand, lineage, set)`, releases
of different volume ordered by `introduced`/`withdrawn` are linked `resize` when unambiguous. Both
directions are written (`supersedes` on the newer, `supersededBy` on the older). A release has at
most one `supersededBy`; report conflicts.

**colourFamily** per release from its storefront observation, else lineage-wide (same SSC).
**colourless: true** when the lineage has storefront evidence and none of it carries `colourFamily`.
**colourGroup/tone** from storefront `toneGroup`/`tone`. **imageUrl** from the listed SKU's
observation.

## 2. Paint archive model (C#; `tools/WarHub.PaintCatalog.Tool/Models/PaintRecord.cs`)

YAML key order (property order) — every new field nullable, lists `List<T>` and never empty:
```
Name, Id, Category, Status, StatusBasis, StatusDate, Availability, SoldSeparately, Colourless, Role,
FirstSeen, Introduced, ReleaseKey, Lineage, FormerNames, ProductCode, Ean, AdditionalEans, Skus, ImageUrl,
PriceGbp, PriceUsd, PriceEur, PriceCad, Supersedes, SupersededBy, Details
Details: Set, R, G, B, Hex, HexBasis, Gradient, ColourFamily, ColourGroup, Tone, VolumeMl, WeightG, Container, Type, Finish
PaintSku: Code, Ean, Region, Introduced, Withdrawn
PaintGradient: Axis (horizontal|vertical), Stops: List<GradientStop{Pos (double, 3 dp), Hex}>
BrandArchive: Brand, BrandSlug, Status (former|null), RenamedOn, SucceededBy, Source, License, RetiredIds, Paints
```
- `Supersedes` (List<string>) and `SupersededBy` (string) hold **ids** (`brand/slug`), possibly of
  another brand. `ReleaseKey` is archive-only (not published).
- `Status` vocabulary: `current | upcoming | suspected-discontinued | discontinued`. `StatusBasis`
  vocabulary: `gw-storefront | gw-register | gw-trade | gw-code-map | superseded |
  absent-from-gw-storefront | override`. Non-roster brands leave StatusBasis/StatusDate null.
- Strict archive loading: an unknown key in a brand file throws (no more silent erasure).
  `PaintRecordMapper` round trip Paint <-> PaintRecord is lossless for every field (reflection
  test). The `migrate` subcommand and PaintMigrator are deleted.

### 2.1 Stored, stable ids (every brand)
- `Id` on every record, e.g. `citadel-colour/abaddon-black-base`. Pattern `^[a-z0-9-]+/[a-z0-9-]+$`,
  prefix == brandSlug, unique; checked by an `IdInvariant` beside `RoleInvariant` (violation ->
  write nothing).
- `Slug.Make` and the publisher's id algorithm move to `WarHub.CatalogStore` (shared). `Slug.Make`
  drops `Normalize(FormD)` so every host produces what production (InvariantGlobalization) publishes
  today (`Olivgrün Base` -> `olivgr-n-base`).
- Seeding: when a loaded archive has records without `Id`, run today's publisher algorithm over the
  archive **as loaded** (before reconcile). By construction this equals today's published ids (8,521
  of 8,521, checked against a reference publish of 9180c0b).
- Minting (records still without an id after reconcile): the bare `brand/slug(name)` when no other
  record of the brand shares that slug and the id is not taken; otherwise qualify by `-slug(set)`,
  then `-slug(code)`, then `-hex`, then `-slug(releaseKey)`, until untaken. Taken = stored ids +
  `RetiredIds` + ids minted this run. A stored id never changes. For a brand with no stored ids this
  IS today's algorithm.
- `RetiredIds`: ids of records that left the archive (retract) are appended (sorted, distinct) and
  never reused.
- Publisher publishes the stored id verbatim and throws on a missing/invalid/duplicate id or a
  natural-key repeat.

## 3. GW brands in the paint tool (C#)
- `BrandRegistry` keyed by slug: `BrandInfo(DisplayName, Slug, ArcturusFile?, Status?, RenamedOn?,
  SucceededBy?)`; add `Warhammer Colour`/`warhammer-colour` (no Arcturus file); citadel-colour gets
  `former`, `2026-03-06`, `warhammer-colour`. Classifiers/VolumeTable keyed by slug; Citadel arms
  apply to both GW slugs. Tone Pro: role colour, type `Standard`, finish `Matte` unless the existing
  vocabulary says otherwise; Tech Pro mediums: role medium, colourless (from the roster).
- `--rosters <dir>`: a brand with a roster file takes its fresh records from the roster, NOT from
  Arcturus (its Arcturus file is skipped) and NOT from the barcode bridge. The bridge retires with
  it, whole, so every PR of the stack stays consistent: `--barcodes`, `BarcodeEnricher`,
  `gen_paint_barcodes.py` and its tests, `data/paints/barcodes/`, and paint-catalog-update.yml's
  bridge step and tool arguments (`--barcodes ...` -> `--rosters data/paints/rosters`); a bridge
  test that still states a true rule is ported. No VolumeEnricher (roster volume is authoritative),
  no Vallejo EAN, no harvest. Overrides and swatches still apply.
- Identity: `IdentityKey` = `release:` + Normalize(ReleaseKey) when ReleaseKey is set; composite
  otherwise.
- First-contact adoption (roster brands only), before reconcile: archive records of the same brand
  without ReleaseKey are matched to releases by tier: (1a) record `ean` in release barcodes, (1b)
  record `additionalEans` intersect release barcodes, (2) record productCode in release SKU codes,
  (3) Normalize(name) + Normalize(set minus " (discontinued)"); each tier accepts only pairs unique
      in both directions among the still-unmatched; adoption stamps ReleaseKey. Escape hatch:
      overrides section `adopt: {<slug>: {"<Name>|<Set>": <releaseKey>}}`. Refuse the run (write
      nothing) when an unadopted release has an unadopted archive twin with the same normalized
      name+set.
- MergeRelease (fresh roster record onto archive record): Status/StatusBasis/StatusDate, Lineage,
  Skus, Introduced, ColourFamily/ColourGroup/Tone, ProductCode, Set, Volume and **Ean/AdditionalEans
  from fresh (authoritative, may shrink)**; Hex/RGB/Gradient from fresh only when fresh has one;
  Name from fresh when `nameSource: storefront` and it differs under Normalize (old name ->
  FormerNames), otherwise keep the archive name; Id and FirstSeen kept. Non-roster brands keep
  today's Merge (sticky discontinued, barcode union).
- Barcode conservation: every barcode a roster-brand record held when loaded must be held by some
  paint record (any brand) in the output, else fail and write nothing (barcodes MOVE Citadel ->
  Warhammer).
- Roster brands are outside the liveness ledger (status comes from the roster); their old ledger
  entries are pruned.
- LineageLinker (after all brands are final, before invariants): resolves roster supersession
  (brandSlug + releaseKey), override `supersededBy: Name|Set` (same brand; override wins) and stored
  ids into ids; writes both directions; fails on a dangling target.
- Relabel colour sharing: for a `relabel` pair (same lineage, set, volume; different brand) fill an
  empty hex/RGB, gradient or colourFamily of either record from the other.
- Equivalences skip pairs that share a non-null `lineage`.
- `SwatchApplier` keys a roster record by `release:<ReleaseKey>` (else today's `Name|Set|Code`),
  fills an empty hex as today, and fills `Gradient` whenever the record has none.
- `Details.HexBasis` (added by the GW-brands layer; published as `hexBasis`, a schema enum): the
  basis of the hex when the tool knows it. SwatchApplier records the entry's `method` (`gw-tile` |
  `svg-fill`) or `chart` for every other chart kind on each hex it fills; an override that sets a
  hex records `override`; every other hex leaves it null (unknown, never guessed). It lets the
  swatch generator tell its own fills from genuine reference hexes, and tells consumers where a
  colour came from.
- An override that changes a roster record's status sets basis `override`; the tool reports every
  such disagreement with the roster.

## 4. Publisher and schema (`tools/WarHub.Catalog.Publish`)
- Ids: stored. Lineage: `supersedes`/`supersededBy` ids resolved across ALL brands; both directions
  must agree; a dangling id throws.
- New published paint fields: `lineage`, `statusBasis`, `statusDate`, `introduced`, `formerNames`,
  `skus`, `colourFamily`, `colourGroup`, `tone`, `gradient`. `status` becomes an enum of the four
  values.
- Brands: `paints.json` gains `brands: [{key,label,status,renamedOn?,succeededBy?,predecessors?}]`
  (`predecessors` derived), each partition document `brand: {...}`, `paints/index.json` entries the
  same optional fields, catalog.sqlite a `brands` table. Partitions group by id prefix, not display
  name.
- Schema version bump; schema descriptions updated (ids are stored, not derived). SchemaParity
  extended to the new defs.

## 5. Colour (`tools/acquisition/scripts/gen_paint_swatches.py` + `swatch/`)
- New chart type `gw-tiles` in `data/paints/swatch-sources.yaml` for `citadel-colour` and
  `warhammer-colour`: reads the brand's roster (imageUrl per release) and both GW archives
  (reference hexes: the record holding that releaseKey, else the relabel partner's record).
- `swatch/svg_fill.py` (Dry/Spray SVG tiles: the single fill inside the `#pot`/`#spray` clip group;
  refuse DOCTYPE/ENTITY, >64 KB, gradients, ambiguity), `swatch/gw_tile.py` (flat core sample;
  horizontal/vertical gradient profile -> stops; calibrated position), pure-Python CIEDE2000 (port
  of C# DeltaE, Sharma test).
- Entries keyed `release:<releaseKey>` with `code`, `imageUrl`, `sourceSha256`, `method` (`gw-tile`
  | `svg-fill`), `layout`, `sample` (the raw measured colour), `gradient` (gradient layouts), `hex`
  only when the set's calibration passes (median dE00 <= 2.5, p90 <= 5.0, n >= 10; flat sets
  calibrated against Base/Layer) AND the archive/partner hex is empty. `svg-fill` entries calibrate
  as ONE group across every SVG-layout set (Dry + Spray), since the method reads GW's declared fill
  (Hexos Palesun 0.00); once the archive carries `hexBasis`, an archive hex whose basis is `gw-tile`
  / `svg-fill` counts as our own fill. Calibration report + contact sheet in
  `data/review/swatches/`. Skip a fetch when the committed entry already has the same imageUrl.
- `ci.yml` installs the `swatch` extra so the swatch tests stop skipping in CI.

## 6. CI and docs
- catalog-acquire.yml: `mfr-gw-webstore-paints` in its own weekly-only group with a detail budget;
  integrate regenerates rosters after carry-over (failure fails the gate; PR body section);
  carry-over restores a source only when the bot branch itself changed it versus its merge-base and
  main did not.
- paint-catalog-update.yml (the bridge step and `--rosters` already changed with the paint tool,
  section 3): fix the false "on demand" comment; run gen_paint_swatches.py for the GW brands
  incrementally (swatch extra, non-fatal, before the paint tool).
- catalog-publish.yml: ignore `data/paints/rosters/**`.
- AGENTS.md writer table, README.md, data/paints/README.md, docs/adjudication.md, docs/OBJECTIVES.md
  (paint ids are now a contract) state the new rules.

## 7. As built: where the code departs (2026-12-20)

Each departure was measured on that day's GW evidence. The code states the rule it now follows, and
the commit that made the change gives the measurement.

- **Brand (1.6).** The region token is the 2026 label's (`12ML ROW X6`), not any `ROW`: 27 Citadel
  spray codes say `(UK/ROW)` or `(ROW)`. A code-map row counts on GW's `Type` or its `Original SKU`.
  Checked against evidence the rule does not read (a tile's ROW and JUC code pair or a storefront
  Tone Pro row shows a Warhammer Colour pot; a code started before the rebrand was announced on
  2026-03-06 is not one), it had no exception over 1,040 codes.
- **Set (1.6).** A code's own range statement beats its SSC prefix: Hexwraith Flame and Nighthaunt
  Gloom kept their Technical SSCs as Contrast pots.
- **Releases (1.6).** A (brand, SSC, set) whose codes state no volume is one release with no volume
  in its key, instead of refusing every code (five retired Dry colours, the Corax White and Runelord
  Brass sprays). A suffixed SSC (`62-25-99`) is a code of its colour's release.
- **Dates and regions (1.6).** A release with a code that was live before the register first records
  it has no introduced date, so GW's 2022 re-code does not date 202 releases. A region never comes
  from a code change's description, which GW writes once for both codes.
- **Status (1.6).** On sale means a register start, a price list's release date, a storefront row or
  a dated China Order Form sheet. A release missing from one or two sweeps stays current unless rule
  2 retires it.
- **Supersession (1.6).** A range's last release links to the next range's first across a deletion
  and an insertion (Technical 24 ml to Contrast 18 ml, 2022). A re-code and its reversal form a
  cycle, which links nothing and is reported (Bestigor Flesh, 2026-09).
- **Paint tool (3).** A name is replaced by GW's storefront spelling or an override rename only.
  `adopt:` takes a `Name|Set` or a stored id. LineageLinker gives an override `supersededBy`
  precedence, and a `--brand` run's other brands keep their stored values. An `additions:` entry on
  a roster brand is reported, not minted. What GW's evidence states (status, pot size, successor)
  left overrides.yaml; an entry stays only for what the evidence cannot state, such as the 250 ml
  Air Cleaner being colourless.
- **Colour (5).** Flat sets calibrate on Base and Layer together, and every SVG set as one group; a
  flat core spreading more than `maxSpread` is refused. On 2026-12-20 the Contrast and Shade tiles
  failed their calibration, so those releases publish a gradient but no tile hex, and Tone Pro took
  150 hexes from its tiles.
