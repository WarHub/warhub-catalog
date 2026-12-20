"""GW storefront paint strategy: what Games Workshop sells as paint today, in GW's own words.

Registered as `STRATEGIES["gw-webstore-paints"]`. warhammer.com is the only place the
MANUFACTURER states, for the brand that dominates this catalog, which paints are on sale now,
their retail names, their range, their colour family, their pot size and the Tone Pro group and
tone of each pot. GW's trade workbooks (`mfr-gw-trade`) carry the codes, barcodes and dated
register events; this source carries the shop window. `scripts/gen_gw_paint_roster.py` reads
both to write the GW paint rosters (`data/paints/rosters/`): it takes names, colour families,
Tone Pro group/tone, volumes and tiles from here, and reads `missStreak` as "is GW still
listing it". The source runs weekly in catalog-acquire.yml, in a group of its own with a detail
budget.

## Two phases, deliberately asymmetric in cost

**Roster (Algolia, one request).** GW's storefront search index carries `productType:paint` as
a first-class facet: 477 paints in 9 `paintType` ranges on 2026-12-19 (Tone Pro 152, Layer 92,
Contrast 58, Base 57, Air 45, Dry 23, Technical 22, Shade 19, Spray 11). One POST to Algolia's
multiple-queries endpoint asks two questions under the same filter: a census (`hitsPerPage=0`,
nbHits plus the counts of four facets) and the roster itself (all hits as one page of 1000,
the most plain pagination can return). Reuses `mfr-gw-algolia`'s public search-only credentials
and index rather than duplicating the key.

Every hit carries `sku`/`objectID` shaped `<listing>-<11-digit GW product code>`: `prod<n>-` on
the older listings, `Paint-<n>-` on the 152 Tone Pro and Tech Pro ones. The trailing code IS the
`pimKey` GW's own product record reports, and it is this source's `sku`. The part before it is
the LISTING, which survives a re-code: Kroak Green was `prod4960241-99189953041` on 2026-08-01
and is `prod4960241-99189953062` on 2026-12-19, same slug. It is emitted as `hints.listingKey`.

**Detail (`_next/data`, budgeted).** The per-product record adds what Algolia does not carry:
GW's features list (`"Pot size: 12ml"`, `"Can size: 400ml"`, the Tone Pro `"... in a 12ml
pot"`) and `productLaunchDate`. It costs 417-456 KB per product (measured on three records,
2026-12-19: the response embeds the whole site nav), so it is a budgeted, cursor-cached queue.
A record is fetched once and fetched again only when its listing changes (see Refresh).

## The access mechanics, each of which independently makes this look impossible

1. **Every HTML route is behind a bot wall.** `GET /en-GB/shop/<slug>` returns HTTP 405 to a
   bare client and an empty HTTP 202 to any browser UA, including a full Chrome header set
   (sec-ch-*, sec-fetch-*, the lot). This is what previous probes hit, and why this repo
   repeatedly concluded GW publishes nothing machine-readable.
2. **The JSON route is NOT walled.** `GET /_next/data/<buildId>/en-GB/shop/<slug>.json` returns
   200 with the full commercetools record to plain httpx with *no* headers at all -- no UA, no
   cookie, no session. `robots.txt` is `Allow: /` with only `/*/cart` and `/*?search*`
   disallowed, so both this and the Algolia index are permitted.
3. **`buildId` rotates and cannot be read from any page**, because of (1). It IS recoverable:
   a `_next/data` request carrying a deliberately invalid buildId 404s with Next.js's own error
   page, and THAT page embeds the current `buildId`. `_discover_build_id` does exactly that, once
   per run that has details to fetch and once more at the run's first 404 (see Refresh), via the
   client's `allow_statuses` opt-out. A wrong buildId 404s every detail fetch, so it is never
   pinned in the descriptor.

## What an observation says

`key` is `mfr-gw-webstore-paints:<pimKey>`, `sku` the pimKey, `name` GW's storefront name with
whitespace collapsed (GW ships "Shade:  Kroak Green"), plus `url`, `imageUrl` (the first tile),
`priceGbp` and `availability` (through `mfr-gw-algolia`'s own reader: two sources over one index
must not disagree about "in stock"). No barcode: the index has none. Hints:

- `category: paint`; `line` = GW's first `paintType`; `lines` = every `paintType`, sorted, on
  every row GW gives one (all 477 on 2026-12-19). The two Tech Pro mediums are
  `[Technical, Tone Pro]`, which is how a reader finds them in the Tone Pro line.
- `colourFamily` = `paintColourRange`, verbatim. Absent on 7 of 477 (2026-12-19): the four
  media, Ardcoat, Stormshield and Air Caste Thinner -- the colourless items. It is per pot:
  Tone Pro: Blackstone Void 1 is Black and Blackstone Void 5 is White.
- `toneGroup` and `tone` (1-5) for names shaped `Tone Pro: <group> <tone>`: 150 of 150 Tone Pro
  pots parse into 30 groups x 5 tones (2026-12-19).
- `volumeMl` and `volumeSource`, see Sizes.
- `imageCodes: {row, juc}` from a tile name that starts with a `99...`/`56...` code pair, see Codes.
- `listingKey`, see above.
- `launchDate` (detail), `lastChanceToBuy` (detail, else the hit), `availableWhileStocksLast`
  and `statusCode`, emitted verbatim and never interpreted. On 2026-12-19 GW flagged 0 of 477
  paints `lastChanceToBuy`, so that flag is a tripwire for future retirements, not a backfill.

## Sizes: three GW assertions, the spec line first

`features[]` is GW's spec block and the only place a spray can states 400ml, so it wins when the
detail has been fetched. Otherwise the size comes from the hit's own `description` ("This paint
is supplied in a 12ml pot."), then from GW's CDN tile name (`..._TECHNICAL_NIHILAKH_OXIDE_12ML.jpg`).
All three are GW's own statements about its own product; `hints.volumeSource` records which spoke.

The order only names the source; it never settles a conflict. When two of the statements give
different sizes (a resize GW wrote into the description but not the tile, say), the row gets NO
`volumeMl`: `hints.volumeClaims` lists every statement (`{features?, description?, image?}`, in
ml) and `stats.volume_sources_disagree` counts the row, so the conflict is recorded, not decided.
No row disagreed on 2026-12-19 (the three details captured that day included).

Measured over all 477 hits (2026-12-19), with no detail fetched: the description states a size
on 310, the tile on 287; where both speak they agree 155/155; together they cover 442 (92.7%).
The 35 left are the 23 Dry paints, the 11 sprays and Contrast: Magmadroth Flame (its tile is
`..._18MLa.jpg`, which the tile reader refuses on purpose). They are emitted with NO volume
unless the detail's features state one. Every Dry paint is in fact a 12ml pot and every spray a
400ml can, but this source will not say so: that is catalog knowledge, not something GW asserts
here, and inventing it is exactly what the pipeline forbids.

## Codes: the sku is the pimKey; a tile code pair is a hint, never the sku

289 of 477 tile names (2026-12-19) start with two codes, `99<9 digits>_56<9 digits>_`, whose last
nine digits agree: the Warhammer Colour ROW and JUC codes of the 2026 relabel (Contrast: Baal
Red's tile `99189960259_56189960259_...` names the trade rows "C:BAAL RED 18ML ROW X6" and "...JUC
X6"). The ROW code equals the pimKey on 234 of them and differs on 55 (Air 45, Technical 6,
Base 2, Contrast 2): `Technical: Nihilakh Oxide` is pimKey `99189956061` behind
`99189956122_56189956122_...`. So the pair is emitted as `hints.imageCodes` and never as `sku`.

A tile name with ONE code is never read as one. On 2026-12-19 those are the 150 Tone Pro and 2
Tech Pro tiles (which show the pimKey itself, so add nothing), and 36 that show some other code:
the 34 Dry and Spray SVG placeholders and two Technical Crackle swatches. Those codes are old ones
(Etherium Blue's `99189952005` and Chaos Black's `99209999042` are "Old Product Code" rows of GW's
code-change sheet), and one spray's (`60249999620_Spray_...svg`) collides with a White Dwarf
issue's code.

## Refresh: a cached detail is fetched again when its listing changes

Each parsed detail records the listing it was fetched for: the roster's pimKey, the tile's file
name and the hit's `version`. A slug whose current pimKey or tile differs is queued again, after
the new and retry slugs and under the same budget. While a re-coded listing waits for that
refresh, its cached detail is kept in the cursor but not emitted: a record fetched for another
product code could state another pot size.

A refresh that fails -- a 404, a server error, a record that no longer parses -- keeps the cached
detail: it is the only copy of GW's `productLaunchDate` and of the sizes only `features[]` states
(the 400ml spray cans), and evidence keeps a hint only while a run emits it. The failure counts
`refreshMisses` against the listing it was tried for; after REFRESH_MISS_CAP of them the slug is
not refetched, and keeps its record, until that listing changes again. Other fetch errors (a
throttle, a network fault) change nothing and the slug stays queued.

The first 404 of a run probes the buildId again. A deploy between the run's probe and its fetches
404s every remaining detail, a stale index entry only its own, so if the buildId moved the fetch
is retried once and the rest of the run uses the new id. If that probe fails, the run cannot tell
the two apart: it stops fetching and leaves the rest of the queue as it was.

A slug given up on (a 404, or DETAIL_MISS_CAP parse misses) records the listing it failed for,
and is queued again, as a fresh start, when that listing changes: a re-code or a new tile is
exactly when a missing detail may have appeared.

`version` alone is NOT a refresh trigger unless the descriptor sets `scope.detailRefresh:
version`. It moves far more often than a listing changes: Tone Pro launched 2026-10-24 and its
150 hits already sat at versions 597-8,093 on 2026-12-19 (median across all 477: 18,781), roughly
10-150 bumps a day, so triggering on it would re-fetch nearly every detail every week -- about
200 MB.

## Liveness

Presence in the roster is the liveness signal. `full_sweep` is True when the roster was
enumerated completely: the census counted as many paints as the roster returned, Algolia did
not cap the page, and every hit carried the product code, name and slug an observation needs.
The detail queue plays no part, so a budgeted run is still a full sweep, a paint GW delists
decays through the normal miss-streak path (`missStreak` counts the weekly runs it has been
absent), and the runner's `maxDropPct` guards every complete run. It is False when nothing was
observed, so an unattributable run can never decay the whole source.

The third condition is deliberately stricter than issue #252's spec (section 1.5), which asks
only that the census match the hits seen. A hit skipped for want of a code still counts as seen
there, so a run that skipped one would be a full sweep that raises the `missStreak` of the paint
that hit really is, and three weeks of a parser fault would read as GW delisting it.

A run that is not a full sweep says nothing about the slugs it did not see, so it carries their
cached details (and pending entries) forward untouched; only a full sweep prunes a slug that has
left the roster.

Cursor schema. It holds only what `_next/data` said, the listing each record was fetched (or
last tried) for, and the miss counts; `volumeSource` is derived at emission, not stored, so
changing the precedence never requires a re-fetch:

    {
      "buildId": "<last discovered>",                 # honesty/debug only, never reused as input
      "details": {"<slug>": {"volumeMl": ..., "launchDate": ..., "lastChanceToBuy": ...,
                             "pimKey": ...,           # keys present only when GW stated them
                             "listing": {"pimKey": ..., "imageFile": ..., "version": ...},
                             "refreshMisses": <n>,    # only after a failed refresh, with the
                             "refreshListing": {...}} #   listing that refresh was tried for
                  | {"detailMisses": <n>,             # never parsed: unparseable, or a 404
                     "listing": {...}}},              #   the listing it last failed for
      "pending_details": ["<slug>", ...]              # new slugs not yet fetched, and retries
    }

A record cached before `listing` existed is compared by its own `pimKey`; a miss record without
one stays as it is.
"""
from __future__ import annotations

