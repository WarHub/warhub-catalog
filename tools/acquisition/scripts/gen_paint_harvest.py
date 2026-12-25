"""Generate data/paints/harvest/<brand>.yaml — manufacturer paint-harvest bridge files.

Projects the committed paint-source evidence (data/evidence/products/mfr-*/observations.jsonl,
produced by the shopify-paints / woo-paints / reaper / ... acquire strategies) onto the paint
catalog's own identities, ONCE, here — so the C# HarvestApplier only ever does exact lookups.
The committed YAML is the audit trail: it shows
exactly which store/catalog product matched which paint.

Per-source ROLES (docs/research/2026-07-23-paint-manufacturer-harvest-design.md, widened since):

- A MAKER'S OWN SHOP OR SITE may propose new paints (`additions`) in the ranges its bridge names,
  and fills blanks on the ones the catalog has (`enrich`). A bridge names a range when the maker
  gives each of its paints a code and a name. A brand upstream does not list is built from these
  alone (Two Thin Coats, The Colour Forge).
- A MAKER'S PRINTED COLOUR LIST does the same where its site names no colours (Mr Hobby) or lacks a
  range (Two Thin Coats' Dark Arts, AK's Real Colors, Vallejo's Shifters). It is read by hand into
  data/paints/lists/<brand>.yaml. It may also say which paints the range replaced, and which of the
  archive's it no longer has.
- A RETAILER never proposes one, and supplies barcodes only. The exception is a can The Colour Forge
  has dropped: Mantic still lists it, under the maker's own number.
- EVERYTHING ELSE IS REPORTED. A row that becomes neither lands in `candidates` with the reason
  (ignored by C#). `unreported` finds a row that left in silence, and the tests hold it at none:
  182 Army Painter rows, 63 of them paints, went missing for months because one `continue` said
  nothing.

Most bridges read one evidence directory. mr-hobby reads THREE inputs because no single source
holds the join: the maker's site knows the codes but names no colour and publishes no barcode, its
colour list (data/paints/lists/mr-hobby.yaml) names them, and data/paints/stores/mr-hobby.yaml, a
committed RETAILER barcode snapshot taken on demand by gen_paint_store_barcodes.py (that script
owns the network; this one never does), has the barcodes.

AK prints no barcode either, and there no snapshot is needed: the shops that stock it are read for the
PRODUCT catalog, whose resolver has already joined their rows on AK's own code. `BARCODES_BY_CODE` names
the brands that take their barcodes from there.

Output shape per brand file:

    <brand-slug>:
      enrich:
        "{Name}|{Set}": {ean?, eanFrom?, imageUrl?, volumeMl?, finish?, status?, supersededBy?,
                         sku?, sourceUrl, source, price<Ccy>?}
        "{Name}|{Set}|{code}": the same, where two paints share a name and a set
        `eanFrom` is the product the barcode was read off, or `code` for one built of the paint's own code
      additions:
        - {name, set, productCode?, imageUrl?, volumeMl?, container?, finish?, sourceUrl, source, price<Ccy>?}
      candidates:
        - {name, sku?, url?, source, reason}

PRICE is carried in the source's OWN quoted currency and never converted -- see
SOURCE_PRICE_FIELD for the per-source evidence, observed_price() for the currency guard and
Catalog.pins() for the identity guard. GW's trade sheets carry no price at all (0 of 938 paint
observations, measured 2026-08-04), so the storefronts here are the only paint price evidence
the repo has.

Paint ranges are mostly one-off snapshots (rarely re-run) — this script reads only committed
files and is deterministic; run it after any manual acquire run:
`uv run --with pyyaml python tools/acquisition/scripts/gen_paint_harvest.py`
"""
from __future__ import annotations

import html
import json
import re
import sys
from collections import Counter
from collections.abc import Callable
from difflib import get_close_matches
from functools import lru_cache
from pathlib import Path
from typing import NamedTuple

import yaml

REPO = Path(__file__).resolve().parents[3]
EVIDENCE_DIR = REPO / "data/evidence/products"
SOURCES_DIR = REPO / "data/catalog/sources"
BRANDS_DIR = REPO / "data/paints/brands"
STORES_DIR = REPO / "data/paints/stores"
LISTS_DIR = REPO / "data/paints/lists"
PRODUCTS_DIR = REPO / "data/catalog/products"
OUT_DIR = REPO / "data/paints/harvest"

# THE INVARIANT: A SOURCE'S CROSSOVER PREDICATE IS EXACTLY WHAT ITS PAINT BRIDGE REFUSES.
#
# Boxed multi-pot sets are products, not paints (maintainer decision 2026-08-05). The product
# resolver admits them via each descriptor's `crossoverToProducts` block; this script must refuse
# precisely the same rows, or a box publishes in both catalogs or in neither. Sharing the
# evaluator rather than restating the rule is what makes that true by construction -- the three
# inline set tests this replaced were three different spellings of the same intent, and the 19
# boxes commit 6b3c930 gated out were the gap between two of them.
#
# The bootstrap keeps this a PURE-PYYAML script: resolve/crossover.py imports only `re` and
# `typing`, paints/catalog.py only `re`/`pathlib`/`yaml`, and the three package __init__ files
# this traverses import nothing third-party (`resolve/__init__.py` and `paints/__init__.py` are
# empty; `warhub_acquisition/__init__.py` holds only `__version__`), so this adds no dependency
# and .github/workflows/paint-catalog-update.yml:75 (`uv run --with pyyaml python ...`) still
# runs unchanged. The RULES are read with plain pyyaml below for the same reason -- loading the
# pydantic SourceDescriptor here would drag in pydantic.
#
# `Catalog`/`norm` moved OUT of this file (2026-08-07) so gen_set_contents.py joins manufacturer
# codes to paints through the same index rather than a second spelling of it -- f181a73's rule.
sys.path.insert(0, str(REPO / "tools/acquisition/src"))
from warhub_acquisition.ean import normalize_ean  # noqa: E402
from warhub_acquisition.paints.catalog import Catalog, norm  # noqa: E402
from warhub_acquisition.resolve.crossover import (  # noqa: E402
    category_for as crossover_category,
    matches as crossover_matches,
)
from warhub_acquisition.resolve.set_refs import contents_from_names  # noqa: E402
from warhub_acquisition.yamlio import dump_yaml  # noqa: E402

# SM (Speedpaint Marker) deliberately excluded: markers share paint NAMES with the Speedpaint
# range but are a different product form with their own EANs -- a marker EAN on a dropper
# paint record would be a false barcode (caught in the 2026-07-23 harvest review).
#
# Its boxes are numbered in the 8000s (WP8082P `Historical: WWII American`, WP8118P `Combat Se7ens:
# ...`) whatever their titles say, and its singles never are. The shipping weight does not tell
# them apart: 21 Historical bottles are listed at 300 g, and a 100 ml primer weighs more than a box
# of three droppers.
TAP_SINGLE_SKU = re.compile(r"^(WP|AW|CP|GM|QS|BF|ST)(?!8)\d{4}[PS]?$")
MONUMENT_NAME = re.compile(r"^PRO Acryl (?:1-Step )?(?:\d+ )?-? ?", re.IGNORECASE)
MONUMENT_PRIME = re.compile(r"^PRO Acryl PRIME \d+ - ", re.IGNORECASE)
MONUMENT_SPRAY = re.compile(r"^PRO Acryl Spray - ", re.IGNORECASE)

# Vallejo product_cat slug -> catalog set name. Existing sets use the Arcturus spelling so
# code-matched enrichment and additions key the same way; starred ones are NEW ranges absent
# from the Arcturus base (additions will create them).
VALLEJO_SET_BY_CATEGORY = {
    "model-color-en": "Model Color",
    "model-air-en": "Model Air",
    "game-color-en": "Game Color",
    "game-air-en": "Game Air",
    "xpress-color-en": "Xpress Color",
    "mecha-color-en": "Mecha Color",
    "metal-color-en": "Metal Color",
    "liquid-metal-en": "Liquid Gold",
    "true-metallic-metal-en": "True Metallic Metal",  # *
    "premium-color-en": "Premium Airbrush Color",
    "hobby-paint": "Hobby Paint",
    "primers-en": "Surface Primer",
    "weathering-fx-en": "Weathering FX",
    "wash-fx-en": "Wash FX",
    "pigment-fx-en": "Pigment FX",  # *
    "diorama-fx-en": "Diorama FX",  # *
    "auxiliary-products-hobby": "Auxiliaries",  # *
}

# Collection of Vallejo's shop (vallejocolors.com) -> set, for a paint the catalog does not hold yet.
VALLEJO_SET_BY_COLLECTION = {
    "squidmar-color": "Squidmar Color",  # *
    "true-metallic-metal": "True Metallic Metal",
    "game-air": "Game Air",
    "model-air": "Model Air",
    "model-color": "Model Color",
    "game-color": "Game Color",
    "xpress-color": "Xpress Color",
    "mecha-color": "Mecha Color",
    "metal-color": "Metal Color",
    "liquid-metal": "Liquid Gold",
    "premium-color": "Premium Airbrush Color",
    "hobby-paint": "Hobby Paint",
    "primers": "Surface Primer",
    "weathering-fx": "Weathering FX",
    "wash-fx": "Wash FX",
    "pigment-fx": "Pigment FX",
    "diorama-fx": "Diorama FX",
}

# The mediums, varnishes and thinners Vallejo files on no shelf, under the names its former site
# gave them (the new shop titles half of these in Spanish). Everything else the catalog does not
# hold is the artists' line.
VALLEJO_AUXILIARIES = {
    "27650": "Gloss Polyurethane Varnish 200 ml",
    "27651": "Matt Polyurethane Varnish 200 ml",
    "27652": "Satin Polyurethane Varnish 200 ml",
    "27653": "Ultra Matt Polyurethane Varnish 200 ml",
    "28100": "White Gesso",
    "28550": "Satin Removable Acrylic Varnish 500 ml",
    "71161": "Airbrush Thinner 200 ml",
    "71199": "Airbrush Cleaner 200 ml",
    "71361": "Airbrush Thinner 60 ml",
    "71562": "Airbrush Flow Improver 200 ml",
    "72650": "Gloss Polyurethane Varnish",
    "72651": "Matt Polyurethane Varnish",
    "72652": "Satin Polyurethane Varnish",
    "73596": "Glaze Medium 60 ml",
}

# The 200 ml bottles have codes of their own: what they begin with instead of the small bottle's,
# whose name they take ("White 200 ml"). `74660` is the gloss black of the Metal Color line, `77660`.
VALLEJO_LARGE = {"746": "706", "630": "620"}

# What Vallejo's auxiliaries and scenery come in, as its shop pictures them. The rest are bottles.
VALLEJO_CONTAINERS = {
    "dropper": re.compile(r"70[45]\d\d|7126\d|7265\d|7321\d"),
    "jar": re.compile(r"26(?!23[01]|270)[238]\d\d|28100|2818[056]|28491|2853[56]|28560|28588|2859[3489]|28890|28900|71099"),
    "tube": re.compile(r"26190|26270"),
    "spray": re.compile(r"2853[012]"),
}

# Army Painter shop title prefix (before ":") -> catalog set. Only prefixes that resolve to an
# Arcturus set enrich; anything else stays name-matched or a candidate.
TAP_SET_BY_PREFIX = {
    "warpaints fanatic": "Warpaints Fanatic",
    "warpaints fanatic wash": "Warpaints Fanatic Wash",
    "warpaints fanatic effects": "Warpaints Fanatic",
    "warpaints fanatic metallic": "Warpaints Fanatic",
    "warpaints air": "Warpaints Air",
    "warpaints air metallics": "Warpaints Air",
    "warpaints air fluorescent": "Warpaints Air",
    "speedpaint": "Speedpaint Set 2.0",
    "colour primer": "Warpaints Primer",
    # Owner-approved promotion 2026-07-24: Masterclass singles join as their own set.
    "john blanche masterclass": "John Blanche Masterclass",
    # The maker's own tag for these is WARPAINTS HISTORICAL.
    "historical": "Warpaints Historical",
    "quickshade dip": "Quickshade Dip",
    "gamemaster": "GameMaster",
    "gamemaster terrain primer": "GameMaster",
}

# The singles whose title carries no range.
TAP_SET_BY_SKU = {
    "WP2000P": "Speedpaint Set 2.0",  # Speedpaint Medium
    "WP2090P": "Speedpaint Set 2.0",  # Speedpaint Medium 100 ml
    "AW2001P": "Warpaints Air",  # Airbrush Medium, 100 ml
    "AW2002P": "Warpaints Air",  # Airbrush Cleaner, 100 ml
}


# Per-source price currency. A storefront's price is NEVER assumed to be GBP (or anything
# else): each entry below is the field that source's own evidence populates, and why it is
# that currency. Measured over the committed observations, 2026-08-05:
#
#   mfr-ak-interactive   priceEur  1142/1142  Woo Store API declares currency_code per product
#   mfr-scale75          priceEur   562/562   descriptor scope.currency: eur (live-verified)
#   mfr-greenstuffworld  priceEur   477/477   recorded only when itemprop=priceCurrency is EUR
#   mfr-armypainter      priceUsd   794/794   descriptor scope.currency: usd (live /cart.js)
#   mfr-reaper           priceUsd   541/576   reapermini.com is a US store; strategy reads cents
#                                             (the 35 set-only paints quote no price -- an
#                                             associatedProducts entry has no price field)
#   mfr-turbodork        priceUsd   357/357   descriptor scope.currency: usd (live /cart.js)
#   mfr-monument         priceUsd   197/197   descriptor scope.currency: usd (live /cart.js)
#
#   mfr-vallejo-shop     priceEur  2317/2317  descriptor scope.currency: eur (live /cart.js, 2026-12-23)
#
# Deliberately absent: mfr-vallejo (the former site, which sold nothing) and mfr-mr-hobby
# (0 of 134; neither the series pages nor the retailer barcode snapshot quote one). No paint
# source quotes GBP or CAD, so those two fields are never emitted by this bridge.
#   mfr-warmachine       priceUsd   110/110   descriptor scope.currency: usd; every P3 single
#                                             quotes $4.10 (91) or $4.65 (19)
SOURCE_PRICE_FIELD = {
    "arc-secret-weapon": "priceUsd",
    "mfr-ak-interactive": "priceEur",
    "mfr-andrea": "priceEur",
    "mfr-armypainter": "priceUsd",
    "mfr-colour-forge": "priceGbp",
    "mfr-elriks": "priceUsd",
    "mfr-greenstuffworld": "priceEur",
    "mfr-humbrol": "priceGbp",
    "mfr-italeri-paints": "priceEur",
    "mfr-mission-models": "priceUsd",
    "mfr-monument": "priceUsd",
    "mfr-pegaso": "priceEur",
    "mfr-mr-paint": "priceEur",
    "mfr-reaper": "priceUsd",
    "mfr-revell": "priceEur",
    "mfr-scale75": "priceEur",
    "mfr-ttcombat": "priceGbp",
    "mfr-turbodork": "priceUsd",
    "mfr-warmachine": "priceUsd",
    "mfr-vallejo-shop": "priceEur",
}

@lru_cache(maxsize=None)
def crossover_rule(source_id: str) -> dict | None:
    """The source's own `crossoverToProducts` block, straight out of its descriptor YAML.

    Plain pyyaml on purpose (see the bootstrap comment at the top): the pydantic
    SourceDescriptor validates the same key in CI (tests/test_repo_data.py), so this reader
    only has to FIND it, not police it. None means the source declares no carve-out -- and
    `crossover_matches` then selects nothing, which is exactly the behaviour the four
    deliberately blockless paint sources want (mfr-turbodork, mfr-mr-hobby, mfr-vallejo,
    mfr-gw-webstore-paints -- each records why in a comment on its own descriptor).
    """
    path = SOURCES_DIR / f"{source_id}.yaml"
    if not path.exists():
        # FAIL LOUD. A missing descriptor means the source id is misspelled or renamed, never
        # "this source has no carve-out" -- that case is a descriptor that EXISTS without the key,
        # handled below. Returning None here instead would silently disable the gate, and the
        # blast radius is not small: pointing SOURCES_DIR at a nonexistent directory takes
        # bridge_ak from 139 additions to 295 (156 boxed sets proposed as individual paints) and
        # puts "Sophie's Mystery Paint Set" back in reaper's -- the exact regression 6b3c930
        # fixed. Since 2026-08-05 `paint_rows` owns both reads, so the gate id and the evidence id
        # can no longer DRIFT (they are one argument) -- but a single misspelled id would silently
        # yield an empty read instead of a loud stop, which is why paint_rows calls this eagerly
        # rather than only on the first row.
        raise SystemExit(
            f"gen_paint_harvest: no descriptor at {path} -- is the source id {source_id!r} right? "
            "Refusing to run with a set gate that would silently pass everything."
        )
    data = yaml.safe_load(path.read_text(encoding="utf-8")) or {}
    return data.get("crossoverToProducts")


def is_set(observation: dict, source_id: str) -> bool:
    """Does the PRODUCT catalog claim this row? Then this bridge must not publish it as a paint.

    The one gate every bridge asks -- through `paint_rows`, which is what makes "every" true
    rather than aspirational -- so that "crosses over" and "refused here" cannot diverge.
    Measured 2026-08-11: 562 rows across the six declaring sources (302 ak, 115 reaper, 69 gsw,
    49 armypainter, 21 monument, 6 scale75), of which the resolver's
    identity floor admits 530 -- the 32 it rejects stay refused here too, which is deliberate.
    They are not paints either; they are unaddressable crossed rows that reach neither catalog and
    surface in review/conflicts.yaml as `paint-set-without-identity` (29) or
    `hobby-auxiliary-without-identity` (3) for a human to resolve.

    BOOLEAN ON PURPOSE, and it stays that way. `category_for` would answer the same question for
    every committed descriptor, but only because `Crossover.category` is a required field -- a
    clause that matched under a block with no category would make it answer None, i.e. silently
    UNGATE the row. The gate asks `matches`; `crossed_reason` below does the labelling, and fails
    loud rather than quietly widening what the paint catalog publishes.
    """
    return crossover_matches(observation, crossover_rule(source_id))


# Why the paint bridge refused a crossed row, KEYED BY THE CATEGORY THE PRODUCT SIDE WILL STAMP.
# Explicit rather than derived from the category string, because this text is the only place the
# PAINT side ever says why (e.g.) `AK712 Acrylic Thinner` is not a paint, and a reader of
# data/paints/harvest/ak-interactive.yaml has no product catalog in front of them.
#
# `paint-set` keeps its wording BYTE-FOR-BYTE (it has been this string since af01ca5). Measured
# 2026-08-11 over the regenerated harvest: of the 562 candidate rows carrying a crossover reason,
# 546 are `paint-set` and 16 are `hobby-auxiliary` -- so rewording the first would rewrite 546 rows
# and five assertions in tests/test_paint_harvest_gate.py to say nothing new, where fixing the
# second rewrites 16. That ratio is the whole reason this is a dict and not a rename.
#
# "CLAIMED BY", not "crosses to", for the auxiliaries, and the asymmetry is deliberate rather than
# sloppy. 16 AK rows stamp `hobby-auxiliary` (measured 2026-08-11) and 3 of them -- AKABT111 /
# AKABT112 / AKABT113, the odourless / matt-effect / fast-dry thinners -- fail the resolver's
# identity floor and reach NEITHER catalog, so "crosses to the product catalog" would be false for
# them. "Claimed by" is true of all 16: the source's own `crossoverToProducts` block claims them,
# which is exactly the fact this gate acted on. The same nuance holds for 29 of the 546 `paint-set`
# rows, and is deliberately NOT fixed by rewording: this script cannot evaluate the identity floor
# without a second spelling of taxonomy.normalize_code (and a pydantic import the pure-pyyaml
# bootstrap at the top of this file exists to avoid), and the resolver already records every one of
# the 32 by name in data/review/conflicts.yaml. Recorded once, in the file that stays current.
CROSSOVER_REASON = {
    "paint-set": "boxed set -- crosses to the product catalog",
    # AK's thinners, cleaners, microfillers and effect fluids. Until 2026-09-03 they crossed as
    # `hobby-auxiliary` ("not a colour"); categories.yaml then redrew `paint` to what a maker's
    # chart lists, colour or not, and they cross as `paint` with a `role`. They are still refused
    # HERE, for the same reason as before: the archive is the chart's colours, and these are the
    # agents sold beside them, addressable as products and not as archive records.
    "paint": "sold beside the pots (a thinner, a cleaner, a marker) -- a product with a role, claimed by the product catalog",
    "hobby-auxiliary": "a brush, a tool or glue -- crosses to the product catalog",
    "miniatures": "a figure -- crosses to the product catalog",
    "terrain": "scenery -- crosses to the product catalog",
    "book": "a book -- crosses to the product catalog",
    "merch": "merchandise -- crosses to the product catalog",
}


def crossed_reason(observation: dict, source_id: str) -> str:
    """The refusal receipt for a row `is_set` just gated, by that row's own crossover category.

    FAIL LOUD on a category with no entry. A descriptor can grow a new `category` at any time (the
    per-clause override that produced `hobby-auxiliary` landed in PR #107), and the alternatives to
    stopping are both silent corruption of an audit trail: a `.get(..., <the set string>)` default
    files the new kind under the old word -- the exact bug this function fixes -- and an empty
    string writes a refusal with no reason at all. The harvest is the record of what left and why;
    a reason it cannot state is a stop, not a shrug.
    """
    stamp = crossover_category(observation, crossover_rule(source_id))
    reason = CROSSOVER_REASON.get(stamp or "")
    if reason is None:
        raise SystemExit(
            f"gen_paint_harvest: {source_id} crosses {observation.get('sku')!r} as {stamp!r}, "
            f"which has no entry in CROSSOVER_REASON. Add one -- a refusal is recorded, not guessed."
        )
    return reason


def observed_price(observation: dict, source_id: str) -> dict:
    """`{'priceEur': 2.27}` when the observation quotes THIS source's currency, else `{}`.

    Reading only the pinned field is a guard, not a lookup shortcut. Both storefront price
    extractors fall back to `priceGbp` for a currency code they do not recognize
    (`_PRICE_FIELDS.get(str(currency).casefold(), "priceGbp")` in woo.py and shopify.py), so a
    store that starts answering in a currency the table lacks would land euros in `priceGbp`
    and nothing downstream would ever notice. Pinning turns that into a DROPPED price, which
    is recoverable, instead of a mislabelled one, which is not.

    A non-positive price is not a price: ak-interactive lists "QUICK GEN COLOR GUIDE [PDF]"
    (AK17000GUIDE) at 0.00 -- a free download, not a free paint. A SET's price is not a paint's
    price either, so a crossed-over row yields nothing -- and "crossed-over" means exactly what
    the SOURCE declared. For a source that declares no block this test is a no-op.

    That is the honest statement, and it is narrower than the one that stood here until
    2026-08-05 ("this guard used to be the title regex alone, which was strictly weaker").
    Priced rows suppressed by the old module-level title regex vs. by `is_set` today, measured
    2026-08-05: WIDER for reaper (19 -> 115), ak-interactive (153 -> 285) and scale75 (0 -> 6);
    identical for monument (21) and greenstuffworld (69); NARROWER for armypainter (56 -> 49)
    and turbodork (4 -> 0). SOURCE_PRICE_FIELD and `crossoverToProducts` are independent
    declarations, so turbodork keeps a price field and loses the set test entirely.

    The 11 rows the narrowing readmits are held out of the harvest by machinery that knows
    nothing about sets, which is why this function is no longer the backstop `bridge_reaper`'s
    docstring used to lean on for blockless sources: armypainter's 7 brush sets (TL5065P-TL5070P,
    BR7055P, $9.71-$97.19, deliberately vetoed from its block by
    `noneOf: hintContainsAny {tags: [brushset]}`) never arrive because TL/BR are outside
    TAP_SINGLE_SKU, and turbodork's 4 (TDK044099 plus three "_R" retailer trade packs) are
    `productType: Retail`, never promoted. 0 of the 11 reach a published price -- inert today,
    resting on a SKU regex and a productType bucket.

    Since `paint_rows` gates every bridge, no crossed row reaches this function from the
    generator at all. Kept as the second line, for direct callers and for the day a bridge
    reads a price off a row it obtained some other way.
    """
    field = SOURCE_PRICE_FIELD.get(source_id)
    if field is None:
        return {}
    if is_set(observation, source_id):
        return {}
    value = observation.get(field)
    if not isinstance(value, (int, float)) or isinstance(value, bool) or value <= 0:
        return {}
    return {field: float(value)}


