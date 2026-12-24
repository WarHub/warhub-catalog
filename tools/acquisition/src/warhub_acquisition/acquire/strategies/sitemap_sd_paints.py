"""Sitemap + structured-data PAINTS strategy (Green Stuff World, Humbrol, Andrea): a manufacturer-store harvest
driven by the shop's own language sitemap.

Registered as `STRATEGIES["sitemap-sd-paints"]`. Derived from sitemap_sd.py's enumeration (its
sitemap fetch/parse helpers are imported, not duplicated) but this is a `mfr-*` paints source,
not a retailer EAN-enricher, so almost every other posture flips (full-population claim,
pinned manufacturer, rich per-page fields, mr_hobby-style detail-queue cursor):

**Enumeration** (every run, cheap): `scope.sitemaps` lists explicit sitemap URLs. Since the shop was
rebuilt (some time after 2026-07-24) it has one file per language for products and others for
categories and the blog. `sitemap_sd._enumerate_urls` handles it verbatim: `_parse_sitemap_locs`
iterates depth-2 children only, so the `<image:image><image:loc>` blocks one level deeper and the
`<xhtml:link>` translations are never mistaken for
page locs. A sitemap-level `FetchError` propagates (enumeration failures are fatal, only
per-page detail fetches are error-tolerant -- same convention as every other strategy).
`scope.urlInclude` (regex, `re.search`) narrows to the paint category slugs; surviving URLs
must then parse as product URLs (`.../{category-slug}/{id}-{slug}.html`, the id being the shop's own
number for the product -- the stable local key, which the rebuilt shop kept; another shop gives its own
pattern in `scope.productUrl`, with an `id` group and, if its URLs name one, a `category` group). Filter-passing URLs without that
shape (e.g. the `/en/122-acrylic-paints` category landing page under a loose filter) count
`skipped_non_product` and are never fetched. The category slug in the URL feeds
`hints.categorySlug`.

**Budgeted detail fetches, cursor discipline** (same shape as mr_hobby.py / shopify_paints.py;
a sitemap `<loc>` carries no product fields at all, so unlike those strategies an id with no
fetched detail yet contributes NO observation -- there is no bulk-listing tier to fall back
on):

    {"details": {"<id>": {"name": ..., "reference": ..., "mpn": ..., "ean": ...,
                          "priceEur": ..., "imageUrl": ..., "availability": ...,
                          "ml": ...}                                  # parsed OK
                         | {"detailMisses": <n>}},                # page fetched, not parseable
     "pending_details": ["<id>", ...]}

New ids first (in order), then parse-miss retries below DETAIL_MISS_CAP. A parsed detail
is never re-fetched (one-off snapshot model -- a fresh-eyes re-harvest means deleting the
cursor), and cached details whose id the budget doesn't reach this run are carried forward
untouched. A 404 is a definitive absence (sitemap staleness): it caps immediately rather than
staying pending, so a dead loc can never pin `full_sweep` False forever. Any other
`FetchError` keeps the id pending (transient; retried next run, never counted against the
cap). Ids that drop out of the filtered sitemap are pruned from the cursor.

**A product page states** (read live on 2026-12-23), in its JSON-LD `Product` node:

- name, and gtin: the barcode.
- sku: GSW's internal reference, the barcode with an `ES` suffix (`8435646505800ES`), NOT the printed
  paint number.
- offers.price: the current selling price, recorded under its priceCurrency.
- offers.availability: a schema.org URL, normalized to snake_case (`in_stock` / `out_of_stock` / ...),
  matching the shopify strategies' vocabulary.
- image: the pictures, the cover first.

And beside it, in the page's own text:

- `Code: 3220`, the TRUE paint number. Observation.sku = that when present, else the reference; the
  reference rides along in `hints.reference` when it differs.
- `Content: 1x Acrylic Paint 17ml`, at the end of the description: how much is in one, for the titles
  that do not say.

**A shop without either** (Andrea, 2026-12-24) is read by the descriptor's own words: `scope.listings` are
shelf pages, whose links are enumerated in place of a sitemap that is years behind, and `scope.page` gives
a pattern per field (`name`, `mpn`, `ml`, `price`, `imageUrl`, `description`) in place of the JSON-LD, with
`scope.currency` for the price.

`scope.contents` keeps what a boxed set holds (extract.py::box_contents), from the same description.

`hints`: category="paint", categorySlug from the URL, ml from the name ("Dipping ink 60 ml - PAPYRUS
DIP" -> 60) or else from the description, reference as above. A fetched page with no Product node
or no name is a parse miss (counts toward
DETAIL_MISS_CAP); missing individual fields on an otherwise-parsed page are just absent (the
descriptor's requiredFieldRates make systemic drift loud).

**Manufacturer is pinned** via `scope.manufacturer` through the taxonomy (same mechanism as
mr_hobby) -- this is the manufacturer's own store. An unresolvable pinned
vendor observes nothing and lets minCount fail the run loudly.

**full_sweep** is True exactly when the detail queue is drained (nothing pending) -- unlike
sitemap_sd.py's hard-coded False: absence from the MANUFACTURER'S OWN sitemap is a genuine
discontinuation signal, so mark_missed may fire once every enumerated id has been fetched (or
capped out). Budget-starved runs leave ids pending and therefore never claim a sweep.
"""
import html
import re
from urllib.parse import urljoin, urlsplit

