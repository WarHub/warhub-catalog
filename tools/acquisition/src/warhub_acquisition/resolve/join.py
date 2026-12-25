# tools/acquisition/src/warhub_acquisition/resolve/join.py
"""Deterministic entity resolution: group observations via union-find."""
import re
from collections.abc import Mapping
from dataclasses import dataclass, field

from pydantic import BaseModel, ConfigDict, Field

from warhub_acquisition.ean import canonical_ean
from warhub_acquisition.models.descriptor import KIND_PRIORITY, kind_of
from warhub_acquisition.models.observation import Observation
from warhub_acquisition.resolve.identity import entity_id, slugify
from warhub_acquisition.resolve.releases import store_releases
from warhub_acquisition.taxonomy import Taxonomy


class Matches(BaseModel):
    model_config = ConfigDict(extra="forbid")
    joins: dict[str, str] = Field(default_factory=dict)
    aliases: dict[str, str] = Field(default_factory=dict)
    # Declared product lineage: `{retired entity id: surviving entity id}`. Unlike `joins` (which
    # merges observations that are ONE product) this is a LINK between two products that both keep
    # their own record -- the retired one keeps its own product code, barcode, name and firstSeen,
    # and gains `supersededBy`; the survivor gains `supersedes`. People own boxes for decades, so a
    # retired code/barcode must stay resolvable rather than being folded away. See resolve/resolver.py
    # for where the link is stamped, and the union barrier below for what stops the two sides
    # silently re-merging.
    supersessions: dict[str, str] = Field(default_factory=dict)
    # Hand corrections for a single observation whose retailer SKU carries the WRONG product code,
    # bridging two genuinely different products into one entity. Maps observation key -> the correct
    # normalized product code. Applied before union-find grouping so the mis-coded observation joins
    # the right entity and the other product splits back out. Use ONLY for a demonstrable retailer
    # mis-code (e.g. a single-miniature listing tagged with an army-set's code); it is not a general
    # re-slotting tool. See resolve/join.py where `code` is computed.
    reassignCodes: dict[str, str] = Field(default_factory=dict)
    # Listings whose number is not theirs, or cannot be told to be: the maker's shop gives one number to
    # two different products. Such a row is read as stating no code, and its product is named by its title.
    # Where the right number is known, `reassignCodes` is the correction.
    rejectCodes: list[str] = Field(default_factory=list)
    # Hand corrections for a single observation attributed to the WRONG MANUFACTURER, mapping
    # observation key -> the correct manufacturer slug. Applied before anything else in
    # `join_observations`, so the corrected row groups, names and publishes as that manufacturer's.
    #
    # WHY A SOURCE GETS THIS WRONG. Manufacturer attribution is per-source machinery, and two of the
    # shapes in use here cannot see who makes a thing at all: `legacy-catalog` takes it from the
    # PATH the old .NET pipeline filed a record under (`migrate/legacy.py` builds the key prefix and
    # the manufacturer from the same `manufacturerSlug` field), and a Shopify `vendor` string is
    # whatever the STORE typed. Both answer "whose shelf was this on", which is the same as "who
    # made it" right up until a store resells someone else's accessory.
    #
    # This is not a re-slotting tool and it is not for a judgement call. The bar is that the item's
    # OWN manufacturer, or its GS1 company prefix, says otherwise -- and the entry says which.
    reassignManufacturer: dict[str, str] = Field(default_factory=dict)
    # Barcodes a source asserted on ONE listing that are demonstrably not that product's, mapping
    # observation key -> the barcodes to disbelieve. The observation keeps everything else it says.
    #
    # WHY THIS CANNOT BE LEFT TO THE CONFLICT. A barcode is an identity, so a wrong one does two
    # things a wrong price never does: it MERGES two unrelated products through
    # `resolve/join.py`'s (manufacturer, ean) union, and it publishes -- a loser lands in
    # `additionalEans` and the record then answers to a barcode belonging to something else.
    # Recording the disagreement in conflicts.yaml leaves both of those in the published catalog.
    #
    # THE BAR IS THE SAME AS reassignManufacturer's, and deliberately high: the item's OWN
    # manufacturer must assert a different barcode for it, or the GS1 company prefix must belong to
    # someone else. "Two sources disagree" is NOT enough -- that is what `ean-mismatch` is for, and
    # a genuine repackaging looks exactly like it. An entry says which of the two it is.
    rejectEans: dict[str, list[str]] = Field(default_factory=dict)
    # `rejectEans` KEYED BY THE CODE A LISTING IS FILED UNDER, not by the listing:
    # `{source_id: {entity id: [barcodes]}}`. Every row of that source whose own catalogue number
    # (its `reassignCodes` entry, else the code parsed from its sku) names that entity disbelieves
    # those barcodes. The bar and the effect are rejectEans's; only the key differs.
    #
    # WHY A SECOND KEY. A nightly harvest can surface a listing that `main`'s ledger has never
    # seen, and its observation key then exists only on the bot branch -- which cannot merge while
    # the fusion that listing causes is unadjudicated. An entry keyed by that observation names a
    # row `main` does not have, and `test_the_fused_entity_tripwire_is_not_vacuous` rightly calls
    # it dangling there. The entity id and the barcode are the MAKER's, and every tree holds the
    # maker's register, so this key can be checked wherever it lands: the test for this map fails
    # unless the maker gives the code another barcode and gives the barcode to another code.
    #
    # IT IS ALSO THE EXACT KEY FOR A LISTING THE STORE RE-FILED: it acts only while the store files
    # a listing under that code. A listing that `main`'s ledger holds under the barcode's own code
    # is right there, and a listing-keyed entry would disbelieve the barcode on it regardless.
    rejectEansByCode: dict[str, dict[str, list[str]]] = Field(default_factory=dict)
    # Which of an entity's competing barcodes is the PRIMARY, mapping entity id -> the ean. For the
    # case `rejectEans` deliberately refuses: two sources disagree, and the loser cannot be shown to
    # be something else, so it must stay published -- but the automatic choice is still wrong.
    #
    # WHY AN AUTOMATIC RULE CANNOT GET THESE RIGHT. With no live MANUFACTURER barcode to be
    # authoritative, `resolve/corroborate.py` falls back to `strength`, which ranks by how live and
    # how numerous the ASSERTING SOURCES are. That is a proxy for freshness, and it knows nothing
    # about the barcode itself -- so a single well-fed retailer outranks a curated import even where
    # the import's value is the one that fits the manufacturer's own allocation.
    #
    # THE BAR IS EVIDENCE ABOUT THE VALUE, not about who says it, and the entry says what that
    # evidence is. This does NOT delete the loser: it keeps every competing barcode in
    # `additionalEans` and leaves `eanConfidence: conflicted`, because the sources really do
    # disagree. It removes only the conflicts.yaml row, which means "a human still has to look at
    # this" and stops being true once one has. An entry naming an ean the entity's own evidence
    # never asserts is a fabrication, and tests/test_repo_data.py fails on it.
    preferEans: dict[str, str] = Field(default_factory=dict)
    # TWO PRODUCTS THAT SHARE A BARCODE BY THE MAKER'S CHOICE: `{bundle id: the id of the product
    # whose barcode the bundle's listing carries}`. Warlord's web store sells a rulebook and a
    # web-only "rulebook with special miniature" listing as two products under two codes, and puts
    # the BOOK's ISBN on both pages -- 30 pairs measured 2026-09-02. The barcode is printed on the
    # book, so it is the book's: resolve/join.py leaves it with the component, drops it from every
    # row filed under the bundle's code, and the two stay two records. The bundle's record links
    # to the component in `bundleOf`. A barcode only the bundle's rows carry is the bundle's own
    # and is untouched.
    #
    # NOT a supersession: nothing was retired, and the maker asserts the barcode under BOTH codes,
    # so the ownership rule that decides a supersession pair (the code the manufacturer asserts a
    # barcode under owns it) would hand the book's ISBN to the bundle.
    bundles: dict[str, str] = Field(default_factory=dict)
    # ONE PRODUCT, TWO OF THE MAKER'S OWN CODES, ONE BARCODE: `{alias id: canonical id}`. A re-code
    # without a re-barcode -- Warlord's Belgian Carabiniers went 302412408 -> 302412504 on the same
    # box, Steamforged's two Warmachine battlegroups carry a steamforged.com code and a
    # warmachine.gg code. The resolver already builds ONE record for these (one barcode, one
    # group); what it could not do was publish the second code, and `supersessions` cannot express
    # it because there is no second barcode for the retired side to own. An alias code is read as
    # the canonical one when a row is coded, and the record publishes it in `additionalCodes` so
    # the old number still names the product.
    codeAliases: dict[str, str] = Field(default_factory=dict)

    def rejected_eans(self, key: str, source_id: str, filed_under: str | None) -> set[str]:
        """The barcodes one row's claim is disbelieved on, canonical: its own `rejectEans` entry
        plus its source's `rejectEansByCode` entry for the entity id it is filed under. The single
        reading that `join_observations` and the repo-data tripwires share."""
        values = list(self.rejectEans.get(key, ()))
        if filed_under is not None:
            values.extend(self.rejectEansByCode.get(source_id, {}).get(filed_under, ()))
        return {ean for ean in map(canonical_ean, values) if ean is not None}


