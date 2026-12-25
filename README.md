# warhub-catalog

A standalone, versioned **data catalog for tabletop miniatures** — a product catalog
(retail boxes with EAN barcodes, by game system) and a paint catalog (with cross-brand
CIEDE2000 **Delta-E** colour equivalences). The data is generated from public sources
and published as clean, versioned JSON for any client to consume.

This one repo holds everything: the generation **tools**, the source-of-truth **data**,
the automation **workflows**, and the **publisher** that bundles it all into the published
artifacts.

The values this catalog is driven by — archive everything, never drop a published barcode, refuse
rather than guess — are in [docs/OBJECTIVES.md](docs/OBJECTIVES.md). Read it before changing what
the catalog *contains*.

## Consuming the catalog

Every release is published two ways:

- **GitHub Pages** — stable "latest" URLs: `https://warhub.github.io/warhub-catalog/<path>`
- **GitHub Release assets** — immutable, versioned snapshots you can pin to.

**Fetch `manifest.json` first.** It is the discovery document: it names the version, the
release, and lists every published file with its byte size and `sha256`.

```
manifest.json                          # start here
products.json                          # every product, one document
products/index.json                    # list of game-system partitions, each naming its setting
products/by-system/<system>.json       # just one game system (e.g. star-wars-legion)
paints.json                            # every paint, equivalents embedded
paints/index.json                      # list of brand partitions
paints/by-brand/<brand>.json           # just one brand (e.g. citadel-colour)
barcodes.json                          # every barcode -> the record(s) carrying it
set-contents.json                      # boxed set -> the paints inside it
catalog.sqlite                         # products, paints, brands and barcode links as SQL tables
schema/*.json                          # JSON Schemas for every document kind
```

The last two are relations rather than catalogs: they join the two id spaces on a key neither
side owns. Scan a box, resolve the barcode through `barcodes.json` to a product id, look that id
up in `set-contents.json`, and follow each member's `paintId` into `paints.json` for the colour.
Read `contentSkusFrom` before treating a member list as the whole box — only one of its three
values means the source published an exhaustive list.

Take the **whole** catalog or just the **slice** you need — a Star Wars Legion app can
fetch one game-system file; a painter can fetch only the brands they own.

`catalog.sqlite` holds the same records for querying rather than fetching. It has four tables.
`products` and `paints` have one row per record, and `brands` one row per entry of `paints.json`'s
`brands`; their columns are the record's JSON properties with the same names. An array or object
column holds the JSON the documents carry, which `json_each()` reads, and an absent property is
`NULL`. `barcodes` has one row per (`barcode`, `catalog`, `id`) link in `barcodes.json`. A fifth
table, `meta`, holds the version envelope. The file is derived from the JSON at publish time and is
never an input to anything.

### Document shape

Every document carries a self-describing envelope plus its payload:

```jsonc
{
  "schemaVersion": "1.1",
  "kind": "paint-catalog",             // or *-partition, product-catalog, index, manifest,
                                       // barcode-index, set-contents
  "version": "2026.7.4",
  "generatedAt": "2026-07-04T05:00:00Z",
  "gitCommit": "abc1234",
  "partition": { "type": "brand", "key": "citadel-colour", "label": "Citadel" }, // partitions only
  "counts": { "paints": 462 },
  "source": {
    "repo": "WarHub/warhub-catalog",
    "release": { "tag": "v2026.7.4", "url": "https://github.com/WarHub/warhub-catalog/releases/tag/v2026.7.4" },
    "pageUrl": "https://warhub.github.io/warhub-catalog/paints/by-brand/citadel-colour.json"
  },
  "paints": [ /* … */ ]
}
```

