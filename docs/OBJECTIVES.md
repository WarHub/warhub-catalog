# What this catalog is for

The values below already govern this repo; each cites where it is enforced. **The citation is the
authority** — if this page and the code disagree, the code is right and this page is stale.

**1. Archive every release, ever.** "Discontinuations, limited runs, site drops, and manufacturer
closures must never remove data." We backfix or add; we drop only the genuinely bad or invalid, and
"it looked redundant" has never qualified. Stale beats deleted. A paint is one record per release:
a relabel, a resize or a move to another range is a new record linked to the one it replaced
(`supersedes` / `supersededBy`, with the colour's `lineage` on both), never merged into it, and a
code-only change stays on the record as SKU history.
— `src/Acquire/Run/Ledger.cs`, which takes out only what never was a product and counts how often
everything else was missed (`missStreak`); `src/Paints/Build/`, which keeps every archived paint;
the release rule in `src/Paints/Roster/`, and the links between releases in
`src/Paints/Build/Links.cs`

**2. A file changes only when a fact changes.** A record not seen this run is kept, not dropped.
Identical input gives byte-identical output. A contract floor is never lowered to make a job green:
a drop is a claim about the world, and it gets evidence or the run fails.
— `src/Core/Files/OutputFiles.cs`, which writes only what differs; `warhub check`, which compares
every generated file with what its inputs give; `src/Acquire/Run/Contract.cs`, which refuses a
reading below the source's `minCount`

**3. Anything published stays addressable.** A decade-old barcode still resolves, and its record
says what replaced it. Re-home a barcode before retracting whatever held it. The BARCODE is a
contract: it is what a consumer stores and scans, and the guard refuses to let one vanish. A PAINT
ID is one too: stored in the paint archive and published verbatim, it does not change when the
paint is renamed, re-coded or re-coloured, and an id that leaves the catalog is never reused. A
product id is not one: it is built from the maker's code, and moves when a product filed under its
name gets its code. The readers we know of store the code or the barcode.
— `README.md`; `docs/consumers.md`; `warhub check` (`src/Core/Rules/BarcodeGuard.cs`), which attests
a confirmed primary `ean`, any `additionalEans` entry and any barcode of a paint;
`src/Paints/Build/Ids.cs`, which assigns and checks the stored paint ids; `matches.yaml` `aliases`,
which records a product rename for the pointers inside the repository

**4. The two catalogs overlap on purpose.** A pot is legitimately a product *and* a paint; the
barcode is the join, computed once at publish. What belongs in which catalog follows from a
source's provenance, never from the fact of overlap.
— `src/Publish/Barcodes.cs`; `catalog` in a source's file (`src/Core/Records/Source.cs`)

**5. Evidence is the truth; the catalog is derived.** A source's claim stays that source's claim.
Conflicts and refusals are recorded, never guessed — a number that hides what it could not decide
is worse than one that admits it. No published field has a fallback behind it: where nothing was
asserted the record carries no value, and its basis says which of those two happened. The maker's
own word decides a status, never a shop that still has stock. GW's own evidence (its trade
register, trade sheets and storefront) decides a GW paint's, and `statusBasis` names which; a
maintainer who overrules it is recorded as `override`.
— `README.md` "How the data comes about"; `src/Paints/BoxedSets.cs`; `categoryBasis` and its like
(`src/Core/Records/Vocabulary.cs`), and `src/Products/Categorize/`, which shrinks what is unknown;
`src/Products/Lifecycle.cs`; `src/Paints/Roster/Releases.cs`, and `src/Paints/Build/` for the
paints that no release covers and for what a maintainer overrules

**6. Take politely; publish only what we may.** Honour robots and per-source rate limits. Read
everything a source makes public and use what the catalog can; source terms bind what is
published, not what is read. Wholesale and dealer prices, rows dated after the run (products or
prices not yet released), and an undated GW code no other GW source attests are not published, as
policy, not as taste.
— `src/Core/Http/Robots.cs`; `src/Acquire/GamesWorkshop/`, which has no field for a dealer price and
drops the rows dated after the run before anything else sees them

---

**Open — not settled by anything in this repo:**

- Which of the readers in `docs/consumers.md` come first when they want different things?
- What counts as good coverage, and for which catalog?
- Which catalog leads when the two compete for effort?
