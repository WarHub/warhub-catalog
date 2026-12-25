"""CDX-archive strategy: out-of-print product recovery via the Wayback Machine's CDX index.

Registered as `STRATEGIES["cdx-archive"]`. Unlike every other strategy in this package, the
source being scraped is not the retailer/manufacturer's live site at all -- it is
web.archive.org's CDX API (bulk URL enumeration) plus its snapshot server (per-URL archived HTML).
This is the out-of-print recovery engine: retailers/manufacturers that have delisted a product
(or gone out of business entirely) can still have their old product pages recovered from whatever
the Wayback Machine crawled while the page was live. See
`docs/research/2026-07-12-source-probe-webarchive.md` for the full probe this strategy is built
from -- every query shape and content pattern below is probe-verified, not assumed.

Descriptor scope: `{cdxUrlPattern, urlInclude, extractor: "shopify-jsonld" | "gw-legacy" | "zen-cart",
snapshotFrom, snapshotTo, reEnumerateAfterDays (default 30), manufacturer, currency, pageParam,
everyCapture, asOf, pictures}`. `descriptor.baseUrl`
is `https://web.archive.org` -- both the CDX endpoint (`/cdx/search/cdx`) and the snapshot server
(`/web/<timestamp>id_/<original>`) live on that one host, so a single `PoliteClient` covers both.

**CDX enumeration (expensive -- cached across runs).** Probe lesson: server-side `filter=`
regexes on `original` time out on any domain of real size (60s, curl exit 28) -- so the CDX query
NEVER carries a filter param; every page of `output=json&collapse=urlkey&fl=original,timestamp,
statuscode` (plus `from`/`to` bounds when the descriptor sets them) is pulled raw and filtered
locally. Page count comes from a separate `showNumPages=true` request first -- its response body
is a bare plain-text integer (probe-verified live: `curl .../cdx/search/cdx?url=...&showNumPages=true`
returned the literal text `8`, not JSON), so it's read via `client.get_response(...).text`, never
`get_json`. Local filtering, across every fetched page: `statuscode == "200"`; `urlInclude`
(`re.search` against `original`) when the descriptor sets one; dedupe by URL path (this strategy's
"urlkey" -- these are per-domain product URLs, so path uniquely identifies a product) keeping
whichever row has the lexicographically-greatest (= newest, 14-digit Wayback timestamps) capture.
The result is cached into the cursor as `url_index: {path: {original, timestamp}}` alongside
`cdx_pages_fetched`/`cdx_num_pages` (bookkeeping for "did the last enumeration actually complete")
and `last_enumerated` (an ISO run-date string). **Re-enumeration only happens when**: no
`last_enumerated` yet (first run), the last enumeration was incomplete (`cdx_pages_fetched <
cdx_num_pages`), or `(run_date - last_enumerated).days >= scope.reEnumerateAfterDays` (default 30)
-- computed via `datetime.date.fromisoformat` on the two ISO date strings, deliberately NOT wall-
clock `date.today()` (matches every other strategy's `context.run_date`-only time model, so tests
never need to mock the clock). A run that doesn't need to re-enumerate makes ZERO CDX requests --
it re-uses the cursor's cached `url_index` outright.

**A shop whose pages are one path** (`/index.php?main_page=product_info&products_id=1213`) names the query
parameter that tells them apart in `scope.pageParam`, and the page is known by the path and that.
`collapse=urlkey` keeps the FIRST capture of an address, so for a page captured over years the index
would name its oldest; `scope.everyCapture` leaves the collapse out, and the newest inside the bounds is
read. `scope.asOf` is a day the shop still stood as it should be read: the newest capture up to it is
taken, and for a page with none the first after it. `scope.pictures`, a second CDX pattern, lists the pictures the archive has: a row links the
archive's copy of its picture, and none where there is no copy.

**Each snapshot is read once.** A capture never changes, so the cursor's `read` map keeps the
timestamp of the capture a path was last read at, and only a path that is new, or whose capture is
another one now, is fetched. `reader` names the extractor and its version: a page read by an older
version says nothing about what the current one would find, so a changed extractor reads the whole
index again. `context.budget` caps how many are fetched this run, in path order. Each fetch hits
`https://web.archive.org/web/<timestamp>id_/<original>` -- the `id_` suffix is Wayback's
"identity"/raw-content replay flag, verified LIVE during this task's fixture capture (see
`tests/fixtures/cdx/` provenance below): the response byte-for-byte matches the original page's
markup, with zero Wayback toolbar injection or link rewriting (`grep -c "web.archive.org"` on the
captured body returned `0`). The plain (non-`id_`) replay form was never needed -- `id_` worked
cleanly on both the archived Shopify page and the old GW webstore page, so no fallback/mangling
workaround exists in this module. A `FetchError` on one snapshot counts `stats["fetch_errors"]`
and simply leaves that path out of the new `read` map, so it stays queued for a later run.

**The index lists captures the archive does not serve.** Asked for one, it redirects to the nearest
capture of that page it has, which is as good: `_snapshot` goes there, and the row says which capture
it was read from. A capture that leads to another page is the site's own redirect, and one it answers
404 for is not there; neither is asked for again until the index names a newer capture (`stats["moved"]`).

**A stored row is taken back when the capture it was made from turns out to hold no product**
(`StrategyResult.no_product`): an earlier version misread it.

**Three extractors**, selected by `scope.extractor`:

- `"shopify-jsonld"`: reuses `acquire.extract._extract_jsonld` UNCHANGED (not the full
  jsonld+microdata+BCData merge `sitemap_sd.py`'s `_extract_page` runs -- archived Shopify pages
  are Shopify's own JSON-LD, the exact shape `_extract_jsonld` already parses; microdata/BCData
  are irrelevant to Shopify markup, so pulling in the full merge would just be dead code paths for
  this source). Manufacturer attribution reuses `acquire.extract._resolve_manufacturer` (brand
  string -> `taxonomy.manufacturer_for_vendor`, falling back to a GS1-prefix match on the
  extracted ean) -- identical logic to `sitemap_sd.py`, `stats["skipped_unknown_manufacturer"]` on
  failure of both.
- `"gw-legacy"`: games-workshop.com as it was before 2020. The pages carry no JSON-LD and no barcode,
  but GW's own 11-digit product codes, a title and a price. The site had three layouts, and
  `_extract_gw_legacy` reads each: plain markup until 2017, then markup drawn from a `ProductDetail`
  object, then (autumn 2019) a page drawn whole by a script, whose template class says "search results"
  even on a product. Manufacturer is PINNED from `scope.manufacturer` (mirrors
  `woo.py`); an unresolvable one skips every candidate and counts
  `stats["skipped_unknown_manufacturer"]`. `ean` is left unset.

  A page is full of other products' codes: the glue and the cutters it recommends, the boxes others
  bought. When its own product could not be bought there (an e-book, a sold-out box, a page that
  offers a whole range of paints) the first code on the page is somebody else's. Until 2026-12-23 it
  was taken, and `Codex: Space Marines (eBook)` was published under the number of a Devastator
  Squad. So a code counts only where the page ties it to its OWN product id, which the template puts
  into the page's class (`test-page-prod-tmpl_product-prod2860224`).

- `"zen-cart"`: a shop on Zen Cart, whose product page has a marked block for the name, the price (the
  regular one, where it has a sale), the shelf it was reached by, the model number, the maker, the day
  it was added and the picture. A row the shop names no maker for is `scope.manufacturer`'s; one it names
  another maker for is that maker's, and is skipped where the taxonomy has no such maker. What a boxed
  paint set holds is read as `acquire.extract.box_contents` says.

**Observations**: `archived=True` ALWAYS (this is the entire point of the strategy -- see the
module-level "archived-only lifecycle" note below), `key = f"{descriptor.id}:{path}"` (the
ORIGINAL live URL's path, matching every other strategy's key convention), `url` = the ORIGINAL
live URL), `hints={"archiveTimestamp": timestamp}` (the 14-digit Wayback capture timestamp; the
resolver makes the published link to the capture out of the two, `resolve/attributes.py`),
`availability` deliberately omitted (an archived snapshot says nothing about current stock),
`extractor = "cdx-archive@1"`. A GW page adds what GW says of the product: `soldAs`, and from
the second layout on `launchDate` (the listing's), `shelves` and `departments`.

**`full_sweep` is hard-coded `False`, always** -- archives must never drive `missStreak` (see
`sitemap_sd.py`'s module docstring for the identical reasoning, doubly true here: a budget-limited
slice of a POSSIBLY YEARS-OLD snapshot index is about as far from "this run observed the full
current population" as a signal can get).

**Lifecycle interaction (verified against `resolve/attributes.py`)**: `resolve_attributes` builds
`live = [member for member in members if not member.archived]` and falls straight to `status =
"discontinued"` when `live` is empty. Every observation this strategy ever produces has
`archived=True`, so an entity whose ONLY evidence is a `cdx-archive` observation is, by
construction, never in `live` -- it resolves to `status="discontinued"` on its very first run, and
can only become `"current"` if some OTHER (live, non-archived) source later corroborates the same
product. This strategy can never itself flip a new entity to `"current"`.

Cursor schema (as-built):

    {
      "url_index": {"<path>": {"original": "<url>", "timestamp": "<14-digit>"}},
      "cdx_pages_fetched": <int>,
      "cdx_num_pages": <int>,
      "last_enumerated": "<run_date ISO>",
      "reader": "<extractor>@<version>",
      "read": {"<path>": "<14-digit>"},
      "pictures": {"<path>": "<address of the archive's copy>"},
    }

`last_good_count` / `last_run_date` are added by `run_source`, never written here.

Fixture provenance (`tests/fixtures/cdx/`), all captured LIVE 2026-07-13 via curl at <=1 req/s
(4 total requests): `goblin-cdx-page.json` (real CDX page for `goblingaming.co.uk/products/*`,
trimmed from ~800 rows to ~20, header row kept -- includes a real 404 and a real `statuscode: "-"`
row alongside 200s, for local-filtering tests), `goblin-shownumpages.txt` (real
`showNumPages=true` body -- the literal `8`), `goblin-archived-product.html` (the archived
`/products/1-x-large-flying-stand` page cited by the probe doc, fetched via the `id_` form and
trimmed to its JSON-LD block + a body skeleton -- real `gtin13: 5060504044745`, `sku: "BRFLY"`,
`brand: "TT COMBAT"`). The `gw-*.html` fixtures are described where the tests use them.
"""
import html as html_lib
import json
import re
from datetime import UTC, date, datetime
from urllib.parse import parse_qs, urljoin, urlsplit

