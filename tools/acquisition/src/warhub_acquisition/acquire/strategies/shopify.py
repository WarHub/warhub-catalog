"""Shopify strategy: bulk /products.json enumeration + budgeted per-handle barcode fetch.

Cursor schema (as-built -- see task-5-report.md for the full rationale):

    {
      "updated_at": {
        "<handle>": {
          "updatedAt": "<bulk updated_at ISO>",
          "ean": "<digits>",          # present only once a barcode has been confirmed
          "detailMisses": <int>,      # present only while ean is unknown and count > 0
        }
      },
      "pending_details": ["<handle>", ...],
    }

`last_good_count` / `last_run_date` are added by `run_source`, never written here.

Deviation from the brief's literal `"updated_at": {handle: iso}` shape: strategies never see the
EvidenceStore (only `(descriptor, client, cursor, context)`), and `EvidenceStore.upsert` fully
replaces a record except firstSeen/lastSeen. A bulk-only candidate that omits `ean` for a handle
whose ean is already known -- because this run's budget didn't reach it -- would silently WIPE
that ean on upsert. Storing the ean itself (not just the timestamp) inside the cursor's
`updated_at` map lets every run's candidate carry forward a previously-confirmed ean without a
fresh detail fetch, closing that data-loss hole while keeping the same two top-level keys/intent.

Give-up mechanism (task 7): a detail fetch that SUCCEEDS but finds no barcode increments the
handle's `detailMisses`. At `detailMisses >= DETAIL_MISS_CAP` the handle stops entering the
missing-ean queue bucket -- it is still enumerated and observed every run (bulk data only), just
never re-fetched for a detail page again. A bulk `updated_at` change newer than what's recorded
resets `detailMisses` to 0 (the product changed upstream -- worth re-checking regardless of past
misses) and re-queues the handle via the existing staleness bucket. `FetchError` never touches
`detailMisses` (transient, handled entirely by the pre-existing preserve-on-error path).

`full_sweep` is true when the listing was read to its empty last page, whatever is left in the
detail queue: every product is observed from the listing, so one that is not in it is one the store
has dropped. Until 2026-12-23 it also waited for the queue to empty. A store that throttles its
detail pages never empties it, so no dropped product was ever marked: 353 of mfr-steamforged's 598
rows and 248 of mfr-wyrd-store's 865 had left their store and were still published as current. A
listed product whose vendor this source does not take is returned as `listed`, never as missed.

`scope.manufacturer` names the maker of everything in a maker's own store that uses the vendor field
for something else: TTCombat's holds the game or the scenery line.

`scope.variants: true` reads a product sold in variants as its variants, each with its own number,
barcode and picture: TTCombat sells the 62 miniatures of one gang as one product with a miniature to
choose. Each is a row of its own, `<handle>?variant=<id>`, under both names, the product's and what is
chosen. A product whose variants share one number stays one row.

`scope.tags` takes only listings with one of these tags, beside those of `scope.vendors`: Elrik's Hobbies
marks what it has of Secret Weapon's range with one. `scope.barcodeOf`, a regex, says which of a shop's
barcodes are one: the same shop gives every article without a barcode an eight-digit number of its own.

`scope.contents` with `scope.contentsOf` keeps what a boxed paint set holds (extract.py::box_contents).
"""
import re

from warhub_acquisition.acquire.client import FetchError, PoliteClient
from warhub_acquisition.acquire.extract import box_contents
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

EXTRACTOR = "shopify@1"
PAGE_LIMIT = 250
DETAIL_MISS_CAP = 3

# Shopify's /products.json enforces a platform-wide cap: any request where page * limit
# exceeds 25000 fails with HTTP 400 ("Page * Limit exceeds the 25000 limit."), regardless of
# how many products the store actually has. Live-verified twice against ret-tistaminis
# (>25k products): enumeration never reaches an empty page before the cap, so it must stop
# itself at the last in-bounds page rather than let the 400 kill the whole source.
PLATFORM_MAX_PAGES = 25_000 // PAGE_LIMIT

_PRICE_FIELDS = {"gbp": "priceGbp", "usd": "priceUsd", "eur": "priceEur", "cad": "priceCad"}


