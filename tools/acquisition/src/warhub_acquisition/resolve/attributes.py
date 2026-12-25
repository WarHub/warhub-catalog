"""Fold an entity's observations into one canonical record; derive lifecycle."""
import re
import unicodedata
from collections.abc import Iterable

from warhub_acquisition.models.catalog import CanonicalProduct, Overrides
from warhub_acquisition.taxonomy import Settings
from warhub_acquisition.models.descriptor import KIND_PRIORITY, is_makers_own, kind_of
from warhub_acquisition.models.observation import Observation
from warhub_acquisition.resolve.corroborate import EanResolution
from warhub_acquisition.resolve.identity import entity_id
from warhub_acquisition.resolve.listings import is_gift_copy, page_is_gone, says_discontinued
from warhub_acquisition.resolve.set_refs import (
    contents_from_case_sku,
    contents_from_description,
    contents_from_lines,
    contents_from_names,
)

# `weightG` is NET CONTENTS in grams for a product sold by mass (added 2026-08-06), first-wins
# across the kind-ordered members exactly like `volumeMl` beside it. It is NOT Shopify's `grams`
# hint, which is gross shipping weight and stays out of this tuple.
# `gameSystem` is NOT here. Every other field in this tuple folds first-wins to a single value;
# game systems fold to a LIST -- of at most one element here; see below -- and the two rules
# cannot share a loop.
_HINT_FIELDS = (
    "faction", "category", "packaging", "quantity", "volumeMl", "weightG",
    "description", "role",
)
_DIRECT_FIELDS = ("name", "sku", "availability", "url", "imageUrl", "priceGbp", "priceUsd", "priceEur", "priceCad")
_OF_THE_PAGE = ("url", "availability")


def _first(values: list[object | None]) -> object | None:
    return next((value for value in values if value is not None), None)


def _is_dropped(row: Observation, miss_threshold: int) -> bool:
    """Whether the shop no longer lists the product."""
    return row.missStreak >= miss_threshold or page_is_gone(row)


def _lifecycle(members: list[Observation], kinds: dict[str, str], miss_threshold: int) -> tuple[str, bool]:
    """The product's status, and whether every shop that had it has stopped listing it.

    A MAKER'S OWN WORD DECIDES. What its shop lists is `current`. What it says it withdrew is
    `discontinued`, whoever still has stock, the maker included: a shop's stock is `availability`.
    It says so in a dated register (an `archived` row: GW's, gw_trade_sheets.py) or in the title of
    the listing ("Orc Army - DISCONTINUED", listings.py). What its shop has merely stopped listing, or
    keeps in its data after taking the page down, is `suspected-discontinued`.

    A PAGE THAT ONLY AN ARCHIVE STILL HAS is one no shop lists. If the shop was the maker's own, the
    product is `discontinued`. If it was a reseller's, the maker has not spoken, and it is
    `suspected-discontinued`.

    A RESELLER'S LISTING says a product is `current` only where the maker says nothing, and not when
    its title says the reseller has discontinued it. That is about the reseller's shelf.

    THE FROZEN IMPORT copied its titles from the makers' shops, so "DISCONTINUED" in one is the
    maker's word too, until the maker lists the product without it. A lifecycle it states as a field
    is a maintainer's decision, and wins.

    A barcode database corroborates a barcode and says nothing about sale: its rows are never missed,
    so they count in neither direction.
    """
    kind = {member.key: kind_of(member, kinds) for member in members}
    curated = [member for member in members if kind[member.key] == "curated"]
    maker = [member for member in members if kind[member.key] == "manufacturer"]
    curated_status = _first([member.hints.get("status") for member in curated])
    if curated_status in ("discontinued", "delisted"):
        return str(curated_status), False

    live = [member for member in members if not member.archived and kind[member.key] != "barcode-db"]
    shops = [member for member in live if kind[member.key] != "curated"]
    dropped = {m.key for m in shops if _is_dropped(m, miss_threshold)}
    listed = [m for m in shops if m.key not in dropped and not says_discontinued(m)]
    if any(kind[member.key] == "manufacturer" for member in listed):
        return "current", False
    withdrawn = any(member.archived for member in maker) or any(says_discontinued(m) for m in [*maker, *curated])
    if withdrawn or (not live and any(is_makers_own(member, kinds) for member in members)):
        return "discontinued", False
    if not live:
        return "suspected-discontinued", True
    if not shops:
        return str(curated_status or "current"), False
    if listed and not maker:
        return "current", False
    return "suspected-discontinued", len(dropped) == len(shops)