from warhub_acquisition.acquire.client import FetchError, PoliteClient
from warhub_acquisition.acquire.extract import _extract_jsonld, _resolve_manufacturer, box_contents
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

EXTRACTOR = "cdx-archive@1"
CDX_PATH = "/cdx/search/cdx"
CDX_FL = "original,timestamp,statuscode"
DEFAULT_REENUMERATE_AFTER_DAYS = 30
WAYBACK = "https://web.archive.org"

_GW_PRICE_RE = re.compile(r'class="price[^"]*">\s*£([\d,]+)(?:(?:<sup>)?\.(\d\d))?')
# The template and the page's own product id. `multi_sku_product` is a page that lets the buyer choose:
# one of the Dry paints, or one of the languages of a book.
_GW_PAGE_RE = re.compile(r"\btest-page-prod-tmpl_(?P<choice>multi_sku_)?product-(?P<own>prod\w+)")
_GW_SOLD_AS_RE = re.compile(r'data-gtm-type="([^"]+)"')
# A product's pictures are named after its code (`60630101101_CodexSpaceMarinesEBOOK.jpg`): the picture
# the page shares, the one it opens with, or the first its script puts in the gallery.
_GW_PICTURE_RE = re.compile(
    r'property="og:image"\s+content="[^"]*/(\d{11})_[^"/]*"|<img\s+src="[^"]*/(\d{11})_[^"/]*"\s+class="main-image'
    r'|productMedia\s*=\s*\[\{"imgPath":"(\d{11})_'
)
# What the second and third layout draw the page's own product from.
_GW_DETAIL_RE = re.compile(r'"@type"\s*:\s*"(?:Product|Record)Detail"')
_GW_YEAR_RE = re.compile(r"\s*\((?:19|20)\d\d\)")
_GW_CODE_RE = re.compile(r"\d{11}")
_EXTERNAL = "external digital product"
_BASKET = "multi product bundle"
# "This can contains 400ml of Khorne Red Spray", "now in a handy 800ml can".
_GW_SIZE_RE = re.compile(r"\b(?:pot|can|tub) contains (\d+)\s?ml\b|\bin a handy (\d+)\s?ml\b", re.I)
_ALL_LANGUAGES = " (All Languages)"
_OGTITLE_RE = re.compile(r'property="og:title"\s+content="([^"]*)"')
_TITLE_RE = re.compile(r"<title[^>]*>(.*?)</title>", re.S)
_TAG_RE = re.compile(r"<[^>]+>")
_SITE_SUFFIX_SEPS = (" | ", " – ", " — ", " - ")


