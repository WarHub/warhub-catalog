"""Canonical catalog records and human overrides."""
from typing import Literal

from pydantic import BaseModel, ConfigDict, Field, model_validator


class ContentItem(BaseModel):
    """One line of a box's contents as its source prints it: a code, a name, or both."""
    model_config = ConfigDict(extra="forbid")
    code: str | None = None
    name: str | None = None
    # Absent means the source did not say, NOT one.
    quantity: int | None = None

    @model_validator(mode="after")
    def _says_something(self) -> "ContentItem":
        if not self.code and not self.name:
            raise ValueError("a content item needs a code or a name")
        return self


class CanonicalProduct(BaseModel):
    model_config = ConfigDict(extra="forbid")

    id: str
    name: str
    manufacturer: str
    productCode: str | None = None
    sku: str | None = None
    ean: str | None = None
    eanConfidence: str | None = None
    # Extra barcodes a repackaged product carries beyond its primary `ean` (same contents,
    # new box/barcode -- joined via matches.yaml). Empty for the single-barcode majority, so
    # the published `ean` is unchanged for existing consumers. A confirmed barcode displaced
    # by a repackaging join lands here rather than being silently dropped (see resolve_ean).
    additionalEans: list[str] = Field(default_factory=list)
    # THE MAKER'S OTHER CODES FOR THIS SAME BOX -- a re-code that kept the barcode (Warlord's
    # 302412408 -> 302412504), or a second store of the maker's numbering the same product
    # differently. Declared in matches.yaml `codeAliases`; the record's id and `productCode` are the
    # canonical code, and these still name it. Distinct from `supersedes`, where the retired code
    # had a barcode of its own and keeps a record of its own.
    additionalCodes: list[str] = Field(default_factory=list)
    # Archival lineage, from matches.yaml `supersessions`. Both records are published: the retired
    # one keeps its own productCode/ean/name and points forward via `supersededBy`; the surviving
    # one lists its predecessors in `supersedes`. Deliberately NOT expressed as a `status` value --
    # `status` is a free string every consumer filters on, and a new value there would silently
    # exclude exactly the archival records this is meant to keep reachable.
    supersedes: list[str] = Field(default_factory=list)
    supersededBy: str | None = None
    # THE PRODUCT THIS WEB BUNDLE CONTAINS, as an entity id -- a link like `supersededBy`, declared
    # in matches.yaml `bundles`. Warlord sells a rulebook and a web-only "rulebook with special
    # miniature" under two codes and puts the book's ISBN on both; the bundle publishes no barcode
    # of the book's and says which book it is. NOT `contents`: that field is the input of the
    # paint-set contents relation (data/catalog/set-contents/, joined against the paint archive),
    # and a product code in it would be searched for as a paint.
    bundleOf: str | None = None
    # WHICH GAMES THIS PRODUCT BELONGS TO. A LIST, because membership genuinely is one -- a
    # Custodes kit is played in both The Horus Heresy and Warhammer 40,000, a Tzeentch daemon kit
    # in both Age of Sigmar and Warhammer 40,000, and a Kill Team box is a Warhammer 40,000 product
    # as well as a Kill Team one. THE SOURCES ALREADY SAY SO and the scalar field was discarding
    # it: `_first` took whichever row sorted first. Measured 2026-09-01, 19 products have a SINGLE
    # source naming two systems (9 legacy-catalog, 8 mfr-gw-algolia, 2 mfr-warlord-store).
    #
    # AN EMPTY LIST IS NOT A SHORTER ANSWER, it is no answer, and `gameSystemsBasis` says which
    # kind: `not-applicable` (a pot of paint) or `unknown` (a game product nothing classified).
    #
    # A LIST IS NOT THE MODEL FOR UNCERTAINTY, and that distinction decides more of this catalog
    # than multi-membership does. A Black Library novel in GW's `01` segment is Warhammer 40,000 OR
    # The Horus Heresy depending on the book's period -- exactly one, and no field records which.
    # The same holds for every class `games-workshop.yaml` vetoes, and it was tempting to read
    # those vetoes as dual-use populations a list would unlock. MEASURED, they are not: of the 670
    # Forge World products carrying an independently-stated system, the split is horus-heresy 331 /
    # other-games 169 / middle-earth 76 / warhammer-40k 47 / the-old-world 46 / age-of-sigmar 1.
    # Forge World is a production line that makes kits for every GW game, so the class is
    # HETEROGENEOUS -- each kit has one system and the code does not say which -- and writing both
    # into a list would assert a membership no source claims. Those five vetoes stay vetoes.
    gameSystems: list[str] = Field(default_factory=list)
    faction: str | None = None
    # WHAT DECIDED `gameSystems` -- or, for most of the catalog, what decided that nothing did.
    # Sibling of `categoryBasis` below and written for the same reason: a field with a fallback
    # behind it hides its own failures, because every product ends up with a value either way.
    # Here the fallback is `null`, which is worse than a wrong value, because `null` was carrying
    # TWO facts that need opposite responses:
    #
    #   not-applicable  nothing is missing. A pot of Vallejo Model Color belongs to no game system
    #                   and never will. 5,870 products, measured 2026-08-31.
    #   unknown         a game product this pipeline failed to classify. 8,395 products.
    #
    # Conflating them is not a cosmetic problem. `classify --emit-queue` selected on
    # `gameSystem is None`, so 41% of a 14,265-item LLM classification queue was paint waiting to
    # be told it was paint -- and because the queue is sliced positionally, the first 176 batches
    # of any partial wave were nothing else (see classify/_llm_common.py::batch_pending).
    #
    #   stated          a source asserted it for this product.
    #   mapped          a committed rule table over the taxonomy that source itself published, or
    #                   over the manufacturer's own structured product code.
    #   classified      an LLM proposed it. RANKED BELOW EVIDENCE, which it was not before: a
    #                   classification wave wrote its guesses into overrides.yaml, the file whose
    #                   entire purpose is human decisions that outrank every source, so 1,819
    #                   Haiku labels were deciding published records over the sources that
    #                   contradicted them -- including `SQUIG ORANGE (6-PACK) 12ML -> the-old-world`.
    #
    # NOT PUBLISHED YET, for exactly the reason `categoryBasis` gives: the vocabulary is still
    # moving, and churning a consumer contract for a field that is about to grow is the wrong
    # trade. It lives in the archive until it settles.
    gameSystemsBasis: str | None = None
    # WHICH SETTINGS THIS PRODUCT BELONGS TO -- the universe or the period, one layer above the
    # game. See taxonomy.py::Settings for what a setting is. Almost always DERIVED: every game in
    # `gameSystems` names its setting in game-systems.yaml, and this is the union of those. It is a
    # field of its own, rather than a lookup left to the reader, because of the products for which
    # it is NOT derived: a novel belongs to a setting and to no game, and so does a building sold
    # for a whole period. Those are the products the game axis could never place honestly.
    settings: list[str] = Field(default_factory=list)
    # WHAT DECIDED `settings`, in the same register as its two siblings:
    #
    #   derived         follows from `gameSystems` through game-systems.yaml. The common case.
    #   stated/mapped/code/lexicon/override
    #                   decided directly, by the same rungs those words mean elsewhere -- for a
    #                   product with NO game: a Black Library novel's setting from GW's own code
    #                   segment, a Sarissa Normandy building from its maker's range.
    #   not-applicable  belongs to no setting and never will -- a pot of paint, a bag of dice, a
    #                   generic terrain kit. Shared with `gameSystemsBasis`, which then reads the
    #                   same, because "nothing" is one fact about both axes.
    #   unknown         nothing decided.
    #
    # And the value it adds to `gameSystemsBasis` is `setting`: this product belongs to a setting
    # and deliberately to no one game in it. That is the elasticity the two axes buy -- a product
    # is placed by game (a codex), by setting (a novel, a period building) or by neither (paint),
    # and each of the three is a positive statement rather than a hole.
    settingsBasis: str | None = None
    category: str | None = None
    # WHAT DECIDED `category` -- or, where it is null, that nothing did.
    #
    # THE FIELD NO LONGER HAS A FALLBACK BEHIND IT, and that is the whole shape of this pair.
    # `category` used to default to `miniatures` whenever nothing spoke, which meant every product
    # carried a value and a wrong one was invisible by construction. `gameSystemBasis` above was
    # cured of exactly this a change earlier; the two now read the same way. The values, and who
    # writes each:
    #
    #   unknown        resolve/attributes.py -- no source asserted a category, so there is none.
    #                  A source's own declared FILL (SourceDescriptor.defaultHints -- today
    #                  legacy-catalog's blanket `miniatures`) never enters the fold at all, so it
    #                  lands here rather than in a basis of its own.
    #   stated         resolve/attributes.py -- a source asserted this category for this product.
    #   mapped         categorize/decide.py -- a committed rule table over the taxonomy the selling
    #                  store itself published for this product.
    #   code           categorize/decide.py -- the manufacturer's own product code, through a
    #                  committed manufacturer table.
    #   paint-barcode  categorize/decide.py -- the paint catalog publishes this product's barcode.
    #   lexicon        categorize/decide.py -- the published NAME matches a cross-source pattern
    #                  (data/catalog/taxonomy/category-lexicon.yaml). Weakest rung, tried last, and
    #                  the only one available to a source that publishes no taxonomy at all.
    #
    # `unknown` is the only value that means UNDECIDED, and it is what report.py counts
    # (UNDECIDED_BASES). It replaced the pair `guessed`/`default`, which were two different
    # accounts of the same fact -- nobody said -- kept apart only because one of them had a value
    # attached that the catalog was publishing as though it were evidence.
    #
    # NOT PUBLISHED YET, deliberately. The value set is still growing and publishing a field whose
    # vocabulary is about to change would churn the consumer contract repeatedly for one feature.
    # It lives in the archive now, where it is free to evolve, and gets published once stable.
    categoryBasis: str | None = None
    # WHAT THIS HOBBY SUPPLY IS FOR -- axis 3 of categories.yaml (colour, primer, varnish, medium,
    # cleaner, texture, pigment, applicator, tool, basing, build). Answerable only for `paint` and
    # `hobby-auxiliary`, null everywhere else, and null on a set of any kind: the members carry
    # their roles. Declared 2026-09-02 when `paint` stopped meaning "deposits colour" and started
    # meaning "what a maker's chart lists" -- the old boundary had made `category` answer this
    # question by mis-filing every varnish as an auxiliary.
    #
    # `roleBasis` reads exactly like `categoryBasis` (unknown / stated / mapped / code / lexicon /
    # override), plus one rung of its own:
    #
    #   paint-archive  categorize -- the paint archive carries this product's barcode, and the
    #                  archive record's own `role` (decided from the maker's range and name, and
    #                  held to the colourless invariant there) is taken as this product's.
    role: str | None = None
    roleBasis: str | None = None
    packaging: str | None = None
    quantity: int | None = None
    volumeMl: int | None = None
    # NET CONTENTS in grams, for the products sold by mass rather than by volume. Sibling of
    # volumeMl, never a replacement -- either, both or neither. Measured 2026-08-06, only a handful
    # of products name a mass at all (the GW `WH COLOUR PLASTIC GLUE (15g)` regional SKUs and
    # Mantic's `Colour Forge Basing Sand - Fine Grit - 400g`) and none of them carries a volume, so
    # this closes an ABSENCE on the product side rather than correcting an error. It exists chiefly so
    # the cross-catalog seam cannot disagree with itself: a barcode resolving to both a paint and
    # a product must not have net contents on one side and silence on the other.
    #
    # NOTHING FEEDS IT YET AND THAT IS DELIBERATE. It flows the moment a source emits a `weightG`
    # hint (it is in resolve.attributes._HINT_FIELDS), and no source does today -- the only
    # mass-shaped hint in the corpus is Shopify's `grams`, which is GROSS SHIPPING weight on well
    # over a thousand observations (a brush 3 g, an 18 ml dropper 26-31 g) and must never be
    # wired here.
    weightG: int | None = None
    status: str
    availability: str | None = None
    firstSeen: str
    priceGbp: float | None = None
    priceUsd: float | None = None
    priceEur: float | None = None
    priceCad: float | None = None
    url: str | None = None
    imageUrl: str | None = None
    description: str | None = None
    # WHAT IS IN THE BOX, as its source prints it: one item per line of the source's own list, in its
    # order, with whatever of code, name and count the line gives. The input of the set-contents
    # relation (data/catalog/set-contents/, written by scripts/gen_set_contents.py), which is where an
    # item is matched to a paint; the resolver never loads the paint catalog. So nothing is corrected
    # here, a misprint included. One source's list is taken whole: two shops' lists of one box are never
    # merged into a third that neither of them states.
    #
    # None, never [], when no source says: "nobody listed it" is not "the box is empty".
    contents: list[ContentItem] | None = None
    # How the source stated them, because the claims differ:
    # - "stated": a machine-readable list the source published (mfr-reaper's `associatedProducts`),
    #   which is the whole box.
    # - "description": read out of the source's own text (resolve/set_refs.py). A LOWER BOUND: a page may
    #   give a count of colours and name only some of them.
    # - "sku": a case pack of one colour, whose own code names the single it holds.
    contentsFrom: Literal["stated", "description", "sku"] | None = None
    evidence: list[str] = Field(default_factory=list)