def _price_field(currency: object) -> str:
    return _PRICE_FIELDS.get(str(currency).casefold(), "priceGbp")


def list_price(variant: dict) -> float | None:
    """What a variant costs when it is not on sale. The published price is the maker's list price, and a shop
    that sells below it states it as `compare_at_price`: Warlord's whole shop was at 15% off on 2026-12-24.
    A `compare_at_price` below the price is the shop's mistake (TTCombat has one) and is not taken."""
    prices = []
    for field in ("price", "compare_at_price"):
        try:
            prices.append(float(variant.get(field) or ""))
        except (TypeError, ValueError):
            continue
    return max(prices, default=None) if variant.get("price") not in (None, "") else None


def _availability(variants: list[dict]) -> str | None:
    flags = [v["available"] for v in variants if isinstance(v, dict) and "available" in v]
    if not flags:
        return None
    return "in_stock" if any(flags) else "out_of_stock"


def _image_url(product: dict) -> str | None:
    images = product.get("images") or []
    if not images:
        return None
    first = images[0]
    if isinstance(first, dict):
        return first.get("src")
    return first if isinstance(first, str) else None


def _apply_hints(product: dict, mapping: dict) -> tuple[dict[str, object], int]:
    """Map bulk product_type/tags -> gameSystem/faction/category via the source's mapping file.

    Never guesses: a product_type/tags value with no entry in the mapping is counted (not
    hinted). Faction match is the first tag (in sorted order, for determinism) present in the
    faction map.

    `category` is read from the SAME product_type value as gameSystem, because a Shopify
    product_type is whatever the store chose to put there and different stores use it for
    different axes: steamforged.com's values name game lines, warmachine.gg's name formats
    ("Miniatures", "Paint", "Digital Download"). A store answering the format question cannot
    also answer the game-system one, so the two maps are independent and a product_type present
    in neither still counts as unmapped exactly once (against gameSystem, as before).

    Without this, resolve/attributes.py defaults `category` to "miniatures" and a store's paint
    range publishes as miniatures -- the same mislabel the GW trade rows carried until their
    `Range` column was read for a category.
    """
    hints: dict[str, object] = {}
    unmapped = 0
    gs_map = mapping.get("gameSystem") or {}
    faction_map = mapping.get("faction") or {}
    category_map = mapping.get("category") or {}

    product_type = product.get("product_type") or ""
    if product_type:
        slug = gs_map.get(product_type)
        if slug:
            hints["gameSystem"] = slug
        else:
            unmapped += 1
        category = category_map.get(product_type)
        if category:
            hints["category"] = category

    tags = product.get("tags") or []
    faction_slug = None
    for tag in sorted(tags):
        if tag in faction_map:
            faction_slug = faction_map[tag]
            break
    if faction_slug:
        hints["faction"] = faction_slug
    elif tags:
        unmapped += 1

    # THE STORE'S OWN TAXONOMY, VERBATIM, whether or not this file maps any of it.
    #
    # Until 2026-08-21 this function returned ONLY its mapped output and the raw values were
    # dropped on the floor. That made categorization an acquire-time decision baked into evidence:
    # a mapping table could not be authored offline (the values it would map were recorded
    # nowhere), and no improved rule could ever be applied to observations already harvested. It
    # is why 93.6% of the catalog's `category` rests on no evidence while the stores themselves
    # publish a usable taxonomy -- mfr-warlord-store's own mapping file documents 84 live
    # product_type values including "Paint", "Terrain", "Rules & Books" and "Ticket", none of which
    # this repo has ever stored.
    #
    # NOT A NEW REQUEST. Both values come off the bulk `/products.json` page this strategy already
    # enumerates in full every run ("Enumerate: always full, cheap pages" below), so capture costs
    # zero extra fetches and lands on the next nightly for every source.
    #
    # Shape copied from the paint sibling `shopify_paints.py`, which has stored exactly these keys
    # since it was written -- sorted `tags` for determinism, `productType` verbatim. Two strategies
    # answering the same question must answer it identically or a shared rule cannot read both.
    #
    # `vendor` is captured too and is NOT redundant with `Observation.manufacturer`: manufacturer
    # is the RESOLVED slug (taxonomy.manufacturer_for_vendor), while this is the string the store
    # actually wrote. The distinction is load-bearing here -- ret-tistaminis tags brand-and-format
    # together ("Warlord-BLISTER", "GW-OOP"), so the raw vendor carries a form signal the resolved
    # slug has already discarded.
    #
    # Nothing reads these yet. `resolve/attributes.py::_HINT_FIELDS` folds a fixed tuple that does
    # not include them, so this adds facts to the ledger and changes no published record.
    if product_type:
        hints["productType"] = product_type
    if tags:
        hints["tags"] = sorted(str(tag) for tag in tags)
    vendor = product.get("vendor")
    if vendor:
        hints["vendor"] = str(vendor)

    return hints, unmapped