# --- CDX enumeration -------------------------------------------------------------------------


def _cdx_base_params(descriptor: SourceDescriptor) -> dict[str, str]:
    scope = descriptor.scope
    params: dict[str, str] = {"url": str(scope["cdxUrlPattern"])}
    snapshot_from = scope.get("snapshotFrom")
    if snapshot_from:
        params["from"] = str(snapshot_from)
    snapshot_to = scope.get("snapshotTo")
    if snapshot_to:
        params["to"] = str(snapshot_to)
    return params


def _show_num_pages(client: PoliteClient, descriptor: SourceDescriptor, base_params: dict[str, str]) -> int:
    """`showNumPages=true`'s response body is a bare plain-text integer, NOT JSON (probe-verified
    live) -- `get_response(...).text`, not `get_json`.

    Fix wave 1 (review finding, Task 2): a body that doesn't parse as a non-negative integer MUST
    raise, never silently return 0. A silent 0 here is indistinguishable from a genuinely-empty
    CDX index (`"0"` is a real, valid body -- see the sibling test) and gets cached straight into
    the cursor as `cdx_num_pages=0`/`cdx_pages_fetched=0`; `_should_reenumerate` then treats that
    as a *complete* enumeration and won't retry until `reEnumerateAfterDays` (default 30) elapses
    -- a single transient garbled 200 would suppress this source's enumeration for a month with no
    signal anything went wrong. Raising instead propagates uncaught out of `_enumerate_cdx` /
    `cdx_archive_strategy` through `run_source` to `cli.py`'s per-source `except Exception` handler
    (`cli.py` `_run_acquire`), which records a loud `SOURCE ERROR {source_id}: ValueError: ...`,
    sets the command's exit code to 4, and -- critically -- never reaches the cursor write (that
    happens only after the strategy call returns), so no cache poisoning occurs. Other sources in
    the same run are unaffected (per-source isolation, same handler).

    Fix wave 2 (live-run defect, controller-verified 2026-07-13): the count query MUST carry ONLY
    `url` + `from`/`to` bounds + `showNumPages=true` -- nothing else. Live CDX behavior: with
    `output=json` also present, Wayback IGNORES showNumPages entirely and returns the full JSON
    DATA page (~224KB for goblingaming) instead of the count; with `fl=`/`collapse=` present it
    returns garbage (`- - -`). Only the minimal query returns the bare integer. The count params
    are therefore WHITELISTED structurally below (never spread from a dict a later refactor might
    grow extra keys into), and the covering test asserts the EXACT param set on the wire."""
    count_params = {key: base_params[key] for key in ("url", "from", "to") if key in base_params}
    count_params["showNumPages"] = "true"
    response = client.get_response(CDX_PATH, params=count_params)
    text = response.text.strip()
    try:
        num_pages = int(text)
    except ValueError:
        num_pages = None
    if num_pages is None or num_pages < 0:
        body_repr = repr(text)
        if len(body_repr) > 80:
            body_repr = body_repr[:77] + "..."
        raise ValueError(
            f"{descriptor.id}: showNumPages response from {response.url} did not parse as a "
            f"non-negative integer: {body_repr}"
        )
    return num_pages