def listed_code(
    source_id: str,
    manufacturer: str | None,
    sku: str | None,
    taxonomy: Taxonomy,
    sku_is_listing_id: Mapping[str, bool],
) -> str | None:
    """The maker's product code a row states in its `sku` -- the one reading every stage shares.

    A SHOP'S OWN LISTING NUMBER IS NOT A PRODUCT CODE, WHATEVER IT LOOKS LIKE. A source that
    declares `skuIsListingId` has said what its sku is, and a maker whose codes are bare digits
    cannot contradict it: Corvus Belli's `codePattern` is six digits and so is every number
    radaddel gives a listing. The day that shop's Corvus Belli shelf was first harvested
    (2026-12-16) its numbers became product codes on 102 records, and put a second code on 236
    more.
    """
    if not manufacturer or sku_is_listing_id.get(source_id):
        return None
    return taxonomy.normalize_code(manufacturer, sku)


def stated_code(
    key: str,
    source_id: str,
    manufacturer: str | None,
    sku: str | None,
    taxonomy: Taxonomy,
    matches: Matches,
    sku_is_listing_id: Mapping[str, bool],
) -> str | None:
    """`listed_code` after the hand corrections: a row's `reassignCodes` entry, nothing for a row in
    `rejectCodes`, else the maker's code parsed from its sku."""
    if key in matches.reassignCodes:
        return matches.reassignCodes[key]
    if key in matches.rejectCodes:
        return None
    return listed_code(source_id, manufacturer, sku, taxonomy, sku_is_listing_id)


def filed_under(
    key: str,
    source_id: str,
    manufacturer: str | None,
    sku: str | None,
    taxonomy: Taxonomy,
    matches: Matches,
    sku_is_listing_id: Mapping[str, bool],
) -> str | None:
    """The entity id a row is filed under by its own catalogue number (`stated_code`), which is what
    `rejectEansByCode` keys on. None for a row with no manufacturer or no parseable code."""
    if not manufacturer:
        return None
    code = stated_code(key, source_id, manufacturer, sku, taxonomy, matches, sku_is_listing_id)
    return f"{manufacturer}/{code}" if code else None


@dataclass
class JoinResult:
    entities: dict[str, list[Observation]] = field(default_factory=dict)
    ambiguous: list[dict] = field(default_factory=list)
    # Observation key -> the maker's OTHER code that row carried, read as the canonical one under
    # `Matches.codeAliases`. The resolver publishes them as `additionalCodes`.
    aliased_codes: dict[str, str] = field(default_factory=dict)
    # The canonical code each of those rows was read as.
    canonical_codes: dict[str, str] = field(default_factory=dict)
    # Observation key -> the maker's code read from `SourceDescriptor.codeFromHint`, for a row whose
    # sku states none. The resolver counts it as that row's code, so a product only such a row
    # names publishes the code and not just an id spelled like one.
    hint_codes: dict[str, str] = field(default_factory=dict)
    # `{retired entity id: surviving entity id}`: the links `matches.yaml` declares, their ids read
    # through `aliases`, and the ones the maker's own store states (resolve/releases.py).
    supersessions: dict[str, str] = field(default_factory=dict)


class _UnionFind:
    def __init__(self) -> None:
        self.parent: dict[str, str] = {}

    def find(self, x: str) -> str:
        self.parent.setdefault(x, x)
        while self.parent[x] != x:
            self.parent[x] = self.parent[self.parent[x]]
            x = self.parent[x]
        return x

    def union(self, a: str, b: str) -> None:
        ra, rb = self.find(a), self.find(b)
        if ra != rb:
            self.parent[max(ra, rb)] = min(ra, rb)  # deterministic root choice


def _priority(observation: Observation, kinds: dict[str, str]) -> tuple[int, str]:
    return (KIND_PRIORITY.get(kind_of(observation, kinds), 9), observation.key)


def _code_pairs(
    declared: dict[str, str], aliases: dict[str, str]
) -> dict[str, list[tuple[str, str]]]:
    """`{entity id: entity id}` as `{manufacturer: [(code, code), ...]}`, alias-resolved on both
    sides. A pair whose sides name different manufacturers, or a name-slug rather than a code, is
    inert here -- nothing can bridge it by code anyway."""
    pairs: dict[str, list[tuple[str, str]]] = {}
    for left, right in sorted(declared.items()):
        left = aliases.get(left, left)
        right = aliases.get(right, right)
        left_manufacturer, _, left_code = left.partition("/")
        right_manufacturer, _, right_code = right.partition("/")
        if left_manufacturer == right_manufacturer and left_code and right_code and left_code != right_code:
            pairs.setdefault(left_manufacturer, []).append((left_code, right_code))
    return pairs


def _code_variants(a: str, b: str) -> bool:
    """Two spellings of one code: equal once punctuation is dropped, or one a prefix of the other."""
    x = "".join(ch for ch in a.upper() if ch.isalnum())
    y = "".join(ch for ch in b.upper() if ch.isalnum())
    return x.startswith(y) or y.startswith(x)