- **Product**: `{ id, manufacturer, ean?, additionalEans?, additionalCodes?, supersedes?, supersededBy?, bundleOf?, name, gameSystems?, settings?, faction?, quantity, productCode?, url?, imageUrl? }`
  — `id` is the stable global key (`manufacturer-slug/product-code-or-slug`) and, with
  `manufacturer`, is present on every product; both are what a cross-product link points at. `ean`
  is optional (not every product has a barcode). `additionalEans` is present only on a product
  genuinely repackaged over time (same contents, new box/barcode): `ean` stays the single primary
  barcode, and the extra barcodes are listed here so existing single-barcode consumers are
  unaffected. `supersedes` / `supersededBy` link the same product across **two product codes** (a
  re-code, a repackaging): both records are published, each keeping its own `productCode` and
  `ean`, so a decade-old box still scans to a record and that record says what replaced it.
  `additionalCodes` is the narrower case of a re-code that kept its barcode: one record, its
  `productCode` the canonical number, the maker's other numbers for the same box listed here.
  Where no source states a number in the maker's form, `productCode` is the one a shop or its
  distributor sells the product under (`GWS40-09-60`).
  `bundleOf` links a maker's web-only bundle (a rulebook sold with a special miniature, under its
  own code) to the product inside it; the bundle publishes no barcode of that product's. `url` of a
  product only an archive still shows is the archived page itself, on `web.archive.org`. The
  relation is deliberately not encoded in `status` — a retired record's status is still whatever
  the evidence says, so existing `status` filters keep working unchanged. `counts.products`
  includes those archival records; `counts.currentProducts` is the subset nothing supersedes.
- **Paint**: `{ id, brand, range?, name, hex?, type?, finish?, status?, statusBasis?, lineage?, supersedes?, supersededBy?, skus?, ean?, additionalEans?, equivalents: [{ id, deltaE, tier? }] }`
  — `id` is the stable global key (`brand-slug/paint-slug`). It is stored in the paint archive
  and published verbatim: it never changes and is never reused, so a renamed, re-coded or
  re-coloured paint keeps it. Two records of one paint become one now and then: the one that stays
  lists the other's id in `formerIds`. `equivalents` reference other paints' ids and are stored
  **bidirectionally**. Colour equivalence is precomputed here, so clients need no colour math. A
  paint is matched only with its own kind: a metallic with metallics, a wash, ink or contrast paint
  with others that let what is under them show, an opaque colour with opaque colours. What kind a
  paint is (`type`, `finish`) comes from its maker's own filing first, then from its range
  (`Configuration/RangeTypes.cs`) and its name. Both are derived on every run and get corrected, so
  key on `id`, never on them.
  A brand built from its manufacturer's own evidence (the two Games Workshop brands) publishes
  one record per **release**, a colour under one label, range and pot size: `lineage` names the
  colour across its releases, `supersedes` / `supersededBy` link a relabel, a resize or a move to
  another range (both records stay published, as with products), `skus` lists the trade codes the
  release was sold under, and `statusBasis` names the evidence that decided `status`. A paint that
  settles into recesses has no single colour, so its `gradient` gives the colours GW's own tile
  runs through. GW draws some of them much paler than the pot, and the tile of a Shade shows the
  formula of 2022 while its `hex` comes from a chart of the one before. The schema lists every field.
  Tamiya's `productCode` is a colour number that several of its paints share (XF-1 is a jar of 23 ml,
  one of 10 ml and an enamel), so its `skus` holds the article number of each. A paint's `ean` is the
  number printed on the pot: 13 digits, 12 on some American paints, 8 on the smallest jars.

- **Set contents**: `{ <productId>: { name, contentSkusFrom, members: [{ paintId, ref, quantity?, resolvedBy?, statedName? }], unresolved?: [{ ref, reason }] } }`
  — keyed by product id, so a consumer holding a product does one lookup. `paintId` is attached
  by the publisher, the one stage that holds both catalogs: the upstream relation names each paint
  by its identity (name, range, product code), and the publisher turns that into the paint's
  stored id. `ref` is what the maker prints, a code or, where it prints none, a name, and
  a code may differ from the resolved paint's `productCode`. An item that names no paint appears under `unresolved` with the
  reason rather than being dropped, so a partly-resolved box is never mistaken for a smaller one.

The authoritative contract is the JSON Schema set under `schema/` (also validated on every build).

### Versioning

`schemaVersion` says whether a reader still works. It changes when one would have to: a field is
removed, renamed or given another type or meaning. New documents, new optional fields and new
`status` or `category` values do not change it, so ignore what you do not know.

