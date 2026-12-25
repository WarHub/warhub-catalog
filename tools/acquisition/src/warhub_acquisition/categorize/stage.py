"""Run the decision over the resolved catalog, and write down what could not be decided.

READS THE CATALOG `resolve` JUST WROTE, and rewrites the records it can improve. Reading the
resolved records rather than re-resolving is what makes this stage cheap to re-run: a rule table
edited today is applied to evidence harvested weeks ago, with no network and no re-derivation of
identity.

THE REVIEW FILE IS THE PRODUCT, as much as the catalog is. A stage that decided 8,000 categories
and said nothing about the 20,000 it did not would be indistinguishable from one whose tables had
silently stopped matching. `data/review/categorize.yaml` therefore carries three things a
maintainer works from: the disagreements, the clauses that match no evidence at all, and the raw
taxonomy values that are still unmapped, ranked by how many undecided products each would decide.

EVERYTHING IT REPORTS IS ABOUT THE CATALOG, NOT ABOUT THE RUN. Running this stage twice is a
no-op the second time -- the first run left nothing replaceable -- so a report phrased as "decided
N this run" reads `0` for a perfectly healthy catalog and would train a reader to ignore it. In
the pipeline `resolve` always precedes it and resets every undecided record, so the run figure and
the catalog figure agree there; by hand they do not, and the catalog is the one that means
something.
"""
from collections import Counter
from dataclasses import dataclass, field
from pathlib import Path
from typing import Mapping, Sequence

from warhub_acquisition.models.catalog import CanonicalProduct, Overrides
from warhub_acquisition.models.observation import Observation
from warhub_acquisition.resolve import layout
from warhub_acquisition.resolve.attributes import DERIVED_BASES, complete_membership_bases
from warhub_acquisition.resolve.resolver import DataPaths, _dump_product, joined_evidence
from warhub_acquisition.taxonomy import Settings, Taxonomy, load_labels
from warhub_acquisition.vocabulary import load_vocabulary
from warhub_acquisition.yamlio import read_yaml, write_yaml

from .armies import load_armies
from .decide import game_axis_vetoed, Conflict, _clause_hit, _product_hit, _signal, decide, flatten_hints
from .lexicon import load_lexicon
from .paints import load_paint_barcodes, load_paint_roles
from .rules import AXES as _AXES, SourceRules, load_category_rules
from .sizes import MEASURED_CATEGORIES, MEASURED_PACKAGING, Size, decide_size, load_paint_sizes

#: The one basis this stage is allowed to replace: the record has no category at all. `stated` is
#: a source's claim about one product and outranks any table; anything an override set is a
#: maintainer's decision. Neither is touched.
#:
#: It used to be the PAIR `{guessed, default}` -- the resolver's own `miniatures` fallback and an
#: upstream pipeline's blanket fill. Both were values that meant "nobody said", and collapsing them
#: into an absent category is what let this set shrink to one member.
REPLACEABLE = frozenset({"unknown"})

#: Bases that record a HUMAN's decision about one product. A rule may neither replace nor extend
#: them -- see `_apply_game_systems`.
_MAINTAINER_DECIDED = frozenset({"override"})

#: The membership bases this stage may recompute -- resolve/attributes.py::DERIVED_BASES,
#: re-exported for the callers here. They are DERIVED: they say what happened when nothing
#: supplied a value, so re-deriving them against a freshly decided category is the whole point.
#: `stated`, `mapped` and `override` trace to a claim and are never touched.
DERIVED_GAME_SYSTEM_BASES = DERIVED_BASES

#: The output axes, in the order `decide` reads them -- rules.py::AXES, named once because the
#: scan, the veto scoping and the dead-clause count must agree on what "an axis" is.

#: Hint keys that are FACTS ABOUT A PRODUCT rather than a shelf it was filed on. Everything else
#: is treated as taxonomy and counted in the unmapped ranking.
#:
#: THE LIST USED TO RUN THE OTHER WAY -- an allow-list of seven keys -- and the failure mode of
#: that shape is silence. A source whose taxonomy key was not among the seven reported an EMPTY
#: worklist, which is indistinguishable from a source that publishes no taxonomy at all. It
#: happened twice: `tradeCategory` was missing until 2026-08-25, hiding the largest single block of
#: undecided products in the catalog, and `productLine` was missing until 2026-09-01, hiding
#: mfr-cmon -- 387 products, every one of them undecided, and 24 clean product-line values.
#: Inverting it means a new source's taxonomy is visible the day it arrives and the maintenance
#: burden falls on the keys we already know are not taxonomies.
#:
#: The claims are here because the resolver already folds them into published fields; re-listing
#: them as unmapped vocabulary would rank things that are not work.
NON_TAXONOMY_HINTS = frozenset({
    # claims the resolver folds directly
    "gameSystem", "faction", "category", "packaging", "quantity", "status", "description",
    "contentSkus", "contentLines", "contentNames", "contentCodes", "namedInSet", "namedOnlyInSets",
    # measurements and identifiers
    "volumeMl", "weightG", "grams", "ml", "reference", "sscCode", "legacyProductCode",
    "supersedes", "retiredOn", "lineageDerived", "eanSource", "modified", "archiveTimestamp",
    # GW's trade sheets (2026-12-20): the pack beside a unit, its release date, a barcode whose
    # check digit was rebuilt, and retail prices per currency (`rrp`, flattened to `rrp.AUD`, so a
    # flattened key is judged by its root)
    "packCode", "caseGtin", "packQuantity", "releaseDate", "eanCheckDigit", "rrp",
})


