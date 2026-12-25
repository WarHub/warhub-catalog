"""WooCommerce Store API strategy: full enumeration + budgeted JSON-LD gtin detail fetch.

Registered as `STRATEGIES["woo-store-api"]`. Mirrors shopify.py's architecture (see
task-5-report.md) with two deliberate, evidence-driven deviations documented in
task-8-report.md:

1. **Manufacturer is PINNED from `descriptor.scope["manufacturer"]`, not derived per-product.**
   WooCommerce's Store API has no vendor/brand field at all (unlike Shopify's bulk payload) --
   every product returned by a descriptor's own `baseUrl` store IS that manufacturer's own
   catalog. `descriptor.scope["manufacturer"]` is a vendor-name string resolved through the
   *same* `Taxonomy.manufacturer_for_vendor` mechanism shopify.py uses per-product (this just
   calls it once per source instead of once per product), so a descriptor whose declared
   manufacturer name doesn't (yet) exist in taxonomy/manufacturers.yaml fails safely: every
   enumerated product is skipped and counted under `stats["skipped_unknown_vendor"]`, exactly
   mirroring shopify's per-product unknown-vendor skip semantics.
2. **No staleness/"updated_at" bucket.** Woo's Store API product objects carry no modification
   timestamp field at all (confirmed absent from the live schema during fixture capture), so
   unlike shopify's cursor (`{handle: {updatedAt, ean}}`) nothing here says when a page is worth
   reading again. Time does instead: see the detail queue below.

**The number a shop writes in the name.** `scope.skuInName` is a pattern for it at the start of the name, and
what follows is the name. Perry Miniatures lists `BH 90 Napoleonic British Light Dragoons`, and its `sku`
field holds a stock number, which stays only on a product whose name has no number.

**The barcode a shop states in the listing itself.** WooCommerce has a field for it, which the Store API
gives as `global_unique_id`. Where a product has one, its page need not be read for it.

Cursor schema:

    {
      "gtin": {"<product id>": "<digits>"},
      "detailMisses": {"<product id>": <int>},   # reads that found no gtin, while none is known
      "gone": {"<product id>": "<where its page redirects, or 404 / 410>"},
    }

`last_good_count` / `last_run_date` are added by `run_source`, never written here.

**Detail queue** (only when `scope.gtinFromJsonLd` is set). First the open products: no gtin known,
page not gone, and read fewer than `DETAIL_MISS_CAP` times; those never read come before the others.
Then the products whose turn it is: each product's page is read once every `REREAD_DAYS`, whatever
is known about it, so that a gtin the store adds later and a page it takes down are both found. A gtin
once found is kept when a later read finds none.

Until 2026-12-23 a product that had reached the cap left `pending_details` and so counted as new on
the next run, and one whose page redirects was never counted at all. mfr-manticgames read 2,672 pages
that night and found no gtin on any.

**A page that is gone.** A store can keep a withdrawn product in its Store API and take its page
down: 258 of mfr-manticgames's products answered 301 on 2026-12-23, to the product that replaced them
or to its shelf. The answer is kept as the hint `pageGone` until the page answers again, and
resolve/attributes.py reads it as the store no longer listing the product. Any other failure says
nothing about the product.
"""
import html
import json
import re
from datetime import date

from warhub_acquisition.acquire.client import FetchError, PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

EXTRACTOR = "woo@1"
PRODUCTS_PATH = "/wp-json/wc/store/products"
PAGE_SIZE = 100
DETAIL_MISS_CAP = 3
REREAD_DAYS = 90

_PRICE_FIELDS = {"gbp": "priceGbp", "usd": "priceUsd", "eur": "priceEur"}

_LDJSON_RE = re.compile(r'<script type="application/ld\+json"[^>]*>(.*?)</script>', re.S)


def _price_field(currency: object) -> str:
    return _PRICE_FIELDS.get(str(currency).casefold(), "priceGbp")