from warhub_acquisition.acquire.client import FetchError, PoliteClient
from warhub_acquisition.acquire.extract import _clean, _digits, box_contents, product_node
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.acquire.strategies.sitemap_sd import _enumerate_urls
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

EXTRACTOR = "sitemap-sd-paints@2"

# Same rationale as mr_hobby.py/shopify.py: after this many successful fetches that yielded no
# parseable Product block, stop re-queuing the page (markup drift on one page must not pin the
# source below full_sweep forever). Fetch ERRORS deliberately don't count -- they stay queued.
DETAIL_MISS_CAP = 3

# Product URL: /{lang}/{category-slug}/{id_product}-{slug}.html.
# Anchored on the last two path segments so any language prefix works.
_PRODUCT_URL = r"/(?P<category>[^/]+)/(?P<id>\d+)-[^/]+\.html$"
_PRICES = {"EUR": "priceEur", "GBP": "priceGbp", "USD": "priceUsd"}

_CODE_RE = re.compile(r"<span[^>]*>\s*Code:\s*</span>\s*<span[^>]*>\s*([^<\s]+)")
_DESCRIPTION_RE = re.compile(r'<div class="prose prose-product">(.*?)</div>', re.S)
# "Content: 1x Acrylic Paint 17ml", "1 bottle of 30ml", "Contains 30ml": one of it, and how much. A set
# ("Contents: 8x 17ml") says something else.
_CONTENT_RE = re.compile(r"\b(?:Contents?|Contains)\b\s*:?\s*(?:1\s*x?\b)?[^\d.]{0,40}?(\d+(?:[.,]\d+)?)\s*ml\b", re.I)
# Volume off the product NAME: "Dipping ink 60 ml - PAPYRUS DIP" / "Dipping ink 17 ml - ...".
# Word-bounded so a name like "17ml" (no space) still parses but "html" never does.
_ML_RE = re.compile(r"\b(\d+(?:[.,]\d+)?)\s*ml\b", re.I)


def _availability(url: object) -> str | None:
    """schema.org availability URL tail -> the shopify strategies' snake_case vocabulary
    (InStock -> in_stock, OutOfStock -> out_of_stock, PreOrder -> pre_order, ...)."""
    tail = str(url or "").rstrip("/").rsplit("/", 1)[-1].strip()
    return re.sub(r"(?<!^)(?=[A-Z])", "_", tail).lower() or None


def _in_order(product_id: str) -> tuple[int, str]:
    return int(product_id) if product_id.isdigit() else 0, product_id


def _number(text: str) -> int | float:
    value = float(text.replace(",", "."))
    return int(value) if value.is_integer() else value


def _ml(name: str) -> int | float | None:
    match = _ML_RE.search(name)
    return _number(match.group(1)) if match else None


def _content_ml(page_html: str) -> int | float | None:
    """How much the description says is in one."""
    description = _DESCRIPTION_RE.search(page_html)
    if description is None:
        return None
    for paragraph in re.split(r"</?(?:p|li|div|br|h\d)\b[^>]*>", description.group(1)):
        text = html.unescape(re.sub(r"<[^>]+>", "", paragraph))
        if stated := _CONTENT_RE.search(text):
            return _number(stated.group(1))
    return None


def _parse_product(page_html: str) -> dict:
    """What a product page states, as cursor-cacheable fields.

    Empty dict = parse miss (no Product node, or one without a name) -- counted against
    DETAIL_MISS_CAP by the caller. Field keys appear only when found.
    """
    node = product_node(page_html)
    if node is None:
        return {}
    offer = node.get("offers")
    offer = offer[0] if isinstance(offer, list) and offer else offer
    offer = offer if isinstance(offer, dict) else {}
    images = node.get("image")
    code = _CODE_RE.search(page_html)
    try:
        price = float(offer["price"])
    except (KeyError, TypeError, ValueError):
        price = None
    fields = {
        "name": _clean(node.get("name")),
        "reference": _clean(node.get("sku")),
        "mpn": html.unescape(code.group(1)) if code else None,
        "ean": _digits(node.get("gtin13") or node.get("gtin")),
        "availability": _availability(offer.get("availability")),
        "imageUrl": images[0] if isinstance(images, list) and images else images,
        "ml": _content_ml(page_html),
    }
    if currency := _PRICES.get(str(offer.get("priceCurrency")).upper()):
        fields[currency] = price
    return {key: value for key, value in fields.items() if value}