def _fetch_cdx_page(
    client: PoliteClient, base_params: dict[str, str], page: int, every_capture: bool = False, fields: str = CDX_FL
) -> list[list[str]]:
    collapse = {} if every_capture else {"collapse": "urlkey"}
    payload = client.get_json(
        CDX_PATH, params={**base_params, "output": "json", **collapse, "fl": fields, "page": page}
    )
    rows = payload if isinstance(payload, list) else []
    if rows and rows[0] == fields.split(","):
        rows = rows[1:]
    return rows


def _page_path(url: str, param: str | None = None) -> str:
    """The path of a page's address, without a session id, and the query parameter that says which page it
    is, in a shop that has them all at one path."""
    parts = urlsplit(url)
    path = parts.path.split(";", 1)[0]
    value = parse_qs(parts.query).get(param) if param else None
    return f"{path}?{param}={value[0]}" if value else path


def _enumerate_cdx(
    client: PoliteClient, descriptor: SourceDescriptor, stats: dict[str, int]
) -> tuple[dict[str, dict[str, str]], int, int]:
    """Full re-enumeration: `showNumPages=true` once, then every page 0..N-1 raw (NO server-side
    `filter=` -- probe: 60s timeouts on real domains), filtered and deduped-by-path-keeping-newest
    locally. Returns `(url_index, pages_fetched, num_pages)`."""
    base_params = _cdx_base_params(descriptor)
    num_pages = _show_num_pages(client, descriptor, base_params)

    url_include = descriptor.scope.get("urlInclude")
    pattern = re.compile(str(url_include)) if url_include else None
    every_capture = bool(descriptor.scope.get("everyCapture"))
    as_of = str(descriptor.scope.get("asOf") or "9")

    index: dict[str, dict[str, str]] = {}
    pages_fetched = 0
    for page in range(num_pages):
        rows = _fetch_cdx_page(client, base_params, page, every_capture)
        pages_fetched += 1
        stats["cdx_pages_fetched"] += 1
        for row in rows:
            if len(row) < 3:
                continue
            original, timestamp, statuscode = row[0], row[1], row[2]
            if statuscode != "200":
                continue
            if pattern is not None and not pattern.search(original):
                continue
            # A visitor's session is no part of the address (`/en-GB/Books-Digital;jsessionid=...`).
            path = _page_path(original, descriptor.scope.get("pageParam"))
            existing = index.get(path)
            if existing is None or _capture_rank(timestamp, as_of) > _capture_rank(existing["timestamp"], as_of):
                index[path] = {"original": original, "timestamp": timestamp}

    return index, pages_fetched, num_pages


def _capture_rank(timestamp: str, as_of: str) -> tuple[bool, int]:
    """The newest capture up to `as_of` ranks first, and after it the oldest of the later ones."""
    before = timestamp[: len(as_of)] <= as_of
    return before, int(timestamp) if before else -int(timestamp)