def stated_kind(observation: dict, source_id: str) -> dict:
    """What the maker says kind of paint this is: `{"metallic": bool}`, a `type`, both or neither.

    A name does not settle it. Reaper sells `Ruby Red`, `Sharkbite` and `Kraken Ink` as metallics,
    and `Tarnished Copper`, one of its "NMM Copper Colors", as an ordinary paint for painting metal.
    So the maker's own filing goes first (`Enrichment/PaintKinds.cs`), and the paint tool reads the
    name only where this says nothing.

    Reaper tags every paint it files with its colours, so a tagged paint without `metallic` is not
    one: the only maker whose silence is an answer. The others are read for what they do say. Army
    Painter leaves its Speedpaint golds untagged, and P3 and Monument tag most of their paints.
    """
    hints = observation.get("hints") or {}
    tags = {str(t).lower() for t in hints.get("tags") or []}
    if source_id == "mfr-reaper":
        colours = {str(t).lower() for t in hints.get("colorTags") or []}
        return {"metallic": "metallic" in colours} if colours else {}
    if source_id == "mfr-turbodork":
        kind = {"Metallic": "Metallic", "TurboShift": "Colorshift", "ZeniShift": "Colorshift"}.get(hints.get("productType"))
        return {"type": kind, "metallic": True} if kind else {}
    if source_id == "mfr-armypainter":
        filed = "metallic" in str(observation.get("name") or "").lower() or any("metallic" in t for t in tags)
        return {"metallic": True} if filed else {}
    if source_id == "mfr-monument":
        return {"metallic": True} if "metallics" in tags else {}
    if source_id == "mfr-warmachine":
        return {"metallic": True} if "p3-metallic" in tags else {}
    if source_id == "mfr-vallejo-shop":
        # The title where it has been given one ("Ink Magenta 18 ml - Game Color Ink"), and for the
        # rest of the range the name of the picture ("vallejo-game-color-ink-72088-1.jpg").
        title, picture = str(observation.get("name") or ""), str(observation.get("imageUrl") or "").rsplit("/", 1)[-1]
        if title.startswith("Wash "):
            return {"type": "Wash", "metallic": False}
        if title.startswith("Metallic paint "):
            return {"type": "Air", "metallic": True} if title.endswith("True Metallic Metal Airbrush") else {"metallic": True}
        if "-game-color-ink-" in picture:
            return {"type": "Ink"}
        return {"metallic": True} if "-game-color-metallic-" in picture else {}
    return {}


_ML = re.compile(r"\b(\d{1,4})\s?ml\b", re.IGNORECASE)
_SIZE = re.compile(r"(\d{1,4}) (ml|g)")
_TAG = re.compile(r"<[^>]+>")


def stated_size(observation: dict) -> dict:
    """`{"volumeMl": n}` when the maker's own words give this product one size, else `{}`.

    Its size field first (Green Stuff World), then the title, then the one plain size its text
    prints (Vallejo) or the text itself (AK Interactive: "It comes in 18ml bottles" on every 3rd Gen
    page).
    A text that names two sizes says nothing here: it may be describing the set the paint also comes
    in, or the other bottles. A jar of dry texture is sold by its net weight: `{"weightG": n}`.
    """
    hints = observation.get("hints") or {}
    field = hints.get("ml")
    if isinstance(field, int) and not isinstance(field, bool) and field > 0:
        return {"volumeMl": field}
    title = str(observation.get("name") or "")
    printed = [m for m in map(_SIZE.fullmatch, hints.get("sizes") or []) if m]
    if len(printed) == 1 and not _ML.search(title):
        return {"volumeMl" if printed[0][2] == "ml" else "weightG": int(printed[0][1])}
    for text in (title, hints.get("description")):
        said = {int(n) for n in _ML.findall(html.unescape(_TAG.sub(" ", str(text or ""))))}
        if said:
            return {"volumeMl": said.pop()} if len(said) == 1 and 0 not in said else {}
    return {}


def stated_contents(observation: dict, container: str | None = None, *, volume: int | None = None) -> dict:
    """`stated_size` with what it comes in: `container` where the bridge knows it, or a bottle in place of
    a dropper from 60 ml up. `volume` stands in where the page gives none."""
    size = stated_size(observation) or ({"volumeMl": volume} if volume else {})
    if container not in ("spray", "jar") and size.get("volumeMl", 0) >= 60:
        container = "bottle"
    return {**size, "container": container} if container else size


def read_observations(source_id: str) -> list[dict]:
    """A source's rows, a 12-digit UPC-A barcode in the 13 digits both catalogs publish."""
    path = EVIDENCE_DIR / source_id / "observations.jsonl"
    if not path.exists():
        return []
    rows = []
    for line in path.read_text(encoding="utf-8").splitlines():
        line = line.strip()
        if line:
            row = json.loads(line)
            if row.get("ean"):
                row["ean"] = normalize_ean(row["ean"]) or row["ean"]
            rows.append(row)
    return rows


def paint_rows(source_id: str, out: "BrandHarvest", among: Callable[[dict], object] | None = None) -> list[dict]:
    """Every observation of `source_id` EXCEPT the ones its own descriptor sends to products.

    The invariant at the top of this file is universal, so the gate has to be. Until 2026-08-05
    it was not: `is_set` was called in 3 of the 9 bridges (ak, gsw, reaper) while
    bridge_armypainter, bridge_monument and bridge_scale75 declared a `crossoverToProducts`
    block and never consulted it -- 76 crossed rows (49 + 21 + 6) refused, if at all, by
    inclusion whitelists that know nothing about sets. Measured 2026-08-05, that held by
    coincidence, and for one of the three it did not hold at all:

      * armypainter -- NOT safe. Its `is_single` shape test refuses 46 of the 49; WP8017P,
        WP8042P and WP8012P ("Kings of War Ogres", "Zombicide 2nd Edition", "Zombicide Black
        Plague" paint sets) carry `WP\\d{4}P` skus and 61-112 g weights and pass it. They stayed
        out of `enrich` only because `match_code` missed and their titles have no ":" prefix --
        i.e. on a FAILED JOIN. All three carry real retail EANs (5713799801707, 5713799804203,
        5713799801202) that the resolver publishes as products right now, so one Arcturus record
        gaining code WP8017, or a store retitle to "Warpaints Fanatic: ...", would land a box's
        EAN and price on a dropper -- the exact double-publish this invariant exists to prevent.
      * monument -- safe only via the one line `productType != "Paint Singles"` (0 of its 21
        crossed rows say Paint Singles). Lift it and 3 become ADDITIONS, not candidates:
        AMP-SET-1 / AMP-SET-2 hit the `sku.startswith("AMP-")` promotion and MPA-SET-1STEP1 the
        `"1-step" in title` one -- boxed sets minted as individual paints, which is what 6b3c930
        fixed.
      * scale75 -- safe twice: all 6 crossed rows sit in collections absent from BOTH
        SCALE75_SET_BY_COLLECTION and SCALE75_NEW_SET_BY_COLLECTION, and 0 of the 6 name-match
        the catalog. Three hand-maintained lists that happen to be disjoint, with nothing
        enforcing the disjointness.

    So the gate moved into the ONE reader every bridge already called, rather than being
    copy-pasted into six more places. It therefore also runs BEFORE every enrich/ratchet branch,
    which fixes bridge_ak's own gate having sat AFTER its enrich branch (inert today -- 0 of its
    285 crossed rows code-match the catalog -- but the same ordering bridge_gsw's comment calls
    load-bearing, and it was one code match away from mattering).

    Crossed rows are REPORTED, never dropped: each becomes a candidate, so the harvest file
    still says what left and why. Measured delta of moving the gate here, 2026-08-05: `enrich`
    and `additions` byte-identical for all nine brands; candidates army-painter 73 -> 119 and
    monument-pro-acryl 1 -> 22, which is 67 rows that used to leave in silence.

    `among` picks the brand's rows out of a shop that sells other makers' goods. The rest are not the
    brand's to use or to report.

    A page the shop has dropped (`missStreak`) still says what was sold there, unless the shop lists the
    same code at another address: then the product was renamed, and the old page would be a second paint.
    """
    crossover_rule(source_id)  # fail loud on a bad id BEFORE an empty read makes it look fine
    rows = []
    observations = [o for o in read_observations(source_id) if not among or among(o)]
    listed = {str(o["sku"]) for o in observations if o.get("sku") and not o.get("missStreak")}
    for observation in observations:
        if observation.get("missStreak") and str(observation.get("sku")) in listed:
            out.refuse(observation, source_id, "old page of a product the shop lists at another address")
            continue
        if is_set(observation, source_id):
            out.crossed.append(observation)
            out.candidates.append(
                {"name": observation.get("name"),
                 "sku": str(observation.get("sku") or "") or None,
                 "url": observation.get("url"),
                 "source": source_id,
                 "reason": crossed_reason(observation, source_id)}
            )
            continue
        rows.append(observation)
        out.handed_out.append((source_id, observation))
    return rows


def read_store_barcodes(slug: str) -> list[dict]:
    """`{sku, ean, name, url, store}` rows from data/paints/stores/<slug>.yaml -- the committed
    retailer barcode snapshot produced on demand by gen_paint_store_barcodes.py. Empty when
    absent: the snapshot is optional per brand, exactly like the evidence directories above."""
    path = STORES_DIR / f"{slug}.yaml"
    if not path.exists():
        return []
    data = (yaml.safe_load(path.read_text(encoding="utf-8")) or {}).get(slug) or {}
    return data.get("items") or []


def read_maker_list(slug: str) -> dict:
    """data/paints/lists/<slug>.yaml: what the maker prints on its colour lists, read by hand. Empty
    when a brand has none."""
    path = LISTS_DIR / f"{slug}.yaml"
    if not path.exists():
        return {}
    return (yaml.safe_load(path.read_text(encoding="utf-8")) or {}).get(slug) or {}


# The brands whose maker prints no barcode while the shops that stock them do, and one whose shop gives some
# paints another's, with the manufacturer the product catalog files them under.
BARCODES_BY_CODE = {"ak-interactive": "ak-interactive", "ak-real-color": "ak-interactive",
                    "secret-weapon-miniatures": "secret-weapon-miniatures"}


def read_product_barcodes(manufacturer: str) -> dict[str, dict]:
    """`{code: {id, name, ean, additionalEans?}}` of the maker's products in the product catalog.

    Its records, not the shops' rows: the resolver has settled which code a row is about and which of
    two barcodes is right, and a rejected barcode (matches.yaml) stays rejected here. A code that two
    products carry names neither.
    """
    found: dict[str, list[dict]] = {}
    for path in sorted([*PRODUCTS_DIR.glob(f"{manufacturer}.yaml"), *PRODUCTS_DIR.glob(f"{manufacturer}.*.yaml")]):
        for product in (yaml.safe_load(path.read_text(encoding="utf-8")) or {}).get("products") or []:
            if product.get("productCode") and product.get("ean"):
                found.setdefault(str(product["productCode"]), []).append(product)
    return {code: products[0] for code, products in found.items() if len(products) == 1}


def fill_barcodes(out: "BrandHarvest", products: dict[str, dict]) -> None:
    """Give every paint of the brand the barcode of the product with its code.

    The code is the maker's and joins exactly. The names only have to share a word, give or take its
    spelling (`Ochre`, `Ocher 17ml`): both are shops' spellings of one label, and a pair without one
    word in common is a code misread by a shop, so it is reported and left out.
    """
    def words(name: str) -> set[str]:
        return set(re.findall(r"[^\W\d_]{3,}|\d+", name.lower().replace("grey", "gray")))

    def barcodes(name: str, code: str | None) -> dict:
        product = products.get(code or "")
        if product is None:
            return {}
        if not any(get_close_matches(word, words(product["name"]), n=1, cutoff=0.75) for word in words(name)):
            out.candidates.append({"name": name, "sku": code, "url": product.get("url"), "source": product["id"],
                                   "reason": f"the product with this code is called {product['name']}"})
            return {}
        eans = [e for e in [product["ean"], *(product.get("additionalEans") or [])] if barcode_ok(e)]
        return {"ean": eans[0], **({"additionalEans": eans[1:]} if eans[1:] else {}), "eanFrom": product["id"]} if eans else {}

    added = {a.get("productCode") for a in out.additions}
    for addition in out.additions:
        if not addition.get("ean"):
            addition.update(barcodes(addition["name"], addition.get("productCode")))
    for paint in out.catalog.paints if out.catalog else []:
        code = paint.get("productCode")
        if code in added or len(out.catalog.paints_for_code(code)) != 1:
            continue
        if found := barcodes(paint["name"], code):
            product = products[code]
            out.add_enrich(out.catalog.key_of(paint), sku=code, **found, sourceUrl=product.get("url"), source=product["id"])


class BarcodeRule(NamedTuple):
    """How a maker's barcodes read. `block` is the company number GS1 gave it."""

    block: str
    # The article a store gives, down to the maker's code. Another is no article of this brand's.
    article: str = r"(.+)"
    # The brand whose stores (data/paints/stores/) have this one's paints too.
    stores_of: str | None = None
    # The five digits after the block are the paint's own code. They leave no digit free, so the barcode
    # of a paint no store stocks is known too.
    is_code: bool = False


BARCODE_RULES = {
    # 122 of the 123 Reaper figures a shop states a barcode for read this way, and every paint does.
    "reaper": BarcodeRule("0762486", r"(\d{5})", is_code=True),
    # `3210257` is A.MIG-0257: the store's shelf comes first.
    "ammo-mig": BarcodeRule("8432074", r"(?:\d{3}(?=\d{4}$)|AMMO-AMIG|AMMO-ATOM-)(\d+)", is_code=True),
    "scale75": BarcodeRule("84(?:12548|35635|23153)", r"(?:SCA-|SC-(?=[A-Z]))?(.+)"),
    # `AKI-AK045` at one store and `AK-045` at the other, whose `ABT-002` is AKABT002.
    "ak-interactive": BarcodeRule("843(?:5568|6535|6564)", r"(?:AKI-)?(AK(?!I-).+|ABT.+)"),
    "ak-real-color": BarcodeRule("843(?:5568|6535|6564)", r"AKI-(RC\d+)", stores_of="ak-interactive"),
}


def store_code(code: str) -> str:
    """A maker's code without what stores spell in more than one way."""
    return re.sub(r"^ABT", "AKABT", code.replace("-", ""))


def code_number(code: str) -> str:
    """The digits of a maker's code, as its barcode has them."""
    return re.sub(r"\D", "", code).zfill(5)


def fill_store_barcodes(out: "BrandHarvest", slug: str, rule: BarcodeRule) -> None:
    """Give the brand's paints the barcodes that stores state for them (data/paints/stores/).

    A store's article holds the maker's code, and the join is on that. One with a wrong check digit, one
    that two paints claim and one outside the maker's block are a store's slips: they are reported and
    left out. Where two stores state the same number for the same article, it is what the bottle says,
    also outside the block. A maker that prints its own number in the barcode has each checked against it.
    """
    def built(code: str) -> str:
        digits = rule.block + code_number(code)
        return next(digits + str(d) for d in range(10) if ean13_ok(digits + str(d)))

    # A paint that was renamed kept its number and its barcode. The present name has them.
    paints = {str(p["productCode"]): p for p in sorted(out.catalog.paints, key=lambda p: not p.get("supersededBy")) if p.get("productCode")}
    spell = code_number if rule.is_code else store_code
    by_code = {spell(code): code for code in paints}
    rows = []
    stores: dict[tuple[str, str], set[str]] = {}
    for row in read_store_barcodes(rule.stores_of or slug):
        article = re.fullmatch(rule.article, str(row["sku"]))
        if article is None:
            continue
        # A store that has no barcode for an article puts a number of its own there, a shorter one.
        ean = str(row["ean"]).zfill(13) if len(str(row["ean"])) == 12 else str(row["ean"])
        rows.append({**row, "ean": ean, "code": spell(article[1])})
        stores.setdefault((rows[-1]["code"], ean), set()).add(row["store"])
    stated: dict[str, list[dict]] = {}
    holder: dict[str, str] = {}
    for row in rows:
        ean = row["ean"]
        paint = by_code.get(row["code"])
        confirmed = (ean.startswith(rule.block + row["code"]) if rule.is_code
                     else re.match(rule.block, ean) or len(stores[row["code"], ean]) > 1)
        reason = (f"rejected barcode {ean}" if not ean13_ok(ean) or not confirmed
                  else "no paint of the catalog has this code" if paint is None
                  else f"rejected barcode {ean}: {holder[ean]} has it" if holder.setdefault(ean, paint) != paint else None)
        if reason:
            out.candidates.append({"name": row["name"], "sku": row["sku"], "url": row["url"], "source": row["store"], "reason": reason})
        elif ean not in {r["ean"] for r in stated.setdefault(paint, [])}:
            stated[paint].append(row)

    for code, paint in paints.items():
        rows = stated.get(code) or []
        eans = [r["ean"] for r in rows] or ([built(code)] if rule.is_code else [])
        if not eans:
            continue
        entry = out.state_barcodes(paint, eans)
        if rows:
            entry.setdefault("sourceUrl", rows[0]["url"])
            entry.setdefault("source", rows[0]["store"])
        else:
            entry.setdefault("eanFrom", "code")


def barcode_ok(value: str | None) -> bool:
    """The check digit of a barcode as it is printed: 13 digits, or the 8 of a jar too small for them."""
    digits = str(value or "")
    return len(digits) in (8, 13) and ean13_ok(digits.zfill(13))


def ean13_ok(value: str | None) -> bool:
    """EAN/JAN-13 check digit. A retailer barcode is third-party keyed data: one transposed
    digit would plant a barcode that resolves to a DIFFERENT product, and nothing downstream
    re-checks it (the C# fills a blank Ean verbatim). Cheap gate, kept inline so this script
    stays a pure-pyyaml script the workflow can run with `uv run --with pyyaml`."""
    digits = str(value or "")
    if len(digits) != 13 or not digits.isdigit():
        return False
    total = sum(int(d) * (3 if i % 2 else 1) for i, d in enumerate(digits[:12]))
    return (10 - total % 10) % 10 == int(digits[12])


def pinned_price(catalog: Catalog, key: str, sku: str | None, observation: dict,
                 source_id: str) -> dict:
    """`observed_price`, but only for an enrich entry that names exactly one paint.

    Additions do not need this -- each one MINTS its own paint under its own
    (name, set, productCode), so its price came from precisely the product that created it.
    Enrichment is the direction that can go wrong: `{Name}|{Set}` is not unique, and a price
    landing on the wrong pot is a lie about a real product, not a missing field.
    """
    return observed_price(observation, source_id) if catalog.pins(key, sku) else {}


class BrandHarvest:
    def __init__(self, catalog: "Catalog | None" = None) -> None:
        self.enrich: dict[str, dict] = {}
        self.additions: list[dict] = []
        self.candidates: list[dict] = []
        # The brand catalog this harvest enriches, when the bridge has one: `add_enrich` asks it
        # whether two paints answer to a key.
        self.catalog = catalog
        # Every store product that has claimed an enrich key, in arrival order, and the subset of
        # keys whose claims disagree about which product they are. See add_enrich.
        self.claims: dict[str, list[dict]] = {}
        self.contested: dict[str, list[dict]] = {}
        # Every row `paint_rows` gave the bridge. See `unreported`.
        self.handed_out: list[tuple[str, dict]] = []
        # And every row it kept back because the row goes to the product catalog: the boxes.
        self.crossed: list[dict] = []
        # The pages that only confirm paints the catalog holds, and so leave no entry of their own.
        self.confirming: set[str | None] = set()

    def refuse(self, observation: dict, source_id: str, reason: str) -> None:
        """Report a row that becomes neither a paint nor evidence for one."""
        self.candidates.append(
            {"name": observation.get("name"), "sku": str(observation.get("sku") or "") or None,
             "url": observation.get("url"), "source": source_id, "reason": reason})

    def unreported(self) -> list[tuple[str, dict]]:
        """The rows the bridge was given and says nothing about: a bug in the bridge, always.

        A row is accounted for when an entry, an addition or a candidate names its page, or when the
        bridge noted that it confirms what the catalog holds.
        """
        out = self.to_yaml()
        told = self.confirming | {e.get("sourceUrl") for e in [*(out.get("enrich") or {}).values(), *(out.get("additions") or [])]}
        told |= {c.get("url") for c in out.get("candidates") or []}
        return [(source, o) for source, o in self.handed_out if o.get("url") not in told]

    def add_enrich(self, key: str, *, code: str | None = None, **fields: object) -> bool:
        """File one store product's evidence under one catalog identity. False = withheld.

        `{Name}|{Set}` is not unique, and what goes wrong depends on whose collision it is.

        TWO PAINTS, ONE KEY. Vallejo's `Black|Game Color` is 72.051 and 72.094, Mr Hobby's `Light
        Blue|Mr Color` is C20 and C323. The product code tells them apart, so the entry is filed
        under `{Name}|{Set}|{code}` and each paint gets its own. `code` is the catalog's own
        spelling of it, for a source that spells it differently (`C20` for the catalog's `20`). A
        product whose code singles out neither paint is withheld.

        TWO PRODUCTS, ONE PAINT. Green Stuff World sells one dipping ink at 17 ml and at 60 ml under
        one name. Filing either would put one bottle's barcode, photo and price on a record that may
        be the other, so both are withheld, also when the first had already landed: keeping it made
        the order of the rows decide (three of Monument's droppers carried a 1-Step bottle's
        barcode that way). `sku` tells two products from one product seen twice, whose later rows
        fill the first one's blanks.

        Whatever is withheld is reported: `contested_candidates`.
        """
        sku = str(fields.get("sku") or "")
        if self.catalog is not None and key in self.catalog.ambiguous:
            owner = self.catalog.owner(key, code or sku)
            if owner is None:
                self.contested.setdefault(key, []).append(dict(fields))
                return False
            key = f"{key}|{owner['productCode']}"
        claims = self.claims.setdefault(key, [])
        rival = bool(claims) and sku not in {str(c.get("sku") or "") for c in claims}
        claims.append(dict(fields))
        if rival or key in self.contested:
            # Every claim, so that the report names all of them.
            self.contested[key] = list(claims)
            self.enrich.pop(key, None)
            return False
        entry = self.enrich.setdefault(key, {})
        for k, v in fields.items():
            if v not in (None, "") and k not in entry:
                entry[k] = v
        return True

    def entry_of(self, paint: dict) -> dict:
        """The entry that lands on this paint of the catalog, made if there is none: its addition, when an
        earlier run brought it in."""
        code = paint.get("productCode")
        for addition in self.additions:
            if code and addition.get("productCode") == code:
                return addition
        key = self.catalog.key_of(paint)
        if key in self.catalog.ambiguous:
            key = f"{key}|{code}"
        return self.enrich.setdefault(key, {})

    def state_barcodes(self, paint: dict, eans: list[str]) -> dict:
        """Add barcodes to the entry of a paint. The one it is published under stays its first."""
        entry = self.entry_of(paint)
        first = entry.get("ean") or paint.get("ean") or eans[0]
        if first in eans:
            entry["ean"] = first
        if more := [e for e in eans if e != first and e not in entry.get("additionalEans", [])]:
            entry["additionalEans"] = [*entry.get("additionalEans", []), *more]
        return entry

    def contested_candidates(self) -> list[dict]:
        """One candidate per withheld claim. Derived, never stored, so asking twice says it once.

        `name` is the catalog's name, not the store's title: the candidate is about the identity. It
        carries no barcode, so what a refused row knew is found by its `sku` or `url` in the evidence.
        """
        out: list[dict] = []
        for key, claims in self.contested.items():
            skus = sorted({str(c.get("sku") or "") or "(none)" for c in claims})
            shared = self.catalog is not None and key in self.catalog.ambiguous
            reason = (f"contested identity ({key}) -- several paints share it and this code singles out none of them"
                      if shared else
                      f"contested identity ({key}) -- {len(skus)} store products claim it: {', '.join(skus)}")
            for claim in claims:
                out.append(
                    {"name": key.split("|", 1)[0],
                     "sku": str(claim.get("sku") or "") or None,
                     "url": claim.get("sourceUrl"),
                     "source": claim.get("source"),
                     "reason": reason}
                )
        return out

    def to_yaml(self) -> dict:
        # A paint the maker's shop has stopped listing. The shop does not say why, so it is a suspicion.
        # The code belongs to the test, because Reaper puts a whole line on one page. Its site writes
        # `09337` for the catalog's `9337`.
        dropped = {(o.get("url"), str(o.get("sku")).lstrip("0")) for _, o in self.handed_out if o.get("missStreak")}
        for entry in [*self.enrich.values(), *self.additions]:
            if (entry.get("sourceUrl"), str(entry.get("sku") or entry.get("productCode")).lstrip("0")) in dropped:
                entry.setdefault("status", "suspected-discontinued")
        out: dict[str, object] = {}
        if self.enrich:
            out["enrich"] = {k: self.enrich[k] for k in sorted(self.enrich)}
        if self.additions:
            out["additions"] = sorted(
                self.additions, key=lambda a: (a.get("set") or "", a.get("name") or "")
            )
        candidates = self.candidates + self.contested_candidates()
        if candidates:
            out["candidates"] = sorted(
                candidates, key=lambda c: (c.get("reason") or "", c.get("name") or "")
            )
        return out