def _listing_url(observation: Observation) -> str | None:
    """One page on one storefront. Query strings and a trailing slash are not part of it."""
    if not observation.url:
        return None
    return str(observation.url).split("?")[0].split("#")[0].rstrip("/").lower() or None


def _shelf_manufacturer_corrections(
    observations: list[Observation], manufacturer_is_shelf: dict[str, bool]
) -> tuple[dict[str, str], list[dict]]:
    """`{observation key: the maker}` for rows whose manufacturer is the shelf they sat on.

    A source that declares `manufacturerIsShelf` filed the row by where it found it. Any other
    source observing the SAME product URL read that page's own vendor field, so it is the one
    saying who made the thing. See SourceDescriptor.manufacturerIsShelf.

    A URL whose non-shelf rows disagree AMONG THEMSELVES corrects nothing: two stores could
    describe one page differently only by one of them being wrong, and this is not the place to
    guess which."""
    if not any(manufacturer_is_shelf.values()):
        return {}, []
    shelf_rows: dict[str, list[Observation]] = {}
    stated: dict[str, set[str]] = {}
    for observation in observations:
        url = _listing_url(observation)
        if url is None or not observation.manufacturer:
            continue
        if manufacturer_is_shelf.get(observation.source_id):
            shelf_rows.setdefault(url, []).append(observation)
        else:
            stated.setdefault(url, set()).add(observation.manufacturer)
    corrections: dict[str, str] = {}
    reports: list[dict] = []
    for url, rows in sorted(shelf_rows.items()):
        makers = stated.get(url) or set()
        if len(makers) != 1:
            continue
        maker = next(iter(makers))
        for observation in rows:
            if observation.manufacturer == maker:
                continue
            corrections[observation.key] = maker
            reports.append(
                {
                    "type": "shelf-manufacturer-corrected",
                    "key": observation.key,
                    "name": observation.name,
                    "shelf": observation.manufacturer,
                    "maker": maker,
                    "url": url,
                }
            )
    return corrections, reports


def _image_code(observation: Observation, taxonomy: Taxonomy) -> str | None:
    """The maker's code in the name of a listing's picture (SourceDescriptor.codeFromImageName).

    `126363-metal-color-burnt-iron-77721-1.webp`: the shop's number, the listing's handle, the code,
    a counter. The handle is what tells a code with a hyphen in it (`ak9600-02`) from the words before
    it, so it is read off letter by letter, past the punctuation the shop's two spellings of it differ
    in (`0-2-needle` and `0_2-needle`). A picture named after anything else says nothing."""
    if not (observation.imageUrl and observation.url and observation.sku and observation.manufacturer):
        return None
    named = _PICTURE_NAME.search(observation.imageUrl)
    if named is None or named["house"] != observation.sku:
        return None
    rest = named["rest"].lower()
    for letter in observation.url.split("?")[0].rstrip("/").rsplit("/", 1)[-1].lower():
        if letter.isalnum():
            rest = rest.lstrip("-_")
            if not rest.startswith(letter):
                return None
            rest = rest[1:]
    if rest[:1] not in ("-", "_"):
        return None
    number = rest.lstrip("-_")
    return taxonomy.normalize_code(observation.manufacturer, number) or taxonomy.pack_code(
        observation.manufacturer, number
    )


_PICTURE_NAME = re.compile(r"/(?P<house>\d+)-(?P<rest>[^/?]+)-\d+\.[a-z]+(?:\?|$)", re.IGNORECASE)


def _own_number(
    observation: Observation, taxonomy: Taxonomy, code_from_image: Mapping[str, bool]
) -> str | None:
    """The one code a listing gives itself short of stating it: the product of the trade pack its
    number names, or the code in its picture's name.

    A shop may give the pack's number a second time as its barcode, with a check digit behind it
    (`9919999910603` beside `99199999079037`). Where the two are different packs there is no telling
    which one the listing is."""
    if not observation.manufacturer:
        return None
    if code_from_image.get(observation.source_id):
        return _image_code(observation, taxonomy)
    code = taxonomy.pack_code(observation.manufacturer, observation.sku)
    scanned = taxonomy.pack_code(observation.manufacturer, (observation.ean or "")[:-1])
    return code if scanned in (None, code) else None


def _short_numbers(
    observations: list[Observation], codes: Mapping[str, str | None]
) -> dict[tuple[str, str], dict[str, str]]:
    """(manufacturer, short number) -> the codes the maker gives it to, each with the maker's name."""
    numbers: dict[tuple[str, str], dict[str, str]] = {}
    for observation in observations:
        number, code = (observation.hints or {}).get(_SHORT_NUMBER), codes[observation.key]
        if number and code and observation.manufacturer:
            numbers.setdefault((observation.manufacturer, str(number).strip()), {})[code] = observation.name
    return numbers


def _short_number_code(
    observation: Observation, taxonomy: Taxonomy, numbers: Mapping[tuple[str, str], Mapping[str, str]]
) -> str | None:
    """The code of the one product with the short number a listing gives (`Manufacturer.shortCode`).

    A shop mistypes a number (`08-08` on a pot of Castellan Green), so the title has to agree with the
    maker's name: half the words of the name are in it, a word GW cut short included."""
    number = taxonomy.short_code(observation.manufacturer or "", observation.sku, observation.name)
    named = numbers.get((observation.manufacturer or "", number or ""), {})
    if len(named) != 1:
        return None
    ((code, name),) = named.items()
    title, words = slugify(observation.name).split("-"), slugify(name).split("-")
    said = [w for w in words if any(w == t or (len(w) > 3 and t.startswith(w)) for t in title)]
    return code if 2 * len(said) >= len(words) else None


_SHORT_NUMBER = "sscCode"


def _hint_candidates(
    observation: Observation, taxonomy: Taxonomy, code_from_hint: Mapping[str, str]
) -> set[str]:
    """Everything in a row's hint that is shaped like its maker's code (SourceDescriptor.codeFromHint)."""
    hint = code_from_hint.get(observation.source_id)
    if hint is None or not observation.manufacturer:
        return set()
    value = (observation.hints or {}).get(hint)
    if value is None:
        return set()
    values = value if isinstance(value, (list, tuple, set)) else [value]
    # A TAG WITH A SPACE IN IT IS A SHELF NAME, NOT AN ARTICLE NUMBER. `normalize_code` drops
    # spaces before it matches, so `Warlord Games` and `BA Deutschland` came out as `WARLORDGAMES`
    # and `BADEUTSCHLAND` -- both shaped like Warlord's alpha codes -- and made every candidate set
    # ambiguous. No maker's article number contains whitespace.
    return {
        code
        for raw in values
        if not any(ch.isspace() for ch in str(raw).strip())
        and (code := taxonomy.normalize_code(observation.manufacturer, str(raw)))
    }