class Overrides(BaseModel):
    # extra="forbid" keeps this file to its two keys. Every other kind of hand-authored decision
    # has a file of its own (set-refs.yaml, retained-eans.yaml, withdrawn-eans.yaml), because an
    # entry is worth nothing without the evidence in its comments, and a tool that rewrites a
    # file through PyYAML deletes comments. The since-removed `classify --apply` did exactly that
    # to `setRefs` when it lived here (2026-08-11). A third top-level key is therefore a
    # ValidationError at load time, not a key that quietly waits to be lost.
    model_config = ConfigDict(extra="forbid")
    retract: list[str] = Field(default_factory=list)
    products: dict[str, dict[str, object]] = Field(default_factory=dict)


class NameRange(BaseModel):
    """Which ranges a box's bare names are looked up in, for the boxes whose name matches."""
    model_config = ConfigDict(extra="forbid")
    # Absent: every box the rules above it did not take.
    nameMatches: str | None = None
    # The first of these ranges (`details.set` in the paint archive) that has the name is the one meant.
    order: list[str] = Field(min_length=1)


class SetRefs(BaseModel):
    model_config = ConfigDict(extra="forbid")
    # WHAT THE SOURCE MISPRINTED IN ITS OWN LIST: {product id: {printed code or name: real code}}.
    # Read by scripts/gen_set_contents.py when it resolves a set's members, and by nothing else.
    #
    # LIVES IN ITS OWN FILE, data/catalog/set-refs.yaml (DataPaths.set_refs), which no code in this
    # repo writes. It was a key in overrides.yaml until 2026-08-11, and that was a real defect
    # rather than a tidiness complaint: the since-removed `classify --apply` rebuilt that file from
    # a two-key literal, deleted the block and its 19 lines of evidence, and exited 0. A
    # hand-authored key never shares a path with anything a tool writes.
    #
    # WHY THIS IS NOT THE GENERATOR REWRITING THE SOURCE, which gen_set_contents.py's header
    # forbids in those words. That prohibition is on INFERENCE -- a generator that quietly repairs
    # a ref to make its own output look complete, deciding for itself what the source meant. This
    # is the same separation `overrides.yaml` draws everywhere else in this repo: a human may state
    # a correction, in a committed file, with the evidence beside it, and be reviewed on it; a
    # generator may not derive one. Nothing here is computed -- no edit distance, no nearest-code
    # search, no fuzzy name match. An entry exists only because somebody wrote it.
    #
    # SCOPED TO ONE PRODUCT, never to a source or globally. The same string can be a typo in one
    # box and a real code in another, and a correction that cannot say WHERE it applies would
    # silently rewrite both. It also keeps the entry auditable: the box is the evidence.
    #
    # `contents` on the product record stays VERBATIM and is not touched -- it is documented as
    # what the source prints, and a catalog that quietly launders them loses the only
    # record that the source ever said something else. The correction applies at RESOLUTION, so
    # the member keeps `ref:` exactly as printed and carries `resolvedBy: correction`. That is the
    # same shape the stated-name repair uses for a code a set contradicts itself about.
    #
    # tests/test_repo_data.py::test_every_set_ref_correction_is_live_and_resolvable holds it to
    # both halves of its claim: the mistyped ref must STILL be in that product's contents (if
    # the manufacturer fixes its own prose, the entry is stale and must be deleted, not left to
    # rot), and the corrected code must name exactly one committed paint.
    setRefs: dict[str, dict[str, str]] = Field(default_factory=dict)
    # WHICH RANGE A BARE NAME MEANS, by manufacturer: Green Stuff World's "Nuclear White" is an acrylic
    # colour and an airbrush paint, and a box that prints the name alone says by its own name which it
    # holds. A name one paint has needs no rule.
    ranges: dict[str, list[NameRange]] = Field(default_factory=dict)