def previous_additions(slug: str) -> list[dict]:
    """The additions in the brand's committed harvest file. See previous_addition_codes."""
    path = OUT_DIR / f"{slug}.yaml"
    if not path.exists():
        return []
    data = yaml.safe_load(path.read_text(encoding="utf-8")) or {}
    return (data.get(slug) or {}).get("additions") or []


def previous_addition_codes(slug: str) -> set[str]:
    """Codes emitted as additions in the brand's committed harvest file. Additions must be a
    STABLE projection of the source: once a merge lands an addition, the catalog code-matches
    it, and a catalog-gated bridge would flip it to enrich-only — the next merge would then
    drop it from the fresh set entirely (it exists nowhere but this file). This ratchet keeps
    prior additions additions (hand-prune the file to actually retire one); the C# (Name, Set,
    Code) skip keeps re-emission idempotent against Arcturus-covered paints."""
    return {str(a.get("productCode")) for a in previous_additions(slug) if a.get("productCode")}


def vallejo_code(raw_sku: str | None) -> str | None:
    """'72001' -> '72.001' (Vallejo's display/catalog code). Non-5-digit codes pass through."""
    if not raw_sku:
        return None
    digits = str(raw_sku)
    if re.fullmatch(r"\d{5}", digits):
        return f"{digits[:2]}.{digits[2:]}"
    return digits


def vallejo_new_paint(shop_row: dict, catalog: Catalog) -> tuple[str, str] | str:
    """The (name, set) of a paint only Vallejo's shop has shown us, or why it is not one."""
    sku, title = str(shop_row.get("sku") or ""), shop_row["name"]
    if sku in VALLEJO_AUXILIARIES:
        return VALLEJO_AUXILIARIES[sku], "Auxiliaries"
    set_name = next((s for c, s in VALLEJO_SET_BY_COLLECTION.items() if c in (shop_row["hints"].get("collections") or [])), None)
    if not sku:
        return "bundle of products sold on their own, without a code"
    if set_name is None:
        return "artists' line, no miniature paint"
    if sku[:3] in VALLEJO_LARGE:
        small = catalog.match_code(vallejo_code(VALLEJO_LARGE[sku[:3]] + sku[3:])) or catalog.match_code(vallejo_code("77" + sku[2:]))
        size = _ML.search(title)
        return (f"{small.split('|')[0]} {size[1]} ml", set_name) if small and size else "larger bottle of a paint the catalog lacks"
    # "Metallic paint Godly Steel 18 ml - Squidmar Color"
    name = re.sub(r"^(?:Metallic paint|Paint|Texture|Effect|Pigment|Wash) |\s+\d+ (?:ml|g) - .*$", "", title)
    return re.sub(r"\bink$", "Ink", name.replace("\u2019", "'")), set_name


def vallejo_contents(shop_row: dict, set_name: str) -> dict:
    """`stated_contents` for a row of Vallejo's shop.

    Where the page prints no size, the picture's name does ("...-gloss-medium-500ml-28450.jpg").
    Goblin Gaming and Radaddel sell the droppers of auxiliaries at 18 ml, the size of the colours'
    bottles. Those held 17 ml before 2023: a page that still says so has not been revised, and says
    nothing.
    """
    sku, picture = str(shop_row.get("sku") or ""), str(shop_row.get("imageUrl") or "").rsplit("/", 1)[-1]
    size = stated_size(shop_row)
    if size == {"volumeMl": 17}:
        return {}
    if set_name not in ("Auxiliaries", "Diorama FX"):
        return stated_contents(shop_row)
    container = next((c for c, codes in VALLEJO_CONTAINERS.items() if codes.fullmatch(sku)), "bottle")
    if not size:
        printed = re.search(r"-(\d+)ml-\d{5}", picture)
        # Of the scenery only Grey Sand and Still Water name two sizes, their own and the 35 ml
        # bottle's, which has another code. The pigment binder comes in the pigments' jar.
        volume = (int(printed[1]) if printed else {"dropper": 18, "spray": 400}.get(container)
                  or (200 if set_name == "Diorama FX" else 35 if sku == "26233" else None))
        size = {"volumeMl": volume} if volume else {}
    return {**size, "container": container}


def bridge_vallejo() -> BrandHarvest:
    """Vallejo, off its former site, the shop that replaced it in 2026, and its printed catalogue.

    The former site's names and shelves came first and are part of what those paints are called
    here, so they stay. The link, the picture, the price and the size come from the shop: the former
    site's pages now lead there, and its pictures are gone, so a paint that only it shows gets no
    picture. The shop also has paints the former site did not.

    The catalogue (data/paints/lists/vallejo.yaml) adds what comes in sets only, gives the former
    site's pages without a code their code, and says which paints of the archive are gone and what
    replaced them.
    """
    catalog = Catalog("vallejo", BRANDS_DIR)
    prior_additions = previous_addition_codes("vallejo")
    out = BrandHarvest(catalog)
    shop = {str(o.get("sku") or o.get("url")): o for o in paint_rows("mfr-vallejo-shop", out)}
    maker_list = read_maker_list("vallejo")
    listed = {code: (paint, group) for group in maker_list.get("ranges") or [] for code, paint in group["paints"].items()}
    listed_pages = {paint["page"]: code for code, (paint, _) in listed.items() if "page" in paint}
    catalogue = {"sourceUrl": next((x["url"] for x in maker_list.get("lists") or []), None), "source": "vallejo-catalogue"}

    def evidence(sku: str, former: dict | None, set_name: str) -> dict:
        row = shop.get(sku)
        if row is None:
            return {"sourceUrl": former.get("url"), "source": "mfr-vallejo"}
        return {"imageUrl": row.get("imageUrl"), "sourceUrl": row.get("url"), "source": "mfr-vallejo-shop",
                **vallejo_contents(row, set_name), **stated_kind(row, "mfr-vallejo-shop")}

    def enrich(key: str, code: str, sku: str, former: dict | None) -> None:
        price = pinned_price(catalog, key, code, shop[sku], "mfr-vallejo-shop") if sku in shop else {}
        out.add_enrich(key, sku=code, **evidence(sku, former, key.split("|")[1]), **price)

    def add(name: str, set_name: str, code: str, sku: str, former: dict | None) -> None:
        price = observed_price(shop[sku], "mfr-vallejo-shop") if sku in shop else {}
        out.additions.append({"name": name, "set": set_name, "productCode": code, **evidence(sku, former, set_name), **price})

    seen = {code.replace(".", "") for code in listed}
    pages: dict[str, str] = {}
    for o in paint_rows("mfr-vallejo", out):
        slugs = (o.get("hints") or {}).get("categorySlugs") or []
        set_name = next((VALLEJO_SET_BY_CATEGORY[s] for s in slugs if s in VALLEJO_SET_BY_CATEGORY), None)
        sku = str(o.get("sku") or "")
        code = vallejo_code(sku)
        if code is None:
            if page := listed_pages.get(str(o.get("url")).rstrip("/").rsplit("/", 1)[-1]):
                pages[page] = o["url"]
                out.confirming.add(o["url"])
            else:
                out.refuse(o, "mfr-vallejo", "no catalog code on product slug")
            continue
        out.confirming.add(o.get("url"))
        if sku in seen:
            continue  # it had two pages for one of the textures
        # Its new-to-catalog singles stay additions once they are in the catalog, see
        # previous_addition_codes. A name says nothing about a paint the catalog has under another
        # code: Dark Green is 72.728 in the old Game Air and 76.028 in the new.
        key = catalog.match_code(code)
        if key is not None and code not in prior_additions:
            enrich(key, code, sku, o)
        elif set_name is not None:
            add(o["name"], set_name, code, sku, o)
        else:
            out.refuse(o, "mfr-vallejo", f"no set mapping for categories: {','.join(slugs) or '(none)'}")
            continue
        seen.add(sku)

    for sku, row in shop.items():
        if sku in seen:
            continue
        code = vallejo_code(row.get("sku"))
        key = catalog.match_code(code) if code else None
        if key is not None and code not in prior_additions:
            enrich(key, code, sku, None)
            continue
        found = vallejo_new_paint(row, catalog)
        if isinstance(found, str):
            out.refuse(row, "mfr-vallejo-shop", found)
        else:
            add(*found, code, sku, None)

    for code, (paint, group) in listed.items():
        sku = code.replace(".", "")
        facts = {k: v for k in ("type", "metallic", "volumeMl", "container", "soldSeparately", "status")
                 if (v := paint.get(k, group.get(k))) is not None}
        if sku in shop:
            add(paint["name"], group["set"], code, sku, None)
            out.additions[-1] = {**facts, **out.additions[-1]}
        else:
            page = {"sourceUrl": pages[code], "source": "mfr-vallejo"} if code in pages else catalogue
            out.additions.append({"name": paint["name"], "set": group["set"], "productCode": code, **facts, **page})

    gone = {code for codes in (maker_list.get("absentPaints") or {}).values() for code in codes}
    added = {a["productCode"]: a for a in out.additions}
    # A successor goes by its id, so one this run adds is linked by the next.
    successors = {old: {"supersededBy": held[0]["id"]} for new, old in (maker_list.get("replaces") or {}).items()
                  if (held := catalog.paints_for_code(new))}
    for paint in catalog.paints:
        code = str(paint.get("productCode") or "")
        if code.replace(".", "") in shop or not (code in gone or paint["details"].get("set") in (maker_list.get("absent") or [])):
            continue
        if code in added:
            added[code].setdefault("status", "suspected-discontinued")
        else:
            out.add_enrich(catalog.key_of(paint), sku=code, status="suspected-discontinued", **successors.get(code, {}), **catalogue)
    return out


# AK store singles suffix their names with the subseries ("PURPLE – STANDARD",
# "SPACE MAGENTA – QUICK GEN COLOR") -- far more reliable than the sprawling category tree.
# Values are the Arcturus set spellings where the subseries exists there; starred are new.
AK_SET_BY_SUFFIX = {
    "STANDARD": "Standard (3rd Gen)",
    "METALLIC": "Metallic (3rd Gen)",
    "INTENSE": "Intense (3rd Gen)",
    "PASTEL": "Pastel (3rd Gen)",
    "INK": "Ink (3rd Gen)",
    "QUICK GEN COLOR": "Quick Gen",  # *
    "COLOR PUNCH": "Color Punch (3rd Gen)",  # *
}

# THE PUBLISHED NAME MAY DROP A SUFFIX ONLY WHEN THIS LIST SAYS THE SUFFIX IS A LABEL.
# INVERTED 2026-08-11. Until then `bridge_ak` published `ak_prettify(base)` unconditionally, so
# the rule was "cut at the last dash" rather than "strip a known range label": ANY suffix the
# mapping above did not recognise was deleted from the name, including the words that said what
# the product WAS. Measured over a live `bridge_ak()` run on the committed evidence: 242
# additions, 143 of which carry a suffix. 141 of those 143 are labels -- 79 QUICK GEN COLOR,
# 28 INK, 18 ACRYLIC WASH, 10 COLOR PUNCH, 2 STANDARD, 1 METALLIC, 3 Spanish glosses -- and lose
# nothing by being dropped. The other 2 are the whole reason this list exists:
#   AK121 'oif & oef – us vehicles wash'              -> `Oif & Oef`
#   AK123 'OIF & OEF – US Vehicles Streaking Effects' -> `Oif & Oef`
# Two different products, one set (`Weathering Effects`), one published name, and the only text
# telling them apart was the part the cut threw away. Inverting the rule changes exactly those 2
# published names and leaves the other 240 additions byte-identical -- so the blast radius of the
# fix is the bug itself. (Their un-swept sibling AK122 is committed as the full
# `Oif & Oef – US Vehicles Base`; it came from the Arcturus base and has no observation at all,
# which is why it never lost its suffix.)
#
# WHY EACH ENTRY IS A LABEL AND NOT NAME TEXT:
#  - the AK_SET_BY_SUFFIX keys ARE the range names, and the `set` the row lands in already says
#    each of them -- the suffix would only repeat half the identity key inside the other half;
#  - ACRYLIC WASH is the same thing one step further out: it routes to set `Acrylic Wash` by
#    slug below, and all 18 of its additions land there;
#  - EFECTO ESCARCHA / EFECTO HIERRO / EFECTO BRONCE / AGENTE OXIDANTE (AK11263/6/7/8) are the
#    SPANISH of the English words immediately before them ('IRON EFFECT – EFECTO HIERRO'), i.e. a
#    translation AK prints in the title, not further product name. They are listed by their literal
#    text because no rule distinguishes a gloss from a qualifier; a fifth needs a line.
#
# `ak_split` itself is deliberately NOT changed. 124 rows reach it with `suffix is None` and the
# set-resolution below reads that value (`AK_SET_BY_SUFFIX.get(suffix or "")`, the `INK` split,
# and the `3rd-acrylics and suffix is None` branch), so moving the cut would move paints between
# sets -- and `set` is half the paint identity key. Only the NAME moved.
AK_LABEL_SUFFIXES = frozenset(AK_SET_BY_SUFFIX) | {
    "ACRYLIC WASH",
    "EFECTO ESCARCHA",
    "EFECTO HIERRO",
    "EFECTO BRONCE",
    "AGENTE OXIDANTE",
}

# WIDENED to 3 digits 2026-08-09. AK's legacy weathering and Xtreme Metal ranges number in
# three (AK012 Streaking Grime, AK479 Xtreme Metal Aluminium), and the archive has held 111
# such codes all along -- they arrived via the Arcturus base, so the shape was never in doubt,
# only unreachable through this bridge. Measured over the 951 observations that survive the
# crossover gate: 71 carry a 3-digit sku, ALL 71 sit in a mapped range (48 weathering, 23
# Xtreme Metal) and 0 would fall through to `candidates`, so widening admits exactly the
# paints the boxed sets were asking for and nothing else. The gate still rejects everything
# without a clean AK-number sku, which is what it was written to do.
AK_SINGLE_SKU = re.compile(r"^AK\d{3,5}$")


class AkFamily(NamedTuple):
    """A range AK sells under article numbers or a title shape of its own."""

    set: str
    sku: re.Pattern[str]
    shelf: frozenset[str]  # one of AK's category slugs the row must carry
    label: re.Pattern[str]  # what the title says beside the paint's name
    container: str | None = None  # None: the archive's own table knows


# The ranges found missing on 2026-12-23: 157 paints AK lists with a code, a name and a range, and
# the bridge reported as "set/bundle/guide" because their codes are not `AK` and digits. The shelf
# keeps out what shares a code block: the brush gels among the oils (AKABT114, AKABT117), the boxes
# among the dense acrylics.
#
# AK's page gives no size for the three Abteilung 502 and gouache ranges. All are 20 ml: the oils
# (AKABT001) and the gouaches (AKG01) in tubes, the pigments (ABTP037) in jars, as the shops that
# stock them print, read on 2026-12-23.
AK_FAMILIES = (
    AkFamily("Abteilung 502 Oils", re.compile(r"AKABT\d{3}"), frozenset({"b2b-oils-single"}),
             re.compile(r"(?!)"), "tube"),
    AkFamily("Abteilung 502 Pigments", re.compile(r"ABTPF?\d{3}"), frozenset({"abteilung502"}),
             re.compile(r"\s+PIGMENT$", re.I), "jar"),
    AkFamily("Artistic Dense Acrylic", re.compile(r"AKAD0\d{2}"), frozenset({"acrylic-dense-paint"}),
             re.compile(r"\s+[–-]\s+ARTISTIC DENSE ACRYLIC COLOR$", re.I), "tube"),
    AkFamily("AK Gouache", re.compile(r"AKG\d{2}"), frozenset({"ak-gouaches"}),
             re.compile(r"\s+[–-]\s+AK GOUACHE$", re.I), "tube"),
    # A box of Dual Exo carries no `NNA`/`NNB`, the pair and the half every bottle is numbered with.
    AkFamily("Dual Exo Scenery", re.compile(r"AK15\d{2}"), frozenset({"b2b-dual-exo-single"}),
             re.compile(r"^DUAL EXO SCENERY\s*[–-]\s*\d+[AB]\s*[–-]\s*|\s*60\s?ml\.?$", re.I)),
    AkFamily("Dual Exo", re.compile(r"AK15\d{2}"), frozenset({"b2b-dual-exo-single"}),
             re.compile(r"^DUAL EXO\s+\d+[AB]\s*[–-]\s*|\s*60\s?ml\.?$", re.I)),
    AkFamily("Spray", re.compile(r"AK10\d{2}"), frozenset({"b2b-sprays"}),
             re.compile(r"(\s+COLOR|\s+[–-]\s+QUICK GEN)?\s+SPRAY$", re.I), "spray"),
    AkFamily("Quick Gen", re.compile(r"AK1708\d"), frozenset({"acrylics-basic-auxiliary"}),
             re.compile(r"(?!)")),
)


def ak_family(sku: str, name: str, slugs: set[str]) -> tuple[AkFamily, str] | None:
    """The family a row belongs to and the paint's own name, or None."""
    for family in AK_FAMILIES:
        if family.sku.fullmatch(sku) is None or not family.shelf & slugs:
            continue
        if family.set.startswith("Dual Exo") and not family.label.match(name):
            continue
        return family, ak_title(family.label.sub("", name).strip())
    return None


def ak_title(name: str) -> str:
    """AK's title with every word capitalised: `Titanium White/Snow white`, `CHAR´S PINK`, `MEDIUM for
    ARTISTIC DENSE ACRYLIC COLOR`. `NCC GREY` is the grey of a starship's registry number."""
    def word(match: re.Match[str]) -> str:
        text = match.group(0)
        return text if text == "NCC" else text[0].upper() + (text[1:].lower() if text.isupper() else text[1:])

    return re.sub(r"(?<![0-9A-Za-z'])[A-Za-z][A-Za-z']*", word, name.replace("´", "'"))


def ak_prettify(name: str) -> str:
    """ALL-CAPS store name -> the Arcturus capitalization style (plain per-word capitalize:
    'APC INTERIOR LIGHT GREEN (FS24533)' -> 'Apc Interior Light Green (fs24533)'-ish)."""
    words = []
    for word in html.unescape(name).lower().split():
        words.append(word if word.startswith("(") and any(ch.isdigit() for ch in word)
                     else word.capitalize())
    return " ".join(words)


# A dash with whitespace on AT LEAST ONE side, never neither. The first version required a space
# on BOTH (` - ` and ` – `), and AK does not always type one: measured 2026-08-07 over the
# 1,142 committed observations, `WARM YELLOW- QUICK GEN COLOR` (AK17010) and
# `SPACE YELLOW- QUICK GEN COLOR` (AK17011) print the hyphen flush against the colour name. Both
# fell through to `suffix = None`, missed AK_SET_BY_SUFFIX, and landed in `candidates:` --
# report-only -- so two paints AK genuinely sells reached no catalog at all. Verified live
# 2026-08-07: ak-interactive.com/product/space-yellow-quick-gen-color/ returns HTTP 200, SKU
# AK17011, in stock. They are the ONLY gap in the archive's AK17001-AK17079 block, and they were
# lost to one missing space.
#
# "At least one side" and not "any hyphen": a bare `-` would split real colour names on their own
# punctuation. Measured over the same 1,142 rows, exactly 2 rows change classification and 0
# others reclassify.
_AK_SUFFIX = re.compile(r"\s[-–]\s|\s[-–]|[-–]\s")


def ak_split(name: str) -> tuple[str, str | None]:
    """'SPACE MAGENTA – QUICK GEN COLOR' -> ('SPACE MAGENTA', 'QUICK GEN COLOR')."""
    matches = list(_AK_SUFFIX.finditer(name))
    if matches:
        last = matches[-1]
        return name[: last.start()].strip(), name[last.end():].strip().upper()
    return name.strip(), None


def bridge_ak() -> BrandHarvest:
    """ak-interactive.com, AK's own shop: every single it lists with a code and a range.

    `AK_FAMILIES` names the ranges with an article number or a title shape of their own; the rest
    are told apart by the range AK prints after the name ("PURPLE – STANDARD") or by the shelf.
    The ranges that reader has never been shown come from AK's catalogue (data/paints/lists/ak-interactive.yaml).
    Additions are born without a colour; AK's charts supply it (swatch-sources.yaml).
    """
    catalog = Catalog("ak-interactive", BRANDS_DIR)
    prior_additions = previous_addition_codes("ak-interactive")
    out = BrandHarvest(catalog)
    listed: set[str] = set()
    for o in paint_rows("mfr-ak-interactive", out):
        sku = str(o.get("sku") or "")
        listed.add(sku)
        key = catalog.match_code(sku)
        common = {"sourceUrl": o.get("url"), "source": "mfr-ak-interactive"}
        if key is not None and sku not in prior_additions:
            out.add_enrich(key, imageUrl=o.get("imageUrl"), sku=sku, **common, **stated_contents(o),
                           **pinned_price(catalog, key, sku, o, "mfr-ak-interactive"))
            continue

        slugs = set((o.get("hints") or {}).get("categorySlugs") or [])
        name_raw = o["name"]
        found = ak_family(sku, name_raw, slugs)
        if found is not None:
            family, name = found
            out.additions.append(
                {"name": name, "set": family.set, "productCode": sku, "imageUrl": o.get("imageUrl"),
                 **stated_contents(o, family.container, volume=20 if family.container in ("tube", "jar") else None),
                 **common, **observed_price(o, "mfr-ak-interactive")})
            continue
        # Sets no longer reach here at all: `paint_rows` removed all 285 of them (of 1,142)
        # before the loop, under their own reason. What is left is the SHAPE test -- bundles,
        # guides and anything without a clean AK-number sku -- which the descriptor's predicate
        # never claimed to cover. Note this line used to also carry the set test, AFTER the
        # enrich branch above; moving it into the reader closed that ordering hole.
        if not AK_SINGLE_SKU.fullmatch(sku):
            out.candidates.append(
                {"name": name_raw, "sku": sku or None, "url": o.get("url"),
                 "source": "mfr-ak-interactive",
                 "reason": "not a single pot of paint"}
            )
            continue

        base, suffix = ak_split(name_raw)
        set_name = AK_SET_BY_SUFFIX.get(suffix or "")
        if suffix == "INK" and not sku.startswith("AK112"):
            # Two distinct ink lines share the "– INK" suffix: 3rd-gen inks are AK112xx
            # (Arcturus "Ink (3rd Gen)"); the standalone The-Inks range is AK16xxx.
            set_name = "Inks"
        if set_name is None:
            if "acrylic-wash" in slugs:
                set_name = "Acrylic Wash"  # new set: Arcturus has no AK wash range
            # THE TWO RANGES THE SWEEP GAINED 2026-08-09, keyed by slug because these products
            # carry no "- RANGE" suffix in their titles the way 3rd Gen and Quick Gen do. Both are
            # colours by AK's own taxonomy (they sit under its `paints` parent) and both are named
            # by the boxed sets: Xtreme Metal answers AK479/AK480/AK488, weathering singles answer
            # AK012/AK014/AK636 and the seven AK121xx wash colours.
            #
            # The auxiliary agents that share these categories never reach here -- the descriptor's
            # crossover block takes them out as `hobby-auxiliary` before `paint_rows` yields, which
            # is the same gate that already removes boxed sets. So "is it a colour?" is answered
            # once, in the descriptor, rather than twice in two spellings.
            elif "xtreme-metal-paints" in slugs:
                set_name = "Xtreme Metal"
            elif "paints-weathering-single" in slugs:
                # ONE set for the whole weathering line rather than one per sub-shelf (filters,
                # washes, deposits, streaking). AK's own slugs partition it four ways and its
                # printed labels do not, so a per-shelf split would invent a taxonomy the bottles
                # do not carry -- and `set` is half the paint identity key, so an invented split is
                # expensive to undo. A future source that states the sub-range can refine it.
                set_name = "Weathering Effects"
            elif "3rd-acrylics" in slugs and suffix in (None, "EFECTO ESCARCHA"):
                # 3rd Gen singles without a range in the title, its effects among them, join the
                # dominant set.
                set_name = "Standard (3rd Gen)"
        if set_name is None:
            out.candidates.append(
                {"name": name_raw, "sku": sku, "url": o.get("url"),
                 "source": "mfr-ak-interactive",
                 "reason": f"single outside promoted ranges (suffix: {suffix or '(none)'})"}
            )
            continue

        # The suffix is dropped only when AK_LABEL_SUFFIXES says it is a label; anything else --
        # including `suffix is None`, where `base` and the raw title are already the same string
        # (verified: 0 of the 124 suffix-less rows differ) -- keeps the FULL title.
        out.additions.append(
            {"name": ak_prettify(base if suffix in AK_LABEL_SUFFIXES else name_raw),
             "set": set_name, "productCode": sku,
             "imageUrl": o.get("imageUrl"), **stated_contents(o), **common,
             **observed_price(o, "mfr-ak-interactive")}
        )

    maker_list = read_maker_list("ak-interactive")
    common = {"sourceUrl": next((x["url"] for x in maker_list.get("lists") or []), None), "source": "ak-catalogue"}
    for group in maker_list.get("ranges") or []:
        for code, paint in group["paints"].items():
            if code not in listed:
                facts = {k: v for k in ("type", "metallic", "finish", "volumeMl", "container", "soldSeparately")
                         if (v := paint.get(k, group.get(k))) is not None}
                out.additions.append({"name": paint["name"], "set": group["set"], "productCode": code, **facts, **common})

    # The old acrylics. AK's catalogue prints, beside each 3rd Gen colour, the "AK old reference" it
    # took over from.
    added = {str(a["productCode"]): f"{a['name']}|{a['set']}" for a in out.additions if a.get("productCode")}
    for code, old in (maker_list.get("replaces") or {}).items():
        # The successor by its id, which no renaming moves; a paint this run adds has none yet.
        held = catalog.paints_for_code(code)
        key, successor = catalog.match_code(old), held[0]["id"] if held else added.get(code)
        if key is None or successor is None:
            out.candidates.append({"name": None, "sku": old, "url": common["sourceUrl"], "source": common["source"],
                                   "reason": f"the old reference of {code}, by a code alone: the catalogue does not name it"})
            continue
        out.add_enrich(key, sku=old, status="discontinued", supersededBy=successor, **common)
    listed.update((maker_list.get("replaces") or {}).values())
    for paint in catalog.paints:
        if paint["details"].get("set") in (maker_list.get("absent") or []) and paint.get("productCode") not in listed:
            out.add_enrich(catalog.key_of(paint), sku=paint.get("productCode"), status="suspected-discontinued", **common)
    return out