def _pictures(client: PoliteClient, descriptor: SourceDescriptor, stats: dict[str, int]) -> dict[str, str]:
    """`{path of a picture: address of the archive's newest copy}`, without the bounds the pages have: a
    picture has one name for as long as the shop uses it. What answers at the address after the shop has
    gone may be a page and no picture."""
    pattern = descriptor.scope.get("pictures")
    if not pattern:
        return {}
    newest: dict[str, tuple[str, str]] = {}
    base_params = {"url": str(pattern)}
    for page in range(_show_num_pages(client, descriptor, base_params)):
        stats["cdx_pages_fetched"] += 1
        for original, timestamp, statuscode, mimetype in _fetch_cdx_page(
            client, base_params, page, every_capture=True, fields=f"{CDX_FL},mimetype"
        ):
            path = _page_path(original)
            if statuscode == "200" and mimetype.startswith("image/") and timestamp > newest.get(path, ("", ""))[0]:
                newest[path] = (timestamp, original)
    return {path: f"{WAYBACK}/web/{at}id_/{original}" for path, (at, original) in sorted(newest.items())}


def _should_reenumerate(cursor: dict, run_date: str, reenumerate_after_days: int) -> bool:
    last_enumerated = cursor.get("last_enumerated")
    if not last_enumerated:
        return True
    pages_fetched = cursor.get("cdx_pages_fetched")
    num_pages = cursor.get("cdx_num_pages")
    if pages_fetched is None or num_pages is None or pages_fetched < num_pages:
        return True
    age_days = (date.fromisoformat(run_date) - date.fromisoformat(str(last_enumerated))).days
    return age_days >= reenumerate_after_days


# --- gw-legacy extraction --------------------------------------------------------------------


def _clean_text(raw: str) -> str | None:
    text = html_lib.unescape(_TAG_RE.sub("", raw)).strip()
    return text or None


def _strip_site_suffix(text: str) -> str:
    for sep in _SITE_SUFFIX_SEPS:
        if sep in text:
            return text.split(sep, 1)[0].strip()
    return text.strip()


def _extract_gw_name(html: str) -> str | None:
    match = _OGTITLE_RE.search(html)
    if match:
        cleaned = _clean_text(match.group(1))
        if cleaned:
            return _strip_site_suffix(cleaned)
    match = _TITLE_RE.search(html)
    if match:
        cleaned = _clean_text(match.group(1))
        if cleaned:
            return _strip_site_suffix(cleaned)
    return None


def _extract_gw_price(html: str) -> float | None:
    match = _GW_PRICE_RE.search(html)
    if not match:
        return None
    return float(f"{match.group(1).replace(',', '')}.{match.group(2) or 0}")


def _gw_detail(html: str) -> dict | None:
    """The object a page of the second or third layout draws its product from, or None."""
    marker = _GW_DETAIL_RE.search(html)
    if marker is None:
        return None
    decoder, start = json.JSONDecoder(), marker.start()
    while (start := html.rfind("{", 0, start)) >= 0:
        try:
            found, end = decoder.raw_decode(html, start)
        except ValueError:
            continue
        # An object that ends before the marker is a member of the one looked for.
        if end > marker.start():
            return found
    return None


def _gw_second_layout(detail: dict) -> dict[str, object]:
    fields = detail.get("productFieldObject") or {}
    shelves = fields.get("dimension10")
    sold_as = (detail.get("gtmAttributes") or {}).get("type")
    return {
        "code": detail.get("skuId"),
        "name": detail.get("productName") or detail.get("displayName"),
        "priceGbp": float(detail.get("price") or 0) if detail.get("currencyCode") == "GBP" else None,
        "hints": {
            "launchDate": detail.get("launchDate"),
            "shelves": shelves and shelves.split("|"),
            "departments": fields.get("category"),
            "soldAs": _EXTERNAL if detail.get("isExternalDigital") else sold_as,
            "madeToOrder": detail.get("isMadeToOrder"),
        },
    }


def _gw_third_layout(attributes: dict) -> dict[str, object]:
    # An index record: every attribute is a list.
    value = {key: values[0] for key, values in attributes.items() if values}
    price = str(value.get("sku.price") or "")
    # A pot is titled by its colour alone; the name with its range is `Air: Leadbelcher (24ml) (2019)`.
    paint = value.get("product.specifiedDimensionValue")
    display = _GW_YEAR_RE.sub("", str(value.get("product.displayName") or ""))
    # `singleProductBundle`, where the layouts before it say `single product bundle`.
    sold_as = re.sub(r"(?=[A-Z])", " ", str(value.get("sku.productType") or "")).lower()
    return {
        "code": value.get("sku.repositoryId"),
        "name": display if paint else value.get("product.title") or display,
        "priceGbp": float(price[1:].replace(",", "")) if price.startswith("£") else None,
        "hints": {
            "launchDate": value.get("product.launchDate"),
            "shelves": paint and [paint],
            "departments": (value.get("analytics.productFieldObject") or {}).get("category"),
            "soldAs": _EXTERNAL if value.get("product.isExternalDigital") == "1" else sold_as,
            "madeToOrder": value.get("product.isMadeToOrder") == "1",
        },
    }