def _price_major_units(prices: dict) -> float | None:
    """Woo Store API prices are strings in MINOR units + a `currency_minor_unit` exponent --
    e.g. `{"price": "2499", "currency_minor_unit": 2}` -> 24.99. A malformed/missing price is
    silently omitted (matches shopify.py's price-parse-failure handling), not a hard failure.
    A product on sale has its list price, the published one, in `regular_price`."""
    raw = prices.get("regular_price") or prices.get("price")
    if raw in (None, ""):
        return None
    try:
        minor_units = int(raw)
    except (TypeError, ValueError):
        return None
    try:
        exponent = int(prices.get("currency_minor_unit", 2))
    except (TypeError, ValueError):
        exponent = 2
    return minor_units / (10**exponent)


def _image_url(product: dict) -> str | None:
    images = product.get("images") or []
    if not images:
        return None
    first = images[0]
    if isinstance(first, dict):
        return first.get("src")
    return first if isinstance(first, str) else None


def _availability(product: dict) -> str | None:
    if "is_in_stock" not in product:
        return None
    return "in_stock" if product["is_in_stock"] else "out_of_stock"


def _apply_hints(categories: list, mapping: dict) -> tuple[dict[str, object], int]:
    """Map Woo category slugs -> gameSystem/faction taxonomy slugs via the source's mapping
    file. Woo's Store API exposes one flat `categories` list per product (no separate
    product_type/tags split like Shopify) -- the same slug set is checked against both the
    gameSystem and faction maps, first (sorted, for determinism) match wins each. Never guesses:
    a non-empty category list with no match in a given map is counted (not hinted), mirroring
    shopify.py's tag-based unmapped-counting exactly.
    """
    hints: dict[str, object] = {}
    unmapped = 0
    gs_map = mapping.get("gameSystem") or {}
    faction_map = mapping.get("faction") or {}

    slugs = sorted(
        category.get("slug", "")
        for category in categories
        if isinstance(category, dict) and category.get("slug")
    )

    gs_slug = next((gs_map[slug] for slug in slugs if slug in gs_map), None)
    if gs_slug:
        hints["gameSystem"] = gs_slug
    elif slugs:
        unmapped += 1

    faction_slug = next((faction_map[slug] for slug in slugs if slug in faction_map), None)
    if faction_slug:
        hints["faction"] = faction_slug
    elif slugs:
        unmapped += 1

    # The store's own category slugs, verbatim, whether or not either map above matched -- the same
    # capture shopify.py::_apply_hints performs and for the same reason: an unmapped taxonomy that
    # is not stored cannot be mapped later without re-harvesting, and it is the raw values a
    # maintainer needs in order to author the table at all. Free: `categories` comes off the Store
    # API page this strategy already reads.
    #
    # Woo gives one flat list where Shopify splits product_type from tags, so this lands under its
    # own key rather than being forced into either of theirs. Sorted for determinism.
    if slugs:
        hints["categories"] = slugs

    return hints, unmapped


def _is_product_node(node: dict) -> bool:
    node_type = node.get("@type")
    return node_type == "Product" or (isinstance(node_type, list) and "Product" in node_type)


def _extract_gtin(html: str) -> str | None:
    """Regex every `<script type="application/ld+json">` block (real captures carry >1, only
    one of which holds the Product node), parse each as JSON, unwrap `@graph` nesting, and take
    `gtin`/`gtin13` off the first Product node found. Digits-only after strip, no EAN-13
    validation (stays downstream, matching shopify.py's barcode extraction)."""
    for block in _LDJSON_RE.findall(html):
        try:
            data = json.loads(block)
        except (json.JSONDecodeError, TypeError):
            continue
        top_level = data if isinstance(data, list) else [data]
        nodes: list[dict] = []
        for entry in top_level:
            if not isinstance(entry, dict):
                continue
            graph = entry.get("@graph")
            if isinstance(graph, list):
                nodes.extend(node for node in graph if isinstance(node, dict))
            else:
                nodes.append(entry)
        for node in nodes:
            if not _is_product_node(node):
                continue
            raw = node.get("gtin") or node.get("gtin13")
            if raw:
                digits = "".join(ch for ch in str(raw) if ch.isdigit())
                if digits:
                    return digits
    return None