def bridge_akrealcolor() -> BrandHarvest:
    """AK's Real Colors, off the maker's catalogue: its shop has no page of the range.

    AK moved the range from 10 ml jars to dropper bottles under new codes, and its catalogue prints the
    jar each bottle replaces. So the bottles are new paints, and every jar is discontinued, with the
    bottle that succeeds it where there is one.
    """
    catalog = Catalog("ak-real-color", BRANDS_DIR)
    out = BrandHarvest(catalog)
    maker_list = read_maker_list("ak-real-color")
    common = {"sourceUrl": next((x["url"] for x in maker_list.get("lists") or []), None), "source": "ak-catalogue"}
    successors: dict[str, str] = {}
    for group in maker_list.get("ranges") or []:
        contents = {k: group[k] for k in ("volumeMl", "container", "type") if k in group}
        for code, paint in group["paints"].items():
            out.additions.append({"name": paint["name"], "set": group["set"], "productCode": code, **contents, **common})
            if "previous" in paint:
                successors[paint["previous"]] = f"{paint['name']}|{group['set']}"
    for paint in catalog.paints:
        if paint["details"]["set"] in (maker_list.get("withdrawn") or []):
            code = paint["productCode"]
            out.add_enrich(catalog.key_of(paint), sku=code, status="discontinued", supersededBy=successors.get(code), **common)
    return out


def tap_split(title: str) -> tuple[str | None, str]:
    """'Warpaints Fanatic: Moldy Wine' -> ('warpaints fanatic', 'Moldy Wine').

    Three Speedpaints are titled with a comma ("Speedpaint, Brazen Copper"). Only a range's own name
    may end at one: "Airbrush Medium, 100 ml" is a name.
    """
    for mark in (":", ","):
        prefix, found, name = title.partition(mark)
        if found and (mark == ":" or prefix.strip().lower() in TAP_SET_BY_PREFIX):
            return prefix.strip().lower(), name.strip()
    return None, title.strip()


# A pot of the first Warpaints carries its own number in its barcode: `256`, WP's four digits and
# `11111` on the first labels, and a barcode of the maker's own block on the later ones.
TAP_WARPAINT_BARCODE = re.compile(r"(?:256(\d{4})11111|5713799(\d{4})\d)\d")


def tap_warpaint_barcodes(out: BrandHarvest) -> dict[str, list[str]]:
    """The barcodes shops state for the first Warpaints, by the maker's code, the later label's first."""
    found: dict[str, list[str]] = {}
    for row in read_store_barcodes("army-painter"):
        ean = str(row["ean"])
        printed = TAP_WARPAINT_BARCODE.fullmatch(ean)
        article = re.search(r"WP\d{4}$", str(row["sku"]))
        code = f"WP{printed[1] or printed[2]}" if printed else None
        if code is None or not ean13_ok(ean) or (article and article[0] != code):
            out.candidates.append({"name": row["name"], "sku": row["sku"], "url": row["url"], "source": row["store"],
                                   "reason": f"rejected barcode {ean}"})
        elif ean not in found.setdefault(code, []):
            found[code].append(ean)
    return {code: sorted(eans, key=lambda ean: ean.startswith("256")) for code, eans in found.items()}


def bridge_armypainter() -> BrandHarvest:
    """thearmypainter.com, the maker's own shop, and what it says of the ranges it no longer sells.

    A row is a paint when its code is a single's (TAP_SINGLE_SKU) and its title names a range the
    catalog has a set for. One without a range still fills in the paint its code names. A paint of a
    range the maker replaced has its barcodes from shops that still list it.
    """
    catalog = Catalog("army-painter", BRANDS_DIR)
    prior_additions = previous_addition_codes("army-painter")
    out = BrandHarvest(catalog)
    for o in paint_rows("mfr-armypainter", out):
        sku = str(o.get("sku") or "")
        prefix, paint_name = tap_split(o["name"])
        if TAP_SINGLE_SKU.fullmatch(sku) is None:
            out.refuse(o, "mfr-armypainter", "shop bundle: several products at one price, with no barcode of its own"
                       if sku.startswith("BNDL") else "not a single pot of paint")
            continue
        set_hint = TAP_SET_BY_PREFIX.get(prefix or "") or TAP_SET_BY_SKU.get(sku)
        # Code-match against ARCTURUS-shaped codes only (store SKUs carry a P/S packaging
        # suffix the base set doesn't). A VERBATIM store-SKU hit is deliberately not trusted:
        # the retired live-Shopify flow planted name-matched store SKUs into the archive
        # (including cross-set false attributions), so a verbatim match can be an echo of a
        # historical mistake, not a join. Name-matching only under a recognized range prefix,
        # in-set only.
        key = catalog.match_code(sku.rstrip("PS"))
        if key is None and set_hint is not None:
            key = catalog.match_name(paint_name, set_hint)
        evidence = {"ean": o.get("ean"), "imageUrl": o.get("imageUrl"), **stated_contents(o),
                    "sourceUrl": o.get("url"), "source": "mfr-armypainter",
                    **stated_kind(o, "mfr-armypainter")}
        if key is not None and sku not in prior_additions:
            out.add_enrich(key, sku=sku, **evidence,
                           **pinned_price(catalog, key, sku, o, "mfr-armypainter"))
        elif set_hint is not None:
            out.additions.append(
                {"name": paint_name, "set": set_hint, "productCode": sku, **evidence,
                 **observed_price(o, "mfr-armypainter")})
        else:
            out.refuse(o, "mfr-armypainter", "no range the catalog knows")

    maker_list = read_maker_list("army-painter")
    common = {"sourceUrl": next((x["url"] for x in maker_list.get("lists") or []), None), "source": "mfr-armypainter"}
    named = {(p["details"]["set"], p["name"].lower()): p.get("id") for p in catalog.paints}
    on_sale = set(out.enrich)
    for status, word in (("discontinued", "withdrawn"), ("suspected-discontinued", "absent")):
        for old, new in (maker_list.get(word) or {}).items():
            for paint in catalog.paints:
                # The gloss varnish is the one pot of the first Warpaints the shop still sells.
                if paint["details"]["set"] != old or catalog.key_of(paint) in on_sale:
                    continue
                out.add_enrich(catalog.key_of(paint), sku=paint.get("productCode"), status=status,
                               supersededBy=named.get((new, paint["name"].lower())), **common)
    for code, eans in tap_warpaint_barcodes(out).items():
        for paint in catalog.paints_for_code(code):
            out.state_barcodes(paint, eans)
    return out


def monument_paint(observation: dict) -> dict | None:
    """The new paint a row of Monument's shop is, or None for a dropper the catalog should know."""
    title, sku = str(observation["name"]), str(observation.get("sku") or "")
    kind = (observation.get("hints") or {}).get("productType")
    if kind == "Primers":
        return {"name": MONUMENT_PRIME.sub("PRIME ", title), "set": "Monument Pro Acrylic Primer"}
    if kind == "Paint Mediums":
        return {"name": MONUMENT_NAME.sub("", title) if "1-Step" not in title else "1-Step Special Sauce Medium",
                "set": "Pro Acryl Mediums"}
    if kind == "Spray Paints":
        return {"name": MONUMENT_SPRAY.sub("", title), "set": "Pro Acryl Spray"}
    paint = title.split(" - ", 1)[-1].strip()
    if sku.startswith("MPA-5") or "1-step" in title.lower():
        return {"name": paint, "set": "Pro Acryl 1-Step"}
    for prefix, range_ in (("AMP-", "AMP Colors"), ("MPA-S", "Monument Pro Signature Series"),
                           ("MEA-", "Pro Acryl Expert Acrylics"), ("MWP-", "Pro Acryl Weathering Pigments")):
        if sku.startswith(prefix):
            return {"name": paint, "set": range_}
    return None


# What a range comes in where it is not the dropper of the rest.
MONUMENT_CONTAINERS = {"Pro Acryl Spray": "spray", "Pro Acryl Expert Acrylics": "tube", "Pro Acryl Weathering Pigments": "bottle"}


def bridge_monument() -> BrandHarvest:
    """monumenthobbies.com, Monument's own shop, joined by code first and by name second.

    Its ranges share colour names: the 1-Step `Blue` (MPA-500) and the dropper `Blue` (MPA-005). So a
    code match owns the identity it hits, and a name match may only take one no code claims. The
    claim stands also where the row goes to `additions` (previous_addition_codes): a coded paint is
    that paint wherever its evidence is filed. The archive writes an airbrush primer's code `002P`
    where the shop writes `MPAP-002`.
    """
    catalog = Catalog("monument-pro-acryl", BRANDS_DIR)
    prior_additions = previous_addition_codes("monument-pro-acryl")
    out = BrandHarvest(catalog)
    rows = paint_rows("mfr-monument", out)

    def code_key(observation: dict) -> str | None:
        sku = str(observation.get("sku") or "")
        if sku.startswith("MPAP-"):
            return catalog.match_code(sku.removeprefix("MPAP-") + "P")
        code = sku.removeprefix("MPA-")
        return catalog.match_code(code) or catalog.match_code(code.zfill(3))

    claimed_by_code = {key for key in map(code_key, rows) if key is not None}

    for o in rows:
        sku = str(o.get("sku") or "")
        paint = monument_paint(o)
        evidence = {"ean": o.get("ean"), "imageUrl": o.get("imageUrl"),
                    **stated_contents(o, MONUMENT_CONTAINERS.get((paint or {}).get("set", ""))),
                    "sourceUrl": o.get("url"), "source": "mfr-monument", **stated_kind(o, "mfr-monument")}
        key = code_key(o)
        if key is None and (o.get("hints") or {}).get("productType") == "Paint Singles":
            named = catalog.match_name(MONUMENT_NAME.sub("", o["name"]).strip())
            key = None if named in claimed_by_code else named
        if key is not None and sku not in prior_additions:
            # The number on the bottle is the archive's code, so the shop's own goes beside it.
            if sku:
                evidence["itemNumber"] = sku
            out.add_enrich(key, sku=sku, **evidence, **pinned_price(catalog, key, sku, o, "mfr-monument"))
        elif paint is not None:
            out.additions.append({**paint, "productCode": sku, **evidence, **observed_price(o, "mfr-monument")})
        else:
            out.refuse(o, "mfr-monument", "single outside promoted ranges (renamed?)")
    return out


# Draconic Tonic's sku in the shop is its barcode with the front cut off. The code is TDK01 (TDK02 for a
# metallic) and the last four digits of the barcode, on 363 of its 364 others (2026-12-23).
TURBO_DORK_SKUS = {"5085781246_1": "TDK011246_1"}


def bridge_turbodork() -> BrandHarvest:
    """turbodork.com, Turbo Dork's own shop. It sells its paints to people and, as `Retail` rows, to
    shops by the case; a case carries its bottle's barcode and names no paint of its own."""
    catalog = Catalog("turbo-dork", BRANDS_DIR)
    prior_additions = previous_addition_codes("turbo-dork")
    out = BrandHarvest(catalog)
    for o in paint_rows("mfr-turbodork", out):
        sku = str(o.get("sku") or "")
        sku = TURBO_DORK_SKUS.get(sku, sku)
        kind = (o.get("hints") or {}).get("productType")
        if kind in ("Retail", "Bundle", "Accessories"):
            out.refuse(o, "mfr-turbodork", "a case, rack or display sold to shops" if kind == "Retail" else "a bundle or a tool, no paint")
            continue
        # The one product in two sizes, "Turbo Dork Thinning Medium - 22ml" and "- 120ml".
        name = re.sub(r"\s+-\s+(\d+)\s?ml$", r" \1 ml", o["name"].removeprefix("Turbo Dork "))
        key = catalog.match_name(name)
        evidence = {"ean": o.get("ean"), "imageUrl": o.get("imageUrl"), **stated_contents(o),
                    "sourceUrl": o.get("url"), "source": "mfr-turbodork", **stated_kind(o, "mfr-turbodork")}
        if key is not None and sku not in prior_additions:
            out.add_enrich(key, sku=sku, **evidence, **pinned_price(catalog, key, sku, o, "mfr-turbodork"))
        else:
            out.additions.append(
                {"name": name, "set": "Turbo Dork", "productCode": sku or None, **evidence,
                 **observed_price(o, "mfr-turbodork")})
    return out


# scale75.com collection handle -> the archive's name for the range. Handles absent here
# (drop-paint, flow/floww, scalecolor-games, prism sets) are ranges the catalog does not know
# yet -> candidates for a later promotion.
SCALE75_SET_BY_COLLECTION = {
    "scalecolor-individual": "Scale Color Range",
    "artist-individuales": "Artist Range",
    "warfront-individuales": "Warfront Range",
    "fantasy-games-individuales": "Fantasy & Games Range",
    "instant-individuales": "Instant Colors Range",
    "metal-n-alchemy-individuales": "Metal N Alchemy Range",
    "inktensity-individuales": "Inktensity Range",
    "fx-fluor-individuales": "FX Range",
}


# Post-Arcturus scale75 ranges, owner-approved promotion 2026-07-24. floww-oleos (oil sets +
# a case) and the prism handles (sets) are deliberately absent -- sets never promote.
SCALE75_NEW_SET_BY_COLLECTION = {
    "drop-paint-individuales": "Drop & Paint",
    "flow-individuales": "Scalecolor Floww",
    "scalecolor-games-individuales": "Scalecolor Games",
}


def bridge_scale75() -> BrandHarvest:
    """CATALOG role since 2026-07-24 (owner-approved): Arcturus scale75 has no product codes,
    so joins are name-based with collection membership as the set hint (the store publishes no
    other range signal). Matched singles get image enrichment (no EANs exist -- variant
    barcodes unpopulated store-wide); unmatched singles in KNOWN sets and the three
    post-Arcturus ranges join as additions with the store SKU as the code.

    THE ONE CONTESTED KEY THIS BRIDGE USED TO CARRY IS GONE (2026-08-14, PR #138), and the way it
    went is worth keeping, because the deferral recorded here for a week rested on a false premise.
    SART-60 and SW-40 are both titled "TITANIUM GREY". The catalog spelled the Warfront one
    `Titanium Gray`, so the in-set match on the line below missed it, SW-40 fell through to the
    BRAND-WIDE `match_name` fallback, and landed on the only `titaniumgrey` in the brand -- the
    ARTIST RANGE record. Two store products claiming one identity is `add_enrich`'s MODE B, so
    `Catalog.owner` returned None for both skus and neither could claim it.

    This docstring used to defer settling it on the grounds that SW-40 would then "fall to the
    addition branch and MINT `Titanium Grey|Warfront Range` ... i.e. assert a new paint on the
    strength of one store collection tag". THAT WAS WRONG: Warfront already HELD the record, under
    the American spelling. The fix was one `name:` override (`Gray` -> `Grey`) plus its alias in
    data/paints/overrides.yaml, which states the evidence. Both skus then match IN-SET, the two
    claims land on two different keys, and there is nothing left to contest -- no mint, no
    promotion, no bridge change. enrich 294 -> 296, candidates 9 -> 7, contested 1 -> 0.

    THE LESSON, since the shape recurs: a Mode B contest can be a NAME-QUALITY defect wearing a
    routing defect's clothes. Before treating one as unsettleable, check whether the loser's real
    home already exists in the catalog under a spelling the join cannot see. `Catalog.match_name`
    normalizes to lowercase alphanumerics only (`norm`), so gray/grey, a doubled letter and a word
    swap all read as different paints -- and the brand-wide fallback then quietly delivers the row
    to whichever record DID normalize alike, which is the worst available outcome.

    AND THE DAMAGE IT LEFT, now repaired: the Artist Range record carried `.../4254.jpg` and
    priceEur 2.25 -- the WARFRONT bottle's photo and price -- because SW-40 arrives first and won
    the old first-wins merge before this refusal existed. Withholding the entry stopped the wrong
    value being re-asserted but could never take it back out, since `ApplyEnrichment` only
    blank-fills. Clearing the contest is what fixed it: SART-60's entry now
    supplies a NON-BLANK fresh imageUrl and price, and `PaintRecordAdapter.Merge` prefers fresh
    over stored for both (:46-53), so the record moved to its own `.../6139.jpg` and EUR 3.72.
    That leaves monument's Blue, Orange and Shadow Flesh on the archive-pass list, not this one."""
    catalog = Catalog("scale75", BRANDS_DIR)
    prior_additions = previous_addition_codes("scale75")
    out = BrandHarvest(catalog)
    for o in paint_rows("mfr-scale75", out):
        collections = (o.get("hints") or {}).get("collections") or []
        sku = str(o.get("sku") or "")
        common = {"imageUrl": o.get("imageUrl"), "sourceUrl": o.get("url"), "source": "mfr-scale75"}
        known_set = next(
            (SCALE75_SET_BY_COLLECTION[c] for c in collections if c in SCALE75_SET_BY_COLLECTION),
            None,
        )
        new_set = next(
            (SCALE75_NEW_SET_BY_COLLECTION[c] for c in collections if c in SCALE75_NEW_SET_BY_COLLECTION),
            None,
        )
        price = observed_price(o, "mfr-scale75")
        if known_set is not None:
            key = catalog.match_name(o["name"], known_set) or catalog.match_name(o["name"])
            if key is not None and sku not in prior_additions:
                out.add_enrich(key, sku=sku, **common,
                               **pinned_price(catalog, key, sku, o, "mfr-scale75"))
                continue
            out.additions.append(
                {"name": ak_prettify(o["name"]), "set": known_set,
                 "productCode": sku or None, **common, **price}
            )
        elif new_set is not None:
            out.additions.append(
                {"name": ak_prettify(o["name"]), "set": new_set,
                 "productCode": sku or None, **common, **price}
            )
        else:
            out.candidates.append(
                {"name": o["name"], "sku": sku or None, "url": o.get("url"),
                 "source": "mfr-scale75",
                 "reason": "sets/unmapped collections: " + ",".join(collections[:4])}
            )
    return out


# greenstuffworld.com category slug -> catalog set. First four use the Arcturus spellings;
# the rest are post-Arcturus ranges (owner-approved promotion 2026-07-24). The store's
# acrylic-inks category spans three Arcturus ink sets -- unmatched inks join the store's own
# umbrella naming rather than guessing a subset.
GSW_SET_BY_CATEGORY = {
    "acrylic-paints": "Acrylic Colors",
    "dipping-inks": "Dipping Inks",
    "metallic-acrylic-paints": "Metallic Colors",
    "chameleon-acrylic-paints": "Chameleon Colorshift Metallic",
    "acrylic-inks": "Acrylic Inks",
    "fluorescent-acrylic-paints": "Fluorescent",
    "dry-brush-paints": "Dry Brush",
    "flexible-paints": "Flexible",
    "liquid-pigments": "Liquid Pigments",
    "chrome-paints": "Chrome",
    "effect-paints": "Effects",
    "varnishes": "Varnish",
    "acrylic-primers": "Primer",
    "colour-primers-spray": "Spray Primer",
    "colorshift-chameleon-spray": "Chameleon Spray",
    "chrome-spray-paint": "Chrome Spray",
    "blackest-black-paint": "Blackest Black",
}

# Archive sets a store category may legitimately JOIN, where that is more than the one set it
# MINTS into. `suffix_match` filters its candidates through this; every slug not named here
# admits its GSW_SET_BY_CATEGORY value alone.
#
# KEYED BY SLUG, NOT BY SET NAME, and that is not cosmetic: the umbrella is a property of
# greenstuffworld.com's `acrylic-inks` category spanning four archive sets, not of the string
# "Acrylic Inks". Slug-keying also stays correct on the day two slugs map to one set.
#
# WHY EXACTLY THESE FOUR AND NOTHING ELSE, measured 2026-08-06 over the 408 rows `paint_rows`
# yields for mfr-greenstuffworld. 42 rows join a set their own category does not map to, and they
# are not one phenomenon:
#   28 are this umbrella -- 12 Intensity Ink, 8 Wash Ink, 8 Candy Ink Metallic -- real Arcturus
#      ink sets the store files under one category. Dropping them from this map re-mints all 28 as
#      `Acrylic Inks` additions ("Wash Ink Aether Blue|Acrylic Inks"), duplicating 28 archive
#      records. Measured: a strict per-slug filter with NO umbrella costs 31 enrich entries.
#   11 are the three crowded `Fluor Metallic` keys (White x3, Orange x4, Yellow x4 claimants),
#      already refused as contested and filed as candidates. Those are what the filter homes.
#    3 are `Fluor Paint YELLOW-ORANGE` (1702), `Fluor Paint VIOLET` (1706) and `Chrome Paint`
#      (2454), each enriching an archive record that is genuinely the same pot under an
#      Arcturus-era set name (`Fluor Metallic`, `Metallic Colors`). Admitting those two set names
#      here WOULD preserve those three enrichments -- and is a trap, measured: it also un-crowds
#      the three contests, so 1701/1703/1760 then enrich `Yellow|Fluor Metallic` and friends, the
#      very records holding a Transparent Acrylic Ink's barcode, and `PaintRecordAdapter.Merge`
#      would promote the fluor barcode to primary and demote the ink's into `additionalEans` --
#      three archival lies, on records from a range the pot was never part of. So those three are
#      answered in data/paints/overrides.yaml by `retract:` plus a `hex:` override each -- NOT by
#      `aliases:`, which cannot fire for them. All three records come from Arcturus, which the
#      workflow re-clones every run, so `fresh` re-supplies each key, `consumed` is seeded with it
#      and CatalogReconciler.cs:84 refuses the alias. That constraint has been invisible until now
#      because every existing alias in overrides.yaml renames a HARVEST-minted record, which
#      Arcturus never supplies -- worth knowing before reaching for `aliases:` again.
#
# ONE DECISION LEFT OPEN, AND IT EXPIRES AT THE NEXT TOOL RUN. Five of the ink additions this
# unblocks inherit the store's own punctuation through `gsw_clean_name`:
# `Acrylic Ink Opaque- Osl White` (no space after the dash, and `OSL` title-cased to `Osl`) will
# sit beside `Acrylic Ink Opaque - Yellow`. `_GSW_PREFIX`'s `^[-–]` branch is ^-anchored and
# cannot reach a mid-title dash, and its `fluor(escent)? (acrylic )?paint` alternative does not
# cover "Fluor Acrylic Ink". This is NOT a decision with a deadline, as an earlier draft of this
# comment claimed: both spellings are ALREADY committed archive identities, minted by earlier
# harvest runs -- `Acrylic Ink Opaque- Black` (4286), `- Light Brown` (4291) and `- Turquoise`
# (4287) carry the missing space, while `Acrylic Ink Opaque - Blue`/`- Brown`/`- Green`/`- Red`/
# `- Siena` carry it. The ratchet re-emits all of them in this very file. So the inconsistency
# predates these five, tidying it is a `gsw_clean_name` change affecting every one of the 175
# additions (an unaliased rename that mints and strands, per
# test_paint_harvest_gsw_names.py::TestNoRenameStrandsAnArchiveRecord), and nothing about it gets
# easier or harder by running the tool. Left as generated, consistent with its own neighbours.
GSW_UMBRELLA_SETS = {
    "acrylic-inks": {"Acrylic Inks", "Intensity Ink", "Wash Ink", "Candy Ink Metallic"},
}