# What a shop shows in place of a picture it does not have: a card that says so (Goblin Gaming's `demo_` files are
# all one), a brand's logo, and a page's background, which the old import took with the end of its CSS rule.
_NO_PICTURE = re.compile(
    r"coming[-_ ]?soon|(?<![a-z])no-?image|/product-default|/demo_[0-9a-f]{8}-|/vallejo-logo|\);$", re.IGNORECASE
)

# What a shop writes where a number is asked for and there is none: a word, a note, its software's own id (Steamforged)
# or its print service's (Wyrd's `3991439_10187`).
_NO_NUMBER = re.compile(
    r"bundle|not ?an ?item|not available|.*\(used elsewhere\)|\d{7}_\d{5}|[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}",
    re.IGNORECASE,
)


def _stated(member: Observation, name: str, on_sale: bool) -> object | None:
    """What a row states in one of `_DIRECT_FIELDS`.

    A page read from a web archive (`archiveTimestamp`) is the page as it was. Its address may lead
    nowhere today, so the link is to the capture. Its price is what the maker or shop asked then: the
    last one, for a product no longer sold, and out of date for one that is.
    An empty text states nothing, and must not stand before what another row says.
    """
    value = getattr(member, name)
    if value == "":
        return None
    if name == "imageUrl" and value and _NO_PICTURE.search(value):
        return None
    if name == "sku" and value and _NO_NUMBER.fullmatch(value):
        return None
    captured = member.hints.get("archiveTimestamp")
    if value is None or not captured:
        return value
    if name == "url":
        return f"https://web.archive.org/web/{captured}/{value}"
    return None if on_sale and name.startswith("price") else value


def _letters(name: str) -> str:
    return "".join(c for c in name.lower() if c.isalnum())


def _whole_name(members: list[Observation], cut_at: dict[str, int]) -> str:
    """The first member's name, or the fuller one it is the beginning of, where its source cuts names
    (`SourceDescriptor.namesCutAt`). A space the cut fell on is gone, hence one character less. A name
    that ends in a closed bracket just fitted."""
    first = members[0]
    limit = cut_at.get(first.source_id)
    if limit is None or len(first.name) < limit - 1 or first.name.endswith(")"):
        return first.name
    begins = _letters(first.name)
    longer = (m.name for m in members[1:] if _letters(m.name).startswith(begins) and len(_letters(m.name)) > len(begins))
    return next(longer, first.name)


def _tidied(name: str) -> str:
    """The name without a separator left over at its end (`Black Seas Rulebook -`), and with each letter one
    character (an e with two dots after it is `ë`)."""
    return unicodedata.normalize("NFC", re.sub(r"\s*[-–,;:]+$", "", name))


def _holds(sku: str | None, code: str | None) -> bool:
    """Whether a shop's number is the code, whatever a shop put around or into it (`VAL-ST-CAM003`)."""
    squash = lambda text: re.sub(r"[^A-Z0-9]", "", (text or "").upper())
    return bool(code) and squash(code) in squash(sku)