def _gw_first_layout(html: str, own: str) -> dict[str, object]:
    # `data-productid="prod2240140" data-skuid="99120104030"`, or both in a link's query.
    code = re.search(
        rf'data-productid="{own}"\s+data-skuid="(\d+)"|skuId=(\d+)&(?:amp;)?(?:type=[^&"]*&(?:amp;)?)?productId={own}\b', html
    )
    # The page's own block ends where its description or the next product starts. A page that no longer
    # sells its product has no price in it, and one further on is that of a product it recommends.
    title = html.find("test-product-title")
    after = re.search(rf'data-productid="(?!{own}")|id="main-details"|<h4\b', html[title:])
    block = html[title : title + after.start()] if after else html[title:]
    sold_as = _GW_SOLD_AS_RE.search(block)
    return {
        "code": code and (code.group(1) or code.group(2)),
        "name": _extract_gw_name(html),
        "priceGbp": _extract_gw_price(block),
        "hints": {"soldAs": sold_as and sold_as.group(1)},
    }


def _gw_date(stated: str) -> str:
    """The day a page states, which the pages of late 2019 write in milliseconds since 1970."""
    if stated.isdigit():
        return datetime.fromtimestamp(int(stated) / 1000, UTC).date().isoformat()
    return datetime.strptime(stated, "%d/%m/%Y").date().isoformat()


def _extract_gw_legacy(html: str) -> dict[str, object] | None:
    """What a page of GW's old webstore says about its own product, or None where it has none (a
    search result, a department, a page that offers a range of paints, or several products at once
    under a name of its own and no number).

    A code the page ties to its own product id is the product's. Where there is none, its picture's
    file name is read, and `codeFrom` says so: on 2026-12-23 the two agreed on every page of a random
    sample that had both (36 of 36). A product with neither keeps its name and has no code.

    `volumeMl` is what the text says a pot or a can holds.

    `launchDate` is when the store began to sell the product under this listing. Where it says
    `madeToOrder`, that is a return of a product from years before."""
    page = _GW_PAGE_RE.search(html)
    detail = _gw_detail(html)
    if detail and detail.get("record"):
        record = _gw_third_layout(detail["record"]["attributes"])
    elif detail:
        record = _gw_second_layout(detail)
    elif page:
        record = _gw_first_layout(html, page["own"])
    else:
        return None
    name = " ".join(html_lib.unescape(str(record["name"] or "")).split())
    if not name:
        return None
    hints = {key: value for key, value in record["hints"].items() if value}
    if "launchDate" in hints:
        hints["launchDate"] = _gw_date(str(hints["launchDate"]))
    if "departments" in hints:
        hints["departments"] = hints["departments"].split("|")
    if size := _GW_SIZE_RE.search(html):
        hints["volumeMl"] = int(size.group(1) or size.group(2))
    code = record["code"]
    if not _GW_CODE_RE.fullmatch(str(code or "")):
        picture = _GW_PICTURE_RE.search(html)
        code = picture and picture[picture.lastindex]
        if code:
            hints["codeFrom"] = "picture"
        elif hints.get("soldAs") == _BASKET or (page and page["choice"]):
            return None
    return {
        "code": code,
        "name": name.removesuffix(_ALL_LANGUAGES),
        "priceGbp": record["priceGbp"] or None,
        "hints": hints,
    }


# --- zen-cart extraction ---------------------------------------------------------------------

_ZEN_NAME_RE = re.compile(r'<h1 id="productName"[^>]*>(.*?)</h1>', re.S)
_ZEN_CRUMBS_RE = re.compile(r'<div id="navBreadCrumb">(.*?)</div>', re.S)
_ZEN_LINK_RE = re.compile(r"<a\b[^>]*>(.*?)</a>", re.S)
_ZEN_PRICES_RE = re.compile(r'<h2 id="productPrices"[^>]*>(.*?)</h2>', re.S)
# The first figure is the regular price: a sale's follows it, in a span of its own.
_ZEN_PRICE_RE = re.compile(r"[$£€]\s*([\d,]+(?:\.\d\d)?)")
_ZEN_DETAILS_RE = re.compile(r'<ul id="productDetailsList"[^>]*>(.*?)</ul>', re.S)
_ZEN_DESCRIPTION_RE = re.compile(r'<div id="productDescription"[^>]*>(.*?)<!--eof Product description', re.S)
_ZEN_ADDED_RE = re.compile(r"added to our catalog on \w+ (\d{1,2} \w+, \d{4})")
_ZEN_PICTURE_RE = re.compile(r'<div id="productMainImage".*?<img src="([^"]+)"', re.S)