class GswRange(NamedTuple):
    """One range the shop's shelves hold, named as its labels name it."""

    shelves: str
    name: str
    volume: int  # the size a title need not state; a jar of another size says so in its name
    container: str | None = None
    titles: str = ""


# The ranges read since 2026-12-23. The shop files the textures on more shelves than the labels have
# ranges, and two of its older shelves hold a newer range beside the old one: those rows are told by title.
GSW_RANGES = (
    GswRange("airbrush-paint", "Airbrush Paints", 17),
    GswRange("fluorescent-acrylic-paints", "Airbrush Fluor", 17, titles=r"fluorescent airbrush paint\b"),
    GswRange("opaque-colors", "Opaque Colors", 17),
    GswRange("effect-paints", "Slime Effects", 10, "jar", titles=r".* 10 ?ml$"),
    GswRange("electrically-conductive-paint", "Effects", 15),
    GswRange("panel-liner", "Panel Liner", 40, "jar"),
    GswRange("water-soluble-patinas", "Water Soluble Patina", 60),
    GswRange("crackle-paint", "Crackle Paint", 60),
    GswRange("weathering-powder-pigments", "Black Steel Pigments", 30, "jar", titles="pigment black steel$"),
    GswRange("weathering-powder-pigments", "Natural Earth Pigments", 30, "jar"),
    GswRange("fluor-pigment", "Fluor Pigments", 30, "jar"),
    GswRange("glow-in-the-dark-pigment", "Glow Pigments", 30, "jar"),
    GswRange("metallic-pigments", "Pure Metal Pigments", 30, "jar"),
    GswRange("earth-textures|sand-textures|asphalt-textures", "Ground Textures", 30, "jar"),
    GswRange("mud-textures", "Mud Textures", 30, "jar"),
    GswRange("splash-mud-textures", "Splash Mud Textures", 30, "jar"),
    GswRange("rust-textures", "Rust Textures", 30, "jar"),
    GswRange("snow-textures", "Snow Textures", 30, "jar"),
    GswRange("martian-earth-textures", "Martian Textures", 30, "jar"),
    GswRange("flaming-textures|water-gel", "Splash Gel", 30, "jar"),
    GswRange("hobby-paint-spray|protective-varnish-spray", "Spray Varnish", 400, "spray"),
    GswRange("acrylic-medium", "Auxiliary", 17),
    GswRange("pigment-fixer", "Auxiliary", 30, "jar"),
    GswRange("paint-remover", "Auxiliary", 240),
)

# What the older shelves' goods come in, where it is not a dropper bottle.
GSW_CONTAINERS = {"dry-brush-paints": "jar", "colour-primers-spray": "spray", "colorshift-chameleon-spray": "spray",
                  "chrome-spray-paint": "spray"}

# What those titles put around the name on the label.
_GSW_AROUND = re.compile(
    r"^(?:(?:fluorescent )?airbrush paint|opaque colors|water soluble patina|crackle paint|glow in the dark|"
    r"pure metal pigments|pigment(?: fluor)?(?! fixer)|(?:earth|mud|splash mud|rust|snow|sand|ground) textures|"
    r"sand texture paint|textured paint(?: - martian)?|splash gel|spray)\b(?: [-–] | )| panel liner$",
    re.IGNORECASE,
)


def gsw_range(o: dict) -> GswRange | None:
    slug = (o.get("hints") or {}).get("categorySlug") or ""
    return next((r for r in GSW_RANGES if slug in r.shelves.split("|")
                 and re.match(r.titles, o["name"], re.IGNORECASE)), None)


def gsw_label_name(o: dict, line: GswRange) -> str:
    """The name on the label, in title case: "Earth Textures - LIGHT EARTH 250ml" is `Light Earth 250 ml`
    and its 30 ml jar `Light Earth`."""
    size = stated_size(o).get("volumeMl", line.volume)
    name = _GSW_AROUND.sub("", re.sub(r"\s*\b\d+ ?ml$", "", o["name"].strip(), flags=re.IGNORECASE))
    name = re.sub(r"^water effect gel [-–] ", "Water Effect ", name, flags=re.IGNORECASE)
    name = re.sub(r"[^\W\d_]+", lambda w: w[0].capitalize(), name)
    return name if size == line.volume else f"{name} {size} ml"


def gsw_allowed_sets(slug: str) -> set[str] | None:
    """Archive sets `slug` may join, or None when the slug maps to no set at all.

    None means "no hint" and restores the unhinted brand-wide-unique rule, matching
    `Catalog.match_name`'s own None branch. Inert today -- 0 of the 408 joining rows sit in an
    unmapped category (an unmapped row cannot become an addition either, it goes to candidates)
    -- but it is the correct reading of "the store told us nothing", not a silent refusal.
    """
    set_name = GSW_SET_BY_CATEGORY.get(slug)
    if set_name is None:
        return None
    return GSW_UMBRELLA_SETS.get(slug) or {set_name}


# Leading marketing descriptors on store titles ("Acrylic Color WONKA VIOLET", "Dipping ink
# 60 ml - Papyrus DIP"). Stripped iteratively; a trailing ALL-CAPS run is title-cased.
#
# TWO things this regex must NOT do, both measured against the 477 committed greenstuffworld
# observations on 2026-08-05:
#
# 1. IT MUST NOT ERASE THE VOLUME. Until today `\d+ ?ml` sat in the alternation below as a peer
#    of the marketing words and was thrown away, which collapsed the store's 17 ml and 60 ml
#    dipping inks -- different skus, different gtin13s, 3.7375 vs 2.125 EUR -- onto one name:
#    32 (set, cleanedName) collisions that do not exist on the raw titles (0). The volume is
#    now CAPTURED and re-emitted as a suffix, which takes that to 0. Naming a pot after its
#    volume is not a convention invented here: 86 GSW archive records ALREADY end in one
#    ("Alpha Turquoise 30 ml", "Antique Gold 17ml") purely because the store writes it last in
#    those titles, where this ^-anchored regex could never reach it. Keeping it in one position
#    and erasing it in the other was the actual defect.
#    Deleting the alternative outright is NOT the fix, and that was measured too: `[-–]` is
#    ^-anchored, so the volume is precisely what unblocks it. Drop it and the loop stalls with
#    the dash unreached -- 69 dipping-ink names become "60 ml - Grey Mist Dip".
#
# 2. IT MUST NOT EAT A PREFIX OUT OF THE MIDDLE OF A WORD. The word alternatives carry no
#    trailing \b before today, so `metallic paint` matched 14 characters of "Metallic Paints
#    Set - Colours" and the `\s*` then matched ZERO (the next character is "s"), yielding
#    "s Set - Colours" -- skus 9910/9911/9912, whose mangled names are still in the archive.
#    Those three are boxed sets `paint_rows` now routes to candidates, so this boundary repairs
#    nothing on disk today (3 of 477 cleaned names change, 474 byte-identical, 0 of them
#    reaching `additions`); it is prevention against the next plural the store ships.
#    `[-–]` stays OUTSIDE the boundary in its own ^-anchored branch, because a hyphen followed
#    by a space has no word boundary between them -- `(-)\b` would never fire and every
#    "... - Colour" title would stop being stripped at all.
_GSW_PREFIX = re.compile(
    r"^(acrylic (color|colors|white paint|black paint|paint)|dipping ink|metallic paint|"
    r"chameleon( paint)?|fluor(escent)? (acrylic )?paint|dry ?brush( paint)?|flexible paint|"
    r"liquid pigments?|chrome paint|effect paint|varnish|primer|colorshift|maxx darth)\b\s*"
    r"|^[-–]\s*",
    re.IGNORECASE,
)
# "Dipping ink 60 ml - PAPYRUS DIP": the bottle, then the ink.
_GSW_DIP = re.compile(r"dipping ink (?P<ml>\d+) ?ml\s*[-–]\s*(?P<name>.+)$", re.IGNORECASE)
# Peeled by the same loop, but REMEMBERED rather than discarded -- see (1) above. Re-emitted in
# one canonical spelling ("60 ml"), so a store retitle from "60ml" to "60 ml" is not a rename --
# but ONLY for a volume in the LEADING position, which is all this `^`-anchored regex can reach.
# A title carrying its volume at the END passes through with the store's own spelling, and the
# brand already holds both forms side by side: measured 2026-08-06 over the 161 committed GSW
# additions, 89 names end in a volume -- 62 in the no-space store spelling ("Satin Varnish 17ml",
# "Chrome Spray Paint 400ml") and 27 with a space, of which only these 3 dipping inks come from
# the capture below. So a TRAILING "17ml" -> "17 ml" respacing is still an unaliased rename that
# would mint and strand. That predates this rule (the `^` anchor always had it) and is not fixed
# here; it is written down so the sentence above is not read as a general guarantee.
_GSW_VOLUME = re.compile(r"^(\d+) ?ml\b\s*", re.IGNORECASE)


def gsw_clean_name(raw: str) -> str:
    name = raw.strip()
    volume: str | None = None
    while True:
        matched = _GSW_VOLUME.match(name)
        if matched:
            volume = matched.group(1)
            name = name[matched.end():].strip()
            continue
        stripped = _GSW_PREFIX.sub("", name, count=1).strip()
        if stripped == name or not stripped:
            break
        name = stripped
    # Title-case fully-uppercase words (WONKA VIOLET -> Wonka Violet), leave mixed-case alone.
    words = [w.capitalize() if w.isupper() and len(w) > 2 else w for w in name.split()]
    cleaned = " ".join(words)
    # .strip() covers a title that is nothing BUT a volume ("Dipping ink 60 ml"), which today
    # also cleans to "60 ml" -- the volume capture must not turn that into " 60 ml".
    return f"{cleaned} {volume} ml".strip() if volume else cleaned


def bridge_gsw() -> BrandHarvest:
    """CATALOG role since 2026-07-24 (owner-approved). greenstuffworld.com titles wrap the
    paint name in marketing prefixes ("Acrylic Color WONKA VIOLET") while the base data keeps
    bare names -- so the join is LONGEST-UNIQUE-SUFFIX on normalized names (>=5 chars, longest
    catalog name that the store title ends with, unique at that length, AND in a set the row's
    own store category is allowed to reach -- see GSW_UMBRELLA_SETS). Enrichment carries
    the store's REAL gtin13 EANs (100% fill) + images; unmatched paints in mapped categories
    join as additions (cleaned name, mpn as productCode, EAN at birth)."""
    catalog = Catalog("green-stuff-world", BRANDS_DIR)
    # A title the shop rewords does not rename a published paint: `Fluor Paint LIME` became
    # `Fluor Paint LIME Green` in 2026, and the new name beside the old one was one bottle twice.
    prior_additions = {str(a["productCode"]): a["name"]
                       for a in previous_additions("green-stuff-world") if a.get("productCode")}
    out = BrandHarvest(catalog)
    # normed catalog name -> keys, for suffix lookup
    by_norm: dict[str, list[str]] = catalog.by_name
    norms = sorted(by_norm, key=len, reverse=True)

    def suffix_match(store_name: str, allowed: set[str] | None = None) -> str | None:
        """The one paint the title ends with, in a set its category may reach. A name found only in
        another set is refused, because a colour name alone (`Fluor Paint WHITE`) names several ranges."""
        n = norm(store_name)
        for cand in norms:
            if len(cand) < 5:
                break  # sorted by length desc; everything after is shorter
            if n == cand or n.endswith(cand):
                keys = by_norm[cand]
                if allowed is not None:
                    # `rsplit`, not `endswith(f"|{set}")`: equivalent only while no paint name
                    # contains a pipe, and this is the spelling that stays true if one ever does.
                    keys = [k for k in keys if k.rsplit("|", 1)[1] in allowed]
                if len(keys) == 1:
                    return keys[0]
                return None  # ambiguous (or out of set) at the longest match -- refuse
        return None

    def match(o: dict) -> str | None:
        """The paint a row sells: the one that carries its code, or else the one its title names. A
        dipping ink comes in two bottles with a code and a barcode each, and its title states which:
        the record is the one of that size, whose name may say it too."""
        coded = catalog.paints_for_code(str(o.get("sku") or ""))
        if len(coded) == 1:
            return catalog.key_of(coded[0])
        if gsw_range(o):
            return None  # a colour name says nothing here: WARCRY GREEN is an acrylic and an airbrush paint
        ink = _GSW_DIP.match(o["name"])
        if ink:
            volume, name = int(ink["ml"]), ink["name"]
            keys = [catalog.key_of(p) for p in catalog.paints
                    if p["details"]["set"] == "Dipping Inks"
                    and (norm(p["name"]) == norm(f"{name} {volume} ml")
                         or norm(p["name"]) == norm(name) and p["details"].get("volumeMl") == volume)]
            return keys[0] if len(keys) == 1 else None
        return suffix_match(o["name"], gsw_allowed_sets((o.get("hints") or {}).get("categorySlug") or ""))

    rows = paint_rows("mfr-greenstuffworld", out)
    # Who claims what is counted before anything is filed: two products that reach one paint are both
    # refused, because the first would otherwise put its barcode on the other's bottle.
    claims: dict[str, set[str]] = {}
    for o in rows:
        key = match(o)
        if key is not None and str(o.get("sku") or "") not in prior_additions:
            claims.setdefault(key, set()).add(str(o.get("sku") or ""))
    contested = {key: skus for key, skus in claims.items() if len(skus) > 1}

    for o in rows:
        slug = (o.get("hints") or {}).get("categorySlug") or ""
        sku = str(o.get("sku") or "")
        line = gsw_range(o)
        common = {"ean": o.get("ean"), "imageUrl": o.get("imageUrl"),
                  **stated_contents(o, line.container if line else GSW_CONTAINERS.get(slug), volume=line and line.volume),
                  "sourceUrl": o.get("url"), "source": "mfr-greenstuffworld"}
        key = match(o)
        if key is not None and sku not in prior_additions:
            if key in contested:
                # Reported here, because a row that merely failed to match would become an addition.
                out.candidates.append(
                    {"name": o["name"], "sku": sku or None, "url": o.get("url"),
                     "source": "mfr-greenstuffworld",
                     "reason": f"contested identity ({key}) -- {len(contested[key])} store "
                               f"products claim it: {', '.join(sorted(contested[key]))}"}
                )
                continue
            out.add_enrich(key, sku=sku, **common,
                           **pinned_price(catalog, key, sku, o, "mfr-greenstuffworld"))
            continue
        set_name = line.name if line else GSW_SET_BY_CATEGORY.get(slug)
        if set_name is not None:
            name = gsw_label_name(o, line) if line else gsw_clean_name(o["name"])
            out.additions.append(
                {"name": prior_additions.get(sku, name), "set": set_name,
                 "productCode": sku or None, **common,
                 **observed_price(o, "mfr-greenstuffworld")}
            )
        else:
            out.candidates.append(
                {"name": o["name"], "sku": sku or None, "url": o.get("url"),
                 "source": "mfr-greenstuffworld",
                 "reason": f"unmapped category ({slug})"}
            )
    return out


# reapermini.com line label -> Arcturus set spelling (they match the site's own page names).
REAPER_SET_BY_LINE = {
    "Master Series Paints Core Colors": "Master Series Paints Core Colors",
    "Master Series Paints Bones": "Master Series Paints Bones",
    "Master Series Paints Pathfinder Colors": "Master Series Paints Pathfinder",
    # NO LINE PAGE ANYWHERE ON reapermini.com, and that is the point. Reaper's High Density range
    # is named only inside set contents now (`associatedProducts.category`), which is why 29815
    # "HD Dragon Blue" resolved to nothing for so long -- see strategies/reaper.py::
    # _set_only_paints. Without this row the observation would land in `candidates` as an "unmapped
    # line" and stay unpublished, which is the same silence in a different file.
    #
    # The set NAME matches the site's own label rather than the shorter "Master Series Paints
    # High Density Colors" the boxes print: `set` is half the paint identity key, and every other
    # entry here takes the site's wording too (only Pathfinder is shortened, and only because the
    # Arcturus base already spells it that way and the archive must agree with itself).
    "Master Series Paints High Density": "Master Series Paints High Density",
}


def bridge_reaper() -> BrandHarvest:
    """CATALOG role (owner-activated + promotion 2026-07-24). Site skus are zero-padded
    ("09412") while the Arcturus base stores bare digits ('9412') -- codes normalize by
    stripping leading zeros, and additions adopt the base convention. Singles only; the
    set-kind observations (triads/sets/LTPK, hints.category paint-set) carry contentSkus as
    committed set-membership evidence but never promote. No EANs exist in the site data.

    The set filter is also what keeps SET prices out: 114 of the 576 observations are
    paint-set kind and all 114 quote a priceUsd (a $47.99 Learn To Paint Kit, a $659.99 full
    range). A set's price is not a paint's price, and `paint_rows` now removes all 115 before
    this loop sees them, so no ordering inside this bridge can expose one. `observed_price`
    asks the same predicate as a second line -- but only for a source that DECLARES one, so it
    is not the backstop an earlier version of this docstring implied it was for every source."""
    catalog = Catalog("reaper", BRANDS_DIR)
    prior_additions = previous_addition_codes("reaper")
    out = BrandHarvest(catalog)
    for o in paint_rows("mfr-reaper", out):
        hints = o.get("hints") or {}
        # ONE gate for both routes out, and it now lives in `paint_rows` above. The old
        # `hints.get("category") != "paint"` continue is subsumed by the descriptor's
        # `hintEquals: {category: paint-set}` clause, so all 114 category-marked sets leave in the
        # reader -- and the 1 the category misses (09985 "Sophie's Mystery Paint Set", which
        # reapermini.com labels category=paint) leaves on the title clause. 115 rows, measured
        # 2026-08-05. Reading through the gate is also what keeps it before the enrich/ratchet
        # branch, so a gated row can never oscillate back in (see bridge_gsw).
        if hints.get("category") != "paint":
            # The site has two kinds today, paints and the boxed sets `paint_rows` removed. A third
            # must not be mistaken for a paint.
            out.refuse(o, "mfr-reaper", f"not a paint ({hints.get('category')})")
            continue
        code = str(o.get("sku") or "").lstrip("0")
        line = str(hints.get("line") or "")
        set_name = REAPER_SET_BY_LINE.get(line)
        common = {"imageUrl": o.get("imageUrl"), "sourceUrl": o.get("url"), "source": "mfr-reaper"}
        # A paint that was renamed kept its number, so the number names the old paint and the new one.
        key = next((catalog.key_of(p) for p in catalog.paints_for_code(code) if p["name"] == o["name"]), catalog.match_code(code))
        if key is not None and code not in prior_additions:
            out.add_enrich(key, sku=code, **common,
                           **pinned_price(catalog, key, code, o, "mfr-reaper"), **stated_kind(o, "mfr-reaper"))
        elif set_name is not None:
            out.additions.append(
                {"name": o["name"], "set": set_name, "productCode": code or None, **common,
                 **observed_price(o, "mfr-reaper"), **stated_kind(o, "mfr-reaper")}
            )
        else:
            out.candidates.append(
                {"name": o["name"], "sku": code or None, "url": o.get("url"),
                 "source": "mfr-reaper", "reason": f"unmapped line ({line or 'none'})"}
            )
    return out


# --- Mr Hobby (GSI Creos) ------------------------------------------------------------------
# The manufacturer source is SERIES-level: mr-hobby.com has no per-colour page anywhere, so one
# observation covers a whole range and its `sku` is the range STRING the site prints under
# "Product Number" -- "C1~C189", "H1~110,151,301~340,511~515", "WC01-08,14-18". Expanding that
# is deliberately the bridge's job (see the strategy docstring: evidence stays faithful to the
# site, re-tuning the parse must never require a re-fetch). Separators are whatever the CMS
# typed that day, including the fullwidth/Japanese forms.
MRHOBBY_SEPARATORS = str.maketrans({"～": "~", "、": ",", "・": ",", "/": ","})
MRHOBBY_TOKEN = re.compile(r"^([A-Z]*)(\d+)(?:\s*[~-]\s*([A-Z]*)(\d+))?$", re.IGNORECASE)
# Widest real range is Mr.COLOR C1~C189; the cap only fires if a malformed string parses into a
# nonsense span, which must fail loudly as "unparseable" rather than mint thousands of codes.
MRHOBBY_MAX_SPAN = 400

# Site code prefix -> the Arcturus base's own spelling. The base stores Mr Color and Mr Metal
# Color codes as BARE digits ('74', '218') with the C/MC prefix implied, and spells the spray
# range SP1 where the site prints S1 (both verified against data/paints/brands/mr-hobby.yaml).
#
# An alias is only applied to a code the MANUFACTURER's own ranges confirm (see bridge_mrhobby):
# dropping a prefix is a claim about which range a number belongs to, and a retailer sku alone
# cannot support it. aztoyhobby lists MC124/127/129/131/132 alongside the real MC211~219 metal
# colours; mr-hobby.com publishes only MC211~219, so the stray MC1xx stay verbatim (-> no match
# -> candidate) instead of aliasing onto Mr Color 124/127/131, three unrelated paints.
MRHOBBY_CODE_ALIAS = {"C": "", "MC": "", "S": "SP"}

# GS1 Japan prefix GSI Creos ships every Mr Hobby JAN under. data/catalog/taxonomy/
# manufacturers.yaml deliberately pins NO gs1Prefixes for this brand (nothing was verifiable
# from the manufacturer), so the gate lives here, next to the retailer data it guards: a
# multi-vendor hobby store mis-keying a Tamiya or Gaia barcode onto a Mr Hobby listing is the
# exact failure this catches, and a rejected row is reported as a candidate, never dropped.
MRHOBBY_GS1_PREFIX = "4973028"

# The store's item numbers that are not the code on the label. `NH06` is titled `NF06 ... Cassis Pink`,
# and it files three thinners under a `GNZ` of its own.
MRHOBBY_STORE_SKU = {"NH06": "NF06", "GNZT104": "T104", "GNZT108": "T108", "GNZT117": "T117"}


def mrhobby_expand(raw: str | None) -> list[str] | None:
    """'C1~C189' -> ['C1'...'C189']; 'WC01-08,14-18' -> ['WC01'...'WC08','WC14'...'WC18'].

    The prefix carries across comma groups (the site drops it after the first: 'XAC01,02',
    'SVC01~11,101'), and zero-padding follows the range's own lower bound ('WC01-08' pads to
    two, 'H1~110' does not). None means "not a code string at all" -- the letter-only product
    numbers ('LG', 'GGX') and anything the CMS typed freehand.
    """
    if not raw:
        return None
    codes: list[str] = []
    prefix = ""
    for token in str(raw).translate(MRHOBBY_SEPARATORS).split(","):
        token = token.strip()
        if not token:
            continue
        match = MRHOBBY_TOKEN.match(token)
        if match is None:
            return None
        lo_prefix, lo, hi_prefix, hi = match.groups()
        prefix = (lo_prefix or prefix).upper()
        if hi is None:
            codes.append(f"{prefix}{lo}")
            continue
        if hi_prefix and hi_prefix.upper() != prefix:
            return None  # 'S1~151・SJ01・02'-style mixed spans: refuse rather than guess
        start, end = int(lo), int(hi)
        if end < start or end - start > MRHOBBY_MAX_SPAN:
            return None
        codes.extend(f"{prefix}{n:0{len(lo)}d}" for n in range(start, end + 1))
    return codes or None


def mrhobby_canonical(code: str) -> str:
    """'NGA01' / 'NGA1' -> 'NGA1'. One spelling per code so the site's padding (which varies
    range by range: 'WC01-08' but 'H1~110') never decides whether two codes are the same."""
    match = re.fullmatch(r"([A-Z]*)(\d+)", code.upper())
    return f"{match.group(1)}{int(match.group(2))}" if match else code.upper()