def _variants(handle: str, product: dict) -> dict[str, dict]:
    """The product as its variants, by `<handle>?variant=<id>`, or as itself when they are one article."""
    variants = [v for v in product.get("variants") or [] if v.get("sku")]
    if len({v["sku"] for v in variants}) < 2:
        return {handle: product}
    rows = [
        {
            **product,
            "handle": f"{handle}?variant={v['id']}",
            "title": f"{product['title']}: {v['title']}",
            "variants": [v],
            "images": [v["featured_image"]] if v.get("featured_image") else product.get("images"),
        }
        for v in variants
    ]
    return {row["handle"]: row for row in rows}


def _extract_barcode(detail: dict, variant_id: str | None = None) -> str | None:
    """First non-empty variant barcode, digits-only after strip, or that of the one variant asked for.
    Validation stays downstream."""
    for variant in detail.get("variants") or []:
        if variant_id and str(variant.get("id")) != variant_id:
            continue
        barcode = variant.get("barcode") if isinstance(variant, dict) else None
        if barcode:
            digits = "".join(ch for ch in str(barcode) if ch.isdigit())
            if digits:
                return digits
    return None


def _build_candidate(
    descriptor: SourceDescriptor,
    product: dict,
    manufacturer: str,
    mapping: dict,
    ean: str | None,
    run_date: str,
) -> tuple[Observation, int]:
    handle = product["handle"]
    variants = product.get("variants") or []
    first_variant = variants[0] if variants else {}
    sku = first_variant.get("sku") or None

    price_kwargs: dict[str, object] = {}
    if (price := list_price(first_variant)) is not None:
        price_kwargs[_price_field(descriptor.scope.get("currency", "gbp"))] = price

    hints, unmapped = _apply_hints(product, mapping)
    hints |= box_contents(descriptor, {"name": product["title"]}, product.get("body_html"))

    observation = Observation(
        key=f"{descriptor.id}:{handle}",
        url=f"{descriptor.baseUrl}/products/{handle}",
        manufacturer=manufacturer,
        name=product["title"],
        sku=sku,
        ean=ean,
        imageUrl=_image_url(product),
        availability=_availability(variants),
        hints=hints,
        firstSeen=run_date,
        lastSeen=run_date,
        extractor=EXTRACTOR,
        **price_kwargs,
    )
    return observation, unmapped