def _parse_by_patterns(page_html: str, url: str, scope: dict) -> dict:
    """The same fields off a page that states them in its markup alone, by `scope.page`."""
    stated = {
        field: text
        for field, pattern in scope["page"].items()
        if (found := re.search(pattern, page_html, re.S)) and (text := _clean(found.group(1)))
    }
    fields = {key: stated[key] for key in ("name", "mpn") if key in stated}
    if "ml" in stated:
        fields["ml"] = _number(stated["ml"])
    if "imageUrl" in stated:
        fields["imageUrl"] = urljoin(url, stated["imageUrl"])
    if "price" in stated:
        fields[_PRICES[str(scope["currency"]).upper()]] = float(stated["price"])
    return fields if "name" in fields else {}


def _shelf_urls(client: PoliteClient, listings: list[str], stats: dict) -> set[str]:
    """Every address a shop's shelf pages link to. An unreachable shelf is fatal, as a sitemap is."""
    urls = set()
    for listing in listings:
        stats["fetched_listings"] = stats.get("fetched_listings", 0) + 1
        urls |= {urljoin(listing, html.unescape(link)) for link in re.findall(r'href="([^"]+)"', client.get_text(listing))}
    return urls


def sitemap_sd_paints_strategy(
    descriptor: SourceDescriptor,
    client: PoliteClient,
    cursor: dict,
    context: AcquireContext,
) -> StrategyResult:
    old_details: dict[str, dict] = dict(cursor.get("details") or {})
    old_pending: set[str] = set(cursor.get("pending_details") or [])

    stats = {
        "fetched_sitemaps": 0,
        "sitemap_urls_total": 0,
        "sitemap_urls_filtered": 0,
        "skipped_non_product": 0,
        "products_enumerated": 0,
        "skipped_unknown_vendor": 0,
        "details_fetched": 0,
        "detail_fetch_errors": 0,
        "detail_not_found": 0,
        "detail_parse_misses": 0,
        "eans_found": 0,
        "prices_found": 0,
        "ml_parsed": 0,
    }

    manufacturer_name = str(descriptor.scope.get("manufacturer") or "")
    manufacturer = (
        context.taxonomy.manufacturer_for_vendor(manufacturer_name) if manufacturer_name else None
    )

    # --- Enumerate the sitemap(s), or the shelves -- the full population, every run. ---
    sitemap_urls = [str(u) for u in (descriptor.scope.get("sitemaps") or [])]
    all_urls = set(_enumerate_urls(client, sitemap_urls, stats)) | _shelf_urls(
        client, [str(u) for u in (descriptor.scope.get("listings") or [])], stats
    )
    stats["sitemap_urls_total"] = len(all_urls)

    url_include = descriptor.scope.get("urlInclude")
    pattern = re.compile(str(url_include)) if url_include else None
    filtered_urls = {u for u in all_urls if pattern is None or pattern.search(u)}
    stats["sitemap_urls_filtered"] = len(filtered_urls)

    # id_product -> {url, categorySlug}. Sorted iteration + setdefault keeps a hypothetical
    # duplicate id (not observed live -- PrestaShop emits one canonical URL per product)
    # deterministic: the lexicographically-smallest URL wins.
    products: dict[str, dict[str, str]] = {}
    product_url = re.compile(str(descriptor.scope.get("productUrl") or _PRODUCT_URL))
    for url in sorted(filtered_urls):
        match = product_url.search(urlsplit(url).path)
        if match is None:
            stats["skipped_non_product"] += 1
            continue
        named = match.groupdict()
        products.setdefault(
            named["id"], {"url": url, **({"categorySlug": named["category"]} if named.get("category") else {})}
        )
    stats["products_enumerated"] = len(products)

    if manufacturer is None:
        # Same posture as mr_hobby: an unattributable pinned vendor observes
        # nothing (and fetches nothing) -- the descriptor's minCount then fails the run loudly
        # rather than emitting manufacturer-less evidence.
        stats["skipped_unknown_vendor"] = len(products)
        products = {}

    # --- Detail queue: new ids first, then parse-miss retries below the give-up cap. ---
    new_candidates: list[str] = []
    retry_candidates: list[str] = []
    for product_id in products:
        recorded = old_details.get(product_id)
        if recorded is None:
            (retry_candidates if product_id in old_pending else new_candidates).append(product_id)
        elif not recorded.get("name"):
            if recorded.get("detailMisses", 0) < DETAIL_MISS_CAP:
                retry_candidates.append(product_id)
            # else: capped out -- never re-queued (and, with no name, never observed).
        # else: parsed data known; never re-fetched (one-off snapshot model -- see docstring).

    detail_queue = sorted(new_candidates, key=_in_order) + sorted(retry_candidates, key=_in_order)
    budget = context.budget
    to_fetch = detail_queue if budget is None else detail_queue[: max(budget, 0)]
    to_fetch_set = set(to_fetch)

    # Carry forward every cached detail this run isn't fetching -- parsed data must never be
    # dropped just because the budget didn't reach its id -- while pruning ids that left the
    # filtered sitemap.
    new_details: dict[str, dict] = {
        product_id: old_details[product_id]
        for product_id in products
        if product_id in old_details and product_id not in to_fetch_set
    }

    refreshed: set[str] = set()
    for product_id in to_fetch:
        stats["details_fetched"] += 1
        try:
            page_html = client.get_text(products[product_id]["url"])
        except FetchError as error:
            if error.status == 404:
                # A sitemap loc whose page is gone is a definitive absence (stale sitemap),
                # not a transient fault: cap NOW so a dead link can't stay pending forever.
                stats["detail_not_found"] += 1
                new_details[product_id] = {"detailMisses": DETAIL_MISS_CAP}
                refreshed.add(product_id)
                continue
            stats["detail_fetch_errors"] += 1
            if product_id in old_details:
                new_details[product_id] = old_details[product_id]
            continue  # stays pending; transient errors never count against the miss cap
        patterns = descriptor.scope.get("page")
        parsed = (
            _parse_by_patterns(page_html, products[product_id]["url"], descriptor.scope)
            if patterns
            else _parse_product(page_html)
        )
        if parsed:
            row = {
                "name": parsed.get("name"),
                "sku": parsed.get("mpn") or parsed.get("reference"),
                "hints": {"category": "paint", "categorySlug": products[product_id].get("categorySlug")},
            }
            description = re.search((patterns or {}).get("description", _DESCRIPTION_RE.pattern), page_html, re.S)
            parsed |= box_contents(descriptor, row, description.group(1) if description else None)
            new_details[product_id] = parsed
            refreshed.add(product_id)
        else:
            stats["detail_parse_misses"] += 1
            misses = old_details.get(product_id, {}).get("detailMisses", 0)
            new_details[product_id] = {"detailMisses": misses + 1}

    # --- Observations: only ids with parsed detail data (a bare sitemap loc has no fields). ---
    observations: list[Observation] = []
    for product_id in sorted(products, key=_in_order):
        detail = new_details.get(product_id) or {}
        name = detail.get("name")
        if not name:
            continue  # pending (budget) or capped-out: nothing observable yet

        mpn = detail.get("mpn")
        reference = detail.get("reference")
        sku = mpn or reference

        hints: dict[str, object] = {"category": "paint"}
        if slug := products[product_id].get("categorySlug"):
            hints["categorySlug"] = slug
        ml = _ml(str(name)) or detail.get("ml")
        if ml is not None:
            hints["ml"] = ml
            stats["ml_parsed"] += 1
        if reference and reference != sku:
            hints["reference"] = reference
        hints |= {key: detail[key] for key in ("contentLines", "contentNames", "contentCodes") if key in detail}

        ean = detail.get("ean")
        if ean:
            stats["eans_found"] += 1
        prices = {field: detail[field] for field in _PRICES.values() if field in detail}
        stats["prices_found"] += len(prices)

        observations.append(
            Observation(
                key=f"{descriptor.id}:{product_id}",
                url=products[product_id]["url"],
                manufacturer=manufacturer,
                name=str(name),
                sku=str(sku) if sku else None,
                ean=str(ean) if ean else None,
                **prices,
                imageUrl=detail.get("imageUrl"),
                availability=detail.get("availability"),
                hints=hints,
                firstSeen=context.run_date,
                lastSeen=context.run_date,
                extractor=EXTRACTOR,
            )
        )

    pending_details = sorted(set(detail_queue) - refreshed, key=_in_order)
    # Queue drained == every enumerated product page fetched (or definitively capped): this IS
    # the manufacturer's full population, so the sweep claim is honest -- see docstring.
    full_sweep = not pending_details

    return StrategyResult(
        observations=observations,
        full_sweep=full_sweep,
        stats=stats,
        cursor={"details": new_details, "pending_details": pending_details},
    )


STRATEGIES["sitemap-sd-paints"] = sitemap_sd_paints_strategy