#: How many unmapped values to list per source. The tail is a long one and mostly identifiers
#: rather than shelves -- 6,793 of ret-radaddel's 7,272 distinct "tags" are the product's own code,
#: occurring exactly once -- so the ranking is what keeps them out: a value seen on one undecided
#: product sorts below every real shelf and never reaches this cut. A file nobody opens is not a
#: worklist.
_UNMAPPED_LIMIT = 40


@dataclass
class Outcome:
    #: Products this RUN moved off a fallback. Zero on a second run over the same catalog.
    decided: int = 0
    #: Products this run examined -- i.e. those still carrying a replaceable basis.
    considered: int = 0
    by_basis: Counter = field(default_factory=Counter)
    conflicts: list[Conflict] = field(default_factory=list)
    unmapped: dict[str, Counter] = field(default_factory=dict)
    #: `{basis: products}` over the WHOLE catalog after this run -- the figure that survives a
    #: re-run, and the one the report and the PR body quote.
    catalog_basis: Counter = field(default_factory=Counter)
    #: `{gameSystemsBasis: products}` over the whole catalog after this run. Sibling of
    #: `catalog_basis`; `unknown` here is the real size of the classification problem, and it is
    #: the number `classify --emit-queue` turns into a queue.
    game_system_basis: Counter = field(default_factory=Counter)
    #: Products this RUN gave a gameSystem, and by which rung.
    game_system_decided: int = 0
    by_game_system_basis: Counter = field(default_factory=Counter)
    #: The settings axis, in the same two shapes: the whole catalog after this run, and what
    #: this run itself decided.
    settings_basis: Counter = field(default_factory=Counter)
    settings_decided: int = 0
    by_settings_basis: Counter = field(default_factory=Counter)
    #: `{"<source> <signal>": observations matched}`, counted over ALL evidence rather than over
    #: the products this run decided. Counting the run instead made every clause look dead the
    #: moment the catalog was already categorized, which is exactly when someone would read it.
    clause_hits: Counter = field(default_factory=Counter)
    #: The role axis, in the same two shapes as the membership axes: the whole catalog after this
    #: run (`none` where the axis does not apply), and what this run itself wrote.
    role_basis: Counter = field(default_factory=Counter)
    role_decided: int = 0
    by_role_basis: Counter = field(default_factory=Counter)
    #: `{where the size came from: products}`, for the sizes this run wrote (sizes.py).
    sized: Counter = field(default_factory=Counter)


def _barcodes(record: CanonicalProduct) -> list[str]:
    return [str(code) for code in [record.ean, *record.additionalEans] if code]


def _count_clause_hits(
    entities: Mapping[str, Sequence[Observation]], rules: Mapping[str, SourceRules]
) -> Counter:
    """Which clause each observation matches, over the whole evidence store.

    A clause matching NOTHING is nearly always a typo -- `hintEquals` is exact, and a store's value
    can differ by a case or a stray space ("Paint set" beside "Paint Set" at Warlord, both real) --
    or a value the store has retired. Neither announces itself: a table with a broken line and a
    store with no taxonomy produce identical output.

    SOURCE TABLES ONLY. A manufacturer table is keyed on the maker, not on a feed, and is evaluated
    against the PRODUCT -- so looking it up by `member.source_id` never matches and reported every
    one of its clauses as dead. 26 of the 42 entries in the last report were that, purely by
    construction. `_count_manufacturer_hits` counts those against the records instead.

    ONE COUNT PER AXIS, for the same reason `decide` scans per axis: a clause that answers a
    different question from the one that matched first is live, and the single `break` reported
    four working `mfr-warmachine vendor=...` clauses as dead because a `productType` clause was
    ahead of them.
    """
    hits: Counter = Counter()
    for members in entities.values():
        for member in members:
            table = rules.get(member.source_id)
            if table is None or table.manufacturer is not None:
                continue
            for axis in (*_AXES, "generic"):
                for clause in table.clauses:
                    if getattr(clause, axis) and _clause_hit(member, clause):
                        hits[f"{member.source_id} {_signal(clause)}"] += 1
                        break
    return hits


def _count_manufacturer_hits(
    record: CanonicalProduct, rules: Mapping[str, SourceRules], hits: Counter
) -> None:
    """The same count for a manufacturer table, against one product's own name and code."""
    table = rules.get(record.manufacturer or "")
    if table is None or table.manufacturer is None:
        return
    code = record.productCode or record.sku or ""
    for axis in _AXES:
        for clause in table.clauses:
            if getattr(clause, axis) and _product_hit(record.name, code, clause):
                hits[f"{table.scope} {_signal(clause)}"] += 1
                break