def resolve_attributes(
    entity: str,
    members: list[Observation],
    kinds: dict[str, str],
    ean: EanResolution,
    code: str | None,
    miss_threshold: int = 3,
    superseded: frozenset[str] = frozenset(),
    category_maps: dict[str, dict] | None = None,
    member_codes: dict[str, str | None] | None = None,
    default_hints: dict[str, dict[str, str]] | None = None,
    stale_fields: dict[str, list[str]] | None = None,
    names_cut_at: dict[str, int] | None = None,
    factions: frozenset[str] | None = None,
    listing_id_sources: frozenset[str] = frozenset(),
) -> CanonicalProduct:
    # A repackaging join folds an OLD product code's observations (superseded) into the surviving
    # entity. Their attributes describe the retired box (a stale price, an old image), so within a
    # source kind they must lose to the surviving code's observations -- otherwise a still-live
    # old-packaging manufacturer page could pin a stale price over the current one. This does NOT
    # touch the curated>manufacturer>retailer>archive kind ladder: it only breaks ties WITHIN a
    # kind, and is a no-op for the single-code majority (no member is superseded there). A
    # promotion's copy of a listing loses the same way (resolve/listings.py), and so does a page its
    # shop has taken down and still states an old price for.
    ordered = sorted(
        members,
        key=lambda m: (
            KIND_PRIORITY.get(kind_of(m, kinds), 9),
            m.key in superseded or is_gift_copy(m.key),
            page_is_gone(m),
            m.key,
        ),
    )
    # `sku` is the only direct field that IDENTIFIES this product rather than describing it, so it
    # is the only one a member may be disqualified from supplying. An observation re-homed onto the
    # record its barcode scans as still carries the OTHER side's product code as its SKU -- that is
    # exactly what join.py's `supersession-stale-code` re-homing establishes about it -- and
    # publishing that would state a falsehood: `productCode: 99070207021` beside
    # `sku: 99120207208`, the code of a different product. A member whose SKU normalizes to a
    # DIFFERENT product code than this entity's is therefore skipped here. A retailer's own
    # catalogue number (`GWS94-22` -- no normalized code at all) is NOT a competing claim about
    # GW's numbering and still qualifies, which is why this tests the NORMALIZED code rather than
    # string-comparing raw SKUs.
    #
    # The number a shop's software gave the listing (`skuIsListingId`, Radaddel's `120563`) says nothing about
    # the product, and the publisher puts `sku` in the place of a missing `productCode`: it stays in the evidence.
    foreign = {
        member.key
        for member in members
        if code is not None
        and member_codes is not None
        and member_codes.get(member.key) not in (None, code)
    }
    # A source can be authoritative AND stale at the same time, so the winner is decided per FIELD
    # rather than once per member. `SourceDescriptor.staleFields` names the fields a source carries
    # as a frozen snapshot; for those, and only those, it sorts behind every other member whatever
    # its kind. `sorted` is stable, so the kind ladder above still decides everything else and this
    # is a no-op for every source that declares nothing.
    #
    # It DEMOTES, it does not exclude: a stale member still supplies a field nothing live has, which
    # is what keeps the 1,714 priceUsd and 231 availability values legacy-catalog is the only source
    # of. See SourceDescriptor.staleFields for the four-way measurement that made this per-field.
    stale = {sid: frozenset(names) for sid, names in (stale_fields or {}).items() if names}

    # The link is to a page that opens, whoever's it is, before one that was taken down. Everything else a
    # maker said before it dropped the product stands: its last price is newer than its trade form's.
    gone = {m.key for m in members if _is_dropped(m, miss_threshold)}

    def _for(name: str) -> list[Observation]:
        return sorted(
            ordered,
            key=lambda m: (name in stale.get(m.source_id, frozenset()), name in _OF_THE_PAGE and m.key in gone),
        )

    # A HINT A SOURCE DECLARES AS ITS OWN FILL IS NOT A CLAIM ABOUT THIS PRODUCT, so it never
    # enters the fold. `SourceDescriptor.defaultHints` names those values; until now it only
    # LABELLED them after the fact, which left the fill winning the fold and a lower-ranked
    # source's real assertion discarded behind it.
    defaults = default_hints or {}

    def _claimed(member: Observation, name: str) -> object | None:
        value = member.hints.get(name)
        if value is not None and defaults.get(member.source_id, {}).get(name) == value:
            return None
        if name == "faction" and factions is not None and value not in factions:
            return None
        return value

    status, off_every_shelf = _lifecycle(members, kinds, miss_threshold)
    on_sale = status == "current"

    fields: dict[str, object] = {}
    for name in _DIRECT_FIELDS:
        eligible = _for(name)
        if name == "sku" and member_codes is not None:
            # A number that holds this record's code comes before one that does not: a publisher's shop
            # numbers a book by its ISBN, and a retailer by its own `137962`.
            eligible = sorted(
                (m for m in eligible if m.key not in foreign), key=lambda m: not _holds(m.sku, code)
            )
        if name == "sku":
            eligible = [m for m in eligible if m.source_id not in listing_id_sources or _holds(m.sku, code)]
        fields[name] = _first([_stated(member, name, on_sale) for member in eligible])
    for name in _HINT_FIELDS:
        fields[name] = _first([_claimed(member, name) for member in _for(name)])
    fields["name"] = _tidied(_whole_name(_for("name"), names_cut_at or {}))

    # A SOURCE ROW NAMES ONE GAME, AND SO DOES THIS FOLD. Measured 2026-09-01 over all 19,904
    # observations carrying a `gameSystem` hint -- legacy-catalog, mfr-gw-algolia,
    # mfr-warlord-store, mfr-corvus-belli, mfr-para-bellum, seed-curated -- exactly ZERO carry more
    # than one value. No source has ever asserted dual membership in this field, so there is
    # nothing here to widen, and the list this writes is empty or a single element.
    #
    # TAKING ONE SOURCE'S SEVERAL ROWS AS A JOINT CLAIM IS WRONG, which is worth recording because
    # it looks right and was briefly implemented here. 19 products have one source whose rows
    # disagree, and not one of them is a listing that names two games. They are two other things:
    #
    #   * ONE PRODUCT CODE COVERING SEVERAL LISTINGS -- `Custodian Guard`, `Shield-Captain` and
    #     `Vexilus Praetor` share a code and the entity holds all three rows. The dual membership
    #     is real there, but it is the JOIN saying so, not the source.
    #   * A BAD JOIN. `M24 Chaffee, US light tank` and `Germanic command` both carry EAN
    #     5060200844311 on the Warlord store, so one entity holds both rows -- and folding them
    #     jointly published a WWII tank as a Hail Caesar product. 3 of the 9 products that rule
    #     produced were false in exactly that way, and its own description names Achtung Panzer!
    #     as the second game, which is not what it published.
    #
    # THE HONEST SIGNAL IS THE TAXONOMY, and `categorize` is where it is read: GW's Algolia rows
    # carry a `hierarchy` whose `lvl0` is a LIST (94 products name two systems once the
    # `Other Games` catch-all is discounted) and Mantic shelves 114 products under both Deadzone
    # and Firefight. Those are claims about a product; this is a fold over rows that may not
    # describe the same one.
    stated_system = _first([_claimed(member, "gameSystem") for member in _for("gameSystem")])
    fields["gameSystems"] = [str(stated_system)] if stated_system is not None else []

    # A source asserted it for this product. Recorded rather than inferred later, because by the
    # time anything downstream sees the record, a value folded from a hint and one written by a
    # rule table are indistinguishable -- which is how 1,819 LLM guesses came to sit in the same
    # field as 12,802 source claims with nothing to tell them apart.
    if fields["gameSystems"]:
        fields["gameSystemsBasis"] = "stated"

    # Fallback classification from a source's raw category taxonomy (today only mfr-gw-trade's
    # `tradeCategory`, mapped in data/catalog/mappings/<source>.yaml). Applied ONLY when no source
    # supplied a gameSystem directly, and it never overrides one -- it fills the products (chiefly
    # the GW trade ingest's China Order Form rows) that would otherwise publish gameSystem: null.
    # `ordered` already puts higher-priority/surviving sources first, so the first member whose
    # source maps its tradeCategory to a system wins.
    if not fields["gameSystems"] and category_maps:
        for member in ordered:
            trade_category = member.hints.get("tradeCategory")
            mapping = category_maps.get(member.source_id) if trade_category else None
            if not mapping:
                continue
            prefix = str(trade_category).split(" - ", 1)[0]
            system = (mapping.get("gameSystem") or {}).get(prefix)
            if system:
                fields["gameSystems"] = [system]
                fields["gameSystemsBasis"] = "mapped"
                break

    # WHAT IS IN THE BOX (CanonicalProduct.contents). The first statement found wins whole, the
    # strongest kind first: a list the source published as data, its own text, and last the code of a
    # case pack. Two sources' lists are never merged.
    def _hint(name: str) -> list | None:
        return _first([_claimed(member, name) for member in _for("contents")])

    stated = [{"code": str(code)} for code in _hint("contentSkus") or []]
    text = fields["description"] and str(fields["description"])
    for source, contents in (
        ("stated", stated),
        ("description", contents_from_description(text)),
        ("description", contents_from_lines(_hint("contentLines"))),
        ("description", contents_from_names(_hint("contentNames"))),
        ("description", [{"code": code} for code in _hint("contentCodes") or []]),
        ("sku", contents_from_case_sku(
            fields.get("sku") and str(fields["sku"]), fields.get("name") and str(fields["name"]))),
    ):
        if contents:
            fields["contents"], fields["contentsFrom"] = contents, source
            break

    # NOTHING IS GUESSED HERE ANY MORE. `category` used to fall back to `miniatures` whenever no
    # source spoke, which put a value on every product and so made a wrong one invisible -- the
    # exact defect `gameSystem` was cured of one change earlier. A category nothing asserted is
    # now absent, and `unknown` says so. `categorize` is what fills it from a rule table.
    fields.setdefault("category", None)
    fields["categoryBasis"] = "unknown" if fields["category"] is None else "stated"
    # THE ROLE AXIS is stated only by a crossover stamp today (no store publishes one), and
    # unlike the category it has no `unknown` here: whether the question applies at all depends
    # on the category, which the categorize stage settles -- it writes `unknown` where it applies
    # and nothing where it does not (categorize/stage.py::_apply_role).
    if fields.get("role") is not None:
        fields["roleBasis"] = "stated"

    if off_every_shelf:
        fields["availability"] = "unknown"

    return CanonicalProduct(
        id=entity,
        manufacturer=members[0].manufacturer,
        productCode=code,
        ean=ean.ean,
        eanConfidence=ean.confidence,
        additionalEans=ean.additional,
        status=status,
        firstSeen=min(member.firstSeen for member in members),
        evidence=sorted(member.key for member in members),
        **fields,
    )