def mrhobby_code_forms(code: str, *, alias_ok: bool = True) -> list[str]:
    """Every spelling of one site code the base might store it under -- zero-stripped,
    zero-padded-to-two and verbatim digits, under the aliased prefix FIRST and the site's own
    prefix second.

    Alias-first is load-bearing, not cosmetic. The Arcturus base duplicates three Mr.COLOR
    singles into its "Mr Color Modulation Set" under their PREFIXED codes -- C38/C39/C40 are
    the same bottles as bare 38/39/40 (Olive Drab 2, Dark Yellow, German Gray). Verbatim-first
    would put the barcode on the set copy; alias-first puts it on the canonical single, which
    is what the site's C<n> means everywhere.
    """
    match = re.fullmatch(r"([A-Z]*)(\d+)", code.upper())
    forms: list[str] = []
    if match is None:
        return [code.upper()]
    prefix, digits = match.groups()
    number = int(digits)
    alias = MRHOBBY_CODE_ALIAS.get(prefix) if alias_ok else None
    prefixes = [prefix] if alias is None else [alias, prefix]
    for candidate_prefix in prefixes:
        for tail in (str(number), f"{number:02d}", digits):
            form = f"{candidate_prefix}{tail}"
            if form and form not in forms:
                forms.append(form)
    return forms


def bridge_mrhobby() -> BrandHarvest:
    """A UNION of three sources, because each holds a part of the paint.

    The maker's COLOUR LIST names a colour and prints its code, its size and its sheen, so it proposes
    the paints the catalog lacks and states the finish of the ones it has. The maker's SITE knows
    which codes exist, as ranges, and has a page for each. Neither prints a barcode: that comes from a
    hobby RETAILER stocking the range, keyed by GSI's own item code. Everything joins on the code, at
    both ends and exactly; no name is ever compared.

    What none of them can place is reported in `candidates`: a range the list does not name (the
    markers, the sets), a store's tool, a barcode that fails its check digit.
    """
    catalog = Catalog("mr-hobby", BRANDS_DIR)
    out = BrandHarvest(catalog)
    maker_list = read_maker_list("mr-hobby")
    list_url = next((x["url"] for x in maker_list.get("lists") or []), None)
    listed = {mrhobby_canonical(code): (code, paint, group)
              for group in maker_list.get("ranges") or [] for code, paint in group["paints"].items()}

    def in_catalog(code: str, *, alias_ok: bool = True) -> str | None:
        return next((f for f in mrhobby_code_forms(code, alias_ok=alias_ok) if f in catalog.by_code), None)

    # What is known of each paint the catalog holds and the list does not name, by catalog code.
    facts: dict[str, dict] = {}
    for finish, codes in (maker_list.get("finishes") or {}).items():
        for code in codes:
            if code in catalog.by_code:
                facts[code] = {"finish": finish, "sku": code, "sourceUrl": list_url, "source": "mr-hobby-colour-list"}

    # Pass 1 -- the maker's site: expand every series range onto the codes the other two know.
    site: dict[str, tuple[str, str | None]] = {}  # canonical code -> (site code, series url)
    for o in paint_rows("mfr-mr-hobby", out):
        codes = mrhobby_expand(o.get("sku"))
        common = {"name": o["name"], "sku": o.get("sku") or None, "url": o.get("url"),
                  "source": "mfr-mr-hobby"}
        if codes is None:
            out.candidates.append({**common, "reason": "product number is not a code range"})
            continue
        absent = []
        for code in codes:
            site.setdefault(mrhobby_canonical(code), (code, o.get("url")))
            if mrhobby_canonical(code) not in listed and in_catalog(code) is None:
                absent.append(code)
        if not absent:
            out.confirming.add(o.get("url"))
        elif len(absent) == len(codes):
            plural = "" if len(codes) == 1 else "s"
            out.candidates.append(
                {**common,
                 "reason": f"manufacturer range absent from catalog ({len(codes)} code{plural})"}
            )
        else:
            # The series table is a span ("C1~C189"), so a hole may be a number GSI never used.
            out.candidates.append(
                {**common, "reason": f"codes of a known range absent from catalog: {', '.join(absent)}"})
    pages = {f: site_code for canonical, site_code in site.items() if (f := in_catalog(canonical)) is not None}

    # Pass 2 -- the retailers: the barcodes, onto a paint one of the maker's two sources names. A
    # bottle sold in Europe has another barcode than the Japanese one, so a paint has two, and the
    # first store's stays its first.
    barcodes: dict[str, list[str]] = {}
    for item in sorted(read_store_barcodes("mr-hobby"), key=lambda r: r.get("store") != "aztoyhobby"):
        sku = str(item.get("sku") or "")
        if sku.startswith("GUNZE-"):
            sku = sku.removeprefix("GUNZE-").replace("-", "")
        ean = str(item.get("ean") or "")
        store = str(item.get("store") or "store")
        common = {"name": item.get("name"), "sku": sku or None, "url": item.get("url"),
                  "source": store}
        canonical = mrhobby_canonical(MRHOBBY_STORE_SKU.get(sku, sku))
        # Manufacturer-corroborated codes may use the prefix alias; store-only ones may not.
        corroborated = canonical in site
        form = None if canonical in listed else in_catalog(sku, alias_ok=corroborated)
        if form is None and canonical not in listed:
            out.candidates.append(
                {**common,
                 "reason": "manufacturer range not in catalog" if corroborated
                 else "store-only code (marker/tool/finish, or a range the catalog lacks)"}
            )
            continue
        if not ean13_ok(ean) or not ean.startswith(MRHOBBY_GS1_PREFIX):
            out.candidates.append({**common, "reason": f"rejected barcode {ean or '(none)'}"})
            continue
        known = barcodes.setdefault(canonical if form is None else form, [])
        if ean in known:
            continue
        known.append(ean)
        if form is None:
            continue
        if len(known) > 1:
            facts[form]["additionalEans"] = known[1:]
            continue
        site_code, series_url = pages.get(form, (None, None))
        facts.setdefault(form, {}).update(
            ean=ean,
            # Prefer the MANUFACTURER's own spelling and page when its ranges cover this code:
            # the store is the barcode's source, but the site is the authority on the identity.
            sku=site_code or sku,
            sourceUrl=series_url or item.get("url"),
            source=f"mfr-mr-hobby+{store}" if site_code else store,
        )

    for form, fields in facts.items():
        out.add_enrich(catalog.by_code[form], code=form, **fields)

    # Every listed paint, also the ones an earlier run brought into the catalog: they exist nowhere
    # but here. The tool skips one that the base has caught up with.
    for canonical, (code, paint, group) in listed.items():
        addition = {
            "name": paint["name"], "set": group["set"], "productCode": code,
            "ean": next(iter(barcodes.get(canonical, [])), None),
            "additionalEans": barcodes.get(canonical, [])[1:] or None, "volumeMl": group.get("volumeMl"),
            "container": group.get("container"), "finish": paint.get("finish"),
            "soldSeparately": group.get("soldSeparately"),
            "sourceUrl": site[canonical][1] if canonical in site else list_url,
            "source": "mr-hobby-colour-list",
        }
        out.additions.append({k: v for k, v in addition.items() if v is not None})
    return out


# --- Italeri --------------------------------------------------------------------------------

# The legend of the colour list, and how the boxes print it.
ITALERI_SHEENS = {
    "F": ("Flat", {"finish": "Matte"}),
    "SG": ("Semi Gloss", {"finish": "Satin"}),
    "G": ("Gloss", {"finish": "Gloss"}),
    "MF": ("Metal Flat", {"metallic": True}),
    "MG": ("Metal Gloss", {"metallic": True}),
}
# Names the list shortens or misspells, as the boxes print them.
ITALERI_NAMES = {
    "4640AP": "Marrone Mimetico 1",
    "4714AP": "Insignia Red",
    "4721AP": "Insignia Yellow",
    "4812AP": "US Army / Marines Gulf Armor Sand",
    "4842AP": "Olive Drab ANA 613",
    "4846AP": "Dark Earth ANA 617",
    "4853AP": "Grey Green RLM 66",
    "4856AP": "Sky Type S",
    "4860AP": "Sandgelb RAL 1002",
    "5049AP": "Thinner for Brush Colors",
}


def bridge_italeri() -> BrandHarvest:
    """The maker's colour list, a row a paint, and what only its boxed sets print (data/paints/lists)."""
    source = "mfr-italeri-paints"
    out = BrandHarvest(Catalog("italeri", BRANDS_DIR))
    printed = read_maker_list("italeri")
    finishes = {code: finish for finish, codes in (printed.get("finishes") or {}).items() for code in codes}
    listed = [(str(o["sku"]), o) for o in paint_rows("mfr-italeri-paints", out)]
    names = {code: ITALERI_NAMES.get(code) or str(o["name"]).removeprefix("Flat ") for code, o in listed}
    shared = {name for name, times in Counter(names.values()).items() if times > 1}  # a flat and a gloss Black
    for code, o in listed:
        hints = o.get("hints") or {}
        label, kind = ITALERI_SHEENS.get(hints.get("sheen"), ("", {}))
        if code in finishes:
            kind = {"finish": finishes[code]}
        name = names[code]
        out.additions.append({
            "name": f"{label} {name}" if name in shared or name == "Clear Acryl" else name,
            "set": "Acrylic Paint", "productCode": code, "volumeMl": hints["ml"], **kind,
            "sourceUrl": o.get("url"), "source": source, **observed_price(o, source),
        })
    for group in printed.get("ranges") or []:
        for code, paint in group["paints"].items():
            out.additions.append({"name": paint["name"], "set": group["set"], "productCode": code,
                                  "volumeMl": group["volumeMl"], "sourceUrl": group["url"], "source": "italeri-boxes"})
    return out


# --- Tamiya ---------------------------------------------------------------------------------

# The range each of the maker's lists is, by the letters of the colour code. X colours are gloss and
# XF colours flat in all three paints they are sold as, which the archive's names for the 10 ml
# acrylics already said.
TAMIYA_SETS = {
    ("Lacquer Paint", "LP"): "Lacquer Paint",
    ("Acrylic Paint", "X"): "Acrylics Gloss",
    ("Acrylic Paint", "XF"): "Acrylics Flat",
    ("Acrylic Paint Mini", "X"): "Acrylics Mini Gloss",
    ("Acrylic Paint Mini", "XF"): "Acrylics Mini Flat",
    ("Enamel Paint", "X"): "Enamels Gloss",
    ("Enamel Paint", "XF"): "Enamels Flat",
    ("Spray", "TS"): "Tamiya Spray",
    ("Aircraft", "AS"): "Aircraft Spray",
    ("Polycarbonate", "PS"): "Polycarbonate Spray",
    ("Decoration", "D"): "Decoration Color",
    ("Decoration", "X"): "Decoration Color",
}

# The ranges the archive's base lists. A paint of theirs is an addition only where the base lacks it.
TAMIYA_BASE_SETS = frozenset({"Lacquer Paint", "Acrylics Mini Gloss", "Acrylics Mini Flat", "Tamiya Spray", "Aircraft Spray"})


class TamiyaFluid(NamedTuple):
    """A paint sold under its item number, because it has no colour code."""

    name: str
    set: str
    volume: int
    container: str


# What the maker's lists of primers, finishing materials and accents hold beside tools: name and
# range from the list, size from the item's own page, read on 2026-12-23.
TAMIYA_FLUIDS = {
    "87026": TamiyaFluid("Surface primer gray", "Primer Spray", 100, "spray"),
    "87042": TamiyaFluid("Surface primer L gray", "Primer Spray", 180, "spray"),
    "87044": TamiyaFluid("Fine surface primer L white", "Primer Spray", 180, "spray"),
    "87061": TamiyaFluid("Metal primer", "Primer Spray", 100, "spray"),
    "87064": TamiyaFluid("Fine surface primer L light gray", "Primer Spray", 180, "spray"),
    "87146": TamiyaFluid("Fine surface primer L pink", "Primer Spray", 180, "spray"),
    "87152": TamiyaFluid("Primer for nylon & polypropylene", "Primer Spray", 100, "spray"),
    "87160": TamiyaFluid("Fine surface primer L oxide red", "Primer Spray", 180, "spray"),
    "87075": TamiyaFluid("Liquid surface primer", "Primer", 40, "bottle"),
    "87096": TamiyaFluid("Liquid surface primer white", "Primer", 40, "bottle"),
    "87204": TamiyaFluid("Metal primer", "Primer", 40, "bottle"),
    "69951": TamiyaFluid("Primer for mirror paint", "Primer", 23, "bottle"),
    "69950": TamiyaFluid("Mirror paint", "Mirror Paint", 10, "bottle"),
    "87228": TamiyaFluid("Black", "Polycarbonate Brush Paint", 23, "bottle"),
    "87077": TamiyaFluid("Lacquer thinner 250 ml", "Painting & Finishing", 250, "bottle"),
    "87114": TamiyaFluid("Paint retarder (acrylic)", "Painting & Finishing", 40, "bottle"),
    "87151": TamiyaFluid("Gloss coating varnish", "Painting & Finishing", 10, "bottle"),
    "87183": TamiyaFluid("Paint remover", "Painting & Finishing", 250, "bottle"),
    "87194": TamiyaFluid("Lacquer thinner (retarder type) 250 ml", "Painting & Finishing", 250, "bottle"),
    "87198": TamiyaFluid("Paint retarder (lacquer)", "Painting & Finishing", 40, "bottle"),
    "87225": TamiyaFluid("Chipping liquid", "Painting & Finishing", 40, "bottle"),
    "87131": TamiyaFluid("Black", "Panel Line Accent Color", 40, "bottle"),
    "87132": TamiyaFluid("Brown", "Panel Line Accent Color", 40, "bottle"),
    "87133": TamiyaFluid("Gray", "Panel Line Accent Color", 40, "bottle"),
    "87140": TamiyaFluid("Dark brown", "Panel Line Accent Color", 40, "bottle"),
    "87189": TamiyaFluid("Light gray", "Panel Line Accent Color", 40, "bottle"),
    "87199": TamiyaFluid("Dark gray", "Panel Line Accent Color", 40, "bottle"),
    "87201": TamiyaFluid("Pink-brown", "Figure Accent Color", 40, "bottle"),
    "87089": TamiyaFluid("Airbrush cleaner 250 ml", "Painting & Finishing", 250, "bottle"),
    "69944": TamiyaFluid("Dark blue", "Polycarbonate Spray", 100, "spray"),
    "87209": TamiyaFluid("Orange-brown", "Accent Color", 40, "bottle"),
    "87210": TamiyaFluid("Deep brown", "Accent Color", 40, "bottle"),
    # Tamiya's pages of the last five to come out print no size. Its US branch and other shops sell
    # them as the 100 ml the first four state.
    "87108": TamiyaFluid("Soil effect, brown", "Diorama Texture Paint", 100, "bottle"),
    "87109": TamiyaFluid("Soil effect, dark earth", "Diorama Texture Paint", 100, "bottle"),
    "87110": TamiyaFluid("Grit effect, light sand", "Diorama Texture Paint", 100, "bottle"),
    "87111": TamiyaFluid("Grass effect, green", "Diorama Texture Paint", 100, "bottle"),
    "87115": TamiyaFluid("Pavement effect, dark gray", "Diorama Texture Paint", 100, "bottle"),
    "87116": TamiyaFluid("Pavement effect, light gray", "Diorama Texture Paint", 100, "bottle"),
    "87117": TamiyaFluid("Grass effect, khaki", "Diorama Texture Paint", 100, "bottle"),
    "87119": TamiyaFluid("Snow effect, white", "Diorama Texture Paint", 100, "bottle"),
    "87120": TamiyaFluid("Powder snow effect, white", "Diorama Texture Paint", 100, "bottle"),
    "87121": TamiyaFluid("Soil effect, dark earth 250 ml", "Diorama Texture Paint", 250, "bottle"),
    "87122": TamiyaFluid("Grit effect, light sand 250 ml", "Diorama Texture Paint", 250, "bottle"),
}

_TAMIYA_PAGE = "https://www.tamiya.com/english/products/{}/index.html"
# Paints the lists leave out. The maker still has a page for the first three; the dark blue was a
# limited edition whose page is gone, and is read from the shop that sells it.
TAMIYA_UNLISTED = {
    "81030": ("ACRYLIC PAINT MINI X-20A ACRYLIC THINNER (40ml)", "Acrylic Paint Mini", _TAMIYA_PAGE.format("81030")),
    "81040": ("ACRYLIC PAINT MINI X-20A ACRYLIC THINNER (250ml)", "Acrylic Paint Mini", _TAMIYA_PAGE.format("81040")),
    "87089": ("TAMIYA AIRBRUSH CLEANER (250ml)", "Painting & Finishing", _TAMIYA_PAGE.format("87089")),
    "69944": (
        "PS DARK BLUE", "Polycarbonate",
        "https://aztoyhobby.com/products/tamiya-69944-ps-dark-blue-polycarbonate-spray-paint-100ml-tam69944",
    ),
}

_TAMIYA_TITLE = re.compile(
    r"^(?:ACRYLIC (?:PAINT )?(?:MINI )?|DECORATION COLOR )?(?P<code>(?P<line>XF|X|LP|TS|AS|PS|D)-\d+A?) (?P<name>.+?)"
    r"(?: ?\((?P<ml>\d+)ml\))?$"
)
# Words the maker's capitals hide the spelling of.
_TAMIYA_PROPER = {w.lower(): w for w in (
    "IJN", "IJA", "JGSDF", "RAF", "DAK", "NATO", "RLM", "J.N.", "J.A.", "Luftwaffe", "Kure", "Sasebo", "Maizuru", "Yokosuka", "Arsenal",
    "Hawaii")}


def tamiya_title(title: str) -> tuple[str, str, str, int | None] | None:
    """`ACRYLIC MINI XF-75 IJN GRAY (KURE ARSENAL)` as code letters, code, name in the archive's
    capitals (`IJN gray (Kure Arsenal)`) and the size a thinner's title states."""
    m = _TAMIYA_TITLE.match(title)
    if m is None:
        return None
    text = re.sub(r"(?<=\w)\(", " (", m["name"]).replace("GRREY", "GREY")
    text = re.sub(r"\bJ\. ?([AN])\.", r"J.\1.", text)
    text = re.sub(r"(?i)\bsemi gloss\b", "semi-gloss", text)
    name = re.sub(r"[A-Za-z.]+", lambda w: _TAMIYA_PROPER.get(w[0].lower(), w[0].lower()), text)
    return m["line"], m["code"], name[0].upper() + name[1:], int(m["ml"]) if m["ml"] else None


# Tamiya gave all its paints new barcodes in one block, in the order of their item numbers: it runs
# from X-1 (81001) past XF-93 to the primers, so it is younger than the paints of every range. An
# older barcode of the same jar, often one of 8 digits, stays on the shelves beside it.
_TAMIYA_BLOCK = range(495034406830, 495034407700)


def tamiya_barcodes() -> dict[str, list[str]]:
    """The barcodes three shops state for each item number, the newest first and one that repeats the item
    number (Tamiya's jars carry one beside their own) last."""
    found: dict[str, list[str]] = {}
    holder: dict[str, str] = {}
    # The second shop gives TS-67 the barcode of TS-66, which the first shop and a third one have
    # right. So the first shop is read first, and a barcode stays with the paint that had it.
    for row in sorted(read_store_barcodes("tamiya"), key=lambda r: r.get("store") != "aztoyhobby"):
        # The shops' article is `TAM` and the item number, or in a dozen rows the colour code; the
        # first shop's titles always start with the number.
        item = re.search(r"^Tamiya (\d{5})\b", str(row.get("name") or "")) or re.search(r"^(?:TAM-?)?(\d{5})$", str(row.get("sku") or ""))
        ean = str(row.get("ean") or "")
        if item and barcode_ok(ean) and (ean.startswith("4950344") if len(ean) == 13 else ean[:2] in ("45", "49")):
            if holder.setdefault(ean, item[1]) == item[1] and ean not in found.setdefault(item[1], []):
                found[item[1]].append(ean)
    return {
        item: sorted(eans, key=lambda e: (int(e[:-1]) not in _TAMIYA_BLOCK, e[7:12] == item)) for item, eans in found.items()
    }


def bridge_tamiya() -> BrandHarvest:
    """The maker's lists name the paints and draw their colours; three shops hold the barcodes.

    A colour code is shared by the sizes a colour is sold in, so a paint is found by its range and its
    code, and carries the maker's item number beside the code.
    """
    catalog = Catalog("tamiya", BRANDS_DIR)
    out = BrandHarvest(catalog)
    prior = {(a["set"], str(a["productCode"]), str(a["name"]).lower()) for a in previous_additions("tamiya")}
    held = {
        (p["details"]["set"], str(p.get("productCode") or "")): p for p in catalog.paints
        if (p["details"]["set"], str(p.get("productCode") or ""), str(p["name"]).lower()) not in prior
    }
    barcodes = tamiya_barcodes()

    listed = paint_rows("mfr-tamiya", out)
    unlisted = [
        {"sku": item, "name": name, "url": url, "hints": {"line": line},
         "source": "mfr-tamiya" if "tamiya.com" in url else "aztoyhobby"}
        for item, (name, line, url) in TAMIYA_UNLISTED.items() if item not in {str(o["sku"]) for o in listed}
    ]
    for o in [*listed, *unlisted]:
        item, line = str(o["sku"]), (o.get("hints") or {}).get("line")
        facts: dict[str, object] = {"imageUrl": o.get("imageUrl"), "sourceUrl": o.get("url"), "source": o.get("source") or "mfr-tamiya"}
        eans = barcodes.get(item, [])
        facts["ean"] = eans[0] if eans else None
        facts["additionalEans"] = eans[1:] or None
        if (fluid := TAMIYA_FLUIDS.get(item)) is not None:
            set_name, code, name = fluid.set, item, fluid.name
            facts |= {"volumeMl": fluid.volume, "container": fluid.container}
        else:
            title = tamiya_title(str(o["name"]))
            set_name = TAMIYA_SETS.get((line, title[0])) if title else None
            if title is None or set_name is None:
                out.refuse(o, "mfr-tamiya", "a marker, a palette, a stick or a tool, not a paint of a range")
                continue
            _, code, name, ml = title
            facts["itemNumber"] = item
            if name.lower().endswith("thinner"):
                name = {"Thinner": "Acrylic thinner"}.get(name, name)
                # The same thinner in several sizes: the size names it, but in the range's own jar.
                if ml and (set_name, ml) not in {("Enamels Gloss", 10), ("Lacquer Paint", 10), ("Acrylics Gloss", 23)}:
                    name, facts["volumeMl"], facts["container"] = f"{name} {ml} ml", ml, "bottle"
        facts = {k: v for k, v in facts.items() if v is not None}
        paint = held.get((set_name, code))
        if set_name in TAMIYA_BASE_SETS and paint is not None and "volumeMl" not in facts:
            out.add_enrich(catalog.key_of(paint), code=code, sku=code, **facts)
        else:
            out.additions.append({"name": name, "set": set_name, "productCode": code, **facts})
    return out


# --- The Colour Forge -----------------------------------------------------------------------

COLOUR_FORGE_CAN = re.compile(r"^Colour Forge Spray: (?P<series>Signature Series \u2013 )?(?P<name>.+?) \(500ml\)$")
# Mantic resells the range under the maker's own numbers, and still lists the cans the maker has dropped.
COLOUR_FORGE_CAN_AT_MANTIC = re.compile(r"^Colour Forge (?P<series>)(?P<name>.+?) Spray 500ml\b")
# The maker writes "a metallic finish" of these; of every other can "a matt finish" or "a Satin finish".
COLOUR_FORGE_METALLICS = {"Gauntlet Gold", "Siege Armour", "Steelforge Silver"}


def bridge_colourforge() -> BrandHarvest:
    """The maker's shop is the whole brand, and states no barcode: two shops that sell the cans do."""
    out = BrandHarvest(Catalog("colour-forge", BRANDS_DIR))
    barcodes: dict[str, str] = {}
    trade_numbers: dict[str, str] = {}
    for row in read_store_barcodes("colour-forge"):
        # One shop's sku is the maker's article number. The other's is the maker's trade number, so its
        # row is found by the name.
        found = re.search(r": (.+?) \(500ml\)$", str(row["name"]))
        key = str(row["sku"]) if str(row["sku"]).isdigit() else found and found.group(1)
        if key and barcode_ok(row["ean"]):
            barcodes.setdefault(key, str(row["ean"]))
        if key and str(row["sku"]).startswith("TCF-SPR-"):
            trade_numbers[key] = str(row["sku"])

    listed = paint_rows("mfr-colour-forge", out)
    numbers = {str(o.get("sku")) for o in listed}
    dropped = paint_rows("mfr-manticgames", out, among=lambda o: (
        COLOUR_FORGE_CAN_AT_MANTIC.match(str(o["name"])) and str(o.get("sku")) not in numbers))
    for o in [*listed, *dropped]:
        source = str(o["key"]).partition(":")[0]
        can = COLOUR_FORGE_CAN.match(str(o["name"])) or COLOUR_FORGE_CAN_AT_MANTIC.match(str(o["name"]))
        if can is None:
            out.refuse(o, source, "not a can of paint")
            continue
        code, name = str(o["sku"]), can["name"]
        out.additions.append({
            "name": name,
            "set": "Signature Series" if can["series"] else "Spray",
            "productCode": code,
            **({"ean": ean} if (ean := barcodes.get(code) or barcodes.get(name)) else {}),
            **({"itemNumber": trade_numbers[name]} if name in trade_numbers else {}),
            "metallic": name in COLOUR_FORGE_METALLICS,
            "imageUrl": o.get("imageUrl"),
            "sourceUrl": o.get("url"),
            "source": source,
            **observed_price(o, source),
        })
    return out