import html
import json
import re
from collections import Counter
from urllib.parse import urlencode

from warhub_acquisition.acquire.client import FetchError, PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.acquire.strategies.algolia import (
    ALGOLIA_HEADERS,
    INDEX_NAME,
    MULTI_QUERY_URL,
    PAGINATION_CAP,
    SITE_BASE,
    _availability,
)
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

EXTRACTOR = "gw-webstore-paints@1"

# The storefront index's own product-type facet. `productType:paint` is GW's classification, not
# ours -- it is what the site's /plp?paintType=... pages filter on. GW's paint SETS are
# `productType:boxedSet` and never match it.
PAINT_FILTER = "productType:paint"

# The census facets: GW's own counts per range, colour family, status code and stock flag, checked
# against the hits the roster query returns (stats.facet_mismatches). Named, never "*": that
# also returns one facet value per sku and per category page (477 and 510 values on 2026-12-19).
ROSTER_FACETS = ("paintType", "paintColourRange", "statusCode", "isInStock")

# One page of the most Algolia returns to plain pagination. A paint population larger than this
# cannot be enumerated by this query at all, and is reported as capped rather than truncated
# silently.
ROSTER_HITS_PER_PAGE = PAGINATION_CAP

# Same rationale as mr_hobby.DETAIL_MISS_CAP: markup drift on one product must not keep its slug
# queued forever. Fetch ERRORS deliberately don't count -- they stay queued and retry.
DETAIL_MISS_CAP = 3