def apply_overrides(product: CanonicalProduct, overrides: Overrides) -> CanonicalProduct:
    patch = overrides.products.get(product.id)
    if not patch:
        return product
    # revalidate the merged record so an unknown key or wrong-typed value in
    # human-edited overrides.yaml fails loudly instead of being dropped
    merged = CanonicalProduct.model_validate({**product.model_dump(), **patch})
    if patch.get("category") is not None:
        merged.categoryBasis = "override"
    if patch.get("role") is not None:
        merged.roleBasis = "override"
    if patch.get("gameSystems") is not None:
        merged.gameSystemsBasis = "override"
    if patch.get("settings") is not None:
        merged.settingsBasis = "override"
    return merged


def apply_classification(
    product: CanonicalProduct,
    decisions: dict[str, dict],
    accepted: str = "classified",
    titles: Iterable[str] = (),
    factions: frozenset[str] | None = None,
) -> CanonicalProduct:
    """Apply an LLM classification, and ONLY where the evidence said nothing.

    THIS USED TO BE AN OVERRIDE, and that was the defect. `classify --apply` merged its decisions
    into data/catalog/overrides.yaml -- the file whose whole purpose is a human's judgement
    outranking every source -- and `apply_overrides` runs last, so a Haiku label beat the
    manufacturer that contradicted it. Measured 2026-08-31: 3,182 decisions, all `decidedBy: llm`,
    1,819 of them deciding a published record. Among them `SQUIG ORANGE (6-PACK) 12ML` ->
    the-old-world and `CONTRAST: BLACK LEGION` -> warhammer-40k: a colour is not a game product,
    and no source ever said it was.

    A guess is now what it always was, ranked accordingly: it fills a hole and can never fill
    anything else. A human override still outranks it, because `apply_overrides` still runs after.

    A decision is filed under the id the product had when it was made. For a product without a code
    that was its listing's title, whatever the resolver has learned to take off titles since, so the
    listings' `titles` are looked up too.
    """
    ids = [product.id, *(entity_id(product.manufacturer, None, title) for title in titles)]
    decision = next((decisions[i] for i in ids if i in decisions), None)
    if not decision or product.gameSystems or not decision.get("gameSystem"):
        return product
    # THE DECISION FILE STAYS SCALAR and is not migrated, because its scalar shape is its contract:
    # the prompt tells the model to "pick EXACTLY ONE slug", so a record there is one answer to one
    # question. Wrapping it here says that plainly; rewriting 3,182 cached decisions into
    # single-element lists would only make a guess look like a measurement of membership.
    army = decision.get("faction")
    if factions is not None and army not in factions:
        army = None
    return product.model_copy(
        update={
            "gameSystems": [str(decision["gameSystem"])],
            "faction": product.faction or army,
            "gameSystemsBasis": accepted,
        }
    )