def categorize(paths: DataPaths, apply: bool = True) -> Outcome:
    """Decide, optionally write, and always report.

    `apply=False` is the dry run: everything is computed and reported, nothing is written. It
    exists so a rule table can be measured before it is committed -- the alternative is editing
    the catalog to find out what an edit does.
    """
    rules = load_category_rules(paths.category_rules)
    vocabulary = load_vocabulary(paths.taxonomy)
    paint_barcodes = load_paint_barcodes(paths.paints)
    paint_roles = load_paint_roles(paths.paints)
    paint_sizes = load_paint_sizes(paths.paints)
    lexicon = load_lexicon(paths.taxonomy)
    joined = joined_evidence(paths)

    # Validate the TABLES, not just their output: a clause naming an undeclared category that
    # happens to match nothing today would sit undetected until the day a store adds that value.
    for index, entry in enumerate(lexicon.entries if lexicon else []):
        vocabulary.check(entry.category, None, f"category-lexicon entry {index}", role=entry.role)
    manufacturers = set(Taxonomy.load(paths.taxonomy).manufacturers)
    for table in rules.values():
        for index, clause in enumerate(table.clauses):
            vocabulary.check(
                clause.category, clause.packaging, f"{table.scope} clause {index}", role=clause.role
            )
        # A TABLE FOR A PAINT SOURCE IS DEAD BY CONSTRUCTION, and it took two of them to notice.
        # `select_product_observations` admits a `catalog: paints` source's rows only where
        # `crossoverToProducts` selects them, and every row it selects arrives with a category
        # already STAMPED by the crossover -- so it is `stated`, and this stage never reaches it.
        # Tables for mfr-monument and mfr-turbodork were written, reviewed and committed before
        # the dead-clause report showed all fourteen of their clauses matching nothing at all.
        # A MANUFACTURER TABLE IS SCOPED TO A MAKER, NOT A FEED, so it is held to the
        # manufacturer taxonomy instead -- same guard, different register: a table naming something
        # that does not exist can never fire, and a silent no-op table is indistinguishable from a
        # store that publishes no taxonomy.
        if table.manufacturer is not None:
            if table.manufacturer not in manufacturers:
                raise ValueError(
                    f"{table.manufacturer}: rules name a manufacturer with no taxonomy entry"
                )
            continue
        descriptor = joined.descriptors.get(table.source)
        if descriptor is None:
            raise ValueError(f"{table.source}: category rules name a source with no descriptor")
        if descriptor.catalog != "products":
            raise ValueError(
                f"{table.source}: category rules on a `catalog: {descriptor.catalog}` source can "
                f"never fire -- its rows reach the product catalog only through "
                f"`crossoverToProducts`, which stamps a category itself. Delete the table."
            )

    system_labels, army_labels = load_labels(paths.taxonomy)
    armies = load_armies(paths.taxonomy, army_labels)
    corrected = Overrides.model_validate(read_yaml(paths.overrides) or {}) if paths.overrides.exists() else Overrides()
    army_is_ours = {entity for entity, patch in corrected.products.items() if "faction" in patch}
    settings_taxonomy = Settings.load(paths.taxonomy)
    # A SET BY ANY SPELLING. legacy-catalog still writes `box` and `starter`, which categories.yaml
    # maps to `set`; a role must not land on those either.
    set_like = frozenset(
        {"set", *(e.slug for e in vocabulary.packaging if e.mapsTo == "set")}
    )
    # THE ARCHIVE'S ROLES ARE VALIDATED LIKE EVERY OTHER SOURCE OF ONE: the resolver checks what it
    # wrote and this stage checks its tables, but an archive record's `role` reaches a product
    # through the barcode with no check in between until this line.
    for archive_role in sorted(set(paint_roles.values())):
        vocabulary.check(None, None, "paint archive", role=archive_role)
    catch_alls = _load_catch_alls(paths.taxonomy)
    default_hints = {
        sid: descriptor.defaultHints
        for sid, descriptor in joined.descriptors.items()
        if descriptor.defaultHints
    }
    outcome = Outcome(clause_hits=_count_clause_hits(joined.entities, rules))
    if not paths.catalog_products.exists():
        return outcome

    # FILE BY FILE, shards included: each is rewritten in place, so the resolver's layout stands.
    for path in layout.product_files(paths.catalog_products):
        document = read_yaml(path) or {}
        records = [CanonicalProduct.model_validate(row) for row in document.get("products") or []]
        touched = False
        for record in records:
            # ASKED ONCE, PER RECORD, WHATEVER IS ALREADY SETTLED. The axes are independent
            # questions and a product decided on one can be open on the others -- a GW paint pot
            # has a category from the paint catalog and no `packaging` at all, and its own name
            # says `X6`. Asking only for records whose CATEGORY was replaceable is the last place
            # the stage was still gating one axis on another; it left the 912 GW trade multipacks
            # with no packaging while a committed clause matched every one of them.
            members = joined.entities.get(record.id) or []
            decision, conflicts = decide(
                record.id, members, joined.kinds, rules, _barcodes(record), paint_barcodes,
                record.name, lexicon,
                # THE FALLBACK TO `sku` IS LOAD-BEARING AND UNDECLARED (review finding, 2026-09-02):
                # 224 records have no product code and hand the manufacturer's code clauses their
                # retailer sku instead. Two tables rely on it -- reaper.yaml's four-digit ranges
                # never match a normalized five-digit Reaper code, wyrd-games.yaml's `WYR40013-`
                # only matches the hyphenated skus Wyrd's own pattern rejects -- and dropping it
                # would cost 85 categories. Left as it is until those tables say what they read.
                manufacturer=record.manufacturer, code=record.productCode or record.sku,
                # So decide.py can re-read what the sources STATED (the resolver's fold, minus
                # each source's declared fill) and unite it with the shelves of a source at least
                # as authoritative, instead of arguing with it. An override is never extended
                # (`_apply_game_systems`), and a catch-all is refined rather than united.
                default_hints=default_hints, catch_alls=catch_alls,
                paint_roles=paint_roles,
            )
            # A category split is reported only where the record could have changed: on a
            # `stated` or `override` record the retailers' argument decides nothing, and 12 of the
            # 53 rows open on 2026-09-02 were exactly that. A record a RULE decided (mapped, code,
            # lexicon, paint-barcode) still reports, so a second run over this stage's own output
            # writes the same rows as the first.
            # The same rule for the role axis: a `role-disagreement` between a shelf and the
            # archive is worth a look only where the shelf's answer is what the record carries. A
            # maintainer's override or a source's own statement has already settled it.
            # And a role disagreement about a record the axis does not apply to (a shelf and the
            # archive arguing about a book's role) is a row nobody can act on.
            role_applies = record.category in _ROLE_BEARING and record.packaging not in set_like
            outcome.conflicts.extend(
                c for c in conflicts
                if (c.kind != "category-disagreement" or record.categoryBasis not in ("stated", "override"))
                and (c.kind != "role-disagreement" or (role_applies and record.roleBasis not in _ROLE_KEPT))
            )

            # THE CATEGORY, and only where nothing has decided it. `stated` is a source's claim
            # about one product and outranks any table; anything an override set is a maintainer's
            # decision.
            if record.categoryBasis in REPLACEABLE:
                outcome.considered += 1
                if decision is not None and decision.category is not None:
                    outcome.decided += 1
                    outcome.by_basis[decision.basis] += 1
                    record.category = decision.category
                    record.categoryBasis = decision.basis
                    touched = True
                else:
                    _count_unmapped(outcome, members)

            # PACKAGING is additive-only and independent of all of that: a source that stated it
            # stated it about this product, and a table that infers `set` from the words "Paint
            # Sets" is inferring it about a shelf.
            if decision is not None and decision.packaging and record.packaging is None:
                record.packaging = decision.packaging
                touched = True
            # A PAINT SET IS A SET, by the definition of the category (categories.yaml promises a
            # reader both values). `single` is legacy-catalog's word for whatever it did not know to
            # be a box, so on a paint set it is corrected too.
            if record.category == "paint-set" and record.packaging in (None, "single"):
                record.packaging = "set"
                touched = True

            # THE ROLE, after the category and the packaging because both are what make the
            # question applicable -- see _apply_role.
            if _apply_role(record, decision, outcome, set_like):
                touched = True
            if _apply_size(record, members, paint_sizes, outcome):
                touched = True

            vetoed_guess = record.gameSystemsBasis == "classified" and game_axis_vetoed(
                rules, record.manufacturer, record.name, record.productCode or record.sku
            )
            if _apply_game_systems(record, decision, outcome, catch_alls, vetoed_guess):
                touched = True
            # THE ARMY. The rules fill it wherever none is stated, whoever named the game: a shop that says
            # which game a box is for rarely says whose army it is. A maker with a tree of armies then has
            # the last word (armies.py), after a maintainer. A pot of paint, a bare base and a spare part are
            # for any army, whatever word their name borrows (`Contrast: Ork Flesh`).
            if record.id not in army_is_ours:
                army = record.faction or (decision.faction if decision is not None else None)
                if record.category == "paint" or record.role in ("basing", "build"):
                    army = None
                elif tree := armies.get(record.manufacturer):
                    army = tree.of(
                        members, record.productCode or record.sku, record.name, record.gameSystems, army
                    )
                if army != record.faction:
                    record.faction = army
                    touched = True
            if _apply_settings(record, decision, outcome, settings_taxonomy, catch_alls):
                touched = True
            if _apply_generic(record, decision, outcome):
                touched = True
            # THE MEMBERSHIP BASES ARE SETTLED HERE, NOT IN `resolve`, because they are questions
            # about the CATEGORY and `resolve` does not yet know the answer to that one. A paint
            # pot leaves the resolver with NO category at all -- nothing had decided -- and only
            # this stage turns it into `paint`. Deciding
            # `not-applicable` upstream therefore asked the question one pass too early and got
            # `unknown` for 4,189 products that are plainly hobby supplies.
            #
            # Only the DERIVED values are ever recomputed. `stated`, `mapped` and `override`
            # trace to something and this stage has nothing to add to them -- the same rule
            # REPLACEABLE states for categoryBasis, for the same reason.
            completed = complete_membership_bases(record, system_labels, settings_taxonomy)
            for name in ("gameSystemsBasis", "settings", "settingsBasis"):
                if getattr(completed, name) != getattr(record, name):
                    setattr(record, name, getattr(completed, name))
                    touched = True
            _count_manufacturer_hits(record, rules, outcome.clause_hits)
            outcome.catalog_basis[record.categoryBasis or "none"] += 1
            outcome.game_system_basis[record.gameSystemsBasis or "none"] += 1
            outcome.settings_basis[record.settingsBasis or "none"] += 1
        if touched and apply:
            write_yaml(
                path,
                {
                    "manufacturer": document.get("manufacturer") or layout.manufacturer_of(path),
                    "products": [_dump_product(record) for record in records],
                },
            )

    if apply:
        _write_review(paths.categorize_review, outcome, rules)
    return outcome