# Failed refreshes (a 404, a server error, a parse miss) of a cached detail, per listing, before
# the slug stops being refetched. Three weekly runs: a deploy race or a stale index entry gets the
# same chances a parse miss does, and a dead route stops costing a 420 KB fetch a week. The cached
# record is kept either way.
REFRESH_MISS_CAP = 3

# `scope.detailRefresh`: what makes a cached detail stale. `code` (the default): the listing's
# product code or tile changed. `version`: any change to the hit's version counter as well.
DETAIL_REFRESH_MODES = ("code", "version")

# A buildId that cannot be a real one, so the 404 it provokes is deterministic rather than a race
# against a real deploy. Next.js build ids are opaque tokens; "0" has never been issued as one.
_INVALID_BUILD_ID = "0"
_BUILD_ID_PROBE_SLUG = "_"
_BUILD_ID_RE = re.compile(r'"buildId"\s*:\s*"([A-Za-z0-9_-]+)"')

# `prod4210388-99189956061` -> `99189956061`. Anchored to end-of-string and to exactly 11 digits
# (games-workshop's codePattern in taxonomy/manufacturers.yaml), so a shape change surfaces as a
# skipped row in stats rather than a bogus code.
_PIM_KEY_RE = re.compile(r"-(\d{11})$")

# How GW states a size in prose: "This paint is supplied in a 12ml pot." (descriptions) and
# "Warhammer paint designed for advanced performance in a 12ml pot" (Tone Pro features).
_IN_A_POT = r"\bin\s+an?\s+(\d+(?:\.\d+)?)\s*ml\s+(?:pot|can|bottle|tub)\b"

# GW's spec lines: "Pot size: 12ml" for pots, "Can size: 400ml" for sprays, or the prose form above.
# Nothing else in features[] is a volume.
_FEATURE_SIZE_RE = re.compile(
    r"\b(?:pot|can|bottle|tub)\s*size\s*:\s*(\d+(?:\.\d+)?)\s*ml\b|" + _IN_A_POT, re.I
)
_DESCRIPTION_SIZE_RE = re.compile(_IN_A_POT, re.I)

# The size GW encodes into its own CDN filename. Delimiter is `_` or `-`; the trailing guard is
# what makes `..._12ML_ALT.jpg` and `...-12ml-Pink-Horror-v2.jpg` both parse while refusing to
# read a digit run that merely happens to precede the letters "ml" inside a word (`_18MLa.jpg`).
_IMAGE_SIZE_RE = re.compile(r"[_-](\d+(?:\.\d+)?)\s*ml(?![a-z0-9])", re.I)

# A tile name that opens with a Warhammer Colour ROW/JUC code pair. Both codes must share their
# last nine digits; the caller checks that, since a regex backreference cannot skip the prefix.
_IMAGE_CODE_PAIR_RE = re.compile(r"^(99\d{9})_(56\d{9})_")