# --- Humbrol --------------------------------------------------------------------------------


class HumbrolRange(NamedTuple):
    """What the first letters of an article number stand for."""

    name: str
    container: str
    by_finish: bool = True  # split by sheen, as the archive splits the acrylics


# A Humbrol number is a colour: 33 is matt black in every form it is sold in. The article number tells the
# form, and only that number tells the maker's five black 33s apart, so each paint carries both.
HUMBROL_RANGES = {
    "DB": HumbrolRange("Humbrol Acrylics", "dropper"),
    "AB": HumbrolRange("Humbrol Acrylics (Pot)", "pot"),
    "AA": HumbrolRange("Humbrol Enamels", "tin"),
    "AC50": HumbrolRange("Humbrol Enamels", "tin"),
    "AQ": HumbrolRange("Humbrol Enamels (50 ml)", "tin"),
    "AD699": HumbrolRange("Humbrol Enamel Sprays", "spray", by_finish=False),
    "AD": HumbrolRange("Humbrol Aerosol Sprays", "spray", by_finish=False),
}
# The two Metal Cote cans are acrylics, on numbers beside the enamel varnishes.
HUMBROL_ACRYLIC_CANS = {"AD6995", "AD6996"}
# What has no colour number: the washes, the powders and the bottles beside the paints.
HUMBROL_UNNUMBERED = {
    "AV02": ("Humbrol Enamel Washes", "pot"),
    "AV00": ("Humbrol Weathering Powders", "pot"),
    "AV0101": ("Humbrol Auxiliaries", "dropper"),
    "AV0102": ("Humbrol Auxiliaries", "pot"),
    "AC": ("Humbrol Auxiliaries", "bottle"),
}
HUMBROL_SETS = {"Metallic": "Metallics"}
HUMBROL_FINISHES = {"Matt": "Matte", "Satin": "Satin", "Gloss": "Gloss"}
# The page calls this pot matt. The box it came in (AB9063) lists it as "Sea Blue Gloss", twice, and the
# enamel of the number is a gloss.
HUMBROL_MISTITLED = {"AB0047EP": "Gloss"}
# "Acrylic Paint - 240 (RLM 02): Grau - Matt - (14ml)", "Enamel Varnish - 35: Gloss - 14ml",
# "Acrylic Paint: 251 - RLM 81: Dunkelbraun - Matt - (14ml + 30% Extra Free Pot)"
HUMBROL_TITLE = re.compile(
    r"^(?P<what>(?:Acrylic|Enamel|Primer)[A-Za-z ]*?)(?::| -) (?P<number>\d+)(?: \((?P<rlm>RLM \d+)\))?(?::| -) (?P<rest>.+?)"
    r" - \(?\d+ml\b.*$")
HUMBROL_RLM = re.compile(r"^RLM ?(\d+): ")


def humbrol_title(title: str) -> tuple[str, str, str | None] | None:
    """The number, the name and the finish in a Humbrol title; None for one without a number."""
    said = HUMBROL_TITLE.match(title)
    if said is None:
        return None
    words = said["rest"].split(" - ")
    finish = words.pop() if words[-1] in {*HUMBROL_FINISHES, "Metallic", "Metal Cote"} else None
    if "Metal Cote" in said["what"]:
        finish = "Metal Cote"
    name = " - ".join(words)
    if "Varnish" in said["what"] or name.endswith("Varnish"):
        name = f"{finish} Varnish"
    elif "Primer" in said["what"]:
        name = f"{name} Primer"
    elif said["rlm"]:
        name = f"{said['rlm']} {name}"
    return said["number"], HUMBROL_RLM.sub(r"RLM \1 ", name).removesuffix(f" {finish}"), finish


def bridge_humbrol() -> BrandHarvest:
    """The maker's shop lists every form of the paints; the archive had the droppers and the cans, in part.

    The droppers took over from the pots. Expo Tools, a trade supplier, announced them so (its page of the
    DB range, read 2026-12-23), the shop calls them a second formula after "the earlier pot range", and it
    has every pot out of stock. So a pot is discontinued, and the dropper of its number succeeds it.
    """
    catalog = Catalog("humbrol", BRANDS_DIR)
    out = BrandHarvest(catalog)
    prior = {(a["set"], str(a["productCode"]), str(a["name"]).lower()) for a in previous_additions("humbrol")}

    def form(set_name: str) -> str:
        """The range without its finish: the one part of a set the shop and the archive agree on."""
        return re.sub(r" - (Gloss|Matt|Satin|Metallics|Metal Cote)$", "", set_name)

    ids = {(form(p["details"]["set"]), str(p.get("productCode"))): p["id"] for p in catalog.paints}
    held = {
        (form(p["details"]["set"]), str(p.get("productCode"))): p for p in catalog.paints
        if (p["details"]["set"], str(p.get("productCode")), str(p["name"]).lower()) not in prior
    }
    # The droppers first: the pots point at them.
    rows = sorted(paint_rows("mfr-humbrol", out), key=lambda o: (not str(o["sku"]).startswith("DB"), str(o["sku"])))
    numbered: dict[tuple[str, str], dict] = {}
    for o in rows:
        item = str(o["sku"])
        if item.startswith(("BUNDLE", "MBUN")):
            out.refuse(o, "mfr-humbrol", "the shop's own bundle, several products at one price")
            continue
        said = humbrol_title(str(o["name"]))
        facts: dict[str, object] = {"imageUrl": o.get("imageUrl"), "sourceUrl": o.get("url"), "source": "mfr-humbrol",
                                    **observed_price(o, "mfr-humbrol")}
        if said is None:
            set_name, container = next(v for k, v in HUMBROL_UNNUMBERED.items() if item.startswith(k))
            name = re.sub(r"^(Enamel Wash|Weathering Powder) - | - \d+ml$", "", str(o["name"]))
            if name.startswith("Clear Varnish - "):
                name = f"{name.removeprefix('Clear Varnish - ')} Clear Varnish"
            out.additions.append({"name": name, "set": set_name, "productCode": item, **facts, **stated_size(o), "container": container})
            continue
        number, name, finish = said
        finish = HUMBROL_MISTITLED.get(item, finish)
        shape = HUMBROL_RANGES["AD" if item in HUMBROL_ACRYLIC_CANS else next(k for k in HUMBROL_RANGES if item.startswith(k))]
        code = f"S{number}" if shape.container == "spray" else number
        # The same pot, some of them with a third more in it for a while.
        if (twin := numbered.get((shape.name, code))) is not None:
            twin.setdefault("additionalItemNumbers", []).append(item)
            out.confirming.add(o.get("url"))
            continue
        facts |= {"itemNumber": item, "finish": HUMBROL_FINISHES.get(str(finish)), "metallic": True if finish in ("Metallic", "Metal Cote") else None}
        facts |= {**stated_size(o), "container": shape.container}
        if shape.name == "Humbrol Acrylics (Pot)":
            acrylics = HUMBROL_RANGES["DB"].name
            facts |= {"status": "discontinued", "supersededBy": ids.get((acrylics, code)) or numbered_key(out, acrylics, code)}
        facts = {k: v for k, v in facts.items() if v is not None}
        paint = held.get((shape.name, code))
        if paint is not None:
            key = catalog.key_of(paint)
            out.add_enrich(key, code=code, sku=code, **facts)
            continue
        set_name = f"{shape.name} - {HUMBROL_SETS.get(str(finish), finish)}" if shape.by_finish else shape.name
        numbered[(shape.name, code)] = addition = {"name": name, "set": set_name, "productCode": code, **facts}
        out.additions.append(addition)

    # The shop keeps the page of a paint it is out of, so a can without a page is one it dropped.
    listed = {(form(str(e["set"])), str(e["productCode"])) for e in out.additions} | {
        (form(k.split("|")[1]), str(e["sku"])) for k, e in out.enrich.items()}
    for place, paint in held.items():
        if place not in listed:
            out.add_enrich(catalog.key_of(paint), code=place[1], sku=place[1], status="suspected-discontinued",
                           sourceUrl="https://uk.humbrol.com", source="mfr-humbrol")
    return out


def numbered_key(out: BrandHarvest, range_name: str, code: str) -> str | None:
    """The `{Name}|{Set}` of a paint this run adds, for a link to it before it has an id."""
    return next((f"{a['name']}|{a['set']}" for a in out.additions
                 if a["productCode"] == code and str(a["set"]).startswith(f"{range_name} - ")), None)


# --- Two Thin Coats ------------------------------------------------------------------------

# What a category of the maker's guide says about the kind of paint. Shadow, Midtone, Highlight and
# Bright are the ordinary paints; "Effect" holds the two varnishes, which their names tell.
TWO_THIN_COATS_KINDS = {"Metallic": {"metallic": True}, "Wash": {"type": "Wash"}, "Glaze": {"type": "Glaze"}}


def bridge_twothincoats() -> BrandHarvest:
    """The maker's product guide is the whole brand: no other source lists it, so every paint is an
    addition. The range the guide does not list yet is read by hand off its chart."""
    out = BrandHarvest(Catalog("two-thin-coats", BRANDS_DIR))
    for o in paint_rows("mfr-trans-atlantis", out):
        ean = str(o.get("ean") or "")
        # Two of the guide's names end in a word without its capital (Vambrace brown).
        name = " ".join(w[:1].upper() + w[1:] for w in str(o["name"]).replace("\u2019", "'").split())
        out.additions.append({
            "name": name,
            "set": "Acrylic",
            "productCode": str(o["sku"]),
            **({"ean": ean} if barcode_ok(ean) else {}),
            **TWO_THIN_COATS_KINDS.get((o.get("hints") or {}).get("line"), {"metallic": False}),
            "sourceUrl": o.get("url"),
            "source": "mfr-trans-atlantis",
        })
    listed = {a["name"].lower() for a in out.additions}
    maker_list = read_maker_list("two-thin-coats")
    chart = next((x["page"] for x in maker_list.get("lists") or []), None)
    for group in maker_list.get("ranges") or []:
        out.additions += [
            {"name": p["name"], "set": group["set"], **({"type": p["type"]} if "type" in p else {}),
             "metallic": p.get("metallic", False), "sourceUrl": chart, "source": "two-thin-coats-chart"}
            for p in group["paints"] if p["name"].lower() not in listed
        ]
    return out


# --- Steamforged P3 (the RELAUNCHED Formula P3) --------------------------------------------

# Every row the store publishes for this range is titled "P3 Paints: <Colour>" -- singles,
# trade cases and the starter set alike (222 of 222, measured 2026-08-13).
P3_TITLE = re.compile(r"^P3 Paints:\s*")

# `SFP3-N###-S` is the SINGLE bottle; the same N-code WITHOUT the suffix is the trade case of
# six identical bottles, and SFP3-N128 is the starter set. Measured over the committed
# evidence 2026-08-13, the 222 SFP3 rows are exactly 110 singles + 110 `(Pack of 6)` cases +
# 2 rows for the one starter set, and the singles are clean: 110/110 carry a check-digit-valid
# EAN-13, a priceUsd, an imageUrl, and 110 DISTINCT names and 110 distinct barcodes.
P3_SINGLE_SKU = re.compile(r"^SFP3-N\d{3}-S$")

# THE SET STRING IS THE WHOLE SEPARATION, so it is chosen rather than defaulted. Identity is
# `set|name|productCode|hex`, and 98 of the 110 relaunched colours name-match a legacy record,
# so this string is the only thing keeping `Cygnar Blue|P3 Paints` off
# `Cygnar Blue Base|Privateer Press Formula P3`.
#
# "P3 Paints" is the MANUFACTURER'S OWN name for the relaunched range -- it is the literal
# title prefix on all 222 evidence rows and the store's own /pages/p3-paints -- which is the
# same rule the other bridges follow ("Warpaints Fanatic", "Quick Gen", "Xtreme Metal"): the
# range's printed name, never a coined disambiguator. Rejected: bare "P3" (says less than the
# evidence does, and reads as an abbreviation of the legacy set rather than a different range)
# and "Steamforged P3" (accurate about the maker, but Steamforged does not print it -- and
# inventing wording for one half of a pair invites re-inventing it for the next relaunch).
# Verified 2026-08-13: 0 of the 131 committed P3 records carry this set, so no minted identity
# can land on one of them.
P3_SET = "P3 Paints"


def bridge_p3() -> BrandHarvest:
    """CATALOG role for warmachine.gg's P3 singles -- THE ONE STOREFRONT ALLOWED TO MINT.

    ROLE EXCEPTION, maintainer-authorised 2026-08-13, against the doctrine at the top of this
    file (owner decision, docs/research/2026-07-23-paint-manufacturer-harvest-design.md:
    "Shopify storefronts are never catalog-providers"). Three grounds, all of which have to
    hold -- this is a carve-out for THIS range, not a precedent that a storefront may mint:

      1. The relaunched range exists on NO other source. The doctrine's reason for refusing a
         storefront is that a shop is a sales surface and some catalog source is the authority
         on what the range contains; here there is no such source to defer to. Left refused,
         these 110 paints reach no catalog at all.
      2. The store is the MANUFACTURER'S OWN. warmachine.gg is where Steamforged moved a line
         it already sold -- 352 products vanished from steamforged.com between 2026-07-13 and
         2026-08-12 and reappeared here, 350 under an identical handle and all 352 matched by
         sku (see docs/research/2026-08-12-steamforged-warmachine-store-split.md). It is not a
         reseller listing somebody else's range.
      3. The range carries MANUFACTURER PRODUCT CODES. `SFP3-N###-S` is Steamforged's own part
         number, so each minted paint has a stable identity that is not its name -- the thing a
         storefront usually cannot supply, and the reason a name-keyed shop listing is weak
         evidence. Independently corroborated: 1001hobbies publishes code+name+EAN per product
         and 3 of 3 spot-checks matched this harvest exactly on both fields.

    WHAT THIS BRIDGE MUST NEVER DO, and the reason it is written catalog-blind: it never calls
    `match_name`. 98 of the 110 relaunched colours name-match a committed P3 record, and
    joining on that is precisely the backfill PR #128 landed and then reverted -- 97 EANs put
    onto the ORIGINAL Privateer Press pots. Those records are a different product: `container:
    pot`, no product codes, Arcturus5404 import, against an 18 ml dropper bottle with preloaded
    mixing balls; the relaunch drops the old Ink (8) and Wash (5) sub-ranges entirely and adds
    colours the old range never had; and the measured colour delta over 89 same-named pairs is
    a median of 39.7 RGB, a systematic reformulation offset rather than measurement noise. A
    barcode is an assertion about one physical product. Same name and shared heritage are not
    the same pot, so this bridge does not look at the archive at all: every single mints, and
    the C#'s (Name, Set, ProductCode) skip in `AppendAdditions` is what keeps that idempotent.
    That is also why there is no `previous_addition_codes` ratchet here -- the ratchet exists
    for bridges that WOULD flip an addition to enrich-only once the catalog code-matches it,
    and a bridge that never consults the catalog cannot flip. `additions` is already the pure
    projection of the source that `previous_addition_codes` asks every bridge to be.

    WHY THE SHAPE TEST IS THIS BRIDGE'S OWN AND NOT THE CROSSOVER GATE'S. `paint_rows` still
    reads the evidence, so the universal invariant holds and a block added later would be
    honoured -- but it selects nothing today, and that is correct rather than an oversight.
    `crossoverToProducts` is the carve-out a `catalog: paints` source needs in order to send a
    row to the PRODUCT catalog instead; mfr-warmachine carries no `catalog:` key, so it is not
    a paint source and all 609 of its rows already publish as products (the 222 P3 rows as
    `category: paint` since PR #128). There is nothing to carve out. The 112 rows that must not
    mint are therefore refused HERE, by sku shape, and reported as candidates.

    Nor does minting re-open the double-publish that invariant guards. That guard is about a
    BOXED SET reaching both catalogs; an individual paint legitimately appears in both, and
    already does by this exact route -- the GW paint rosters read mfr-gw-trade's product
    evidence (also a source with no `catalog:` key) to build the paint catalog's GW records.
    What must not happen is a case of six, or a starter set, becoming a paint. That is what
    `P3_SINGLE_SKU` refuses, and the refusal is the same shape the product side already draws:
    the case's own sku is the single's minus `-S`.

    MINTED COLOUR-LESS BY DESIGN (`AppendAdditions` stamps Hex "" and R/G/B 0). See
    data/paints/swatch-sources.yaml for the P3 swatch pass that fills them.
    """
    catalog = Catalog("p3", BRANDS_DIR)
    out = BrandHarvest(catalog)
    rows = paint_rows("mfr-warmachine", out)
    # The store tags the trade case of six, never the single pot, and a case's sku is its pot's
    # without the `-S`.
    case_kinds = {str(o.get("sku") or ""): stated_kind(o, "mfr-warmachine") for o in rows}
    for o in rows:
        sku = str(o.get("sku") or "")
        if not sku.startswith("SFP3-"):
            continue  # miniatures, books and downloads: this one is a product source, not a paint shop
        name = P3_TITLE.sub("", o["name"]).strip()
        common = {"sourceUrl": o.get("url"), "source": "mfr-warmachine"}
        if not P3_SINGLE_SKU.fullmatch(sku):
            # The trade case and the starter set. Reported, not dropped: both are real products
            # and both already publish as such, so the harvest has to say why the paint catalog
            # declined them rather than leave a reader to infer it from an absence.
            out.candidates.append(
                {"name": name, "sku": sku, "url": o.get("url"), "source": "mfr-warmachine",
                 "reason": "multi-bottle pack -- crosses to the product catalog"}
            )
            continue

        price = observed_price(o, "mfr-warmachine")
        kind = case_kinds.get(sku.removesuffix("-S"), {})
        # `productCode` is the SINGLE's full sku, `-S` INCLUDED. The suffix is Steamforged's,
        # not ours, and it is what names the one physical product this record is about: strip
        # it and the paint carries `SFP3-N173`, which is the trade case's own part number and
        # the code that case publishes under in the product catalog. One code, two products,
        # and a later set-contents or barcode join with no way to tell them apart.
        out.additions.append(
            {"name": name, "set": P3_SET, "productCode": sku,
             "imageUrl": o.get("imageUrl"), **common, **price, **kind}
        )
        # AND an enrich entry on the identity the addition just minted. Not redundant: this is
        # the route the barcode takes (`additions` mint colour-less and barcode-less; the C#
        # runs `AppendAdditions` BEFORE `ApplyEnrichment`, so the paint born this run takes its
        # EAN in the same run), and it is what still lands the barcode on the day some other
        # import ships `<name>|P3 Paints|SFP3-N###-S` first -- `AppendAdditions` skips an
        # addition whose (Name, Set, ProductCode) already exists, and would otherwise leave
        # that record barcode-less forever.
        key = f"{name}|{P3_SET}"
        ean = str(o.get("ean") or "")
        out.add_enrich(
            key,
            ean=ean if ean13_ok(ean) else None,
            imageUrl=o.get("imageUrl"),
            sku=sku,
            **common,
            **pinned_price(catalog, key, sku, o, "mfr-warmachine"),
            **kind,
        )
    return out


# --- Kimera Kolors --------------------------------------------------------------------------

# The number of each box and the range its paints are filed under. The shop sells the pots of several
# ranges together, so the boxes tell which pot is of which.
KIMERA_BOXES = {
    "KM-PPS1": "Kimera Kolors Pure Pigments",
    "KM-PPS2": "Kimera Kolors Expansion Set 1",
    "KM-PPS3": "Kimera Kolors Expansion Set 2",
    "KM-SSDC1": "Kimera Kolors Danilo Cartacci Signature Set",
    "KM-SSFR1": "Kimera Kolors Fabrizio Russo Signature Set",
    "KM-SSMM1": "Kimera Kolors Marc Masclans Signature Set",
    "KM-SSMP1": "Kimera Kolors Michal Pisarski Signature Set",
    "KM-SSMR1": "Kimera Kolors Massimiliano Richiero Signature Set",
    "KM-SSRK1": "Kimera Kolors Robert Karlsson Signature Set",
    **{f"KMV-S0{n}": "Velvet Inks" for n in range(1, 6)},
    **{f"KMV-S0{n}": "Velvet Light Blender" for n in range(6, 9)},
}
# Where the shop's text and the name we file a paint under differ. The first four are the archive's own
# spelling, and a paint's id holds its name. The others are the name printed on the pot and the chart.
KIMERA_NAMES = {
    ("Kimera Kolors Pure Pigments", "phthalo green"): "Phtalo Green",
    ("Kimera Kolors Pure Pigments", "phthalo blue (green shade)"): "Phthalo Blu (Green Shade)",
    ("Kimera Kolors Pure Pigments", "phthalo blue (red shade)"): "Phthalo Blu (Red Shade)",
    ("Kimera Kolors Pure Pigments", "red oxide"): "Red Oxide",
    ("Kimera Kolors Michal Pisarski Signature Set", "cloud sky"): "Cloudy Sky",
    ("Kimera Kolors Massimiliano Richiero Signature Set", "soft green"): "Pastel Green",
    ("Velvet Inks", "yellow"): "Cold Yellow",
    ("Velvet Inks", "blue"): "Phthalo Blue",
    ("Velvet Inks", "deep turquoise"): "Turquoise Deep",
    ("Velvet Inks", "phtalo green"): "Phthalo Green",
}
# "PB16 \u2013 Turquoise Deep": the pigment, which the archive files as the code of a paint made of one.
KIMERA_PIGMENT = re.compile(r"^(P[A-Z]+\d+) \u2013 ")
# The ranges whose pots the shop shows with a picture that is no longer there (all 12 answer 404, 2026-12-24).
KIMERA_LOST_PICTURES = {"Kimera Kolors Fabrizio Russo Signature Set", "Kimera Kolors Robert Karlsson Signature Set"}
KIMERA_VELVET = {"type": "Ink", "finish": "Satin", "volumeMl": 15, "container": "dropper"}


def bridge_kimera() -> BrandHarvest:
    """The maker's shop lists every pot by its name, its boxes say which range a name is of, and its colour
    chart has three paints more. None has a number or a barcode of its own."""
    source = "mfr-pegaso"
    catalog = Catalog("kimera-kolors", BRANDS_DIR)
    out = BrandHarvest(catalog)
    prior = {(a["name"], a["set"]) for a in previous_additions("kimera-kolors")}
    archived = {catalog.key_of(p): p for p in catalog.paints if (p["name"], p["details"]["set"]) not in prior}

    rows = paint_rows("mfr-pegaso", out)
    boxed: dict[tuple[str, str], dict] = {}  # (range, name): the box it is in, and its pigment
    for box in out.crossed:
        if set_name := KIMERA_BOXES.get(str(box.get("sku"))):
            for line in (box.get("hints") or {}).get("contentNames") or []:
                name = str(contents_from_names([line, line])[0]["name"])
                pigment = KIMERA_PIGMENT.match(line)
                boxed[set_name, KIMERA_NAMES.get((set_name, name.lower()), name)] = {
                    "box": box, "productCode": pigment and set_name == "Kimera Kolors Expansion Set 2" and pigment[1]}

    pots: dict[tuple[str, str], dict] = {}
    for o in rows:
        said, line = str((o.get("hints") or {}).get("variant") or ""), str(o["name"])
        found = [
            (set_name, name) for set_name, name in boxed
            if ("VELVET" in line) == set_name.startswith("Velvet")
            for printed in ([said, said.partition(" ")[2]] if "SIGNATURE" in line else [said])
            if KIMERA_NAMES.get((set_name, printed.lower()), printed) == name
        ]
        if len(found) != 1:
            out.refuse(o, source, "in no box of paints" if said else "no paint, or several products at one price")
            continue
        pots[found[0]] = o

    for (set_name, name), stated in boxed.items():
        pot = pots.get((set_name, name))
        page = pot or stated["box"]
        facts = {**(KIMERA_VELVET if set_name.startswith("Velvet") else {}),
                 **({"imageUrl": pot.get("imageUrl")} if pot and set_name not in KIMERA_LOST_PICTURES else {}),
                 **(observed_price(pot, source) if pot else {"soldSeparately": False}),
                 "sourceUrl": page.get("url"), "source": source}
        key = f"{name}|{set_name}"
        if key in archived:
            out.add_enrich(key, sku=archived[key].get("productCode"), **facts)
        else:
            code = {"productCode": stated["productCode"]} if stated["productCode"] else {}
            out.additions.append({"name": name, "set": set_name, **code, "metallic": False, **facts})
    maker_list = read_maker_list("kimera-kolors")
    chart = next((x["url"] for x in maker_list.get("lists") or []), None)
    out.additions += [
        {"name": p["name"], "set": group["set"], "metallic": False, "sourceUrl": chart, "source": "kimera-kolors-chart"}
        for group in maker_list.get("ranges") or [] for p in group["paints"]
    ]
    return out