Versions are per-day `yyyy.m.d` (e.g. `2026.7.4`); a second build the same day becomes
`2026.7.4.2`. The git tag is `v<version>`. Consume `.../latest` (Pages) for the newest, or pin
a release tag for a frozen snapshot.

### What stays the same between releases

- a barcode, once published, keeps leading to a record
- a paint `id` never changes and is never reused. If one is gone, look for it in `formerIds`: that
  record is the same paint
- a maker's `productCode` stays with its product. A product `id` is built from it and moves when a
  product filed under its name gets its code, so store the code or the barcode, not the `id`

[docs/consumers.md](docs/consumers.md) lists the projects known to read these files and what each
one relies on. If yours is not there, open an issue.

## Repository layout

```
tools/
  WarHub.PaintCatalog.Tool/      # parses paint lists, computes Delta-E -> data/paints YAML
  WarHub.Catalog.Publish/        # bundles data/ YAML -> dist/ JSON (the published catalog)
  acquisition/                   # python: acquire/resolve/categorize/classify/report
data/
  evidence/                      # source of truth: per-source observations (evidence ledger)
  catalog/                       # source of truth: resolved canonical catalog (products/, taxonomy/)
  paints/                        # source of truth: brands/*.yaml, equivalences.yaml, overrides.yaml
                                 #   (rosters/: the GW paint rosters, generated from GW evidence)
.github/workflows/
  catalog-acquire.yml            # nightly + weekly deep-sweep: harvest live sources -> evidence -> resolve -> categorize -> sticky PR
                                 #   (every run also regenerates the GW paint rosters)
  paint-catalog-update.yml       # weekly: GW tile colours, then regenerate paint data + equivalences (PR)
  catalog-publish.yml            # on catalog/paint data change: bundle -> Release + Pages
```

`data/catalog/products/` holds one `<manufacturer>.yaml` per manufacturer. A manufacturer too big
for one file is written as shards, `<manufacturer>.<code prefix>.yaml` plus `<manufacturer>._.yaml`
for the codes no prefix claims, all in the same document shape. The resolver picks the file names
by the rule in `tools/acquisition/src/warhub_acquisition/resolve/layout.py`. Every reader, Python
and .NET, merges a sharded manufacturer back into one list in id order. Which file a record is in
carries no meaning.

## Pipeline