# GW names every Tone Pro pot `Tone Pro: <group> <tone>`, tone 1 (darkest) to 5 (lightest).
_TONE_PRO_NAME_RE = re.compile(r"^Tone Pro:\s+(?P<group>.+?)\s+(?P<tone>[1-5])$")

_TAG_RE = re.compile(r"<[^>]+>")

# Path to the commercetools record inside the Next.js page payload.
_PRODUCT_PATH = ("pageProps", "context", "productInformation", "inStore", "product")


def _dig(payload: object, path: tuple[str, ...]) -> object:
    for key in path:
        if not isinstance(payload, dict):
            return None
        payload = payload.get(key)
    return payload


def _localised(value: object) -> object:
    """commercetools stores most attributes as `{"en-GB": ...}`; a few are bare scalars."""
    if isinstance(value, dict) and "en-GB" in value:
        return value["en-GB"]
    return value


def _clean_name(raw: object) -> str | None:
    """Collapse internal whitespace -- GW ships at least one double-spaced name
    ("Shade:  Kroak Green"), which would otherwise not match anything else GW publishes."""
    text = re.sub(r"\s+", " ", str(raw or "")).strip()
    return text or None


def _plain_text(raw: object) -> str:
    """Markup-free, entity-decoded, whitespace-collapsed text (descriptions are HTML)."""
    text = html.unescape(_TAG_RE.sub(" ", str(raw or "")))
    return re.sub(r"\s+", " ", text).strip()


def _as_number(raw: str) -> float | int:
    parsed = float(raw)
    return int(parsed) if parsed.is_integer() else parsed


def _pim_key(sku: object) -> str | None:
    match = _PIM_KEY_RE.search(str(sku or ""))
    return match.group(1) if match else None


def _listing_key(sku: str, pim_key: str) -> str | None:
    """`prod4960241-99189953062` -> `prod4960241`: the listing, without the code GW re-codes."""
    suffix = f"-{pim_key}"
    key = sku[: -len(suffix)] if sku.endswith(suffix) else ""
    return key or None


def _basename(image_path: object) -> str:
    """The file name only: directory segments carry render sizes (`/920x950/`), never data."""
    return str(image_path or "").rsplit("/", 1)[-1]


def _volume_from_image(image_path: object) -> float | int | None:
    """GW's own CDN filename, read from the BASENAME only: the directory segments carry image
    dimensions (`/920x950/`) that must never be mistaken for a volume."""
    match = _IMAGE_SIZE_RE.search(_basename(image_path))
    return _as_number(match.group(1)) if match else None


def _volume_from_features(features: object) -> float | int | None:
    for feature in features if isinstance(features, list) else []:
        match = _FEATURE_SIZE_RE.search(_plain_text(_localised(feature)))
        if match is not None:
            return _as_number(match.group(1) or match.group(2))
    return None


def _volume_from_description(description: object) -> float | int | None:
    match = _DESCRIPTION_SIZE_RE.search(_plain_text(description))
    return _as_number(match.group(1)) if match else None


def _image_codes(image_path: object) -> dict[str, str] | None:
    """`{row, juc}` from a tile name opening with a ROW/JUC pair of the same code, else None.

    Never a code from a tile name holding ONE code: those show old, superseded or colliding
    codes (see the module docstring)."""
    match = _IMAGE_CODE_PAIR_RE.match(_basename(image_path))
    if match is None or match.group(1)[2:] != match.group(2)[2:]:
        return None
    return {"row": match.group(1), "juc": match.group(2)}


def _tone_pro(name: str) -> tuple[str, int] | None:
    match = _TONE_PRO_NAME_RE.match(name)
    return (match.group("group"), int(match.group("tone"))) if match else None


def _flag(value: object) -> bool | None:
    """commercetools ships these booleans as the STRINGS "true"/"false"; Algolia ships real
    bools. Anything else (absent, empty, unexpected) is None -- never silently False."""
    if isinstance(value, bool):
        return value
    text = str(value or "").strip().lower()
    return True if text == "true" else False if text == "false" else None


def _facet_value(value: object) -> str:
    """A hit attribute as Algolia spells it in a facet: booleans become "true"/"false"."""
    if isinstance(value, bool):
        return "true" if value else "false"
    return str(value)


def _facet_mismatches(facets: dict[str, dict[str, int]], hits: list[dict]) -> int:
    """(facet, value) pairs whose census count differs from the count over the enumerated hits.

    Both answers come from one request under one filter, so any disagreement means the roster
    query did not return what the index holds, or a census attribute was renamed."""
    mismatches = 0
    for facet in ROSTER_FACETS:
        counted: Counter[str] = Counter()
        for hit in hits:
            raw = hit.get(facet)
            values = raw if isinstance(raw, list) else [raw]
            counted.update(_facet_value(value) for value in values if value not in (None, ""))
        census = facets.get(facet, {})
        mismatches += sum(
            1 for value in set(census) | set(counted) if census.get(value, 0) != counted[value]
        )
    return mismatches


def _detail_refresh_by_version(descriptor: SourceDescriptor) -> bool:
    mode = str(descriptor.scope.get("detailRefresh") or "code")
    if mode not in DETAIL_REFRESH_MODES:
        raise ValueError(
            f"{descriptor.id}: scope.detailRefresh must be one of {list(DETAIL_REFRESH_MODES)}, "
            f"got {mode!r}"
        )
    return mode == "version"