def _load_catch_alls(taxonomy_dir) -> frozenset[str]:
    """Slugs declared `catchAll: true` -- buckets rather than claims. Read from the taxonomy so
    the set is reviewable data, not a constant compiled into this stage."""
    data = read_yaml(taxonomy_dir / "game-systems.yaml") or {}
    return frozenset(
        e["slug"] for e in data.get("gameSystems") or [] if e.get("catchAll")
    )


def _apply_game_systems(
    record: CanonicalProduct, decision, outcome: "Outcome", catch_alls: frozenset[str],
    vetoed_guess: bool = False,
) -> bool:
    """Fill game systems the evidence never supplied, or report a disagreement. Never overwrite.

    THE RULE ONLY EVER FILLS A HOLE. Where a source already stated a system and a rule disagrees,
    the disagreement is RECORDED and nothing changes -- OBJECTIVES value 5, and the only defensible
    treatment of `legacy-catalog`, which states a gameSystem for 12,395 of 12,395 products it
    touches and is therefore never silent about being unsure.

    "DISAGREES" IS JUDGED AFTER decide.py HAS ASSEMBLED THE WHOLE CLAIM (2026-09-02): a claim from
    a source at least as authoritative as the one that stated the record's value already carries
    that value in its union, so it arrives here as an extension and passes the containment test
    below. What still reports is a lower-ranked claim against a higher-ranked statement.

    ITS 99.9% AGREEMENT IS A BIASED FIGURE, and the bias runs the way that matters. Measured
    2026-08-31 it agreed with live sources 99.9% (Warlord) and 97.4% (GW) -- but that measurement
    can only be taken where a live source also states one, which for Warlord is exactly the 2,871
    products whose store `productType` names a game. Outside that bucket (2026-09-01) 1,027 of
    1,031 Warlord products are stamped `bolt-action`, and 675 of those are contradicted by the
    store's own single game tag: `Viking Hirdmen` and `Boromite Engineers` are not Bolt Action.
    So the fill IS there; the earlier number simply could not see it, because the products it is
    wrong about are the ones nothing else spoke about. Recording the disagreement rather than
    overwriting is still right -- correcting 675 published values is a data change that belongs in
    its own review -- but the report is now expected to grow, not to stay near zero.
    """
    # A GUESS WHERE THE MAKER'S TABLE SAYS NO GAME APPLIES IS CLEARED. Black Library's segment is
    # vetoed for the game axis in games-workshop.yaml (a novel belongs to a setting, not a game),
    # and 111 novels carried an LLM-guessed game there anyway, which then derived a setting and
    # blocked the settings clause; two of the three Old World ones were in the wrong universe.
    # Measured 2026-09-02. The clause that follows places them by setting.
    cleared = False
    if vetoed_guess and record.gameSystemsBasis == "classified":
        record.gameSystems = []
        record.gameSystemsBasis = "unknown"
        cleared = True
    if decision is None or not decision.gameSystems:
        return cleared
    proposed = list(decision.gameSystems)
    settled = set(record.gameSystems)
    if settled == set(proposed) and record.gameSystemsBasis != "classified":
        return False

    # THE TEST IS CONTAINMENT, and on a set-valued field that one test covers what used to be two
    # separate cases plus the one that mattered most.
    #
    #   settled is EMPTY      -- nothing decided; the rule fills it. (`set() <= anything`.)
    #   settled is a SUBSET   -- the rule ADDS a membership and contradicts none. Mantic sells one
    #                            Forge Father squad box into both Deadzone and Firefight;
    #                            legacy-catalog had to pick one and picked `deadzone`, so the rule
    #                            saying `[deadzone, firefight]` is strictly more informative about
    #                            the same product. Under a scalar field there was no such thing as
    #                            extending a claim, which is why the rule used to be "fill a hole
    #                            or report"; on a list there is, and refusing it left 114 products
    #                            asserting half of what their manufacturer says.
    #   otherwise             -- the rule drops or replaces something the catalog states. That is a
    #                            disagreement and is reported, never applied.
    #
    # REFINING A CATCH-ALL IS THE ONE CASE CONTAINMENT DOES NOT COVER, because it REPLACES rather
    # than extends. `other-games` is Games Workshop's own shelf for everything outside its flagship
    # systems and this catalog inherited it wholesale -- 593 products spanning six games GW's own
    # codes name individually. Only slugs explicitly marked `catchAll` qualify, and ALL of the
    # record's current values must be such buckets: refining `[other-games]` is informative, but
    # replacing `[warhammer-40k, other-games]` would drop a real claim to gain a guess.
    #
    # EXTENDING IS A RATCHET, and the pipeline is what makes that safe. Once a rule has added a
    # system, NARROWING that rule cannot take it back -- the record's list is no longer a subset of
    # what the table now proposes, so the next run reports a disagreement and leaves the value
    # alone. That is correct for a stage that must never overwrite a claim, and it is harmless
    # because `resolve` always precedes `categorize` (.github/workflows/catalog-acquire.yml) and
    # rebuilds `gameSystems` from evidence first. Running this stage ALONE after narrowing a table
    # will not undo the wider value; run `resolve` first.
    #
    # A MAINTAINER'S DECISION IS NEVER EXTENDED. `override` is the one basis that means a person
    # weighed this exact product, and the 78 Kill Team entries in overrides.yaml are precisely a
    # decision that those products are `kill-team` AND NOT `warhammer-40k`. A rule proposing both
    # would quietly undo it.
    # STRICTLY MORE, or nothing. An exact agreement is NOT an extension: rewriting the record
    # because a table happens to name what a source already stated would demote its basis from
    # `stated` to `mapped` and lose the fact that a source said it. Measured when this read
    # `<=`: 4,242 products silently lost `stated` provenance to a rule that agreed with them.
    extends = (
        (not settled or settled < set(proposed))
        and record.gameSystemsBasis not in _MAINTAINER_DECIDED
    )
    refines = (
        bool(settled) and settled <= catch_alls
        and record.gameSystemsBasis not in _MAINTAINER_DECIDED
    )
    # A GUESS YIELDS TO EVIDENCE. `classified` is the one basis that means "nothing said anything,
    # so a classifier guessed"; a shelf or the product's own name (decide.py's `claimed`) is
    # something saying something, and it replaces the guess. A code range ALONE does not: GW's
    # `02` range spans two settings, and the classifier is right about `Alith Anar` where the
    # range is not. The replacement is the claim as decide.py assembled it and nothing more, so
    # the next run assembles the same value and finds nothing to do. Measured 2026-09-02: 4 rows
    # where the guess was contradicted (two Kill Team products a classifier had filed as 40k, two
    # Ratkin sculpts Mantic's own store shelves for Firefight) and 179 where a claim confirmed it
    # and the basis becomes `mapped`.
    replaces = record.gameSystemsBasis == "classified" and decision.game_systems_claimed
    if extends or refines or replaces:
        record.gameSystems = proposed
        record.gameSystemsBasis = decision.game_systems_basis
        outcome.game_system_decided += 1
        outcome.by_game_system_basis[decision.game_systems_basis or "?"] += 1
        return True
    # A MAINTAINER'S DECISION ENDS THE QUESTION, so a source contradicting it is not review
    # material -- it is the thing they decided against. GW's own store shelves Kill Team boxes
    # under `Warhammer 40,000 > Unit Type`, which is exactly why the 78 `overrides.yaml` entries
    # exist; reporting that disagreement every night, forever, would be the review file arguing
    # with a decision instead of surfacing an open one.
    if record.gameSystemsBasis in _MAINTAINER_DECIDED:
        return False
    if settled and settled != set(proposed):
        outcome.conflicts.append(
            Conflict(
                record.id,
                "gameSystem-disagreement",
                f"catalog says {'+'.join(sorted(settled))} ({record.gameSystemsBasis}); "
                f"{decision.game_systems_why or decision.why} says {'+'.join(proposed)}",
            )
        )
    return False