1. Product data flows through an **evidence ledger**: per-source observations under
   `data/evidence/` are resolved into the canonical catalog under `data/catalog/`
   (`tools/acquisition`). **`catalog-acquire.yml`** runs nightly (04:00 UTC, Sun-Fri -- Saturday
   is deliberately skipped so the nightly run never clobbers that day's weekly-sweep evidence)
   and does a **weekly deep sweep** (Saturdays, 02:00 UTC, or `workflow_dispatch` with
   `mode: weekly`): a
   job matrix harvests each live source group into `data/evidence/`, then an integrate job
   merges the evidence, runs `resolve`/`categorize`/`report`/`report --ean-guard`, and opens or updates a
   sticky PR (`catalog/acquisition`) with the combined health report, coverage table, and any
   confirmed-EAN guard findings. It supersedes the legacy `product-catalog-update.yml` /
   `product-catalog-enrich.yml` generation workflows. How each source's latest run ended is in
   `data/state/source-health.yaml`: a `status` (`ok` / `rate-limited` / `blocked` / `out-of-time` /
   `error` / `contract-violation`), the day the source was last read, that run's numbers, and how its
   last 14 runs ended. The health report (`data/review/acquisition-health.md`) is drawn from it and
   lists the sources that were not read first. GitHub-runner IPs are routinely
   rate-limited by Shopify/Cloudflare: the client waits as long as the site asks, within a limit,
   and a source still refused after that is recorded as `rate-limited`. One that answers with an
   anti-bot challenge page is recorded as `blocked`; no later run gets past that, and the bot does
   not try to. A run also stops asking for pages after a set time (`--time-limit`) and saves what it
   has read; a source whose listing it did not reach is `out-of-time`. All three make the run exit
   **degraded** (a distinct exit code the workflow treats as success-with-annotation) rather than fail:
   the source keeps its evidence and cursor, and real failures still fail the run loudly. Every nightly run does full
   (cheap) enumeration plus budgeted detail fetches with persistent per-source cursors, converging
   to full coverage across nights; the weekly sweep additionally runs two source kinds that are too
   slow/quota-limited for nightly cadence: **archive mining** (`arc-*` sources, e.g. Wayback
   Machine snapshots of goblingaming/gw-webstore — one shared host, budgeted and paced
   accordingly) and **barcode-db corroboration** (`bdb-*` sources, e.g. upcitemdb/Go-UPC —
   always small, explicit per-source budgets, since upcitemdb's trial tier is quota-limited to
   ~100 requests/day). It runs GW's two paint sources as well, the trade sheets (`mfr-gw-trade`)
   and the storefront's paint index (`mfr-gw-webstore-paints`, whose per-product details are
   budgeted), and the integrate job turns their evidence into the GW paint rosters
   (`data/paints/rosters/`, by `scripts/gen_gw_paint_roster.py`), which the sticky PR carries
   beside that evidence. A source the run saved nothing for (a weekly one on a nightly, or one
   that failed) keeps the unmerged evidence the branch holds for it, unless `main` has changed that
   source since the branch was built. The weekly run also raises the slower retailer sources'
   budgets to converge their backlog faster. Live-source strategies are covered by
   `pytest -m live` smoke tests under `tools/acquisition/tests/` (opt-in real-network checks,
   excluded from the default test run — see `test_live_smoke.py` / `test_live_smoke_woo.py`).
   A source whose data is a **point-in-time document** rather than a live listing also commits a
   normalized extract under `data/snapshots/<source-id>/`, and `acquire --from-snapshot` re-parses
   that with no network at all. Today this is `mfr-gw-trade`: GW's workbooks rotate, get re-uploaded
   under new names, and its `Code Changes` register is cumulative only for as long as GW keeps
   restating old rows — so the product-code lineage the catalog's archival records depend on must
   not be re-derivable *only* by re-scraping someone else's site. The extract is column-filtered to
   exactly what the parser reads (never the raw workbook, so the wholesale `Trade Price`/`Cost`
   columns are not published), and rows dated after the run are dropped before it is written:
   unreleased product information is not published (docs/OBJECTIVES.md 6), and the next run takes
   such a row once its date has passed.
2. **`categorize`** runs immediately after every `resolve`, in the same job, and decides what a
   product IS. `resolve` sets `category` from a source's own claim where one exists and leaves it
   ABSENT otherwise (`categoryBasis: unknown`) -- it guesses nothing; `categorize` then fills the
   absent ones -- and only those -- from three kinds of evidence the resolver does not read, in
   this order. First, each store's own taxonomy, stored verbatim at harvest time
   and mapped by a committed table per source under
   `data/catalog/taxonomy/category-rules/<source>.yaml`. Second, the paint catalog's barcodes,
   read live from `data/paints/` rather than through an index, so a paint that gained a barcode
   last night cannot keep yesterday's guess. Third, the product's own name, against a cross-source
   lexicon (`data/catalog/taxonomy/category-lexicon.yaml`) -- weakest, and the only signal
   available for a source that publishes no taxonomy at all. A store's filing about one product
   outranks the cross-catalog inference, which outranks the name; where the first two disagree the
   product keeps the store's answer and the disagreement is written to
   `data/review/categorize.yaml` for a human, alongside the ranked list of raw store values that
   would decide the most still-undecided products. The same pass answers the third axis, `role`
   (what a paint or a hobby auxiliary is FOR -- `categories.yaml`), by the same ladder plus one
   rung: the paint archive's own `role` for the product's barcode, ranked like its category
   counterpart. It also gives a paint or a supply its size (`volumeMl`, `weightG`) where no source
   states one as data: the paint catalog's, by barcode, or else the one the listings' titles agree
   on (`categorize/sizes.py`), and it decides the army (`faction`): what a source or a rule says, and
   for Games Workshop the place in `taxonomy/armies/games-workshop.yaml` that holds every shelf the box
   is on (`categorize/armies.py`). Every rule carries the measurement that justified it, re-derivable with
   `scripts/measure_category_rules.py` (`--axis role` grades role rules against the archive). **Anywhere `resolve` runs,
   `categorize` must run after it** -- `resolve` rewrites every product file, so a run that skips
   it republishes decided products as guesses.