class WithdrawnEans(BaseModel):
    model_config = ConfigDict(extra="forbid")
    # BARCODES THIS CATALOG PUBLISHED THAT ARE NOT THIS PRODUCT'S: {product id: [ean, ...]}.
    # The exact inverse of RetainedEans below, and it exists for the case that one cannot reach.
    #
    # `report --ean-guard` refuses to let a published barcode disappear -- rightly, since that is
    # the regression it was built to catch. But the guard cannot tell a barcode LOST from one
    # deliberately WITHDRAWN, so while it was the only voice, a value the evidence had disproved
    # could not be removed: correcting the catalog and passing CI were mutually exclusive. Every
    # entry here is a barcode a maintainer has established belongs to something else, and the guard
    # reports it as `withdrawn` instead of `lost`.
    #
    # THE BAR IS OBJECTIVES 1's "genuinely bad or invalid", which is deliberately high and which
    # "it looks wrong" does not clear. What clears it is evidence that the value IS SOMETHING ELSE:
    # it belongs to a different, named product, or it was minted by a reseller rather than the
    # manufacturer. A barcode that is merely uncorroborated stays published and stays `conflicted`
    # -- that is what `ean-mismatch` is for, and a thin case belongs there, not here.
    #
    # WITHDRAWING IS NOT RE-HOMING. If the value belongs to another product IN this catalog, the
    # fix is to let that product's own evidence carry it, not to move it by hand -- nothing here
    # adds a barcode anywhere. An entry only ever removes.
    #
    # HAND-AUTHORED, in its own file (data/catalog/withdrawn-eans.yaml, DataPaths.withdrawn_eans),
    # for the same reason RetainedEans and SetRefs have theirs: an entry here is worth nothing
    # without the evidence in its comments, and no tool writes this file.
    withdrawn: dict[str, list[str]] = Field(default_factory=dict)