def _apply_settings(
    record: CanonicalProduct, decision, outcome: "Outcome", settings: Settings,
    catch_alls: frozenset[str] = frozenset(),
) -> bool:
    """Place a product in a setting where nothing placed it in a game. Never overwrite.

    THE SAME CONTAINMENT TEST `_apply_game_systems` USES, with one more case in front of it: a
    product that HAS games derives its settings from them, so a clause proposing settings for it
    can only agree or disagree with that derivation. Agreement changes nothing; disagreement is
    reported -- `Kings of War: Uncharted Empires` being filed in the Warhammer 40,000 setting by
    some rule is exactly the sort of thing a maintainer should see.
    """
    if decision is None or not decision.settings:
        return False
    proposed = sorted(set(decision.settings))
    # A catch-all-only list (`[other-games]`) places the product in no game and derives no
    # setting; the clause speaks for it as it would for a novel.
    if record.gameSystems and not set(record.gameSystems) <= catch_alls:
        derived = set(settings.for_games(record.gameSystems))
        if derived and not set(proposed) <= derived:
            outcome.conflicts.append(
                Conflict(
                    record.id,
                    "setting-disagreement",
                    f"the games say {'+'.join(sorted(derived))}; "
                    f"{decision.settings_why} says {'+'.join(proposed)}",
                )
            )
        return False
    settled = set(record.settings)
    extends = (
        (not settled or settled < set(proposed))
        and record.settingsBasis not in _MAINTAINER_DECIDED
    )
    if extends:
        record.settings = proposed
        record.settingsBasis = decision.settings_basis
        outcome.settings_decided += 1
        outcome.by_settings_basis[decision.settings_basis or "?"] += 1
        return True
    if record.settingsBasis in _MAINTAINER_DECIDED:
        return False
    if settled and settled != set(proposed):
        outcome.conflicts.append(
            Conflict(
                record.id,
                "setting-disagreement",
                f"catalog says {'+'.join(sorted(settled))} ({record.settingsBasis}); "
                f"{decision.settings_why} says {'+'.join(proposed)}",
            )
        )
    return False