3. Entities the resolver can't auto-classify (no confident `gameSystem`) or that need
   duplicate-entity adjudication go through **`warhub-data classify`**, driven **locally, by
   hand**. There is no workflow: LLM spend stays human-triggered, and a classification wave is a
   campaign a person runs and reviews, not something a schedule starts.
   `scripts/classify_local.py` is the driver. It swaps the one SDK surface the committed pipeline
   calls (`client.messages.create`) for the locally-installed, account-billed `claude` CLI — same
   prompts, same batching, same cache, same thresholds, same provenance, and no
   `ANTHROPIC_API_KEY` anywhere. A full classify wave, from `tools/acquisition`:

   ```bash
   uv run warhub-data classify --data ../../data --emit-queue
   uv run --no-sync python scripts/classify_local.py \
       --data ../../data --run-date "$(date -u +%F)" --mode classify --budget 500
   uv run warhub-data resolve   --data ../../data
   uv run warhub-data categorize --data ../../data
   ```

   `--emit-queue` writes `data/review/classification-queue.yaml`; the driver sends it in batches
   and writes accepted decisions to `data/catalog/classifications/products.yaml`, which **`resolve`
   reads directly**. There is no `--apply` step: a machine guess never enters
   `data/catalog/overrides.yaml`, which is for human decisions that outrank every source. A
   classification fills only what the evidence left empty and is recorded as
   `gameSystemBasis: classified`, so it can never overrule a source that disagrees.
   **The queue holds only `gameSystemBasis: unknown`** — products where the question applies and
   nothing has answered it. A paint pot is `not-applicable` and is never queued.
   **`--emit-queue` also prices the wave before you start it**, reporting how many cache entries
   the new queue can still reach and how many requests a full wave therefore costs. Read that line:
   the price is the part the cache cannot answer, not the queue length, and the two diverge without
   warning — `compute_input_hash` covers the shared `candidates` block, so a single slug entering
   or leaving the taxonomy re-keys every item at once and orphans the whole file. Note also that
   `--budget` caps **requests** and slices the queue **positionally**, in entity-id order: a
   partial budget is spent from the front of the alphabet, not spread across the catalog. **None of the classify verbs re-run `resolve`
   themselves** — a decision is invisible on the published catalog until `resolve` runs, and
   `categorize` must follow `resolve` for the reason step 2 gives.
   `--mode propose-joins` is the other wave: it finds suspected duplicate-entity pairs (shared
   EAN / normalized name / legacy-code match) and asks the model for a same-product verdict,
   writing `data/review/join-proposals.yaml` for human/controller review only — it never edits
   `data/catalog/matches.yaml`, and promoting a proposed join stays a manual step.
   The SDK path is still there (`warhub-data classify --llm` / `--propose-joins`, which want
   `ANTHROPIC_API_KEY`); nothing in this repository has ever run a classification wave that way.
   **Neither path gives repeatable answers.** The driver never passes a `temperature` to the CLI,
   and the SDK path sends none: API version 2026-10-21, which `anthropic` 2.x uses, rejects it.
   The same item asked twice can come back with a different answer. What stops an answered item
   being asked again is the input-hash cache, and an accepted classification leaves the queue at
   the next `resolve`.
   `warhub-data classify --propose-supersessions` is the lineage counterpart and needs **no** LLM
   and no key: the manufacturer's own re-coding register asserts that two product codes are the
   same product, so nothing needs adjudicating. It classifies each asserted edge by whether it is
   safe to declare and writes `data/review/supersession-proposals.yaml`, whose `readyToPromote`
   block pastes straight into `matches.yaml`'s `supersessions:`. Like the join proposer it never
   edits `matches.yaml` itself. The nightly refreshes the file.
