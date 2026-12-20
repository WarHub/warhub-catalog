# What this catalog is for

The values below already govern this repo; each cites where it is enforced. **The citation is the
authority** — if this page and the code disagree, the code is right and this page is stale.

**1. Archive every release, ever.** "Discontinuations, limited runs, site drops, and manufacturer
closures must never remove data." We backfix or add; we drop only the genuinely bad or invalid, and
"it looked redundant" has never qualified. Stale beats deleted. A paint is one record per release:
a relabel, a resize or a move to another range is a new record linked to the one it replaced
(`supersedes` / `supersededBy`, with the colour's `lineage` on both), never merged into it, and a
code-only change stays on the record as SKU history.
— `docs/superpowers/specs/2026-07-07-catalog-storage-model-design.md`;
`docs/superpowers/specs/2026-07-12-data-acquisition-rewrite-design.md`; `EvidenceStore.drop`,
the only deletion path, and `mark_missed` / `missStreak`, how everything else decays instead;
`CatalogReconciler`; the release rule in `tools/acquisition/scripts/gen_gw_paint_roster.py`, and
`Reconcile/LineageLinker.cs` and `Reconcile/LineageInvariant.cs` in the paint tool

**2. A file changes only when a fact changes.** A record not seen this run is kept, not dropped.
Identical input gives byte-identical output. A contract floor is never lowered to make a job green:
a drop is a claim about the world, and it gets evidence or the run fails.
— same specs; `yamlio.dump_yaml`; the wipe guard in `resolve_catalog`; `_check_contract`, which
raises on a count below the descriptor's `minCount`

**3. Anything published stays addressable.** A decade-old barcode still resolves, and its record
says what replaced it. Re-home a barcode before retracting whatever held it. The BARCODE is a
contract: it is what a consumer stores and scans, and the guard refuses to let one vanish. A PAINT
ID is one too: stored in the paint archive and published verbatim, it does not change when the
paint is renamed, re-coded or re-coloured, and an id that leaves the catalog is never reused. A
product id is not yet one — the catalog has no external consumers, and an id whose code half was
a retailer's spelling of the maker's code is renamed to the maker's spelling rather than kept.
When consumers exist, a product id rename needs an `aliases` entry and a publisher redirect, and
this sentence changes.
— `README.md`; `report --ean-guard`, which attests a confirmed primary `ean` or any
`additionalEans` entry; `tools/WarHub.CatalogStore/PaintIds.cs`, and `Reconcile/PaintIdAssigner.cs`
and `Reconcile/IdInvariant.cs` in the paint tool, which assign and check stored paint ids;
`matches.yaml` `aliases`, which records a product rename for the pointers inside the repository

**4. The two catalogs overlap on purpose.** A pot is legitimately a product *and* a paint; the
barcode is the join, computed once at publish. What belongs in which catalog follows from a
source's provenance, never from the fact of overlap.
— `tools/WarHub.Catalog.Publish/CrossCatalogLinks.cs`; `SourceDescriptor.catalog`

**5. Evidence is the truth; the catalog is derived.** A source's claim stays that source's claim.
Conflicts and refusals are recorded, never guessed — a number that hides what it could not decide
is worse than one that admits it. No published field has a fallback behind it: where nothing was
asserted the record carries no value, and its basis says which of those two happened. GW's own
evidence (its trade register, trade sheets and storefront) decides a GW paint's status, and
`statusBasis` names which; a maintainer who overrules it is recorded as `override`.
— `README.md` "Pipeline"; `tools/acquisition/scripts/gen_set_contents.py`;
`CanonicalProduct.categoryBasis` and the `categorize` stage that shrinks it; `_status` in
`tools/acquisition/scripts/gen_gw_paint_roster.py`, and `Roster/UncoveredRecords.cs` and
`Reconcile/PaintRecordMapper.cs` in the paint tool

**6. Take politely; publish only what we may.** Honour robots and per-source rate limits. Read
everything a source makes public and use what the catalog can; source terms bind what is
published, not what is read. Wholesale and dealer prices, rows dated after the run (products or
prices not yet released), and an undated GW code no other GW source attests are not published, as
policy, not as taste.
— `acquire/robots.py`; `acquire/strategies/gw_trade_sheets.py`, "What is published from GW's files"

---

**Open — not settled by anything in this repo:**

- Who are the priority consumers?
- What counts as good coverage, and for which catalog?
- Which catalog leads when the two compete for effort?