#: The categories the `role` axis applies to. Everything else -- and every set -- carries none: a
#: miniature has no painting role, and a box of pots answers through its members (categories.yaml
#: axis 3; maintainer decision, 2026-09-02).
_ROLE_BEARING = frozenset({"paint", "hobby-auxiliary"})
#: The roles that can only belong to the OTHER category. A pot of paint is never an applicator or
#: a tool; a hobby auxiliary never deposits colour, primes, seals, thins, cleans, textures or
#: pigments -- those are things a chart lists, and a chart-listed thing is `paint`. The rest
#: (basing, build) sit on both sides, because the archive lists Vallejo's ballast jars, putty and
#: bookbinding glue and categories.yaml says the range decides the category and the material the
#: role. A record that crosses this line is a category error or a role error, and until 2026-09-03
#: it published silently -- 36 of them, a colour-forge shelf here, a `MEDIUM`-sized brush there.
_ROLES_NOT_FOR = {
    "paint": frozenset({"applicator", "tool"}),
    "hobby-auxiliary": frozenset({"colour", "primer", "varnish", "medium", "cleaner", "texture", "pigment"}),
}
#: The role bases this stage never rewrites: a maintainer's word and a source's own statement.
_ROLE_KEPT = frozenset({*_MAINTAINER_DECIDED, "stated"})