def _listed_gtin(product: dict) -> str | None:
    """WooCommerce's own "GTIN, UPC, EAN, or ISBN" field, digits only."""
    return "".join(ch for ch in str(product.get("global_unique_id") or "") if ch.isdigit()) or None


def _name_and_sku(product: dict, sku_in_name: str | None) -> tuple[str, str | None]:
    # Woo's Store API returns `name` HTML-entity-encoded (e.g. `&#8211;` for a dash) -- every
    # other strategy that pulls free text out of an HTML-flavored payload unescapes it
    # (appsync.py's `html.unescape(product.Shortname)`), this one didn't. Never guessed:
    # unescaping plain text with no entities in it is a no-op.
    name = html.unescape(product["name"])
    number = re.match(sku_in_name, name) if sku_in_name else None
    rest = " ".join(name[number.end():].lstrip(" \t:.-\u2013\u2014").split()) if number else ""
    return (rest, number[0]) if rest else (name, product.get("sku") or None)


def _build_candidate(
    descriptor: SourceDescriptor,
    product: dict,
    manufacturer: str,
    mapping: dict,
    gtin: str | None,
    gone: str | None,
    run_date: str,
) -> tuple[Observation, int]:
    price_kwargs: dict[str, object] = {}
    price = _price_major_units(product.get("prices") or {})
    if price is not None:
        price_kwargs[_price_field(descriptor.scope.get("currency", "gbp"))] = price

    hints, unmapped = _apply_hints(product.get("categories") or [], mapping)
    if gone is not None:
        hints["pageGone"] = gone

    name, sku = _name_and_sku(product, descriptor.scope.get("skuInName"))
    observation = Observation(
        key=f"{descriptor.id}:{product['id']}",
        url=product.get("permalink"),
        manufacturer=manufacturer,
        name=name,
        sku=sku,
        ean=_listed_gtin(product) or gtin,
        imageUrl=_image_url(product),
        availability=_availability(product),
        hints=hints,
        firstSeen=run_date,
        lastSeen=run_date,
        extractor=EXTRACTOR,
        **price_kwargs,
    )
    return observation, unmapped