def _listing_snapshot(entry: dict) -> dict:
    """The roster's view of a listing, recorded with the detail fetched (or tried) for it."""
    snapshot = {"pimKey": entry["pimKey"], "imageFile": entry["imageFile"], "version": entry["version"]}
    return {key: value for key, value in snapshot.items() if value is not None}


def _listing_changed(snapshot: object, entry: dict, by_version: bool) -> bool:
    """True when the roster's listing differs from a recorded snapshot: another product code,
    another tile, or (only when `by_version`) another version. No snapshot: nothing to compare."""
    if not isinstance(snapshot, dict):
        return False
    if snapshot.get("pimKey") != entry["pimKey"] or snapshot.get("imageFile") != entry["imageFile"]:
        return True
    return by_version and snapshot.get("version") != entry["version"]


def _fetched_for_code(recorded: dict) -> str | None:
    """The product code the roster listed when this detail was fetched (a record cached before
    listings were recorded answers with its own pimKey)."""
    listing = recorded.get("listing")
    if isinstance(listing, dict):
        code = listing.get("pimKey")
    else:
        code = recorded.get("pimKey")
    return str(code) if code else None


def _detail_is_stale(recorded: dict, entry: dict, by_version: bool) -> bool:
    """True when the listing changed since its detail was fetched."""
    listing = recorded.get("listing")
    if isinstance(listing, dict):
        return _listing_changed(listing, entry, by_version)
    # Cached before listings were recorded: its own code is all there is to compare.
    code = _fetched_for_code(recorded)
    return code is not None and code != entry["pimKey"]


def _is_parsed(recorded: object) -> bool:
    """A cached detail GW's record yielded fields for, as opposed to a miss record."""
    return isinstance(recorded, dict) and not recorded.get("detailMisses")


def _refresh_misses(recorded: dict, entry: dict, by_version: bool) -> int:
    """Failed refreshes of a cached detail for the listing the roster shows now: they start again
    from 0 once the listing moves on from the one they were tried for."""
    misses = int(recorded.get("refreshMisses") or 0)
    if misses and _listing_changed(recorded.get("refreshListing"), entry, by_version):
        return 0
    return misses


def _discover_build_id(client: PoliteClient, base_url: str) -> str:
    """Read the current Next.js buildId out of the 404 page a bad buildId provokes.

    This is the only route to it: every HTML page on the site is bot-walled (see the module
    docstring), so `__NEXT_DATA__` cannot be read from a real page. The 404 body is Next.js's own
    error page and embeds the live buildId in its `__NEXT_DATA__` and its `/_next/static/<id>/`
    asset URLs.
    """
    url = f"{base_url}/_next/data/{_INVALID_BUILD_ID}/en-GB/shop/{_BUILD_ID_PROBE_SLUG}.json"
    response = client.get_response(url, allow_statuses=(404,))
    match = _BUILD_ID_RE.search(response.text)
    if match is None:
        raise FetchError(url, response.status_code)
    return match.group(1)


def _fetch_detail(
    client: PoliteClient, base_url: str, build_id: str, slug: str
) -> tuple[object, FetchError | None]:
    """One `_next/data` product record: (payload, None), or (None, the error)."""
    try:
        return client.get_json(f"{base_url}/_next/data/{build_id}/en-GB/shop/{slug}.json"), None
    except FetchError as error:
        return None, error


def _volume_claims(detail: dict, hit: dict, image_path: object) -> dict[str, float | int]:
    """Every size GW states for one paint, in precedence order: the detail's spec line, the hit's
    description, the tile name."""
    claims = {
        "features": detail.get("volumeMl"),
        "description": _volume_from_description(hit.get("description")),
        "image": _volume_from_image(image_path),
    }
    return {source: volume for source, volume in claims.items() if volume is not None}


def _parse_detail(payload: object) -> dict:
    """Pull the fields Algolia does not carry out of one `_next/data` product record.

    Empty dict = parse miss (no product record, or a record with no attributes) -- counted
    against DETAIL_MISS_CAP by the caller.
    """
    variant = _dig(payload, (*_PRODUCT_PATH, "masterData", "current", "masterVariant"))
    if not isinstance(variant, dict):
        return {}
    raw_attributes = variant.get("attributesRaw")
    if not isinstance(raw_attributes, list):
        return {}
    attributes = {
        str(entry.get("name")): entry.get("value")
        for entry in raw_attributes
        if isinstance(entry, dict) and entry.get("name")
    }
    if not attributes:
        return {}

    fields: dict[str, object] = {}
    volume = _volume_from_features(_localised(attributes.get("features")))
    if volume is not None:
        fields["volumeMl"] = volume
    launch = str(_localised(attributes.get("productLaunchDate")) or "").strip()
    if launch:
        # "2022-05-28 00:00:00" -> "2022-05-28". GW states a date; the 00:00:00 is padding, and
        # every non-midnight value observed is a CMS edit timestamp, not a launch time.
        fields["launchDate"] = launch.split(" ", 1)[0]
    last_chance = _flag(_localised(attributes.get("lastChanceToBuy")))
    if last_chance is not None:
        fields["lastChanceToBuy"] = last_chance
    pim_key = _localised(attributes.get("pimKey"))
    if pim_key:
        fields["pimKey"] = str(pim_key)
    return fields