def _apply_role(
    record: CanonicalProduct, decision, outcome: "Outcome", set_like: frozenset[str] = frozenset({"set"})
) -> bool:
    """Write the role, or its absence, exactly as the category the record NOW carries allows.

    RECOMPUTED EVERY RUN rather than filled once, unlike `packaging`. The category is what makes
    the question applicable and the category can change under it: a record that gains `paint` from
    a new rule table should gain its role the same night, and one an override moves to
    `miniatures` should lose it. `override` alone survives -- a maintainer's word is not recomputed.
    Where the axis applies and nothing answered, the basis says `unknown`, as `categoryBasis`
    does; where it does not apply, both fields are absent, which is a different fact.

    A `stated` role is kept too: it is a source's own word about this product (today only a
    crossover clause stamps one -- resolve/crossover.py::role_for), and a table's inference about a
    shelf does not overrule it, exactly as REPLACEABLE keeps a stated category.
    """
    if record.roleBasis in _ROLE_KEPT:
        outcome.role_basis[record.roleBasis] += 1
        _report_crossing(record, record.role, record.roleBasis, outcome)
        return False
    applicable = record.category in _ROLE_BEARING and record.packaging not in set_like
    role = decision.role if (decision is not None and applicable) else None
    basis = (decision.role_basis if role else "unknown") if applicable else None
    changed = (record.role, record.roleBasis) != (role, basis)
    if changed and role:
        outcome.role_decided += 1
        outcome.by_role_basis[basis] += 1
    record.role, record.roleBasis = role, basis
    outcome.role_basis[basis or "none"] += 1
    _report_crossing(record, role, basis, outcome)
    return changed


def _apply_size(
    record: CanonicalProduct, members: Sequence[Observation], paint_sizes: Mapping[str, Size], outcome: "Outcome"
) -> bool:
    """Fill the net contents of a paint or a supply no source sized. sizes.py has the rules."""
    if record.volumeMl is not None or record.weightG is not None:
        return False
    if record.category not in MEASURED_CATEGORIES or record.packaging not in MEASURED_PACKAGING:
        return False
    titles = [member.name for member in members]
    size, origin, disagree = decide_size(_barcodes(record), titles, paint_sizes)
    if disagree:
        outcome.conflicts.append(Conflict(record.id, "size-disagreement", " | ".join(sorted(set(titles)))))
    if origin is None:
        return False
    record.volumeMl, record.weightG = size
    outcome.sized[origin] += 1
    return True