def _hint_codes(
    observations: list[Observation],
    codes: Mapping[str, str | None],
    taxonomy: Taxonomy,
    code_from_hint: Mapping[str, str],
    code_from_image: Mapping[str, bool],
    sku_is_listing_id: Mapping[str, bool],
    declared_codes: frozenset[tuple[str, str]],
) -> dict[str, str]:
    """Observation key -> the code taken from its listing. `codes` is what each row states itself,
    and a row that states a code never gets another. `_own_number` is asked before the tags, because it
    is one number and not a list of words, and the maker's short number after them, because it is not
    the code itself.

    A SHELF IS NOT A CODE. A shop also tags its shelves, and a permissive `codePattern` reads
    `FLIEGERASSE` ("flying aces", 18 listings), `USA-K47` (12) and `DEAKTIVIERT` ("disabled") as
    Warlord codes. A code names one product, so a tag that several listings share is a shelf, and
    a tag of letters alone is a word -- unless some other source files a product under it, which
    makes it a code however it looks (`401510008`: one box, a German and an English listing).

    EXACTLY ONE CANDIDATE OR NOTHING, once the shelves are out: a shop's tag list is prose, and a
    code that names the wrong product MERGES two records.

    A BARCODE THAT ANOTHER ROW FILES UNDER A CODE DECIDES, AND THE TAG IS SILENT. The barcode
    identifies the box in hand while a lister's catalogue number goes stale across a re-code.
    `ret-radaddel:soulblight-gravelords-lauka-vai-...` tagged GW's CURRENT code while the listing
    carried the RETIRED box's barcode, and taking the tag fused a declared supersession pair into
    one record. THE UNIT IS THE LISTING: `skuIsListingId` re-attaches a listing's rows to each
    other, so a barcode on one of them speaks for all of them.

    BUT A BARCODE THAT NO ROW FILES UNDER ANY CODE SAYS NOTHING ABOUT WHICH PRODUCT IT IS, and
    there the tag is the only thing that does. It is taken when the barcode and the tag are on the
    same row, no row or other listing gives the code another barcode, and no listing with this
    barcode is tagged with another code. An `_own_number` may also be on another row of the listing,
    when the listing has had that one barcode only: 34 listings on 2026-12-23, all read, all right.
    Silencing the tag here too published the product twice where the maker lists it without a barcode
    (`ak-interactive/AK712` beside `ak-interactive/acrylic-thinner`), and without its product code
    everywhere else.

    THE ONE EXCEPTION TO THE FIRST BARCODE RULE is a barcode declared to belong to two products
    (`Matches.bundles`): a book and the web bundle that contains it scan the same, so the tag is
    the only thing that says which of the two the listing is, and it is taken when it names either
    side of a declared pair, unless that side is known to have another barcode.
    """

    def listing(observation: Observation) -> tuple[str, str]:
        if observation.sku and sku_is_listing_id.get(observation.source_id):
            return (observation.source_id, observation.sku)
        return (observation.source_id, observation.key)

    candidates: dict[str, set[str]] = {}
    numbered: set[str] = set()
    hinted: dict[str, str] = {}
    stated_codes: set[tuple[str, str]] = set()
    stated_eans: set[tuple[str, str]] = set()
    eans_of_code: dict[tuple[str, str], set[str]] = {}
    listing_eans: dict[tuple[str, str], set[str]] = {}
    short_numbers = _short_numbers(observations, codes)
    for observation in observations:
        if not observation.manufacturer:
            continue
        ean = canonical_ean(observation.ean)
        code = codes[observation.key]
        if ean is not None:
            listing_eans.setdefault(listing(observation), set()).add(ean)
        if code is not None:
            stated_codes.add((observation.manufacturer, code))
            if ean is not None:
                stated_eans.add((observation.manufacturer, ean))
                eans_of_code.setdefault((observation.manufacturer, code), set()).add(ean)
        elif own := _own_number(observation, taxonomy, code_from_image):
            candidates[observation.key] = {own}
            numbered.add(observation.key)
        elif found := _hint_candidates(observation, taxonomy, code_from_hint):
            candidates[observation.key] = found
        elif short := _short_number_code(observation, taxonomy, short_numbers):
            candidates[observation.key] = {short}
            numbered.add(observation.key)

    listings_of_code: dict[tuple[str, str], set[tuple[str, str]]] = {}
    for observation in observations:
        for code in candidates.get(observation.key, ()):
            listings_of_code.setdefault((observation.manufacturer, code), set()).add(listing(observation))

    codes_of_ean: dict[tuple[str, str], set[str]] = {}
    hinted_eans: dict[tuple[str, str], set[str]] = {}
    for observation in observations:
        named = {
            code
            for code in candidates.get(observation.key, ())
            if (observation.manufacturer, code) in stated_codes
            or not (code.isalpha() or len(listings_of_code[(observation.manufacturer, code)]) > 1)
        }
        if len(named) != 1:
            continue
        code = hinted[observation.key] = next(iter(named))
        for ean in listing_eans.get(listing(observation), ()):
            codes_of_ean.setdefault((observation.manufacturer, ean), set()).add(code)
            hinted_eans.setdefault((observation.manufacturer, code), set()).add(ean)

    taken: dict[str, str] = {}
    for observation in observations:
        if (code := hinted.get(observation.key)) is None:
            continue
        coded = (observation.manufacturer, code)
        ean = canonical_ean(observation.ean)
        eans = {ean} if ean else listing_eans.get(listing(observation), set())
        bundled = coded in declared_codes and eans <= eans_of_code.get(coded, eans)
        if eans and not bundled:
            scanned = (observation.manufacturer, min(eans))
            if (
                (ean is None and (observation.key not in numbered or len(eans) > 1))
                or scanned in stated_eans
                or eans_of_code.get(coded)
                or codes_of_ean[scanned] != {code}
                or hinted_eans[coded] - listing_eans[listing(observation)]
            ):
                continue
        taken[observation.key] = code
    return taken