4. Merging a data PR triggers **`catalog-publish.yml`**, which runs the publisher — reading
   `data/catalog` for products and `data/paints` for paints — to build the `dist/` JSON tree,
   then publishes it as a versioned Release **and** to GitHub Pages. The publish trigger only
   watches `data/catalog/**` and `data/paints/**`, so evidence-only churn never mints a release.
   Three things sit outside it on purpose: `data/paints/README.md`, because prose for maintainers
   reaches no consumer; `data/paints/rosters/`, because a roster is an input of the paint tool and
   reaches consumers only through the brand files built from it; and the paint liveness ledger at
   `data/state/paint-liveness.yaml`, because per-run operational state would otherwise cut a
   Release every week on its own.

**The paint catalog** has a weekly workflow of its own, `paint-catalog-update.yml`, which runs
`tools/WarHub.PaintCatalog.Tool` over its inputs and opens a sticky PR (`catalog/paint-update`)
that the maintainer merges. Most brands come from
[Arcturus5404/miniature-paints](https://github.com/Arcturus5404/miniature-paints), filled in from
committed manufacturer harvests (`data/paints/harvest/`), makers' printed colour lists
(`data/paints/lists/`) and swatch charts (`data/paints/swatches/`). A brand is built from its maker's
harvest alone where the maker's own shop or list has the whole range (`ArcturusFile: null` in
`Configuration/BrandRegistry.cs`). AK's two brands take their barcodes from the product catalog, by
AK's own code: AK prints none, and the shops that do are read there. The two Games Workshop brands
come from GW's own evidence instead:
`citadel-colour`, the former label, and `warhammer-colour`, which succeeded it and holds the
relabelled pots and Tone Pro. The path is trade and storefront evidence (the weekly acquisition
sweep), then a roster per brand (`data/paints/rosters/`, committed by the acquisition PR), then the
paint tool (`--rosters`), which builds one record per release with GW's evidence deciding its
status. Before the tool runs, the workflow refreshes the GW tile colours from GW's storefront
(`scripts/gen_paint_swatches.py`). `data/paints/README.md` describes the records, and
[docs/adjudication.md](docs/adjudication.md) how to correct one.

`catalog-acquire.yml` uses a **sticky PR** (one persistent branch, updated in place rather than
opened fresh every run): cursor progress from a given run only actually lands in `data/` — and so
only becomes visible to the *next* run — once that sticky PR is merged. An unmerged sticky PR
means the next scheduled run still starts from the previously-merged state, not from what's
sitting in the open PR. The same is true of a local classification wave for a different reason:
its output is an ordinary working-tree change, and the next `--emit-queue` reads the tree it is
run against.

A run withdraws any earlier auto-merge on the sticky PR before it pushes. It enables auto-merge
(squash) again only if it ends fully green and built the PR on `main`'s current tip, and the PR
then merges itself once the required checks pass on it. Otherwise the PR waits for the maintainer
or the next run. `paint-catalog-update.yml`'s PR is always merged by hand.

## Build locally

Prerequisites: [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).

```bash
dotnet test WarHub.Catalog.slnx           # tools + publisher tests

# Bundle the committed data into ./dist
dotnet run --project tools/WarHub.Catalog.Publish -- \
  --catalog-version 0.0.0-local --page-base-url http://localhost:8080
# --catalog-dir defaults to data/catalog (products/*.yaml, taxonomy/*.yaml); pass it to point
# at another canonical catalog checkout

# Serve it like a client would
python -m http.server 8080 --directory dist
```

## Data sources & licensing

Product data is scraped from manufacturer and retailer sites and resolved through the evidence
ledger (`data/evidence/` → `data/catalog/`). Paint data derives from
[Arcturus5404/miniature-paints](https://github.com/Arcturus5404/miniature-paints) (MIT) plus
public swatch sources, except the two Games Workshop brands, which are built from GW's own trade
sheets and storefront, and the brands upstream does not list, which are built from their makers' own
lists. For source-data terms see `data/paints/LICENSE` (paints) and
`data/evidence/products/legacy-catalog/LICENSE` (the legacy product catalog that seeded the
evidence ledger) — both MIT, matching this repo's [LICENSE](LICENSE); tooling is under this
repo's [LICENSE](LICENSE).