class RetainedEans(BaseModel):
    model_config = ConfigDict(extra="forbid")
    # BARCODES THIS CATALOG PUBLISHED THAT NO SOURCE ATTESTS ANY MORE: {product id: [ean, ...]}.
    # Re-attached to that record's `additionalEans` at resolve time so they keep resolving
    # (docs/OBJECTIVES.md 3: anything published stays addressable).
    #
    # THE HOLE IT PLUGS is narrow and real. `resolve/corroborate.py` builds `additionalEans` out of
    # the barcodes some observation currently asserts, and the ledger keeps only the LATEST
    # observation per key -- `EvidenceStore.upsert` replaces a record wholesale. So a source that
    # silently CHANGES the barcode on a handle it already had does not leave a loser to retain; the
    # old value leaves the evidence entirely and there is nothing for the resolver to keep. That is
    # the one path by which a published barcode can still vanish, and it is the only one measured:
    # 2026-08-22, across every barcode the catalog has ever published (14,295 at 98fa5f9), exactly
    # two have disappeared, both by this route.
    #
    # STATED, NEVER DERIVED, and in its own hand-authored file (data/catalog/retained-eans.yaml,
    # DataPaths.retained_eans) for the same reason SetRefs has one: an entry here is worthless
    # without the evidence in its comments, and no tool writes this file. A generator must not add
    # entries -- "this barcode was published once" is a fact about our own releases that a human
    # checks against git history, not something to infer from the current tree.
    #
    # ADDITIVE ONLY. Retention can add a barcode to `additionalEans`; it can never change a primary
    # `ean`, never remove anything, and never resurrect a retracted record. A retained value that
    # some source starts asserting again is simply already there, and de-duplicated.
    retained: dict[str, list[str]] = Field(default_factory=dict)