def _report_crossing(record: CanonicalProduct, role: str | None, basis: str | None, outcome: "Outcome") -> None:
    """A role from the wrong side of the boundary is a review row, not a silent publication. The
    role is still written: the answer may be that the CATEGORY is wrong, and a human reading the
    row needs both halves to decide which."""
    if role and role in _ROLES_NOT_FOR.get(record.category or "", frozenset()):
        outcome.conflicts.append(
            Conflict(record.id, "role-category-mismatch", f"{record.category} with role {role} ({basis})")
        )


def _apply_generic(record: CanonicalProduct, decision, outcome: "Outcome") -> bool:
    """A clause said this product belongs to no game and no setting. Honour it only where nothing
    placed the product anywhere.

    AGAINST A STATED MEMBERSHIP IT IS SILENT, NOT A CONFLICT, and that is a judgement about what
    the two claims mean rather than about which is right. `generic` is the WEAKER statement: a
    shelf saying "this is terrain" or "this is dice" is a claim about the product's kind, and a
    source naming the game it is sold for is a claim about the product. When both exist the
    specific one stands, and a report would say only that a product is on a generic shelf as
    well -- measured 2026-09-02, 89 such rows on the first run, every one a Mantic product that
    legacy-catalog names a game for and Mantic also cross-shelves under TerrainCrate or its
    tournament calendar. Not one was a question.
    """
    if decision is None or not decision.generic:
        return False
    if record.gameSystems or record.settings:
        return False
    touched = False
    for name in ("gameSystemsBasis", "settingsBasis"):
        if getattr(record, name) in DERIVED_BASES and getattr(record, name) != "not-applicable":
            setattr(record, name, "not-applicable")
            touched = True
    if touched:
        outcome.settings_decided += 1
        outcome.by_settings_basis["not-applicable"] += 1
    return touched


def _count_unmapped(outcome: Outcome, members: Sequence[Observation]) -> None:
    """Every raw taxonomy value on a product this stage could not decide, counted per source.

    Counted from the UNDECIDED products only, which is what makes the ranking a worklist rather
    than a census: a value appearing on 900 already-decided products is not work.
    """
    for member in members:
        bucket = outcome.unmapped.setdefault(member.source_id, Counter())
        for key, value in flatten_hints(member.hints).items():
            if value is None or key in NON_TAXONOMY_HINTS or key.split(".", 1)[0] in NON_TAXONOMY_HINTS:
                continue
            for item in value if isinstance(value, (list, tuple, set)) else [value]:
                text = str(item)
                if text:
                    bucket[f"{key}={text}"] += 1


def _write_review(path: Path, outcome: Outcome, rules: Mapping[str, SourceRules]) -> None:
    undecided = sum(outcome.catalog_basis[basis] for basis in REPLACEABLE)
    total = sum(outcome.catalog_basis.values())
    write_yaml(
        path,
        {
            "summary": {
                "products": total,
                "undecided": undecided,
                "byBasis": dict(sorted(outcome.catalog_basis.items())),
                # The run's own contribution, distinct from the catalog state above: 0 here with a
                # low `undecided` means the catalog was already categorized, not that anything is
                # broken.
                "decidedThisRun": outcome.decided,
                # THE TWO MEMBERSHIP AXES, in the same shape. `unknown` on the game axis is the size
                # of the classification problem; on the settings axis it is smaller by exactly the
                # products a rule placed in a setting without a game.
                "gameSystemsByBasis": dict(sorted(outcome.game_system_basis.items())),
                "settingsByBasis": dict(sorted(outcome.settings_basis.items())),
                # THE ROLE AXIS. `none` is the products the axis does not apply to (everything
                # but a paint or a hobby auxiliary, and every set); `unknown` is the ones it
                # applies to and nothing answered -- the role work's own undecided figure.
                "rolesByBasis": dict(sorted(outcome.role_basis.items())),
            },
            "conflicts": [
                {"entity": c.entity, "type": c.kind, "detail": c.detail}
                for c in sorted(outcome.conflicts, key=lambda c: (c.entity, c.kind, c.detail))
            ],
            # Clauses matching NO observation anywhere in the evidence -- see _count_clause_hits.
            # Reported rather than failed: a legitimately dead clause is a fact about the store
            # (a retired value), not a fault in the run, and failing the nightly for it would stop
            # the catalog because a shop renamed a shelf.
            "deadClauses": sorted(
                f"{source} {_signal(clause)}"
                for source, table in rules.items()
                for clause in table.clauses
                if f"{source} {_signal(clause)}" not in outcome.clause_hits
            ),
            # Ranked worklist: the raw values that would decide the most still-undecided products.
            # A tie is broken by the value, not by `most_common`'s first-counted order: that order
            # is the order the product files were read, and which file holds a record is layout,
            # not data (resolve/layout.py). Sharding warlord-games swapped the last two entries of
            # one source's list, both at 12, until this ordered them.
            "unmapped": {
                source: [
                    {"value": value, "wouldDecide": count}
                    for value, count in sorted(counter.items(), key=lambda vc: (-vc[1], vc[0]))[:_UNMAPPED_LIMIT]
                ]
                for source, counter in sorted(outcome.unmapped.items())
                if counter
            },
        },
    )