def _extract_zen_cart(html: str) -> dict[str, object] | None:
    """What a Zen Cart product page states, or None where the page is not one."""
    name = _ZEN_NAME_RE.search(html)
    title = name and _clean_text(name[1])
    if not title:
        return None

    def block(pattern: re.Pattern[str]) -> str:
        found = pattern.search(html)
        return found[1] if found else ""

    details = dict(
        line.split(": ", 1)
        for line in (_clean_text(item) or "" for item in re.findall(r"<li>(.*?)</li>", block(_ZEN_DETAILS_RE), re.S))
        if ": " in line
    )
    price = _ZEN_PRICE_RE.search(_clean_text(block(_ZEN_PRICES_RE)) or "")
    added = block(_ZEN_ADDED_RE)
    return {
        "name": " ".join(title.split()),
        "code": details.get("Model"),
        "maker": details.get("Manufactured by"),
        "price": float(price[1].replace(",", "")) if price else None,
        "picture": block(_ZEN_PICTURE_RE) or None,
        # The first link is the shop's front page.
        "shelves": [shelf for link in _ZEN_LINK_RE.findall(block(_ZEN_CRUMBS_RE))[1:] if (shelf := _clean_text(link))],
        "added": datetime.strptime(added, "%d %B, %Y").date().isoformat() if added else None,
        "description": block(_ZEN_DESCRIPTION_RE),
    }


# --- Strategy ----------------------------------------------------------------------------------


def _build_shopify_observation(
    descriptor: SourceDescriptor,
    context: AcquireContext,
    path: str,
    original: str,
    timestamp: str,
    html: str,
    stats: dict[str, int],
) -> Observation | None:
    record = _extract_jsonld(html)
    if record is None:
        stats["extraction_failed"] += 1
        return None

    manufacturer = _resolve_manufacturer(context.taxonomy, record.get("brand"), record.get("ean"))
    if manufacturer is None:
        stats["skipped_unknown_manufacturer"] += 1
        return None

    if record.get("ean"):
        stats["eans_found"] += 1

    return Observation(
        key=f"{descriptor.id}:{path}",
        url=original,
        manufacturer=manufacturer,
        name=record["name"],
        sku=record.get("sku"),
        ean=record.get("ean"),
        hints={"archiveTimestamp": timestamp},
        firstSeen=context.run_date,
        lastSeen=context.run_date,
        archived=True,
        extractor=EXTRACTOR,
    )


def _build_gw_legacy_observation(
    descriptor: SourceDescriptor,
    context: AcquireContext,
    path: str,
    original: str,
    timestamp: str,
    html: str,
    stats: dict[str, int],
) -> Observation | None:
    record = _extract_gw_legacy(html)
    if record is None:
        stats["extraction_failed"] += 1
        return None

    manufacturer_name = str(descriptor.scope.get("manufacturer") or "")
    manufacturer = context.taxonomy.manufacturer_for_vendor(manufacturer_name) if manufacturer_name else None
    if manufacturer is None:
        stats["skipped_unknown_manufacturer"] += 1
        return None

    if record["code"]:
        stats["codes_found"] += 1

    return Observation(
        key=f"{descriptor.id}:{path}",
        url=original,
        manufacturer=manufacturer,
        name=str(record["name"]),
        sku=record["code"],
        priceGbp=record["priceGbp"],
        hints={"archiveTimestamp": timestamp, **record["hints"]},
        firstSeen=context.run_date,
        lastSeen=context.run_date,
        archived=True,
        extractor=EXTRACTOR,
    )


def _build_zen_cart_observation(
    descriptor: SourceDescriptor,
    context: AcquireContext,
    path: str,
    original: str,
    timestamp: str,
    html: str,
    stats: dict[str, int],
) -> Observation | None:
    record = _extract_zen_cart(html)
    if record is None:
        stats["extraction_failed"] += 1
        return None

    maker = str(record["maker"] or descriptor.scope.get("manufacturer") or "")
    manufacturer = descriptor.makerByVendor.get(maker) or context.taxonomy.manufacturer_for_vendor(maker)
    if manufacturer is None:
        stats["skipped_unknown_manufacturer"] += 1
        return None

    if record["code"]:
        stats["codes_found"] += 1

    price_field = f"price{str(descriptor.scope.get('currency') or 'usd').capitalize()}"
    hints = {
        "archiveTimestamp": timestamp,
        "vendor": record["maker"],
        "shelves": record["shelves"],
        "listedDate": record["added"],
        **box_contents(descriptor, {"name": record["name"]}, str(record["description"])),
    }
    return Observation(
        key=f"{descriptor.id}:{path}",
        url=original,
        manufacturer=manufacturer,
        name=str(record["name"]),
        sku=record["code"],
        imageUrl=record["picture"] and urljoin(original, str(record["picture"])),
        hints={key: value for key, value in hints.items() if value},
        firstSeen=context.run_date,
        lastSeen=context.run_date,
        archived=True,
        extractor=EXTRACTOR,
        **{price_field: record["price"]},
    )


_CAPTURE_RE = re.compile(r"/web/(\d{14})id_/(https?://.+)$")
_MAX_CAPTURES = 5