def _roster_request() -> dict:
    """The multi-query body: a census of the paint population, then the whole roster."""
    common = {"query": "", "filters": PAINT_FILTER, "analytics": "false", "clickAnalytics": "false"}
    census = {
        **common,
        "hitsPerPage": 0,
        "facets": json.dumps(list(ROSTER_FACETS), separators=(",", ":")),
        "maxValuesPerFacet": 1000,
    }
    roster = {**common, "hitsPerPage": ROSTER_HITS_PER_PAGE, "page": 0, "attributesToHighlight": "[]"}
    return {
        "requests": [
            {"indexName": INDEX_NAME, "params": urlencode(census)},
            {"indexName": INDEX_NAME, "params": urlencode(roster)},
        ],
        "strategy": "none",
    }


def _fetch_roster(
    client: PoliteClient, stats: dict
) -> tuple[list[dict], dict[str, dict[str, int]], bool]:
    """Every `productType:paint` hit in GW's storefront index (sorted by objectID), the census
    facets, and whether Algolia capped the roster page."""
    payload = client.post_json(MULTI_QUERY_URL, _roster_request(), headers=ALGOLIA_HEADERS)
    stats["fetched_pages"] += 1
    results = payload.get("results") if isinstance(payload, dict) else None
    if not (isinstance(results, list) and len(results) == 2 and all(isinstance(r, dict) for r in results)):
        # The response shape broke. Observe nothing: minCount then fails the run loudly, which
        # never decays existing evidence (run_source checks the contract before any write).
        stats["roster_malformed"] = 1
        return [], {}, False
    census, roster = results

    # GW's own population count, the honesty baseline products_seen is measured against.
    reported = census.get("nbHits")
    if isinstance(reported, int):
        stats["reported_nbhits"] = reported
    raw_facets = census.get("facets")
    facets = {
        str(name): {str(value): count for value, count in values.items() if isinstance(count, int)}
        for name, values in (raw_facets.items() if isinstance(raw_facets, dict) else [])
        if isinstance(values, dict)
    }

    raw_hits = roster.get("hits")
    raw_hits = raw_hits if isinstance(raw_hits, list) else []
    hits_by_id: dict[str, dict] = {}
    for hit in raw_hits:
        if isinstance(hit, dict) and hit.get("objectID"):
            hits_by_id.setdefault(str(hit["objectID"]), hit)
    capped = False
    listed = roster.get("nbHits")
    if isinstance(listed, int) and listed > len(raw_hits):
        # More paints than one page can return: Algolia's pagination cap, not a short catalog.
        capped = True
        stats["enumeration_capped"] = 1
    return [hits_by_id[object_id] for object_id in sorted(hits_by_id)], facets, capped