def woo_strategy(
    descriptor: SourceDescriptor,
    client: PoliteClient,
    cursor: dict,
    context: AcquireContext,
) -> StrategyResult:
    mapping = context.mappings.get(descriptor.id, {}) if context.mappings else {}
    gtin_enabled = bool(descriptor.scope.get("gtinFromJsonLd"))

    stats = {
        "fetched_pages": 0,
        "products_seen": 0,
        "details_fetched": 0,
        "gtins_found": 0,
        "skipped_unknown_vendor": 0,
        "unmapped_hints": 0,
        "detail_fetch_errors": 0,
        "details_throttled": 0,
        "pages_gone": 0,
    }

    # --- Enumerate: always full, terminate ONLY on an empty page (mirrors shopify.py). Woo's
    # `X-WP-Total` header is informational only (stats["reported_total"]) -- a missing or
    # garbled header must never end enumeration early, so it is never consulted for loop
    # control. Confirmed live during fixture capture: an out-of-range page past the last one
    # returns an empty list, which is what actually terminates the loop. ---
    products: dict[str, dict] = {}
    page = 1
    while True:
        payload, headers = client.get_json_response(
            PRODUCTS_PATH, params={"per_page": PAGE_SIZE, "page": page}
        )
        stats["fetched_pages"] += 1
        page_products = payload if isinstance(payload, list) else []
        if "reported_total" not in stats:
            reported_total = headers.get("X-WP-Total")
            if reported_total is not None:
                try:
                    stats["reported_total"] = int(reported_total)
                except (TypeError, ValueError):
                    pass
        if not page_products:
            break
        for product in page_products:
            products[str(product["id"])] = product
        page += 1

    stats["products_seen"] = len(products)

    # --- Manufacturer: pinned per-source (Woo has no per-product vendor field at all -- see
    # module docstring). An unresolvable scope.manufacturer skips everything, mirroring
    # shopify.py's per-product unknown-vendor skip. ---
    manufacturer_name = str(descriptor.scope.get("manufacturer") or "")
    manufacturer = context.taxonomy.manufacturer_for_vendor(manufacturer_name) if manufacturer_name else None

    if manufacturer is None:
        stats["skipped_unknown_vendor"] = len(products)
        kept_ids: set[str] = set()
    else:
        kept_ids = set(products)

    # --- Detail queue / budget: see module docstring. Whatever this run does not read keeps what an
    # earlier one found. ---
    new_gtin_map: dict[str, str] = {}
    new_detail_misses: dict[str, int] = {}
    new_gone: dict[str, str] = {}

    if gtin_enabled and kept_ids:
        new_gtin_map = {pid: gtin for pid, gtin in (cursor.get("gtin") or {}).items() if pid in kept_ids}
        new_detail_misses = {pid: n for pid, n in (cursor.get("detailMisses") or {}).items() if pid in kept_ids}
        new_gone = {pid: to for pid, to in (cursor.get("gone") or {}).items() if pid in kept_ids}

        today = date.fromisoformat(context.run_date).toordinal()
        open_ids, turn_ids = [], []
        for pid in sorted(kept_ids, key=int):
            misses = new_detail_misses.get(pid, 0)
            known = pid in new_gtin_map or _listed_gtin(products[pid])
            if not known and pid not in new_gone and misses < DETAIL_MISS_CAP:
                open_ids.append(pid)
            elif (today - int(pid)) % REREAD_DAYS == 0:
                turn_ids.append(pid)
        detail_queue = sorted(open_ids, key=lambda pid: pid in new_detail_misses) + turn_ids

        budget = context.budget
        to_fetch = detail_queue if budget is None else detail_queue[: max(budget, 0)]
        for position, pid in enumerate(to_fetch):
            permalink = products[pid].get("permalink")
            if not permalink:
                continue  # nothing to fetch
            stats["details_fetched"] += 1
            try:
                page_html = client.get_text(permalink)
            except FetchError as error:
                if error.location or error.status in (404, 410):
                    stats["pages_gone"] += 1
                    new_gone[pid] = error.location or str(error.status)
                    continue
                stats["detail_fetch_errors"] += 1
                if error.ends_queue:
                    # Not asked for, so not an error: exactly what the budget does to the queue's tail.
                    stats["details_throttled"] = len(to_fetch) - position - 1
                    break
                continue

            new_gone.pop(pid, None)
            gtin = _extract_gtin(page_html)
            if gtin:
                stats["gtins_found"] += 1
                new_gtin_map[pid] = gtin
                new_detail_misses.pop(pid, None)
            elif pid not in new_gtin_map:
                new_detail_misses[pid] = new_detail_misses.get(pid, 0) + 1

    observations: list[Observation] = []
    for pid in sorted(kept_ids, key=int):
        product = products[pid]
        observation, unmapped = _build_candidate(
            descriptor, product, manufacturer, mapping, new_gtin_map.get(pid), new_gone.get(pid), context.run_date
        )
        stats["unmapped_hints"] += unmapped
        observations.append(observation)

    return StrategyResult(
        observations=observations,
        # The enumeration above only ends on an empty page, so it is the whole listing, whatever is
        # left in the detail queue (shopify.py).
        full_sweep=manufacturer is not None,
        stats=stats,
        cursor={"gtin": new_gtin_map, "detailMisses": new_detail_misses, "gone": new_gone},
    )


STRATEGIES["woo-store-api"] = woo_strategy