def _snapshot(
    client: PoliteClient, timestamp: str, original: str, param: str | None = None
) -> tuple[str, str] | None:
    """A page as the archive has it, and the time of the capture it gave. None when the archive has none,
    or only that the page led to another one."""
    page, url = _page_path(original, param).lower(), f"/web/{timestamp}id_/{original}"
    # GW's webstore went by way of the address without its country, and back.
    without_country = page[page.rindex("/"):]
    at = page
    for _ in range(_MAX_CAPTURES):
        try:
            html = client.get_text(url)
        except FetchError as error:
            capture = _CAPTURE_RE.search(error.location or "")
            if capture is None:
                if error.status == 404:
                    return None
                raise
            timestamp, url, at = capture[1], capture[0], _page_path(capture[2], param).lower()
            if at not in (page, without_country):
                return None
        else:
            return (html, timestamp) if at == page else None
    raise FetchError(url, None)


# Each with the version of what it finds: raise it when the extractor changes, and every snapshot is
# read again.
_BUILDERS = {
    "shopify-jsonld": (_build_shopify_observation, 1),
    "gw-legacy": (_build_gw_legacy_observation, 3),
    "zen-cart": (_build_zen_cart_observation, 1),
}


def cdx_archive_strategy(
    descriptor: SourceDescriptor,
    client: PoliteClient,
    cursor: dict,
    context: AcquireContext,
) -> StrategyResult:
    stats = {
        "cdx_pages_fetched": 0,
        "urls_indexed": 0,
        "snapshots_fetched": 0,
        "eans_found": 0,
        "codes_found": 0,
        "extraction_failed": 0,
        "fetch_errors": 0,
        "moved": 0,
        "skipped_unknown_manufacturer": 0,
    }

    scope = descriptor.scope
    raw_reenumerate_after_days = scope.get("reEnumerateAfterDays")
    reenumerate_after_days = (
        DEFAULT_REENUMERATE_AFTER_DAYS if raw_reenumerate_after_days is None else int(raw_reenumerate_after_days)
    )

    if _should_reenumerate(cursor, context.run_date, reenumerate_after_days):
        url_index, cdx_pages_fetched, cdx_num_pages = _enumerate_cdx(client, descriptor, stats)
        last_enumerated = context.run_date
        pictures = _pictures(client, descriptor, stats)
    else:
        url_index = {path: dict(entry) for path, entry in (cursor.get("url_index") or {}).items()}
        cdx_pages_fetched = cursor.get("cdx_pages_fetched", 0)
        cdx_num_pages = cursor.get("cdx_num_pages", 0)
        last_enumerated = cursor.get("last_enumerated")
        pictures = dict(cursor.get("pictures") or {})

    stats["urls_indexed"] = len(url_index)

    extractor_name = str(scope.get("extractor"))
    if extractor_name not in _BUILDERS:
        raise ValueError(f"{descriptor.id}: unknown cdx-archive extractor {extractor_name!r}")
    builder, version = _BUILDERS[extractor_name]
    reader = f"{extractor_name}@{version}"

    already: dict[str, str] = dict(cursor.get("read") or {}) if cursor.get("reader") == reader else {}
    read = {path: at for path, at in already.items() if path in url_index}
    queue = sorted(path for path, entry in url_index.items() if read.get(path) != entry["timestamp"])
    stats["unread"] = len(queue)
    to_fetch = queue if context.budget is None else queue[: max(context.budget, 0)]

    observations: list[Observation] = []
    no_product: dict[str, str] = {}
    for path in to_fetch:
        entry = url_index[path]
        original = entry["original"]
        stats["snapshots_fetched"] += 1
        try:
            snapshot = _snapshot(client, entry["timestamp"], original, scope.get("pageParam"))
        except FetchError:
            stats["fetch_errors"] += 1
            continue  # stays queued, retried next run

        read[path] = entry["timestamp"]
        if snapshot is None:
            stats["moved"] += 1
            continue
        html, timestamp = snapshot
        failed = stats["extraction_failed"]
        observation = builder(descriptor, context, path, original, timestamp, html, stats)
        if observation is not None:
            if scope.get("pictures"):
                picture = observation.imageUrl and pictures.get(_page_path(observation.imageUrl))
                observation = observation.model_copy(update={"imageUrl": picture})
            observations.append(observation)
        elif stats["extraction_failed"] > failed:
            no_product[f"{descriptor.id}:{path}"] = timestamp

    return StrategyResult(
        observations=observations,
        # ALWAYS False -- archives never drive missStreak. See module docstring.
        full_sweep=False,
        stats=stats,
        cursor={
            "url_index": url_index,
            "cdx_pages_fetched": cdx_pages_fetched,
            "cdx_num_pages": cdx_num_pages,
            "last_enumerated": last_enumerated,
            "reader": reader,
            "read": read,
            **({"pictures": pictures} if pictures else {}),
        },
        no_product=no_product,
    )


STRATEGIES["cdx-archive"] = cdx_archive_strategy