def join_observations(
    observations: list[Observation],
    taxonomy: Taxonomy,
    kinds: dict[str, str],
    matches: Matches,
    sku_is_listing_id: dict[str, bool] | None = None,
    manufacturer_is_shelf: dict[str, bool] | None = None,
    code_from_hint: dict[str, str] | None = None,
    code_from_image: dict[str, bool] | None = None,
    id_outlives_code: dict[str, bool] | None = None,
) -> JoinResult:
    result = JoinResult()
    sku_is_listing_id = sku_is_listing_id or {}
    code_from_hint = code_from_hint or {}
    derived_manufacturers, shelf_reports = _shelf_manufacturer_corrections(
        observations, manufacturer_is_shelf or {}
    )
    result.ambiguous.extend(shelf_reports)
    # Hand corrections to WHAT AN OBSERVATION SAYS come first, so every later step -- grouping, the
    # cross-manufacturer-ean check, `group_entity_id`, and the members `resolve_attributes` and
    # `corroborate` fold -- sees one answer. The evidence file is never rewritten: a source's claim
    # stays that source's claim (OBJECTIVES 5), and the correction lives in matches.yaml where it
    # is reviewable next to its reason.
    if (
        matches.reassignManufacturer
        or matches.rejectEans
        or matches.rejectEansByCode
        or derived_manufacturers
    ):
        corrected_observations = []
        for observation in observations:
            update: dict[str, object] = {}
            # A hand correction names one row and its reason, so it outranks the derivation.
            manufacturer = matches.reassignManufacturer.get(
                observation.key
            ) or derived_manufacturers.get(observation.key)
            if manufacturer:
                update["manufacturer"] = manufacturer
            # Read with the CORRECTED manufacturer, since that is the one the row groups under.
            rejected = matches.rejected_eans(
                observation.key,
                observation.source_id,
                filed_under(
                    observation.key,
                    observation.source_id,
                    manufacturer or observation.manufacturer,
                    observation.sku,
                    taxonomy,
                    matches,
                    sku_is_listing_id,
                )
                if observation.source_id in matches.rejectEansByCode
                else None,
            )
            if rejected and canonical_ean(observation.ean) in rejected:
                update["ean"] = None
            corrected_observations.append(
                observation.model_copy(update=update) if update else observation
            )
        observations = corrected_observations
    ordered = sorted(observations, key=lambda o: _priority(o, kinds))

    # barcode-db observations must never MINT an entity -- they exist only to corroborate an
    # ean some OTHER (non-barcode-db) source already asserted for the same manufacturer. Collect
    # every (manufacturer, ean) pair asserted by a non-barcode-db observation up front, so the
    # classify loop below can tell a barcode-db observation that is genuinely joining an existing
    # entity from one whose ean matches nothing -- the latter must be dropped, not name-joined.
    non_barcode_db_eans: dict[str, set[str]] = {}
    for observation in ordered:
        if not observation.manufacturer:
            continue
        if kind_of(observation, kinds) == "barcode-db":
            continue
        ean = canonical_ean(observation.ean)
        if ean is not None:
            non_barcode_db_eans.setdefault(observation.manufacturer, set()).add(ean)

    # classify: unattributed (no manufacturer), unjoined barcode-db (ean matches no other
    # source's assertion for this manufacturer -- see above), degenerate (no code/EAN/forced-join
    # and empty name slug -- would otherwise form a bogus "manufacturer/" entity), else attributed.
    # Declared pairs of the maker's OWN codes, both read the way the supersession barrier reads
    # its pairs: entity ids resolved through `aliases`, reduced to two codes under one manufacturer.
    bundle_pairs = _code_pairs(matches.bundles, matches.aliases)
    declared_codes = frozenset(
        (manufacturer, code)
        for manufacturer, pairs in bundle_pairs.items()
        for pair in pairs
        for code in pair
    )
    alias_codes = {
        (manufacturer, alias): canonical
        for manufacturer, pairs in _code_pairs(matches.codeAliases, matches.aliases).items()
        for alias, canonical in pairs
    }

    stated = {
        observation.key: stated_code(
            observation.key,
            observation.source_id,
            observation.manufacturer,
            observation.sku,
            taxonomy,
            matches,
            sku_is_listing_id,
        )
        for observation in ordered
    }
    # AFTER the corrections above, because `rejectEans` takes barcodes away and a listing whose
    # only barcode was disbelieved has none.
    result.hint_codes = _hint_codes(
        ordered, stated, taxonomy, code_from_hint, code_from_image or {}, sku_is_listing_id, declared_codes
    )

    attributed: list[Observation] = []
    codes: dict[str, str | None] = {}
    eans: dict[str, str | None] = {}
    for observation in ordered:
        if not observation.manufacturer:
            result.ambiguous.append({"type": "unattributed", "key": observation.key, "name": observation.name})
            continue
        code = stated[observation.key] or result.hint_codes.get(observation.key)
        # A DECLARED ALIAS IS READ AS THE CANONICAL CODE, and remembered: the row still said the
        # other number, and the record publishes it (`additionalCodes`).
        if code is not None and (observation.manufacturer, code) in alias_codes:
            result.aliased_codes[observation.key] = code
            code = alias_codes[(observation.manufacturer, code)]
            result.canonical_codes[observation.key] = code
        ean = canonical_ean(observation.ean)
        forced = matches.joins.get(observation.key)
        is_barcode_db = kind_of(observation, kinds) == "barcode-db"
        if (
            is_barcode_db
            and not forced
            and ean not in non_barcode_db_eans.get(observation.manufacturer, set())
        ):
            result.ambiguous.append(
                {
                    "type": "barcode-db-unjoined",
                    "key": observation.key,
                    "name": observation.name,
                    "ean": observation.ean,
                }
            )
            continue
        if code is None and ean is None and not forced and slugify(observation.name) == "":
            result.ambiguous.append(
                {"type": "degenerate-name", "key": observation.key, "name": observation.name}
            )
            continue
        codes[observation.key] = code
        eans[observation.key] = ean
        attributed.append(observation)

    # --- declared bundles: the barcode both sides carry belongs to the component ----------------
    # A barcode asserted under the bundle's code AND under the component's code is the component's
    # (that is what the declaration says), so every row filed under the bundle's code loses it
    # before the unions below -- the two never meet through it, and nothing re-homes: the row keeps
    # the bundle's code, because that is what its store sells under it. A barcode the bundle's rows
    # alone carry is the bundle's own. Reported per row, as a placement rather than a question.
    if bundle_pairs:
        # THE UNIT IS THE LISTING, as it is for `_code_from_hint`'s barcode guard: a source that
        # declares `skuIsListingId` holds one listing as two rows, and radaddel's older copy
        # carries the barcode while the newer one carries the tag that names the code. Read per
        # row, the plain book's ISBN was never "asserted under the plain code" and the bundle kept
        # it -- three of the 32 pairs, 2026-09-02. So a listing's barcode counts for the one code
        # any of its rows carries.
        listing_rows: dict[tuple[str, str], list[Observation]] = {}
        for observation in attributed:
            if observation.sku and sku_is_listing_id.get(observation.source_id):
                listing_rows.setdefault((observation.source_id, observation.sku), []).append(observation)

        def listing_code(observation: Observation) -> str | None:
            code = codes[observation.key]
            if code is not None:
                return code
            rows = listing_rows.get((observation.source_id, observation.sku or ""), ())
            found = {codes[row.key] for row in rows} - {None}
            return next(iter(found)) if len(found) == 1 else None

        eans_by_code: dict[tuple[str, str], set[str]] = {}
        for observation in attributed:
            code, ean = listing_code(observation), eans[observation.key]
            if code is not None and ean is not None:
                eans_by_code.setdefault((observation.manufacturer, code), set()).add(ean)
        component_of: dict[tuple[str, str, str], str] = {}
        for manufacturer, pairs in bundle_pairs.items():
            for bundle_code, component_code in pairs:
                shared = eans_by_code.get((manufacturer, bundle_code), set()) & eans_by_code.get(
                    (manufacturer, component_code), set()
                )
                for ean in shared:
                    component_of[(manufacturer, bundle_code, ean)] = component_code
        # The row itself loses the barcode, the way `rejectEans` takes one away: the resolver's
        # barcode fold reads the observations, not this function's bookkeeping.
        # STRIPPED BY LISTING TOO (review finding, 2026-09-02): the shared barcode was computed per
        # listing but cut per row, so a radaddel listing whose newer row carries the bundle's code
        # and whose older row carries the ISBN kept the ISBN on the older row, joined the book
        # through it, and the listing union then fused bundle and book. Nothing in the ledger did
        # this yet -- radaddel tags only plain codes today -- and the first listing tagged with a
        # bundle code would have.
        stripped: list[Observation] = []
        for observation in attributed:
            code, ean = listing_code(observation), eans[observation.key]
            component_code = (
                component_of.get((observation.manufacturer, code, ean))
                if code is not None and ean is not None
                else None
            )
            if component_code is None:
                stripped.append(observation)
                continue
            result.ambiguous.append(
                {
                    "type": "bundle-shared-barcode",
                    "key": observation.key,
                    "ean": ean,
                    "bundle": f"{observation.manufacturer}/{code}",
                    "component": f"{observation.manufacturer}/{component_code}",
                }
            )
            eans[observation.key] = None
            stripped.append(observation.model_copy(update={"ean": None}))
        attributed = stripped

    # --- supersessions: the two sides must never end up in one group ----------------------------
    # What replaced what: the links a person declared, and the ones the maker's own store states by
    # keeping one page id across a change of code (resolve/releases.py). From here on they are the
    # same thing, and the resolver publishes both.
    result.supersessions = {
        matches.aliases.get(retired, retired): matches.aliases.get(surviving, surviving)
        for retired, surviving in matches.supersessions.items()
    }
    if id_outlives_code:
        stated_eans: dict[bool, dict[tuple[str, str], set[str]]] = {True: {}, False: {}}
        for observation in attributed:
            code, ean = codes[observation.key], eans[observation.key]
            if code is not None and ean is not None:
                by_maker = kind_of(observation, kinds) == "manufacturer"
                stated_eans[by_maker].setdefault((observation.manufacturer, code), set()).add(ean)
        releases = store_releases(
            attributed,
            id_outlives_code,
            codes,
            {**stated_eans[False], **stated_eans[True]},
            {
                slug: spec.barcodesRise
                for slug, spec in taxonomy.manufacturers.items()
                if spec.barcodesRise
            },
            result.supersessions,
        )
        result.supersessions.update(releases.links)
        result.ambiguous.extend(releases.unordered)

    # A pair is expressed as entity ids; both sides of every pair in use today are
    # `manufacturer/<product code>`, so the pair reduces to two codes under one manufacturer (a
    # name-slug suffix simply never equals any observation's normalized code, and the pair is then
    # inert here -- nothing can bridge it by code anyway).
    barred_pairs: dict[str, list[tuple[str, str]]] = {}
    for retired, surviving in sorted(result.supersessions.items()):
        retired_manufacturer, _, retired_code = retired.partition("/")
        surviving_manufacturer, _, surviving_code = surviving.partition("/")
        if (
            retired_manufacturer == surviving_manufacturer
            and retired_code
            and surviving_code
            and retired_code != surviving_code
        ):
            barred_pairs.setdefault(retired_manufacturer, []).append((retired_code, surviving_code))

    # Which side of a declared pair OWNS a contested barcode: a barcode the MANUFACTURER asserts
    # under code C is C's own barcode. `(manufacturer, ean) -> (owning code, the other side)`.
    manufacturer_code_eans: dict[tuple[str, str], set[str]] = {}
    for observation in attributed:
        if kind_of(observation, kinds) != "manufacturer":
            continue
        code, ean = codes[observation.key], eans[observation.key]
        if code is not None and ean is not None:
            manufacturer_code_eans.setdefault((observation.manufacturer, code), set()).add(ean)
    pair_owner: dict[tuple[str, str], tuple[str, str]] = {}
    for manufacturer, pairs in barred_pairs.items():
        for retired_code, surviving_code in pairs:
            retired_eans = manufacturer_code_eans.get((manufacturer, retired_code), set())
            surviving_eans = manufacturer_code_eans.get((manufacturer, surviving_code), set())
            for ean in retired_eans - surviving_eans:
                pair_owner.setdefault((manufacturer, ean), (retired_code, surviving_code))
            for ean in surviving_eans - retired_eans:
                pair_owner.setdefault((manufacturer, ean), (surviving_code, retired_code))

    uf = _UnionFind()
    code_index: dict[tuple[str, str], str] = {}
    # GS1 EANs are manufacturer-scoped, so joins are keyed by (manufacturer, ean): a
    # validated EAN shared by two DIFFERENT manufacturers is bad data to surface, not a
    # merge instruction -- ean_owners tracks the first manufacturer to claim each ean so a
    # second, different manufacturer asserting it is reported instead of unioned.
    ean_index: dict[tuple[str, str], str] = {}
    ean_owners: dict[str, str] = {}
    ean_conflicts: set[str] = set()
    # ean_claims tracks EVERY observation key that asserted a given validated ean, regardless
    # of manufacturer -- used to build cross-manufacturer-ean payloads with the complete set of
    # disputing keys (not just the owner's anchor + the other manufacturers' keys).
    ean_claims: dict[str, set[str]] = {}
    # Product codes present in each union-find group, maintained alongside the unions so the
    # supersession barrier can ask "would merging these two groups put both sides of a declared
    # pair in one entity?" -- the transitive question, not just "do these two observations
    # disagree". Keyed by group root; merged on every union.
    group_codes: dict[str, set[str]] = {}

    def union(a: str, b: str) -> None:
        root_a, root_b = uf.find(a), uf.find(b)
        if root_a == root_b:
            return
        uf.union(a, b)
        merged = group_codes.pop(root_a, set()) | group_codes.pop(root_b, set())
        if merged:
            group_codes[uf.find(a)] = merged

    def barred(a: str, b: str, manufacturer: str) -> tuple[str, str] | None:
        root_a, root_b = uf.find(a), uf.find(b)
        if root_a == root_b:
            return None  # already one group; nothing to bar and no union to report
        merged = group_codes.get(root_a, set()) | group_codes.get(root_b, set())
        # A declared bundle pair is barred the same way a supersession pair is: two of the maker's
        # codes that must never share a group, whatever bridge -- a shared barcode, a re-keyed
        # listing -- offers to join them.
        return next(
            (
                pair
                for pair in (*barred_pairs.get(manufacturer, ()), *bundle_pairs.get(manufacturer, ()))
                if pair[0] in merged and pair[1] in merged
            ),
            None,
        )

    blocked_bridges: dict[tuple[str, str, str], set[str]] = {}
    for observation in attributed:
        code = codes[observation.key]
        ean = eans[observation.key]
        # A bridging observation carrying one side of a declared pair as its SKU while scanning as
        # the other side's barcode is placed by BARCODE: the barcode identifies the box in hand,
        # the SKU is only the lister's catalogue number, and it goes stale across a re-code. This
        # is what puts a retailer's live price/url on the record a shopper can actually buy, and
        # leaves the retired record attested by its own (usually archived) manufacturer evidence.
        owner = pair_owner.get((observation.manufacturer, ean)) if ean is not None else None
        if owner is not None and code == owner[1]:
            result.ambiguous.append(
                {
                    "type": "supersession-stale-code",
                    "key": observation.key,
                    "ean": ean,
                    "listed_code": code,
                    "barcode_code": owner[0],
                    "manufacturer": observation.manufacturer,
                }
            )
            # Discard the stale code EVERYWHERE, not just for the unions below. `codes` is what
            # `group_entity_id` ranks to name a group, and it ranks by source kind -- so a re-homed
            # observation left holding its stale code can still NAME the group it was re-homed
            # into. Measured 2026-07-30 on Mortisan Boneshaper and Boingrot Bounderz: the retired
            # component is built correctly (the manufacturer's own retired code + barcode, plus the
            # re-homed bridges) and is then named `games-workshop/<SURVIVING code>` by a re-homed
            # `curated` observation, whose kind outranks the manufacturer's. The retired component
            # collides with the survivor's id and the final id-keyed merge folds the two back into
            # one entity -- undoing the split that the barrier and the re-homing just achieved, and
            # reporting the declared pair as `unresolved-supersession`. The three pairs declared
            # before this escaped only because their bridge was a `retailer`, which loses that rank.
            codes[observation.key] = None
            code = None
        if code is not None:
            group_codes.setdefault(uf.find(observation.key), set()).add(code)
            anchor = code_index.setdefault((observation.manufacturer, code), observation.key)
            union(anchor, observation.key)
        if ean is not None:
            ean_claims.setdefault(ean, set()).add(observation.key)
            owner_manufacturer = ean_owners.setdefault(ean, observation.manufacturer)
            if owner_manufacturer == observation.manufacturer:
                anchor = ean_index.setdefault((observation.manufacturer, ean), observation.key)
                pair = barred(anchor, observation.key, observation.manufacturer)
                if pair is None:
                    union(anchor, observation.key)
                else:
                    # THE union barrier. Without it a single bridging observation re-merges a
                    # declared pair through the shared barcode and the retired record disappears
                    # again -- measured on every GW repackaging pair, 2026-07-30.
                    blocked_bridges.setdefault(
                        (observation.manufacturer, pair[0], pair[1]), set()
                    ).update({anchor, observation.key})
            else:
                ean_conflicts.add(ean)

    # --- per-source listing identity: one store article number is one store listing -------------
    # For a source that declares `skuIsListingId`, two of ITS OWN observations carrying the same
    # non-empty `sku` are the same listing re-keyed, and are unioned as such. This runs AFTER the
    # code/ean unions above so it attaches an anchorless member to whatever its twin already
    # anchored on, rather than founding a group of its own.
    #
    # WHY A SOURCE NEEDS THIS. A source's observation key is a function of its strategy -- a
    # sitemap path under `sitemap-structured-data`, a handle under `shopify` -- so changing a
    # source's strategy re-keys every listing it has. `EvidenceStore.upsert` is keyed per
    # observation and a `full_sweep=False` source never prunes, so both generations stay in the
    # ledger and the store is represented twice. The store's own article number is the one
    # identity that survives the change.
    #
    # THE GUARD IS THE POINT, and it is why this is opt-in per source rather than a global rule.
    # A group whose members assert MORE THAN ONE distinct barcode is not one listing -- it is a
    # store reusing an article number, and unioning it would fabricate a product. Such a group is
    # reported and left alone. Measured 2026-08-26 over all 31 evidence sources: 4,323 groups of
    # >= 2 observations share a sku, and exactly 3 disagree on the barcode (2 `arc-tistaminis`,
    # 1 `arc-wargameportal`) -- none of which has an anchorless member, so none of them is a group
    # this pass would otherwise change. Nothing anywhere disagrees on the normalized product code
    # or on the manufacturer.
    #
    # THE THIRD CASE IS A LISTING THAT FOLLOWED ITS PRODUCT TO A NEW CODE. The maker repackages, the
    # shop restocks the new box under the listing it already had, and the two generations of that
    # listing carry the two boxes' barcodes. Each row is already in the record its barcode names,
    # and when the declared lineage connects those records there is nothing to decide: it is
    # reported as a placement (`listing-recoded`), never unioned. Measured 2026-12-23: 96 of the
    # 102 groups radaddel's fresh barcodes put in the working set. A group whose barcodes are all
    # in ONE record already is a re-barcode the catalog knows, and joins like any other.
    lineage = _UnionFind()
    for manufacturer, pairs in barred_pairs.items():
        for retired_code, surviving_code in pairs:
            lineage.union(f"{manufacturer}/{retired_code}", f"{manufacturer}/{surviving_code}")
    sku_groups: dict[tuple[str, str], list[Observation]] = {}
    for observation in attributed:
        if not observation.sku or not sku_is_listing_id.get(observation.source_id):
            continue
        sku_groups.setdefault((observation.source_id, observation.sku), []).append(observation)
    for (source_id, sku), members in sorted(sku_groups.items()):
        if len(members) < 2:
            continue
        distinct_eans = {eans[m.key] for m in members} - {None}
        roots = {uf.find(m.key): m.manufacturer for m in members if eans[m.key] is not None}
        if len(roots) > 1:
            lines = [
                {lineage.find(f"{manufacturer}/{code}") for code in group_codes.get(root, ())}
                for root, manufacturer in roots.items()
            ]
            recoded = all(len(line) == 1 for line in lines) and len(set().union(*lines)) == 1
            result.ambiguous.append(
                {
                    "type": "listing-recoded" if recoded else "sku-group-ean-conflict",
                    "source": source_id,
                    "sku": sku,
                    "keys": sorted(m.key for m in members),
                    "eans": sorted(distinct_eans),
                }
            )
            continue
        anchor = min(members, key=lambda m: _priority(m, kinds)).key
        for member in members:
            pair = barred(anchor, member.key, member.manufacturer)
            if pair is None:
                union(anchor, member.key)
            else:
                blocked_bridges.setdefault((member.manufacturer, pair[0], pair[1]), set()).update(
                    {anchor, member.key}
                )

    for (manufacturer, retired_code, surviving_code), keys in sorted(blocked_bridges.items()):
        result.ambiguous.append(
            {
                "type": "supersession-blocked-merge",
                "retired": f"{manufacturer}/{retired_code}",
                "surviving": f"{manufacturer}/{surviving_code}",
                "keys": sorted(keys),
            }
        )

    for ean in sorted(ean_conflicts):
        result.ambiguous.append(
            {"type": "cross-manufacturer-ean", "ean": ean, "keys": sorted(ean_claims[ean])}
        )

    # ONE RECORD, TWO OF THE MAKER'S OWN CODES. A group holding codes that are not spellings of
    # each other is one of four things, and none of them is decidable here: the maker renumbered
    # the product and the register does not know (a supersession nobody declared), the maker's own
    # listings put one barcode on two products, a reseller's row bridged two products, or a bundle
    # carries the barcode of the book inside it. Measured 2026-09-02: 56 such records, and until
    # this row existed every one was invisible -- the catalog published one code and the other
    # simply stopped being addressable. A spelling variant (one code contained in the other once
    # punctuation is dropped -- `WGB-BI-35`/`WGB-BI-35K`, `280873`/`280873-0990`) is not reported;
    # `codeRewrite` and the named groups in `codePattern` are where those get unified.
    groups: dict[str, set[str]] = {}
    for key, code in codes.items():
        if code is not None:
            groups.setdefault(uf.find(key), set()).add(code)
    for root, group_code_set in sorted(groups.items()):
        distinct = sorted(group_code_set)
        if len(distinct) < 2 or all(
            _code_variants(a, b) for i, a in enumerate(distinct) for b in distinct[i + 1:]
        ):
            continue
        result.ambiguous.append(
            {
                "type": "multi-code-entity",
                "manufacturer": next(o.manufacturer for o in attributed if uf.find(o.key) == root),
                "codes": distinct,
                "keys": sorted(o.key for o in attributed if uf.find(o.key) == root),
            }
        )

    # provisional entity id per group
    def group_entity_id(members: list[Observation]) -> str:
        best_code = min(
            (
                (_priority(m, kinds), codes[m.key])
                for m in members
                if codes[m.key] is not None
            ),
            default=None,
        )
        anchor = min(members, key=lambda m: _priority(m, kinds))
        raw = entity_id(anchor.manufacturer, best_code[1] if best_code else None, anchor.name)
        return matches.aliases.get(raw, raw)

    def current_groups_and_ids() -> tuple[dict[str, list[Observation]], dict[str, str]]:
        current: dict[str, list[Observation]] = {}
        for observation in attributed:
            current.setdefault(uf.find(observation.key), []).append(observation)
        return current, {root: group_entity_id(members) for root, members in current.items()}

    # forced joins from matches.yaml: resolve targets through aliases (targets written as old
    # ids follow the alias like everything else), then apply as a fixpoint -- unioning a forced
    # key's group into whichever group currently carries the resolved target id, recomputing
    # groups/provisional ids after each successful union so chained forced joins (where one
    # union changes another group's provisional id) still resolve. Bounded by len(entries) + 1
    # full passes.
    manufacturer_by_key = {observation.key: observation.manufacturer for observation in attributed}
    forced_entries = sorted(
        (key, target) for key, target in matches.joins.items() if key in manufacturer_by_key
    )

    groups, provisional = current_groups_and_ids()
    for _ in range(len(forced_entries) + 1):
        pass_changed = False
        for key, target in forced_entries:
            resolved_target = matches.aliases.get(target, target)
            root = uf.find(key)
            if provisional.get(root) == resolved_target:
                continue
            match_root = next(
                (
                    other_root
                    for other_root, eid in sorted(provisional.items())
                    if eid == resolved_target and other_root != root
                ),
                None,
            )
            if match_root is not None:
                # A forced join that would collapse a declared supersession is a contradiction
                # between two hand-written instructions. The supersession wins (it is the whole
                # point of keeping the retired record) and the join is left unresolved -- the
                # existing `unresolved-forced-join` report below then names it for a human.
                if barred(root, match_root, manufacturer_by_key[key]) is not None:
                    continue
                union(root, match_root)
                pass_changed = True
                groups, provisional = current_groups_and_ids()
        if not pass_changed:
            break

    # a forced join has "resolved" once its observation's group carries the (alias-resolved)
    # target id -- record which group roots that applies to, so the name-join pass below only
    # skips groups whose forced join actually took effect (an unresolved forced join must not
    # suppress the name-join fallback).
    resolved_forced_roots: set[str] = set()
    for key, target in forced_entries:
        resolved_target = matches.aliases.get(target, target)
        root = uf.find(key)
        if provisional.get(root) == resolved_target:
            resolved_forced_roots.add(root)

    # name-join pass for anchorless observations (no code, no valid EAN, no resolved forced join)
    slug_index: dict[tuple[str, str], list[str]] = {}
    for root, members in groups.items():
        if any(codes[m.key] is not None for m in members):
            for slug in sorted({slugify(m.name) for m in members}):
                slug_index.setdefault((members[0].manufacturer, slug), []).append(root)

    for root, members in sorted(groups.items()):
        if any(codes[m.key] is not None or eans[m.key] is not None for m in members):
            continue
        if root in resolved_forced_roots:
            continue
        candidates = sorted(
            {r for m in members for r in slug_index.get((m.manufacturer, slugify(m.name)), [])}
        )
        # Releases of one product share its name. A row last seen before the newer release appeared
        # anywhere can only be the older one.
        if len({lineage.find(provisional[c]) for c in candidates}) == 1:
            until = max(m.lastSeen for m in members)
            out_by_then = [c for c in candidates if min(m.firstSeen for m in groups[c]) <= until]
            if len(out_by_then) == 1:
                candidates = out_by_then
        if len(candidates) == 1:
            union(candidates[0], root)
        elif len(candidates) > 1:
            result.ambiguous.append(
                {
                    "type": "ambiguous-join",
                    "keys": sorted(m.key for m in members),
                    "name": members[0].name,
                    "candidates": sorted(provisional[c] for c in candidates),
                }
            )

    # final grouping + ids -- distinct union-find components can still resolve to the same
    # final id (alias collapsing two coded groups, or two anchorless groups sharing a
    # manufacturer+name-slug that name-join never merges since it only joins anchorless INTO
    # coded groups). Merge member lists on collision instead of silently dropping one group.
    final_groups: dict[str, list[Observation]] = {}
    for observation in attributed:
        final_groups.setdefault(uf.find(observation.key), []).append(observation)
    entities: dict[str, list[Observation]] = {}
    for members in final_groups.values():
        entities.setdefault(group_entity_id(members), []).extend(members)
    for members in entities.values():
        members.sort(key=lambda m: _priority(m, kinds))
    result.entities = dict(sorted(entities.items()))

    # report matches.joins entries that never resolved: the observation exists but did not end
    # up in an entity whose id equals the (alias-resolved) target.
    observation_by_key = {observation.key: observation for observation in observations}
    key_to_entity = {
        member.key: eid for eid, members in result.entities.items() for member in members
    }
    for key, target in sorted(matches.joins.items()):
        if key not in observation_by_key:
            continue
        resolved_target = matches.aliases.get(target, target)
        if key_to_entity.get(key) != resolved_target:
            result.ambiguous.append({"type": "unresolved-forced-join", "key": key, "target": target})

    # report supersessions whose ids resolve to no entity: entity ids fall back to name slugs, so
    # a code that stops being observed (or a typo) leaves the link pointing at nothing. A dangling
    # link publishes as silence, which is exactly what this whole phase exists to prevent.
    for retired, surviving in sorted(matches.supersessions.items()):
        missing = sorted(
            {
                eid
                for eid in (
                    matches.aliases.get(retired, retired),
                    matches.aliases.get(surviving, surviving),
                )
                if eid not in result.entities
            }
        )
        if missing:
            result.ambiguous.append(
                {
                    "type": "unresolved-supersession",
                    "retired": retired,
                    "surviving": surviving,
                    "missing": missing,
                }
            )

    # The same for the other two declared relations: a bundle whose component (or bundle) resolves
    # to no entity, and an alias whose canonical id does. An alias code that no row carries any
    # more is inert rather than wrong and is not reported.
    for bundle, component in sorted(matches.bundles.items()):
        missing = sorted(
            eid
            for eid in (matches.aliases.get(bundle, bundle), matches.aliases.get(component, component))
            if eid not in result.entities
        )
        if missing:
            result.ambiguous.append(
                {"type": "unresolved-bundle", "bundle": bundle, "component": component, "missing": missing}
            )
    for alias, canonical in sorted(matches.codeAliases.items()):
        resolved = matches.aliases.get(canonical, canonical)
        if resolved not in result.entities:
            result.ambiguous.append(
                {"type": "unresolved-code-alias", "alias": alias, "canonical": canonical}
            )

    return result