def gw_webstore_paints_strategy(
    descriptor: SourceDescriptor,
    client: PoliteClient,
    cursor: dict,
    context: AcquireContext,
) -> StrategyResult:
    base_url = (descriptor.baseUrl or SITE_BASE).rstrip("/")
    by_version = _detail_refresh_by_version(descriptor)
    old_details: dict[str, dict] = dict(cursor.get("details") or {})
    old_pending: set[str] = set(cursor.get("pending_details") or [])

    stats = {
        "fetched_pages": 0,
        "products_seen": 0,
        "roster_malformed": 0,
        "enumeration_capped": 0,
        "facet_mismatches": 0,
        "skipped_unknown_vendor": 0,
        "skipped_no_product_code": 0,
        "duplicate_listings": 0,
        "details_fetched": 0,
        "detail_fetch_errors": 0,
        "detail_not_found": 0,
        "detail_parse_misses": 0,
        "build_id_discovery_failed": 0,
        "build_id_reprobes": 0,
        "build_id_changed": 0,
        "stale_details": 0,
        "stale_details_withheld": 0,
        "refresh_misses": 0,
        "refresh_given_up": 0,
        "absent_details_kept": 0,
        "pim_key_disagreements": 0,
        "volume_from_features": 0,
        "volume_from_description": 0,
        "volume_from_image": 0,
        "volume_missing": 0,
        "volume_sources_disagree": 0,
        "image_missing": 0,
        "lines_missing": 0,
        "colour_family_missing": 0,
        "tone_pro_names": 0,
        "image_code_pairs": 0,
        "image_codes_differ_from_sku": 0,
        "last_chance_to_buy": 0,
    }

    manufacturer_name = str(descriptor.scope.get("manufacturer") or "")
    manufacturer = (
        context.taxonomy.manufacturer_for_vendor(manufacturer_name) if manufacturer_name else None
    )

    hits, facets, enumeration_capped = _fetch_roster(client, stats)
    stats["products_seen"] = len(hits)
    if hits or facets:
        stats["facet_mismatches"] = _facet_mismatches(facets, hits)

    entries: dict[str, dict] = {}
    claimed_codes: set[str] = set()
    for hit in hits:
        sku = str(hit.get("sku") or hit.get("objectID") or "")
        pim_key = _pim_key(sku)
        name = _clean_name(hit.get("name"))
        slug = str(hit.get("slug") or "").strip()
        if pim_key is None or name is None or not slug:
            # No product code means no join key. Emitting a code-less paint would leave the roster
            # to match it by name, which is what GW's own code exists to avoid.
            stats["skipped_no_product_code"] += 1
            continue
        if slug in entries or pim_key in claimed_codes:
            # One observation per product code and one detail per slug: a second listing of either
            # would overwrite the first in evidence, so it is counted instead.
            stats["duplicate_listings"] += 1
            continue
        claimed_codes.add(pim_key)
        images = hit.get("images")
        image_path = images[0] if isinstance(images, list) and images and images[0] else None
        entries[slug] = {
            "hit": hit,
            "sku": sku,
            "pimKey": pim_key,
            "name": name,
            "slug": slug,
            "imagePath": image_path,
            "imageFile": _basename(image_path) or None,
            "version": hit.get("version"),
        }

    if manufacturer is None:
        # Same posture as mr_hobby/wp_rest_paints: an unattributable pinned vendor observes
        # nothing (and the descriptor's minCount then fails the run loudly) rather than emitting
        # manufacturer-less evidence.
        stats["skipped_unknown_vendor"] = len(entries)
        entries = {}

    # The roster alone decides this, before any detail is fetched (see Liveness): complete, not
    # capped, and every hit attributable -- the last a deliberate tightening of the census check.
    full_sweep = (
        bool(entries)
        and not enumeration_capped
        and stats["skipped_no_product_code"] == 0
        and stats.get("reported_nbhits") == stats["products_seen"]
    )

    # --- Detail queue: new slugs, then retries below the give-up cap, then listings that changed
    # since their record was written (a cached detail to refresh, or a miss record to start
    # again). One budget covers all three. ---
    new_candidates: list[str] = []
    retry_candidates: list[str] = []
    stale_candidates: list[str] = []
    for slug, entry in entries.items():
        recorded = old_details.get(slug)
        if recorded is None:
            (retry_candidates if slug in old_pending else new_candidates).append(slug)
        elif not _is_parsed(recorded):
            if _listing_changed(recorded.get("listing"), entry, by_version):
                # The 404 or the markup it failed on belonged to another listing: a fresh start,
                # even for a slug that was given up.
                stale_candidates.append(slug)
            elif recorded["detailMisses"] < DETAIL_MISS_CAP:
                retry_candidates.append(slug)
            # else: given up (a 404, or DETAIL_MISS_CAP parse misses) until its listing changes
        elif _detail_is_stale(recorded, entry, by_version):
            if _refresh_misses(recorded, entry, by_version) < REFRESH_MISS_CAP:
                stale_candidates.append(slug)
            else:
                stats["refresh_given_up"] += 1  # kept and still emitted; refetched on the next change
    stats["stale_details"] = len(stale_candidates)

    detail_queue = sorted(new_candidates) + sorted(retry_candidates) + sorted(stale_candidates)
    budget = context.budget
    to_fetch = detail_queue if budget is None else detail_queue[: max(budget, 0)]

    # Every cached record is carried forward, and a fetch below only ever replaces one: parsed
    # data must never be dropped because the budget did not reach its slug, a fetch failed, or a
    # partial roster did not show it. Only a full sweep prunes the slugs GW no longer lists.
    new_details: dict[str, dict] = {
        slug: record for slug, record in old_details.items() if not full_sweep or slug in entries
    }
    stats["absent_details_kept"] = sum(1 for slug in new_details if slug not in entries)

    build_id: str | None = None
    if to_fetch:
        try:
            build_id = _discover_build_id(client, base_url)
        except FetchError:
            # Detail data is an enrichment, not the point of the source: without a buildId every
            # roster observation is still emitted (with the description- or image-derived size),
            # the run degrades rather than fails, and the queue stays pending for next run.
            stats["build_id_discovery_failed"] = 1
            to_fetch = []

    refreshed: set[str] = set()
    reprobed = False
    for slug in to_fetch:
        entry = entries[slug]
        recorded = old_details.get(slug)
        stats["details_fetched"] += 1
        payload, error = _fetch_detail(client, base_url, build_id, slug)
        if error is not None and error.status == 404 and not reprobed:
            # The first 404 of the run: a deploy since the probe 404s every remaining detail, a
            # stale index entry only this one. Ask again, and retry once if the buildId moved.
            reprobed = True
            stats["build_id_reprobes"] = 1
            try:
                fresh_build_id = _discover_build_id(client, base_url)
            except FetchError:
                # No way to tell the two apart: this slug and the rest keep their records and
                # their place in the queue.
                stats["build_id_discovery_failed"] = 1
                break
            if fresh_build_id != build_id:
                stats["build_id_changed"] = 1
                build_id = fresh_build_id
                payload, error = _fetch_detail(client, base_url, build_id, slug)

        if error is None:
            parsed = _parse_detail(payload)
            if parsed:
                new_details[slug] = {**parsed, "listing": _listing_snapshot(entry)}
                refreshed.add(slug)
                continue
            stats["detail_parse_misses"] += 1
        elif error.status == 404:
            stats["detail_not_found"] += 1
        else:
            stats["detail_fetch_errors"] += 1
            server_error = error.status is not None and error.status >= 500
            if not (server_error and _is_parsed(recorded)):
                # A throttle or a network fault says nothing about the slug, and neither does a
                # server error on a slug with no detail yet: its record stands and it stays
                # queued. Transient fetch errors never count against the miss cap.
                continue

        snapshot = _listing_snapshot(entry)
        if _is_parsed(recorded):
            # A failed refresh keeps what GW said last time; the miss is counted against the
            # listing it was tried for.
            stats["refresh_misses"] += 1
            new_details[slug] = {
                **recorded,
                "refreshMisses": _refresh_misses(recorded, entry, by_version) + 1,
                "refreshListing": snapshot,
            }
        elif error is not None:
            # Only a 404 gets here for a slug with no detail, and the run's first 404 re-checked
            # the buildId: a definitive absence (a stale index entry), not a transient fault. Give
            # up now, until the listing changes. The roster hit still observes the product.
            new_details[slug] = {"detailMisses": DETAIL_MISS_CAP, "listing": snapshot}
            refreshed.add(slug)
        else:
            misses = 0
            if recorded is not None and not _listing_changed(recorded.get("listing"), entry, by_version):
                misses = int(recorded.get("detailMisses") or 0)
            new_details[slug] = {"detailMisses": misses + 1, "listing": snapshot}

    observations: list[Observation] = []
    for slug in sorted(entries):
        entry = entries[slug]
        hit = entry["hit"]
        detail = new_details.get(slug) or {}
        if detail.get("detailMisses"):
            detail = {}
        elif detail and _fetched_for_code(detail) not in (None, entry["pimKey"]):
            # Fetched for another product code and not refreshed yet: it may describe another
            # pot, so it waits in the cursor for its refresh instead of reaching evidence.
            stats["stale_details_withheld"] += 1
            detail = {}

        # Integrity guard, not a fallback: the search index and the product record are two GW
        # systems, and the source rests on their product codes being the same number. They agreed
        # 331/331 on 2026-08-01. If that ever stops being true the roster code is still what is
        # emitted (it is the one the roster is keyed by) and the disagreement surfaces in health
        # rather than silently picking a winner.
        if detail.get("pimKey") and str(detail["pimKey"]) != entry["pimKey"]:
            stats["pim_key_disagreements"] += 1

        hints: dict[str, object] = {"category": "paint"}
        raw_types = hit.get("paintType")
        paint_types = [
            str(value) for value in (raw_types if isinstance(raw_types, list) else [raw_types]) if value
        ]
        if paint_types:
            hints["line"] = paint_types[0]
            hints["lines"] = sorted(set(paint_types))
        else:
            stats["lines_missing"] += 1
        if hit.get("paintColourRange"):
            hints["colourFamily"] = str(hit["paintColourRange"])
        else:
            stats["colour_family_missing"] += 1
        tone = _tone_pro(entry["name"])
        if tone is not None:
            hints["toneGroup"], hints["tone"] = tone
            stats["tone_pro_names"] += 1

        # features[] names the source when it speaks: it is GW's spec block, and it is the only
        # place a spray states 400ml. Two GW statements of different sizes settle nothing.
        claims = _volume_claims(detail, hit, entry["imagePath"])
        if len(set(claims.values())) > 1:
            hints["volumeClaims"] = claims
            stats["volume_sources_disagree"] += 1
        elif claims:
            volume_source, volume = next(iter(claims.items()))
            hints["volumeMl"] = volume
            hints["volumeSource"] = volume_source
            stats[f"volume_from_{volume_source}"] += 1
        else:
            stats["volume_missing"] += 1

        codes = _image_codes(entry["imagePath"])
        if codes is not None:
            hints["imageCodes"] = codes
            stats["image_code_pairs"] += 1
            if codes["row"] != entry["pimKey"]:
                stats["image_codes_differ_from_sku"] += 1
        listing_key = _listing_key(entry["sku"], entry["pimKey"])
        if listing_key:
            hints["listingKey"] = listing_key

        if detail.get("launchDate"):
            hints["launchDate"] = detail["launchDate"]
        # Algolia and the product record agree on this flag; prefer the record when fetched.
        last_chance = detail.get("lastChanceToBuy")
        if last_chance is None:
            last_chance = _flag(hit.get("isLastChanceToBuy"))
        if last_chance is not None:
            hints["lastChanceToBuy"] = last_chance
            if last_chance:
                stats["last_chance_to_buy"] += 1
        while_stocks = _flag(hit.get("isAvailableWhileStocksLast"))
        if while_stocks is not None:
            hints["availableWhileStocksLast"] = while_stocks
        if hit.get("statusCode"):
            hints["statusCode"] = str(hit["statusCode"])

        price = hit.get("price")
        image_path = entry["imagePath"]
        image_url = None
        if isinstance(image_path, str):
            image_url = image_path if image_path.startswith("http") else f"{base_url}{image_path}"
        else:
            stats["image_missing"] += 1  # still observed; the contract's imageUrl rate bounds these
        observations.append(
            Observation(
                key=f"{descriptor.id}:{entry['pimKey']}",
                url=f"{base_url}/en-GB/shop/{slug}",
                manufacturer=manufacturer,
                name=entry["name"],
                sku=entry["pimKey"],
                priceGbp=(
                    float(price)
                    if isinstance(price, (int, float)) and not isinstance(price, bool)
                    else None
                ),
                imageUrl=image_url,
                availability=_availability(hit),
                hints=hints,
                firstSeen=context.run_date,
                lastSeen=context.run_date,
                extractor=EXTRACTOR,
            )
        )

    # Bookkeeping only: new slugs not fetched yet, and retries. Stale slugs need no entry -- their
    # cached record keeps them stale until a refresh lands. Like the details, the entries of slugs
    # a partial roster did not show are kept.
    pending = set(new_candidates + retry_candidates) - refreshed
    if not full_sweep:
        pending |= old_pending - set(entries)
    pending_details = sorted(pending)

    new_cursor: dict = {"details": new_details, "pending_details": pending_details}
    if build_id is not None:
        new_cursor["buildId"] = build_id

    return StrategyResult(
        observations=observations,
        full_sweep=full_sweep,
        stats=stats,
        cursor=new_cursor,
    )


STRATEGIES["gw-webstore-paints"] = gw_webstore_paints_strategy