#: Categories for which a game system is a category error rather than a missing value. A pot of
#: paint belongs to no game system and never will; saying `unknown` about it invites a classifier
#: to keep asking. `terrain` and `book` are deliberately NOT here -- a Necromunda bulkhead and a
#: Space Marines codex both belong to a system.
_NO_GAME_SYSTEM_CATEGORIES = frozenset({"paint", "paint-set", "hobby-auxiliary"})


#: The `gameSystemsBasis` / `settingsBasis` values this module is allowed to rewrite. Everything
#: else -- `stated`, `mapped`, `code`, `classified`, `override` -- traces to something and is left
#: exactly as it was. `setting` is here because it is derived from the settings axis and must
#: follow it; `derived` because it follows the game axis.
DERIVED_BASES = frozenset({"unknown", "not-applicable", "setting", "derived", None})


def complete_membership_bases(
    product: CanonicalProduct, system_labels: dict[str, str], settings: "Settings"
) -> CanonicalProduct:
    """Settle the two membership axes against each other, and name what an empty one means.

    THREE POSITIVE STATES AND ONE HOLE, and a product ends in exactly one of them:

      by game      `gameSystems` is non-empty. `settings` DERIVES from it -- each game names its
                   setting in game-systems.yaml -- and `settingsBasis` says `derived`. A hand
                   override of `settings` is the one thing that is not re-derived.
      by setting   `gameSystems` is empty and `settings` is not: a novel, a building sold for a
                   whole period. `gameSystemsBasis` says `setting` -- this product belongs to a
                   setting and deliberately to no one game in it.
      by nothing   both empty, and the category says why: a pot of paint belongs to no game and
                   no universe. Both bases say `not-applicable`.
      unknown      both empty and nothing said why. Both bases say `unknown`.

    THE PREDICATE FOR THE LAST TWO IS SAFE BY CONSTRUCTION, not by accuracy: it is only consulted
    when both lists are ALREADY empty, so it cannot erase a value anything else established. That
    matters, because the obvious formulation -- "category is paint, therefore no game system" --
    is measurably wrong: 411 products carry both, and they are real. `Infinity: JSA Paint Set` is
    a paint set AND an Infinity product; a faction transfer sheet is hobby-auxiliary AND belongs
    to its army.

    A NAMED COLOUR IS STILL A COLOUR, which is the one judgement encoded here. `CONTRAST: BLACK
    LEGION (18ML)` names a 40k faction and is a pot of paint; `Warhammer 40,000: Paints + Tools`
    is a boxed product for a game. The separator is whether the record is a single colour, and
    the test for that is the source's own words -- a volume, a multipack count, or `spray`.

    ONLY DERIVED BASES ARE EVER REWRITTEN (`DERIVED_BASES`). A `stated` game, a `mapped` setting
    or an `override` on either axis is a fact someone established and this function has nothing
    to add to it.
    """
    update: dict[str, object] = {}
    # A CATCH-ALL IS NOT A PLACEMENT. `other-games` is GW's own shelf for everything outside its
    # flagship systems; a record holding only that has not been placed in any game, so its settings
    # come from a clause (the 06 segment is 40k-universe boxed games, all 24 read) exactly as a
    # novel's do, and the games it holds derive nothing. Measured 2026-09-02: 18 records with no
    # setting and no way to one.
    placing = [g for g in product.gameSystems if g not in settings.catch_alls]
    if placing:
        if product.settingsBasis != "override":
            derived = settings.for_games(product.gameSystems)
            update["settings"] = derived
            if derived:
                update["settingsBasis"] = "derived"
            elif settings.all_settingless(product.gameSystems):
                update["settingsBasis"] = "not-applicable"
            else:
                update["settingsBasis"] = "unknown"
        return product.model_copy(update=update) if update else product
    if product.settings:
        if not product.gameSystems and product.gameSystemsBasis in DERIVED_BASES:
            update["gameSystemsBasis"] = "setting"
        return product.model_copy(update=update) if update else product
    if product.category not in _NO_GAME_SYSTEM_CATEGORIES or _names_a_game_system(
        product.name, system_labels
    ):
        basis = "unknown"
    else:
        basis = "not-applicable"
    # A `not-applicable` ALREADY ON THE RECORD IS A VERDICT AND STAYS. The categorize stage writes
    # it when a store's own shelf says the product belongs to no game (`generic`, e.g. Mantic's
    # TerrainCrate shelf), and that is a claim about the product this predicate -- a guess from the
    # category -- must not downgrade to `unknown`. Measured 2026-09-02: 18 TerrainCrate kits lost
    # the verdict this way the moment a code-range fill stopped pre-empting it. The predicate can
    # still set `not-applicable` where nothing spoke; it only never takes one away.
    for name in ("gameSystemsBasis", "settingsBasis"):
        if name == "gameSystemsBasis" and product.gameSystems:
            continue  # a catch-all-only list keeps whatever basis put it there
        current = getattr(product, name)
        if current in DERIVED_BASES and current != "not-applicable":
            update[name] = basis
    return product.model_copy(update=update) if update else product


_COLOUR_RECORD = re.compile(r"\d+\s*ml\b|\(\s*\d+\s*[- ]?pack\s*\)|\bx\s?\d+\b|\bspray\b", re.IGNORECASE)


def _names_a_game_system(name: str, system_labels: dict[str, str]) -> bool:
    """True when the product's own name names a game system AND the record is not a single colour.

    Driven by the taxonomy's labels rather than a hand-listed set of game names, so a system added
    to `game-systems.yaml` is recognised here the same day.
    """
    text = (name or "").lower()
    # A label is found as words of the name: `Square Bases` does not name the game Quar.
    labels = (re.escape(label.lower()) for label in system_labels.values() if len(label) > 3)
    if not any(re.search(rf"(?<!\w){label}(?!\w)", text) for label in labels):
        return False
    return _COLOUR_RECORD.search(text) is None