# --- Mission Models -------------------------------------------------------------------------

# "Mission Models RC - MMRC-003 Red", "Mission Models - MMA-002 Thinner / Airbrush Cleaner 2oz".
MISSION_TITLE = re.compile(r"Mission Models(?: RC)? - (MM[A-Z]+-\d{3})\s+(.+?)(?:\s+(\d)oz)?")
# The ranges the archive does not have. It files everything else under `Mission Models`.
MISSION_NEW_RANGES = {"MMRC": "Mission Models RC", "MMA": "Mission Models Additives"}
# The shop prints MMRC-018's barcode on this page too. The numbers run on, so it is 018's.
MISSION_MISPRINTED = {"MMRC-037": "0855888007241"}


def bridge_mission() -> BrandHarvest:
    """Mission Models' own shop: a page for each pot, with the number the archive files it under."""
    source = "mfr-mission-models"
    catalog = Catalog("mission-models", BRANDS_DIR)
    prior = previous_addition_codes("mission-models")
    out = BrandHarvest(catalog)
    for o in paint_rows("mfr-mission-models", out):
        title = MISSION_TITLE.fullmatch(str(o["name"]).strip())
        if not title or not str(o.get("sku") or "").endswith(title[1]):
            out.refuse(o, source, "no paint")
            continue
        code, name, ounces = title.groups()
        family = code.partition("-")[0]
        pot = {"volumeMl": 30 * int(ounces or (2 if family == "MMRC" else 1))}
        if pot["volumeMl"] > 30:
            pot["container"] = "bottle"
        if name.startswith("Color Change "):
            pot |= {"type": "Colorshift", "metallic": True}
        ean = o.get("ean") if o.get("ean") != MISSION_MISPRINTED.get(code) else None
        facts = {"ean": ean, "imageUrl": o.get("imageUrl"), **pot, "sourceUrl": o.get("url"), "source": source}
        key = catalog.match_code(code)
        if key and code not in prior:
            out.add_enrich(key, sku=code, **facts, **pinned_price(catalog, key, code, o, source))
            continue
        if ounces and family == "MMA" and name.startswith("Thinner"):
            name = f"{name} {ounces} oz"  # sold in two sizes, each with a number
        out.additions.append({"name": name, "set": MISSION_NEW_RANGES.get(family, "Mission Models"), "productCode": code,
                              **{k: v for k, v in facts.items() if v}, **observed_price(o, source)})
    return out


# --- Revell ---------------------------------------------------------------------------------

REVELL_TITLE = re.compile(r'(?:(Matt|Gloss|Silk|Metallic|Met\.|Clear) )?"([^"]+)"')
REVELL_RANGES = {"32": "Email Color", "34": "Spray Color", "36": "Aqua Color"}
REVELL_SHEENS = {"Matt": "Matte", "Gloss": "Gloss", "Silk": "Satin", "Metallic": "Metallic"}
# The title of 32146 is that of 32145. The other two ranges call the number NATO Olive.
REVELL_MISTITLED = {"32146": "NATO Olive"}
# What goes with the paints: the name on the label, and how much is in it.
REVELL_AUXILIARIES = {
    "39005": ("Airbrush Clean", 500, "spray"),
    "39612": ("Color Mix", 100, "bottle"),
    "39614": ("Painta Clean", 100, "bottle"),
    "39617": ("Paint Remover", 100, "bottle"),
    "39620": ("Aqua Color Clean", 100, "bottle"),
    "39621": ("Aqua Color Mix", 100, "bottle"),
    "39622": ("Aqua Color Basic", 25, "jar"),
    "39627": ("Spray Color Metallic Finisher", 100, "spray"),
    "39628": ("Chrome Spray", 150, "spray"),
    "39693": ("Decal Soft", 30, "bottle"),
    "39801": ("Color Stop", 30, "bottle"),
    "39804": ("Basic Color", 150, "spray"),
}


def bridge_revell() -> BrandHarvest:
    """Revell's own shop: one numbering over three ranges, enamel (32), acrylic (36) and spray (34)."""
    source = "mfr-revell"
    out = BrandHarvest(Catalog("revell", BRANDS_DIR))
    for o in paint_rows("mfr-revell", out):
        code = str(o.get("sku") or "")[:5]
        title = REVELL_TITLE.search(str(o["name"]))
        facts = {**({"ean": o["ean"]} if o.get("ean") else {}), "imageUrl": o.get("imageUrl"),
                 "sourceUrl": o.get("url"), "source": source, **observed_price(o, source)}
        if code in REVELL_AUXILIARIES:
            name, size, container = REVELL_AUXILIARIES[code]
            out.additions.append({"name": name, "set": "Auxiliaries", "productCode": code, "volumeMl": size, "container": container, **facts})
        elif title and code[:2] in REVELL_RANGES:
            sheen, name = title.groups()
            name = REVELL_MISTITLED.get(code, name.replace("Lum. ", "Luminous "))
            kind = {}
            if sheen == "Clear" or name.startswith("Clear "):  # two clear coats, and three clear colours, which are glossy
                name = f"Clear {name.removeprefix('Clear ')}"
                sheen = "Matt" if name == "Clear Matt" else "Gloss"
                kind = {} if name in ("Clear Matt", "Clear Gloss") else {"type": "Transparent"}
            sheen = "Metallic" if sheen == "Met." else sheen
            out.additions.append({"name": name, "set": f"{REVELL_RANGES[code[:2]]} - {sheen}", "productCode": code,
                                  "finish": REVELL_SHEENS[sheen], **kind, **facts})
        else:
            out.refuse(o, source, "no paint")
    return out


# --- MR. Paint ------------------------------------------------------------------------------

MRP_TITLE = re.compile(r"MRP-([A-Z]*)(\d*) (?:/ )?(.+)")
# Words of its titles that are abbreviations. Every other word in capitals is only shouted.
MRP_ABBREVIATIONS = frozenset(
    "AFV AMT ANA BBS BRZ BS BSC CDL ČSN FS GR GT HAVE IDF II IJAAF IJNAF KR NATO NC PC PFI RAF RAL RLM SAC SCC SEA SL SMT "
    "SP US WRC ZI".split()
)
# Misprints of the shop's titles, corrected from the label (every label was read against its title, 2026-12-24).
MRP_MISPRINTS = {
    "Bronz": "Bronze", "CAMOUFLGE": "Camouflage", "COCPIT": "Cockpit", "DOMBRA": "d'Ombra", "FS363118": "FS36118",
    "Gey": "Gray", "Metalic": "Metallic", "NOBELS": "Nobel's", "RICHTHOFENS": "Richthofen's", "VIOLLET": "Violet",
}
# Names the label tells better: two paints share the title of the RLM 76 pair, and A014 is titled Dark Aluminium,
# where the bottle says Gunmetal and the colour is that of the lacquer Gun Metal, MRP-149.
MRP_NAMES = {"MRP-A014": "Gunmetal", "MRP-A066": "Blaugrün RLM 76", "MRP-A067": "Grünblau RLM 76"}
# "Metallic" on the label, and not on the shop's shelf of metals. That shelf also has the black sold to go under
# one, and Bronze Green is a green.
MRP_METALS = {"MRP-409", "MRP-410", *(f"MRP-A{n:03}" for n in range(11, 26)),
              # Drawn as a bar of metal, like the ones on that shelf, where a plain colour's card is flat.
              "MRP-C003", "MRP-C004", "MRP-C005", "MRP-C006", "MRP-C007", "MRP-C012", "MRP-C022"}
MRP_COATS = ("Super Clear", "FLAT BASE", "HAVE Glass")  # on the shelf of clear colours, and no colour
MRP_LINES = {"": "Lacquer", "A": "Aqua Colors", "C": "Cars", "AP": "Aqua Primer", "LP": "Fine Surface Primer"}
# What thins and cleans: the name and the size on the label.
MRP_AUXILIARIES = {
    "MRP-AT": ("Aqua Thinner & Cleaner", 125), "MRP-DG": ("MR. Degreaser", 50), "MRP-LT": ("MR. Thinner", 125),
    "MRP-LTSD": ("MR. Thinner Slow Dry", 125),
}


def mrp_name(title: str) -> str:
    """The title in the catalog's capitals: `DARK SEA GREY BS 638` -> `Dark Sea Grey BS 638`. SEA is a word
    but in `SEA Camouflage`, South-East Asia's."""
    def word(match: re.Match[str]) -> str:
        text = match[0]
        if text in MRP_MISPRINTS:
            return MRP_MISPRINTS[text]
        if text in MRP_ABBREVIATIONS or text in ("for", "var") or re.search(r"\d", text) or re.fullmatch(r"(?:[A-Z]\.)+[A-Z]?|[A-Z]", text):
            return text
        return text[0].upper() + (text[1:].lower() if text.isupper() else text[1:])

    title = re.sub(r"\bU\.S\.(?=\w)", "U.S. ", title).replace("PRIMER-", "PRIMER ").rstrip(".")
    title = re.sub(r"\bSEA(?! Camouflage)\b", "Sea", title)
    title = re.sub(r"(?<!\w)[^\W\d_](?:[^\W_]|')*(?:\.[A-Z](?![a-z]))*(?!\w)", word, title)
    title = re.sub(r"(?<=[a-z]) - (?=(?:Blue|Gray|Green|Pink|Tan)\b)", "-", title)  # as the labels have it
    return re.sub(r"\. (?=FS|RLM)", " ", title).replace("{", "(").replace("}", ")")


def bridge_mr_paint() -> BrandHarvest:
    """MR. Paint's own shop, a title for each paint: its number, then its name in capitals of every kind."""
    source = "mfr-mr-paint"
    out = BrandHarvest(Catalog("mr-paint", BRANDS_DIR))
    for o in paint_rows("mfr-mr-paint", out):
        code, title = str(o.get("sku") or ""), MRP_TITLE.fullmatch(str(o["name"]))
        facts = {"imageUrl": o.get("imageUrl"), "sourceUrl": o.get("url"), "source": source, **observed_price(o, source)}
        if code in MRP_AUXILIARIES:
            name, size = MRP_AUXILIARIES[code]
            out.additions.append({"name": name, "set": "Auxiliaries", "productCode": code, "volumeMl": size, **facts})
            continue
        letters, number, name = title.groups() if title else ("", "", "")
        line = MRP_LINES.get(letters if number else letters[:2])
        if line is None or not title:
            out.refuse(o, source, "no paint")
            continue
        shelves = (o.get("hints") or {}).get("lines") or []
        kind = {}
        if code in MRP_METALS or "Metallic" in shelves:
            kind["metallic"] = "BLACK BLUE" not in name
        elif "BRONZE" in name:
            kind["metallic"] = False
        if "Chameleon" in name:
            kind |= {"type": "Colorshift", "metallic": True}
        if "Clear" in shelves and not name.startswith(MRP_COATS):
            line = "Clear"
        # 77 is the one number the shop writes without its zero.
        out.additions.append({"name": MRP_NAMES.get(code) or mrp_name(name), "set": line, "productCode": f"MRP-{letters}{number.zfill(3) if number else ''}",
                              **kind, **facts})
    return out


# --- Andrea Color ---------------------------------------------------------------------------


# Its five metals. The first is printed "Cooper", which no word list knows; the pot says cuivre and cobre too.
ANDREA_METALS = {"XNAC-53", "XNAC-54", "XNAC-55", "XNAC-56", "XNAC-57"}
ANDREA_WRONG_PICTURE = {"XNAC-56"}  # the page of Silver shows the pot of NAC-46 Medium brown (2026-12-24)
ANDREA_NAMES = {"AMP-01": "Multipurpose Primer (White)"}  # as printed, without the brand


def bridge_andrea() -> BrandHarvest:
    """The maker's own shelves: 60 numbered pots and a primer. No page states a barcode."""
    source = "mfr-andrea"
    out = BrandHarvest(Catalog("andrea-color", BRANDS_DIR))
    for o in paint_rows("mfr-andrea", out):
        code = str(o.get("sku") or "")
        primer = code.startswith("AMP-")
        if not primer and not code.startswith("XNAC-"):
            out.refuse(o, source, "no paint")
            continue
        ml = (o.get("hints") or {}).get("ml")
        out.additions.append({
            "name": ANDREA_NAMES.get(code) or str(o["name"]).strip(),
            "set": "Primer" if primer else "Andrea Color",
            "productCode": code,
            **({"volumeMl": ml} if ml else {}),
            **({"metallic": True} if code in ANDREA_METALS else {}),
            **({"finish": "Satin"} if code == "XNAC-03" else {}),  # the label of Shiny Black: noir satiné, negro satinado
            **({"imageUrl": o.get("imageUrl")} if code not in ANDREA_WRONG_PICTURE else {}),
            "sourceUrl": o.get("url"),
            "source": source,
            **observed_price(o, source),
        })
    return out


# --- TTCombat -------------------------------------------------------------------------------

TTCOMBAT_CODE = re.compile(r"(TTP|TTPFX|TTAP-)(\d{3})")
# Two titles the shop misspells. The pot prints the first word right, the core set's page the second.
TTCOMBAT_SPELLED = {"Lavendar": "Lavender", "Forbidden Fushia": "Forbidden Fuchsia"}
TTCOMBAT_LARGE = {"TTP182", "TTP183", "TTP184"}  # 95 ml, as their pages say: what goes in an airbrush


def ttcombat_range(family: str, number: int) -> str:
    """The numbers run by range, and the shop's tags do not say it as well: one metallic lacks the tag,
    and one blue has it (2026-12-24)."""
    if family != "TTP":
        return {"TTPFX": "Candy Coats", "TTAP-": "Spray Primers"}[family]
    for last, name in (12, "Washes"), (156, "Paints"), (180, "Metallics"), (187, "Auxiliaries"), (193, "Effect Paints"):
        if number <= last:
            return name
    return "Paints"


def bridge_ttcombat() -> BrandHarvest:
    """TTCombat's own shop, which also feeds the product catalog: its paints, numbered without a gap."""
    source = "mfr-ttcombat"
    out = BrandHarvest(Catalog("ttcombat", BRANDS_DIR))
    for o in paint_rows("mfr-ttcombat", out, among=lambda o: (o.get("hints") or {}).get("productType") == "Paint"):
        code = str(o.get("sku") or "")
        found = TTCOMBAT_CODE.fullmatch(code)
        if not found:
            out.refuse(o, source, "a set of paints -- in the product catalog")
            continue
        name = re.sub(r"( Spray Primer| Spray|\s*\*)$", "", str(o["name"]).strip())
        out.additions.append({
            "name": TTCOMBAT_SPELLED.get(name, name),
            "set": ttcombat_range(found[1], int(found[2])),
            "productCode": code,
            **({"ean": o["ean"]} if o.get("ean") else {}),
            **({"volumeMl": 95, "container": "bottle"} if code in TTCOMBAT_LARGE else {}),
            **({"finish": "Satin"} if found[1] == "TTPFX" else {}),  # "a slightly glossy finish"
            "imageUrl": o.get("imageUrl"),
            "sourceUrl": o.get("url"),
            "source": source,
            **observed_price(o, source),
        })
    return out


# --- Secret Weapon Miniatures ---------------------------------------------------------------

SECRET_WEAPON_CODE = re.compile(r"A\d{3}|W\d{3}|WP1\d{3}")
SECRET_WEAPON_TITLE = re.compile(r"(?:Acrylics?: |Acrylic Wash - |Weathering Pigment - )(.+?)(?: \((metallic|gloss|satin)\))?")
SECRET_WEAPON_RANGES = {"W0": "Washes", "WP": "Weathering Pigments"}
SECRET_WEAPON_ACRYLICS = ("Weathering Acrylics", "Mech Acrylics")
# The page of this one says Brick Red. The pages of two sets with it, and the shop that sells it now, say this.
SECRET_WEAPON_MISTITLED = {"WP1010": "Red Brick"}
# The archive lists a copy of this one's picture and answers 404 for it. Elrik's Hobbies shows the same tile.
SECRET_WEAPON_LOST_PICTURES = {"A051"}


def secret_weapon_code(observation: dict) -> str:
    """The paint's number. Elrik's Hobbies writes most of the pigments' without the W (`P1001`)."""
    code = str(observation.get("sku") or "").upper()
    return f"W{code}" if re.fullmatch(r"P1\d{3}", code) else code


def bridge_secret_weapon() -> BrandHarvest:
    """Secret Weapon Miniatures' own shop, which closed in 2021, as the Internet Archive has it, and the shop of
    Elrik's Hobbies, who bought what was left. A paint is discontinued unless Elrik's Hobbies sells it. Both
    shops also feed the product catalog."""
    archive, owner = "arc-secret-weapon", "mfr-elriks"
    out = BrandHarvest(Catalog("secret-weapon-miniatures", BRANDS_DIR))

    def is_paint(observation: dict) -> object:
        return SECRET_WEAPON_CODE.fullmatch(secret_weapon_code(observation))

    sold = {secret_weapon_code(o): o for o in paint_rows(owner, out, among=is_paint)}
    for o in paint_rows(archive, out, among=is_paint):
        code, hints = secret_weapon_code(o), o.get("hints") or {}
        title = SECRET_WEAPON_TITLE.fullmatch(str(o["name"]).strip())
        shelf = next((shelf for shelf in hints.get("shelves") or [] if shelf in SECRET_WEAPON_ACRYLICS), None)
        found = SECRET_WEAPON_RANGES.get(code[:2], shelf)
        if title is None or found is None:
            out.refuse(o, archive, "a name or a shelf of no range of its paints")
            continue
        now = sold.pop(code, None)
        out.confirming.add(o["url"])  # The entry names the archive's address of this page, or the owner's page.
        out.additions.append({
            "name": SECRET_WEAPON_MISTITLED.get(code, title[1]),
            "set": found,
            "productCode": code,
            **({"metallic": True} if title[2] == "metallic" else {"finish": title[2].capitalize()} if title[2] else {}),
            **({} if now else {"status": "discontinued"}),
            # The second shop does not have a tile of the colour for every paint.
            "imageUrl": (now if now and code in SECRET_WEAPON_LOST_PICTURES else o).get("imageUrl"),
            "sourceUrl": now["url"] if now else f"https://web.archive.org/web/{hints['archiveTimestamp']}/{o['url']}",
            "source": owner if now else archive,
            **(observed_price(now, owner) if now else {}),
        })
    for o in sold.values():
        out.refuse(o, owner, "a number that the maker's own shop did not have")
    return out


def bridge_ammo() -> BrandHarvest:
    """AMMO by Mig: its shop refuses this bot, so stores' barcodes are all there is to add."""
    return BrandHarvest(Catalog("ammo-mig", BRANDS_DIR))


BRIDGES = {
    "andrea-color": bridge_andrea,
    "ammo-mig": bridge_ammo,
    "vallejo": bridge_vallejo,
    "ak-interactive": bridge_ak,
    "ak-real-color": bridge_akrealcolor,
    "army-painter": bridge_armypainter,
    "monument-pro-acryl": bridge_monument,
    "turbo-dork": bridge_turbodork,
    "scale75": bridge_scale75,
    "green-stuff-world": bridge_gsw,
    "reaper": bridge_reaper,
    "mr-hobby": bridge_mrhobby,
    "tamiya": bridge_tamiya,
    "two-thin-coats": bridge_twothincoats,
    "colour-forge": bridge_colourforge,
    "p3": bridge_p3,
    "humbrol": bridge_humbrol,
    "italeri": bridge_italeri,
    "kimera-kolors": bridge_kimera,
    "mission-models": bridge_mission,
    "mr-paint": bridge_mr_paint,
    "revell": bridge_revell,
    "secret-weapon-miniatures": bridge_secret_weapon,
    "ttcombat": bridge_ttcombat,
}


def main() -> None:
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    for slug, bridge in BRIDGES.items():
        harvest = bridge()
        if slug in BARCODES_BY_CODE:
            fill_barcodes(harvest, read_product_barcodes(BARCODES_BY_CODE[slug]))
        if slug in BARCODE_RULES:
            fill_store_barcodes(harvest, slug, BARCODE_RULES[slug])
        data = harvest.to_yaml()
        out_path = OUT_DIR / f"{slug}.yaml"
        if not data:
            if out_path.exists():
                print(f"{slug}: no evidence -> leaving existing {out_path.name} untouched")
            else:
                print(f"{slug}: no evidence, nothing to emit")
            continue
        content = (
            "# GENERATED by tools/acquisition/scripts/gen_paint_harvest.py -- do not hand-edit.\n"
            "# Projection of committed manufacturer evidence onto the paint catalog's identities.\n"
            "# `enrich` keys are exact identities, {Name}|{Set}, or {Name}|{Set}|{code} where two paints\n"
            "# share a name and a set. `additions` are new paints. `candidates` are report-only.\n"
            "# `type`, `metallic` and `volumeMl` are the maker's own word on the paint, absent where it\n"
            "# gives none. priceEur/priceUsd are in the shop's own currency, never converted.\n"
            # dump_yaml, NOT yaml.safe_dump, because `sku` is a zero-padded numeric string on
            # Reaper and stock PyYAML emits half of those unquoted. Its YAML 1.1 resolver quotes
            # '89556' (that reads as an int, so it must be protected) but leaves '09736' BARE --
            # the 9 makes it invalid octal, so PyYAML itself reads it back as a string and never
            # notices the omission. A YAML 1.2 consumer has no octal rule for a bare leading zero
            # and reads 9736, losing the pad.
            #
            # Measured 2026-08-07 on the committed data/paints/harvest/reaper.yaml: 115 of 487
            # `sku` scalars bare against 372 quoted -- ONE field contradicting itself, decided by
            # nothing but which digits happen to appear. Every one of the 115 carries `reason:
            # boxed set -- crosses to the product catalog`, and the pad IS the join: 115 of 115
            # match a productCode in data/catalog/products/reaper.yaml verbatim (which stores them
            # quoted, '08906'), and 0 of 115 match once a 1.2 reader strips the zero.
            #
            # Nothing consumes it wrongly today -- the C# ignores `candidates` outright and PyYAML
            # round-trips its own output -- so this closes an exposure rather than a live bug. The
            # sibling generator gen_set_contents.py already refuses safe_dump for this exact shape
            # and says so in the same words. The wider reformat in the same commit (indented
            # sequences, longer lines) is _Dumper doing what it does everywhere else in the repo.
            #
            # This comment used to end "this was the last generator of committed data still using
            # it", and that was simply WRONG -- audited 2026-08-11, three more were still on
            # safe_dump: the Citadel barcode bridge (retired 2026-12-20), gen_paint_store_barcodes.py
            # and gen_paint_swatches.py. All three were migrated, which is why the claim is not
            # restated in the present tense either: the standing guarantee lives in
            # tests/test_repo_data.py::test_no_committed_yaml_string_changes_type_between_readers,
            # which scans the committed data instead of trusting a prose count that goes stale the
            # next time somebody adds a generator.
            + dump_yaml({slug: data})
        )
        out_path.write_bytes(content.encode("utf-8"))
        # `contested` is the count of Mode B identities NO evidence could settle, withheld by
        # add_enrich rather than resolved by the bridge. It should stay at 0 for a brand whose
        # bridge disambiguates (monument by code, gsw by routing its own refusals) and for one
        # whose collisions are Mode A (vallejo -- an ambiguous catalog key the store's skus
        # route correctly, so nothing is withheld). scale75's 1 is the only one left.
        contested = f" contested={len(harvest.contested)}" if harvest.contested else ""
        print(
            f"{slug}: enrich={len(harvest.enrich)} additions={len(harvest.additions)} "
            f"candidates={len(data.get('candidates') or [])}{contested}"
        )


if __name__ == "__main__":
    main()