def shopify_strategy(
    descriptor: SourceDescriptor,
    client: PoliteClient,
    cursor: dict,
    context: AcquireContext,
) -> StrategyResult:
    mapping = context.mappings.get(descriptor.id, {}) if context.mappings else {}
    old_updated_at: dict[str, dict] = dict(cursor.get("updated_at") or {})
    old_pending: set[str] = set(cursor.get("pending_details") or [])

    stats = {
        "fetched_pages": 0,
        "products_seen": 0,
        "details_fetched": 0,
        "barcodes_found": 0,
        "barcodes_not_taken": 0,
        "skipped_unknown_vendor": 0,
        "out_of_scope_vendor": 0,
        "unmapped_hints": 0,
        "detail_fetch_errors": 0,
        "details_throttled": 0,
        "enumeration_capped": 0,
        "enumeration_capped_by_400": 0,
    }

    # scope.maxEnumerationPages only ever LOWERS the platform cap -- it can never raise
    # enumeration past the 25k-product limit Shopify itself enforces.
    max_pages = PLATFORM_MAX_PAGES
    scoped_max_pages = descriptor.scope.get("maxEnumerationPages")
    if isinstance(scoped_max_pages, int):
        max_pages = min(max_pages, scoped_max_pages)

    # --- Enumerate: always full, cheap pages -- until an empty page or the platform cap. ---
    products: dict[str, dict] = {}
    page = 1
    enumeration_capped = False
    while page <= max_pages:
        try:
            payload = client.get_json("/products.json", params={"limit": PAGE_LIMIT, "page": page})
        except FetchError as error:
            if error.status == 400:
                # Defensive: a 400 mid-enumeration means the platform cap moved (or this store
                # is already past it on page 1). Treat exactly like reaching the cap cleanly --
                # never kill the whole source over it. A store that 400s on page 1 yields 0
                # observations, which fires the minCount contract loudly instead.
                stats["enumeration_capped_by_400"] += 1
                enumeration_capped = True
                break
            raise
        stats["fetched_pages"] += 1
        page_products = payload.get("products") if isinstance(payload, dict) else None
        page_products = page_products or []
        if not page_products:
            break
        for product in page_products:
            products[product["handle"]] = product
        page += 1
    else:
        # Loop exhausted max_pages without an empty page or a 400 -- enumeration hit the
        # platform (or scope-lowered) cap cleanly. The store almost certainly has more
        # products beyond this point that were never observed.
        enumeration_capped = True

    if enumeration_capped:
        stats["enumeration_capped"] = 1

    if descriptor.scope.get("variants"):
        products = {key: row for handle, product in products.items() for key, row in _variants(handle, product).items()}

    stats["products_seen"] = len(products)

    # --- Attribute manufacturer, bucket into priority classes for the detail queue. ---
    manufacturer_by_handle: dict[str, str] = {}
    new_candidates: list[str] = []
    missing_ean_candidates: list[str] = []
    stale_candidates: list[str] = []

    # Retailer allow-list (e.g. ret-goblingaming's scope.vendors: [Games Workshop]): when
    # declared, only these exact raw vendor strings are eligible at all -- applied BEFORE
    # taxonomy attribution, and counted separately from an ordinary unknown-vendor skip so a
    # health report can distinguish "not the brand this retailer source is scoped to" from "not
    # in the taxonomy anywhere." Manufacturer-kind sources (no scope.vendors) are unaffected.
    scope_vendors, scope_tags = descriptor.scope.get("vendors"), descriptor.scope.get("tags")

    def _in_scope(product: dict) -> bool:
        return (scope_vendors is None and scope_tags is None) or (
            (product.get("vendor") or "") in (scope_vendors or ())
            or not set(scope_tags or ()).isdisjoint(product.get("tags") or ())
        )

    for handle, product in sorted(products.items()):
        vendor = product.get("vendor") or ""
        if not _in_scope(product):
            stats["out_of_scope_vendor"] += 1
            continue
        manufacturer = context.taxonomy.manufacturer_for_vendor(str(descriptor.scope.get("manufacturer") or vendor))
        if manufacturer is None:
            stats["skipped_unknown_vendor"] += 1
            continue
        manufacturer_by_handle[handle] = manufacturer

        bulk_updated_at = product.get("updated_at") or ""
        recorded = old_updated_at.get(handle)
        if recorded is not None:
            if bulk_updated_at > recorded.get("updatedAt", ""):
                # Product changed upstream since the last recorded value -- worth re-checking
                # regardless of past misses (this is also where a capped-out handle's
                # detailMisses effectively resets: see the fetch-outcome branch below).
                stale_candidates.append(handle)
            elif not recorded.get("ean") and recorded.get("detailMisses", 0) < DETAIL_MISS_CAP:
                missing_ean_candidates.append(handle)
            # else: ean already known (nothing to do), or detailMisses hit the cap with an
            # unchanged updated_at -- given up, excluded from every queue bucket.
        elif handle in old_pending:
            missing_ean_candidates.append(handle)
        else:
            new_candidates.append(handle)

    kept_handles = set(manufacturer_by_handle)
    detail_queue = (
        sorted(new_candidates)
        + sorted(missing_ean_candidates)
        + sorted(stale_candidates, key=lambda h: old_updated_at[h].get("updatedAt", ""))
    )

    budget = context.budget
    to_fetch = detail_queue if budget is None else detail_queue[: max(budget, 0)]
    to_fetch_set = set(to_fetch)

    # Carry forward every already-known ean for a handle this run isn't (re)fetching --
    # never silently drop a confirmed ean just because the budget didn't reach it this run.
    new_updated_at: dict[str, dict] = {
        handle: old_updated_at[handle]
        for handle in kept_handles
        if handle in old_updated_at and handle not in to_fetch_set
    }

    refreshed_this_run: set[str] = set()
    details: dict[str, object] = {}  # the page of a product sold in variants is asked for once
    throttled = False
    for handle in to_fetch:
        if throttled:
            # Not asked for, so not an error: exactly what the budget does to the queue's tail.
            stats["details_throttled"] += 1
            if handle in old_updated_at:
                new_updated_at[handle] = old_updated_at[handle]
            continue
        product = products[handle]
        page, _, variant_id = handle.partition("?variant=")
        try:
            if page not in details:
                stats["details_fetched"] += 1
                detail = client.get_json(f"/products/{page}.js")
                if variant_id:
                    details[page] = detail
            else:
                detail = details[page]
        except FetchError as error:
            stats["detail_fetch_errors"] += 1
            # A 429 gets here only after the client has waited as long as the store asked, or as
            # long as it is allowed to. The store has answered for every page, not for this one, so
            # the rest of the queue waits for the next run. (On 2026-12-19, 655 of mfr-warmachine's
            # 663 detail requests failed one after another.) Any other failure is one page's own.
            throttled = error.ends_queue
            # A transient fetch failure must not destroy a previously-confirmed ean: preserve it
            # and leave the handle queued (via pending_details below) for a later run.
            if handle in old_updated_at:
                new_updated_at[handle] = old_updated_at[handle]
            continue

        bulk_updated_at = product.get("updated_at") or ""
        barcode = _extract_barcode(detail if isinstance(detail, dict) else {}, variant_id)
        if barcode and not re.fullmatch(str(descriptor.scope.get("barcodeOf") or r"\d+"), barcode):
            stats["barcodes_not_taken"] += 1
            barcode = None
        if barcode:
            stats["barcodes_found"] += 1
            new_updated_at[handle] = {"updatedAt": bulk_updated_at, "ean": barcode}
            refreshed_this_run.add(handle)
        else:
            # Detail fetch succeeded but no barcode -- any previously-known ean for this handle
            # is dropped (the live response is the freshest truth). Track/increment the give-up
            # counter: a bulk updated_at newer than what was last recorded resets it to 0 (fresh
            # start for a changed product) before this run's own miss brings it back to 1; an
            # unchanged updated_at just carries the prior count forward and increments it.
            previous = old_updated_at.get(handle)
            if previous is not None and bulk_updated_at <= previous.get("updatedAt", ""):
                misses = previous.get("detailMisses", 0)
            else:
                misses = 0
            new_updated_at[handle] = {"updatedAt": bulk_updated_at, "detailMisses": misses + 1}
            # not added to refreshed_this_run -- re-queues below via pending_details unless the
            # new count just hit the cap, in which case the classification loop above will
            # exclude it from every bucket on the NEXT run.

    observations: list[Observation] = []
    for handle in sorted(kept_handles):
        product = products[handle]
        ean = new_updated_at.get(handle, {}).get("ean")
        observation, unmapped = _build_candidate(
            descriptor, product, manufacturer_by_handle[handle], mapping, ean, context.run_date
        )
        stats["unmapped_hints"] += unmapped
        observations.append(observation)

    pending_details = sorted(set(detail_queue) - refreshed_this_run)
    # A cap-ended enumeration never saw the store's full population, so a product missing from it
    # may only lie past the platform cap.
    full_sweep = not enumeration_capped

    result_cursor = {
        "updated_at": new_updated_at,
        "pending_details": pending_details,
    }

    return StrategyResult(
        observations=observations,
        full_sweep=full_sweep,
        stats=stats,
        cursor=result_cursor,
        listed=frozenset(f"{descriptor.id}:{handle}" for handle in products),
    )


STRATEGIES["shopify"] = shopify_strategy
