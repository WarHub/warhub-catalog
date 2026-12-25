"""cdx-archive strategy: Wayback CDX enumeration (paging, local filtering, urlkey dedupe-newest,
cursor re-enumeration gating), budgeted `id_`-form snapshot fetches, and the two extractors
(archived Shopify JSON-LD, old-GW-webstore legacy HTML).

Fixture provenance (`tests/fixtures/cdx/`), all captured LIVE 2026-07-13 via curl at <=1 req/s (4
requests total) -- see `docs/research/2026-07-12-source-probe-webarchive.md` for the probe this is
built from and `cdx_archive.py`'s module docstring for full detail:

- `goblin-cdx-page.json`: real CDX page for `goblingaming.co.uk/products/*`, trimmed from ~800
  rows to ~20 (header row kept), including a real 404 and a real `statuscode: "-"` row.
- `goblin-shownumpages.txt`: real `showNumPages=true` response body -- the literal `8`.
- `goblin-archived-product.html`: the archived `/products/1-x-large-flying-stand` page the probe
  doc cites, fetched via the `id_` form (verified live: zero `web.archive.org` link-rewriting in
  the body) and trimmed to its JSON-LD block + a body skeleton. Real `gtin13: 5060504044745`,
  `sku: "BRFLY"`, `brand: "TT COMBAT"`.
- `gw-legacy-product.html`: the probe doc's `10-man-kill-team` 2016 capture, `id_` form, trimmed
  to the primary product's title/skuid/price block. Real `data-skuid="99020109002"`, `£44`, title
  `"10-Man Kill Team | Games Workshop Webstore"`.
  Its container line was put back on 2026-12-23, in the form every page of that layout has.
- the other `gw-*.html`: real archived pages of GW's old webstore, fetched 2026-12-23 at one a second
  and cut down to their own product and one other of the page's products. `gw-page-of-an-ebook` and
  `gw-page-of-a-paint-range` are of the first layout, `gw-page-with-product-detail` of the second,
  `gw-page-drawn-by-script` and `gw-page-of-a-paint` of the third.
- the `zen-cart-*.html`: pages of Secret Weapon Miniatures' closed shop, fetched 2026-12-25 and cut down
  to the marked blocks of the product.
- `tistaminis-archived-product.html`: REAL, captured LIVE 2026-07-13 (single polite request, UA
  `warhub-catalog-bot/1.0`) via `https://web.archive.org/web/20250323050632id_/https://
  tistaminis.com/products/adeptus-custodes-blade-champion`, trimmed to its two `ld+json` blocks + a
  body skeleton. This is the regression fixture for the offers-nested-gtin bug (Task 3b, 2026-07-13):
  `_extract_jsonld` used to read gtin13/gtin/gtin12 ONLY from the Product node's own top level, but
  this page's first (and matching) Product node -- injected by a "Booster Apps Seo" widget, ahead of
  Shopify's own native Product JSON-LD later in the page -- carries `gtin13` only inside a LIST-
  shaped `offers`, not at the Product node's top level. Real `gtin13: "5011921163106"`, `sku:
  "01-17"`, `brand: "GW-Local"`, `name: "ADEPTUS CUSTODES: BLADE CHAMPION"`.
"""
import re
from pathlib import Path

import httpx
import pytest

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, run_source
from warhub_acquisition.acquire.strategies.cdx_archive import (
    _capture_rank,
    _enumerate_cdx,
    _extract_gw_legacy,
    _show_num_pages,
    cdx_archive_strategy,
)
from warhub_acquisition.evidence.store import EvidenceStore
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation
from warhub_acquisition.resolve.resolver import DataPaths
from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

FIXTURES = Path(__file__).parent / "fixtures" / "cdx"
WAYBACK_BASE = "https://web.archive.org"

# Real values captured live 2026-07-13 (see module docstring).
GOBLIN_GTIN13 = "5060504044745"
GOBLIN_SKU = "BRFLY"
GOBLIN_NAME = "1 x Large Flying Stand"
GOBLIN_ORIGINAL = "https://www.goblingaming.co.uk/products/1-x-large-flying-stand"
GOBLIN_TIMESTAMP = "20210624021531"

GW_CODE = "99020109002"
GW_NAME = "10-Man Kill Team"
GW_PRICE_GBP = 44.0
GW_ORIGINAL = "https://www.games-workshop.com/en-GB/10-man-kill-team"
GW_TIMESTAMP = "20160826220543"

# Real values captured live 2026-07-13 -- see module docstring's tistaminis-archived-product.html
# provenance note (offers-nested-gtin regression fixture).
TISTAMINIS_GTIN13 = "5011921163106"
TISTAMINIS_SKU = "01-17"
TISTAMINIS_NAME = "ADEPTUS CUSTODES: BLADE CHAMPION"
TISTAMINIS_ORIGINAL = "https://tistaminis.com/products/adeptus-custodes-blade-champion"
TISTAMINIS_TIMESTAMP = "20250323050632"


def load_text(name: str) -> str:
    return (FIXTURES / name).read_text(encoding="utf-8")


def taxonomy() -> Taxonomy:
    return Taxonomy(
        {
            "games-workshop": Manufacturer(
                slug="games-workshop",
                name="Games Workshop",
                gs1Prefixes=["5011921"],
                vendorNames=["Games Workshop", "Citadel", "Forge World"],
            ),
            "tt-combat": Manufacturer(
                slug="tt-combat", name="TT Combat", gs1Prefixes=["5060504"], vendorNames=["TT COMBAT"]
            ),
        }
    )


def context(budget: int | None = None, run_date: str = "2026-07-13") -> AcquireContext:
    return AcquireContext(taxonomy=taxonomy(), mappings={}, run_date=run_date, budget=budget)


def goblin_descriptor(**scope_overrides: object) -> SourceDescriptor:
    scope: dict[str, object] = {
        "cdxUrlPattern": "goblingaming.co.uk/products/*",
        "urlInclude": r"/products/1-x-large-flying-stand$",
        "extractor": "shopify-jsonld",
        "snapshotFrom": "2014",
        "snapshotTo": "2021",
    }
    scope.update(scope_overrides)
    return SourceDescriptor(
        id="arch-goblingaming", kind="archive", strategy="cdx-archive", baseUrl=WAYBACK_BASE, scope=scope
    )


def gw_descriptor(**scope_overrides: object) -> SourceDescriptor:
    scope: dict[str, object] = {
        "cdxUrlPattern": "games-workshop.com/en-GB/*",
        "urlInclude": r"/en-GB/10-man-kill-team$",
        "extractor": "gw-legacy",
        "manufacturer": "Games Workshop",
        "snapshotFrom": "2014",
        "snapshotTo": "2019",
    }
    scope.update(scope_overrides)
    return SourceDescriptor(
        id="arch-gw-legacy", kind="archive", strategy="cdx-archive", baseUrl=WAYBACK_BASE, scope=scope
    )


def tistaminis_descriptor(**scope_overrides: object) -> SourceDescriptor:
    scope: dict[str, object] = {
        "cdxUrlPattern": "tistaminis.com/products/*",
        "urlInclude": r"/products/adeptus-custodes-blade-champion$",
        "extractor": "shopify-jsonld",
        "snapshotFrom": "2020",
        "snapshotTo": "2026",
    }
    scope.update(scope_overrides)
    return SourceDescriptor(
        id="arch-tistaminis", kind="archive", strategy="cdx-archive", baseUrl=WAYBACK_BASE, scope=scope
    )


GOBLIN_SNAPSHOT_PATH = f"/web/{GOBLIN_TIMESTAMP}id_/{GOBLIN_ORIGINAL}"
GW_SNAPSHOT_PATH = f"/web/{GW_TIMESTAMP}id_/{GW_ORIGINAL}"
TISTAMINIS_SNAPSHOT_PATH = f"/web/{TISTAMINIS_TIMESTAMP}id_/{TISTAMINIS_ORIGINAL}"

GW_CDX_PAGE = (
    '[["original","timestamp","statuscode"],'
    f'["{GW_ORIGINAL}","{GW_TIMESTAMP}","200"]]'
)

TISTAMINIS_CDX_PAGE = (
    '[["original","timestamp","statuscode"],'
    f'["{TISTAMINIS_ORIGINAL}","{TISTAMINIS_TIMESTAMP}","200"]]'
)


def goblin_transport(
    calls: list[str] | None = None, num_pages: int = 1, product_response: httpx.Response | None = None
) -> httpx.MockTransport:
    def handler(request: httpx.Request) -> httpx.Response:
        if calls is not None:
            calls.append(str(request.url))
        path = request.url.path
        params = request.url.params
        if path == "/cdx/search/cdx":
            if params.get("showNumPages") == "true":
                return httpx.Response(200, text=str(num_pages))
            return httpx.Response(200, text=load_text("goblin-cdx-page.json"))
        if path == GOBLIN_SNAPSHOT_PATH:
            if product_response is not None:
                return product_response
            return httpx.Response(200, text=load_text("goblin-archived-product.html"))
        raise AssertionError(f"unexpected request: {request.url}")

    return httpx.MockTransport(handler)


def gw_transport(calls: list[str] | None = None, product_response: httpx.Response | None = None) -> httpx.MockTransport:
    def handler(request: httpx.Request) -> httpx.Response:
        if calls is not None:
            calls.append(str(request.url))
        path = request.url.path
        params = request.url.params
        if path == "/cdx/search/cdx":
            if params.get("showNumPages") == "true":
                return httpx.Response(200, text="1")
            return httpx.Response(200, text=GW_CDX_PAGE)
        if path == GW_SNAPSHOT_PATH:
            if product_response is not None:
                return product_response
            return httpx.Response(200, text=load_text("gw-legacy-product.html"))
        raise AssertionError(f"unexpected request: {request.url}")

    return httpx.MockTransport(handler)


def tistaminis_transport(
    calls: list[str] | None = None, product_response: httpx.Response | None = None
) -> httpx.MockTransport:
    def handler(request: httpx.Request) -> httpx.Response:
        if calls is not None:
            calls.append(str(request.url))
        path = request.url.path
        params = request.url.params
        if path == "/cdx/search/cdx":
            if params.get("showNumPages") == "true":
                return httpx.Response(200, text="1")
            return httpx.Response(200, text=TISTAMINIS_CDX_PAGE)
        if path == TISTAMINIS_SNAPSHOT_PATH:
            if product_response is not None:
                return product_response
            return httpx.Response(200, text=load_text("tistaminis-archived-product.html"))
        raise AssertionError(f"unexpected request: {request.url}")

    return httpx.MockTransport(handler)


def test_strategy_is_registered() -> None:
    assert STRATEGIES["cdx-archive"] is cdx_archive_strategy


# --- showNumPages parsing (real captured fixture) -----------------------------------------------


def test_show_num_pages_parses_real_captured_plain_text_body() -> None:
    """showNumPages=true's body is bare plain text, not JSON -- real captured body was the
    literal `8\\n` (curl output), confirmed live 2026-07-12 for goblingaming.co.uk/products/*."""

    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(200, text=load_text("goblin-shownumpages.txt"))

    client = PoliteClient(WAYBACK_BASE, transport=httpx.MockTransport(handler), sleep=lambda s: None)
    assert _show_num_pages(client, goblin_descriptor(), {"url": "goblingaming.co.uk/products/*"}) == 8


def test_show_num_pages_zero_body_is_a_valid_empty_index() -> None:
    """A literal `0` (with the trailing newline curl output has) means a genuinely-empty CDX
    index -- must return 0, not raise. Fix wave 1 regression guard alongside the garbled-body
    test below: zero-pages-because-empty and zero-pages-because-garbled must NOT be conflated."""

    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(200, text="0\n")

    client = PoliteClient(WAYBACK_BASE, transport=httpx.MockTransport(handler), sleep=lambda s: None)
    assert _show_num_pages(client, goblin_descriptor(), {"url": "goblingaming.co.uk/products/*"}) == 0


def test_show_num_pages_garbled_body_raises_value_error_naming_source_url_and_body() -> None:
    """Fix wave 1 (review finding, Task 2): a non-numeric showNumPages body must raise, not
    silently return 0 -- see `_show_num_pages`'s docstring for why a silent 0 is dangerous
    (indistinguishable from a real empty index, suppresses re-enumeration for a month)."""

    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(200, text="<html>oops")

    client = PoliteClient(WAYBACK_BASE, transport=httpx.MockTransport(handler), sleep=lambda s: None)
    with pytest.raises(ValueError) as excinfo:
        _show_num_pages(client, goblin_descriptor(), {"url": "goblingaming.co.uk/products/*"})
    message = str(excinfo.value)
    assert "arch-goblingaming" in message  # source id
    assert "showNumPages" in message
    assert "<html>oops" in message  # truncated repr of the garbled body


def test_show_num_pages_negative_body_raises() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(200, text="-3")

    client = PoliteClient(WAYBACK_BASE, transport=httpx.MockTransport(handler), sleep=lambda s: None)
    with pytest.raises(ValueError):
        _show_num_pages(client, goblin_descriptor(), {"url": "goblingaming.co.uk/products/*"})


def test_count_request_sends_exactly_url_bounds_and_shownumpages_only() -> None:
    """Fix wave 2 (live-run defect, controller-verified 2026-07-13): the count query must carry
    ONLY url + from/to + showNumPages=true. Live CDX behavior: `output=json` alongside
    showNumPages makes Wayback ignore showNumPages and return the full ~224KB DATA page;
    `fl=`/`collapse=` return garbage (`- - -`). The previous tests routed the mock by path and
    `params.get("showNumPages")` alone, which masked any extra params riding along -- this
    asserts the EXACT param set on the wire, via a full strategy run."""
    count_requests: list[dict[str, str]] = []

    def handler(request: httpx.Request) -> httpx.Response:
        params = request.url.params
        if request.url.path == "/cdx/search/cdx":
            if params.get("showNumPages") == "true":
                count_requests.append(dict(params))
                return httpx.Response(200, text="1")
            return httpx.Response(200, text=load_text("goblin-cdx-page.json"))
        if request.url.path == GOBLIN_SNAPSHOT_PATH:
            return httpx.Response(200, text=load_text("goblin-archived-product.html"))
        raise AssertionError(f"unexpected request: {request.url}")

    client = PoliteClient(WAYBACK_BASE, transport=httpx.MockTransport(handler), sleep=lambda s: None)
    cdx_archive_strategy(goblin_descriptor(), client, {}, context())

    assert count_requests == [
        {
            "url": "goblingaming.co.uk/products/*",
            "from": "2014",
            "to": "2021",
            "showNumPages": "true",
        }
    ]


def test_show_num_pages_whitelists_params_even_from_a_polluted_base_params_dict() -> None:
    """Structural guard for the fix-wave-2 whitelist: even if a future refactor grows extra keys
    (output/collapse/fl/...) into the base_params dict passed in, the count request on the wire
    must still carry only url + from/to + showNumPages."""
    seen_params: list[dict[str, str]] = []

    def handler(request: httpx.Request) -> httpx.Response:
        seen_params.append(dict(request.url.params))
        return httpx.Response(200, text="3")

    client = PoliteClient(WAYBACK_BASE, transport=httpx.MockTransport(handler), sleep=lambda s: None)
    polluted = {
        "url": "goblingaming.co.uk/products/*",
        "from": "2014",
        "to": "2021",
        "output": "json",
        "collapse": "urlkey",
        "fl": "original,timestamp,statuscode",
    }
    assert _show_num_pages(client, goblin_descriptor(), polluted) == 3
    assert seen_params == [
        {
            "url": "goblingaming.co.uk/products/*",
            "from": "2014",
            "to": "2021",
            "showNumPages": "true",
        }
    ]


def test_garbled_shownumpages_via_full_strategy_run_does_not_poison_cursor(tmp_path: Path) -> None:
    """End-to-end (via `run_source`, matching `cli.py`'s call path): a garbled showNumPages body
    must raise ValueError uncaught, and -- because `run_source` only writes the cursor AFTER the
    strategy call returns -- the cursor file for this source must never be written. This is the
    "no cache poisoning" guarantee: a transient garbled 200 must never get cached as
    `cdx_num_pages=0` and silently suppress enumeration for `reEnumerateAfterDays`."""

    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.path == "/robots.txt":
            # Permissive (no robots.txt published) -- keeps this test focused on the garbled
            # showNumPages body, not the robots preflight (see tests/test_robots.py for that).
            return httpx.Response(404)
        if request.url.path == "/cdx/search/cdx" and request.url.params.get("showNumPages") == "true":
            return httpx.Response(200, text="<html>oops")
        raise AssertionError(f"unexpected request: {request.url}")

    paths = DataPaths(tmp_path)
    desc = goblin_descriptor()

    with pytest.raises(ValueError) as excinfo:
        run_source(desc, paths, context(), transport=httpx.MockTransport(handler))

    assert "arch-goblingaming" in str(excinfo.value)
    assert not (paths.evidence_products / "arch-goblingaming" / "cursor.yaml").exists()
    assert not (paths.evidence_products / "arch-goblingaming" / "observations.jsonl").exists()


# --- CDX enumeration: paging + local filtering + urlkey dedupe-newest ---------------------------


def test_enumerate_cdx_pages_filters_locally_and_dedupes_by_path_keeping_newest() -> None:
    page0 = (
        '[["original","timestamp","statuscode"],'
        '["https://example.test/products/widget-a","20180101000000","200"],'
        '["https://example.test/products/widget-b","20190101000000","200"],'
        '["https://example.test/products/widget-c","20200101000000","404"]]'
    )
    page1 = (
        '[["original","timestamp","statuscode"],'
        # newer capture of widget-a on a later page -- dedupe must keep THIS one
        '["https://example.test/products/widget-a","20210101000000","200"],'
        # excluded by urlInclude (not under /products/)
        '["https://example.test/other/not-a-product","20210101000000","200"],'
        # excluded: statuscode "-" (not "200")
        '["https://example.test/products/widget-d","20220101000000","-"]]'
    )

    def handler(request: httpx.Request) -> httpx.Response:
        params = request.url.params
        if params.get("showNumPages") == "true":
            return httpx.Response(200, text="2")
        page = params.get("page")
        return httpx.Response(200, text=page0 if page == "0" else page1)

    client = PoliteClient(WAYBACK_BASE, transport=httpx.MockTransport(handler), sleep=lambda s: None)
    descriptor = SourceDescriptor(
        id="arch-test",
        kind="archive",
        strategy="cdx-archive",
        baseUrl=WAYBACK_BASE,
        scope={"cdxUrlPattern": "example.test/*", "urlInclude": r"/products/", "extractor": "shopify-jsonld"},
    )
    stats = {"cdx_pages_fetched": 0}
    index, pages_fetched, num_pages = _enumerate_cdx(client, descriptor, stats)

    assert pages_fetched == 2
    assert num_pages == 2
    assert stats["cdx_pages_fetched"] == 2
    assert set(index) == {"/products/widget-a", "/products/widget-b"}
    assert index["/products/widget-a"] == {
        "original": "https://example.test/products/widget-a",
        "timestamp": "20210101000000",  # newest of the two captures kept
    }
    assert index["/products/widget-b"]["timestamp"] == "20190101000000"


def test_enumerate_cdx_against_real_goblin_fixture_filters_404_and_dash_statuscodes() -> None:
    client = PoliteClient(WAYBACK_BASE, transport=goblin_transport(), sleep=lambda s: None)
    descriptor = goblin_descriptor(urlInclude=None)
    stats = {"cdx_pages_fetched": 0}
    index, pages_fetched, num_pages = _enumerate_cdx(client, descriptor, stats)

    assert pages_fetched == 1
    assert num_pages == 1
    # real fixture: header + 1 "#a" 404 row + 20 status-200 rows + 1 statuscode "-" row = 22 data rows
    assert len(index) == 20
    assert "/products/1-x-large-flying-stand" in index
    assert index["/products/1-x-large-flying-stand"] == {"original": GOBLIN_ORIGINAL, "timestamp": GOBLIN_TIMESTAMP}
    # the 404 and "-" rows must never appear
    assert "/products/%23a" not in index
    assert "/products/1.00" not in index


# --- Cursor caching: re-enumeration gating -------------------------------------------------------


def test_second_run_within_reenumerate_window_makes_no_cdx_requests() -> None:
    calls: list[str] = []
    client = PoliteClient(WAYBACK_BASE, transport=goblin_transport(calls), sleep=lambda s: None)
    first = cdx_archive_strategy(goblin_descriptor(), client, {}, context(run_date="2026-07-13"))
    assert any("/cdx/search/cdx" in c for c in calls)
    assert first.cursor["last_enumerated"] == "2026-07-13"

    calls.clear()
    second = cdx_archive_strategy(
        goblin_descriptor(), client, first.cursor, context(run_date="2026-07-20")
    )
    assert not any("/cdx/search/cdx" in c for c in calls)  # cached url_index reused, no re-enumeration
    assert second.stats["cdx_pages_fetched"] == 0
    assert second.cursor["last_enumerated"] == "2026-07-13"  # unchanged


def test_reenumerates_once_reenumerate_after_days_elapses() -> None:
    old_cursor = {
        "url_index": {"/products/1-x-large-flying-stand": {"original": GOBLIN_ORIGINAL, "timestamp": GOBLIN_TIMESTAMP}},
        "cdx_pages_fetched": 1,
        "cdx_num_pages": 1,
        "last_enumerated": "2026-06-01",  # 42 days before the run below
        "reader": "shopify-jsonld@1",
        "read": {},
    }
    calls: list[str] = []
    client = PoliteClient(WAYBACK_BASE, transport=goblin_transport(calls), sleep=lambda s: None)
    result = cdx_archive_strategy(
        goblin_descriptor(reEnumerateAfterDays=30), client, old_cursor, context(run_date="2026-07-13")
    )
    assert any("/cdx/search/cdx" in c for c in calls)
    assert result.cursor["last_enumerated"] == "2026-07-13"


def test_does_not_reenumerate_before_reenumerate_after_days_elapses() -> None:
    old_cursor = {
        "url_index": {"/products/1-x-large-flying-stand": {"original": GOBLIN_ORIGINAL, "timestamp": GOBLIN_TIMESTAMP}},
        "cdx_pages_fetched": 1,
        "cdx_num_pages": 1,
        "last_enumerated": "2026-06-20",  # 23 days before the run below, under the 30-day default
        "reader": "shopify-jsonld@1",
        "read": {},
    }
    calls: list[str] = []
    client = PoliteClient(WAYBACK_BASE, transport=goblin_transport(calls), sleep=lambda s: None)
    result = cdx_archive_strategy(goblin_descriptor(), client, old_cursor, context(run_date="2026-07-13"))
    assert not any("/cdx/search/cdx" in c for c in calls)
    assert result.cursor["last_enumerated"] == "2026-06-20"


def test_reenumerates_when_prior_enumeration_was_incomplete() -> None:
    old_cursor = {
        "url_index": {"/products/1-x-large-flying-stand": {"original": GOBLIN_ORIGINAL, "timestamp": GOBLIN_TIMESTAMP}},
        "cdx_pages_fetched": 1,  # fewer than cdx_num_pages -> incomplete
        "cdx_num_pages": 3,
        "last_enumerated": "2026-07-13",  # same day -- would NOT trigger the age check
        "reader": "shopify-jsonld@1",
        "read": {},
    }
    calls: list[str] = []
    client = PoliteClient(WAYBACK_BASE, transport=goblin_transport(calls), sleep=lambda s: None)
    cdx_archive_strategy(goblin_descriptor(), client, old_cursor, context(run_date="2026-07-13"))
    assert any("/cdx/search/cdx" in c for c in calls)


def test_reenumerate_after_days_explicit_zero_means_always_reenumerate() -> None:
    """Regression: `scope.get(...) or DEFAULT` would silently treat an explicit `0` (falsy) as
    "unset" and fall back to the 30-day default -- `reEnumerateAfterDays: 0` must mean "always
    re-enumerate," not "wait 30 days."""
    old_cursor = {
        "url_index": {"/products/1-x-large-flying-stand": {"original": GOBLIN_ORIGINAL, "timestamp": GOBLIN_TIMESTAMP}},
        "cdx_pages_fetched": 1,
        "cdx_num_pages": 1,
        "last_enumerated": "2026-07-13",  # same day as the run below
        "reader": "shopify-jsonld@1",
        "read": {},
    }
    calls: list[str] = []
    client = PoliteClient(WAYBACK_BASE, transport=goblin_transport(calls), sleep=lambda s: None)
    cdx_archive_strategy(
        goblin_descriptor(reEnumerateAfterDays=0), client, old_cursor, context(run_date="2026-07-13")
    )
    assert any("/cdx/search/cdx" in c for c in calls)


def test_first_run_with_empty_cursor_always_enumerates() -> None:
    calls: list[str] = []
    client = PoliteClient(WAYBACK_BASE, transport=goblin_transport(calls), sleep=lambda s: None)
    cdx_archive_strategy(goblin_descriptor(), client, {}, context())
    assert any("/cdx/search/cdx" in c for c in calls)


# --- What is read, and how much of it ------------------------------------------------------------


def test_budget_caps_snapshot_fetches() -> None:
    calls: list[str] = []
    client = PoliteClient(WAYBACK_BASE, transport=goblin_transport(calls), sleep=lambda s: None)
    result = cdx_archive_strategy(goblin_descriptor(), client, {}, context(budget=0))
    assert result.stats["snapshots_fetched"] == 0
    assert not any(GOBLIN_SNAPSHOT_PATH in c for c in calls)


FLYING_STAND = "/products/1-x-large-flying-stand"


def stored_cursor(**overrides: object) -> dict:
    """A complete index of one address, whose capture has been read."""
    return {
        "url_index": {FLYING_STAND: {"original": GOBLIN_ORIGINAL, "timestamp": GOBLIN_TIMESTAMP}},
        "cdx_pages_fetched": 1,
        "cdx_num_pages": 1,
        "last_enumerated": "2026-07-13",
        "reader": "shopify-jsonld@1",
        "read": {FLYING_STAND: GOBLIN_TIMESTAMP},
        **overrides,
    }


@pytest.mark.parametrize(
    "overrides, fetched",
    [
        ({}, 0),
        ({"read": {}}, 1),
        ({"read": {FLYING_STAND: "20190101000000"}}, 1),  # read at another capture
        ({"reader": "shopify-jsonld@0"}, 1),  # read by an earlier version of the extractor
    ],
)
def test_a_capture_is_read_once_by_each_version_of_the_reader(overrides: dict, fetched: int) -> None:
    client = PoliteClient(WAYBACK_BASE, transport=goblin_transport(), sleep=lambda s: None)
    result = cdx_archive_strategy(goblin_descriptor(), client, stored_cursor(**overrides), context())
    assert result.stats["unread"] == result.stats["snapshots_fetched"] == fetched
    assert result.cursor["reader"] == "shopify-jsonld@1"
    assert result.cursor["read"] == {FLYING_STAND: GOBLIN_TIMESTAMP}


# --- shopify-jsonld extractor: real fixture -------------------------------------------------------


def test_shopify_jsonld_extracts_real_gtin_sku_name_from_real_archived_fixture() -> None:
    client = PoliteClient(WAYBACK_BASE, transport=goblin_transport(), sleep=lambda s: None)
    result = cdx_archive_strategy(goblin_descriptor(), client, {}, context())

    assert result.stats["snapshots_fetched"] == 1
    assert result.stats["eans_found"] == 1
    assert result.stats["extraction_failed"] == 0
    assert result.stats["skipped_unknown_manufacturer"] == 0

    by_key = {o.key: o for o in result.observations}
    assert list(by_key) == ["arch-goblingaming:/products/1-x-large-flying-stand"]
    obs = by_key["arch-goblingaming:/products/1-x-large-flying-stand"]
    assert obs.name == GOBLIN_NAME
    assert obs.sku == GOBLIN_SKU
    assert obs.ean == GOBLIN_GTIN13
    assert obs.manufacturer == "tt-combat"
    assert obs.url == GOBLIN_ORIGINAL  # ORIGINAL live url, never the wayback replay url
    assert obs.archived is True
    assert obs.hints["archiveTimestamp"] == GOBLIN_TIMESTAMP
    assert obs.availability is None
    assert obs.extractor == "cdx-archive@1"
    assert result.full_sweep is False


def test_shopify_jsonld_extracts_gtin_nested_in_offers_from_real_tistaminis_fixture() -> None:
    """Regression guard for Task 3b (2026-07-13): `_extract_jsonld` used to read gtin13/gtin/
    gtin12 ONLY from the Product node's top level, so this real archived page -- whose barcode is
    nested inside `offers` (a list), not at the Product node's top level -- yielded `ean: None`
    despite the gtin being plainly present in the page's HTML (live-diagnosed on
    arc-tistaminis: 0.0 EAN fill). `GW-Local` doesn't match any taxonomy vendor name, so
    resolution here goes through the GS1-prefix fallback on the gtin13 itself -- proving the fix
    also unblocks manufacturer attribution, not just the raw extraction."""
    client = PoliteClient(WAYBACK_BASE, transport=tistaminis_transport(), sleep=lambda s: None)
    result = cdx_archive_strategy(tistaminis_descriptor(), client, {}, context())

    assert result.stats["snapshots_fetched"] == 1
    assert result.stats["eans_found"] == 1
    assert result.stats["extraction_failed"] == 0
    assert result.stats["skipped_unknown_manufacturer"] == 0

    by_key = {o.key: o for o in result.observations}
    assert list(by_key) == ["arch-tistaminis:/products/adeptus-custodes-blade-champion"]
    obs = by_key["arch-tistaminis:/products/adeptus-custodes-blade-champion"]
    assert obs.name == TISTAMINIS_NAME
    assert obs.sku == TISTAMINIS_SKU
    assert obs.ean == TISTAMINIS_GTIN13 == "5011921163106"
    assert obs.manufacturer == "games-workshop"  # via GS1 prefix "5011921", "GW-Local" is not a vendor name
    assert obs.url == TISTAMINIS_ORIGINAL
    assert obs.archived is True
    assert obs.hints["archiveTimestamp"] == TISTAMINIS_TIMESTAMP
    assert result.full_sweep is False


def test_shopify_jsonld_gs1_prefix_fallback_when_brand_unresolvable() -> None:
    unbranded_html = load_text("goblin-archived-product.html").replace(
        '"name": "TT COMBAT"', '"name": "Some Unknown Reseller"'
    )
    client = PoliteClient(
        WAYBACK_BASE,
        transport=goblin_transport(product_response=httpx.Response(200, text=unbranded_html)),
        sleep=lambda s: None,
    )
    result = cdx_archive_strategy(goblin_descriptor(), client, {}, context())
    obs = result.observations[0]
    assert obs.manufacturer == "tt-combat"  # via GS1 prefix "5060504", not vendor name


def test_shopify_jsonld_skips_and_counts_unknown_brand_and_gs1_prefix() -> None:
    unresolvable_html = (
        load_text("goblin-archived-product.html")
        .replace('"name": "TT COMBAT"', '"name": "Totally Unknown Brand"')
        .replace("5060504044745", "9999999999999")
    )
    client = PoliteClient(
        WAYBACK_BASE,
        transport=goblin_transport(product_response=httpx.Response(200, text=unresolvable_html)),
        sleep=lambda s: None,
    )
    result = cdx_archive_strategy(goblin_descriptor(), client, {}, context())
    assert result.observations == []
    assert result.stats["skipped_unknown_manufacturer"] == 1
    # the snapshot was still fetched successfully -- counts toward "fetched" cursor bookkeeping
    assert "/products/1-x-large-flying-stand" in result.cursor["read"]


def test_shopify_jsonld_extraction_failed_when_no_product_node() -> None:
    client = PoliteClient(
        WAYBACK_BASE,
        transport=goblin_transport(product_response=httpx.Response(200, text="<html><body>nothing</body></html>")),
        sleep=lambda s: None,
    )
    result = cdx_archive_strategy(goblin_descriptor(), client, {}, context())
    assert result.observations == []
    assert result.stats["extraction_failed"] == 1


# --- gw-legacy extractor: real fixture -------------------------------------------------------------


@pytest.mark.parametrize(
    "fixture, code, name, price, hints",
    [
        ("gw-legacy-product.html", GW_CODE, GW_NAME, GW_PRICE_GBP, {"soldAs": "single product bundle"}),
        # The first code on the page is a Devastator Squad's, whom the page recommends. The e-book's own
        # is in its picture's name.
        (
            "gw-page-of-an-ebook.html",
            "60630101101",
            "Codex: Space Marines (eBook)",
            29.99,
            {"soldAs": "external digital product", "codeFrom": "picture"},
        ),
        (
            "gw-page-with-product-detail.html",
            "60030116005",
            "Codex: Adeptus Mechanicus",
            25.0,
            {
                "launchDate": "2017-09-22",
                "shelves": [
                    "GW: Warhammer 40K - Armies - Adeptus Mechanicus",
                    "GW: Warhammer 40K - Gaming and Painting Books - Codexes",
                    "GW: Warhammer 40k - Format - Hardback",
                    "GW: Warhammer 40k - Language - English",
                ],
                "departments": ["GW: New and Exclusive", "GW: Warhammer 40K"],
                "soldAs": "single product",
            },
        ),
        (
            "gw-page-drawn-by-script.html",
            "99120113059",
            "XV95 Ghostkeel Battlesuit",
            50.0,
            {"launchDate": "2015-10-17", "departments": ["GW: Warhammer 40K"], "soldAs": "single product"},
        ),
        # The page's title is `Balor Brown` alone, which is also a layer paint's.
        (
            "gw-page-of-a-paint.html",
            "99189958092",
            "Air: Balor Brown (24ml)",
            4.75,
            {"launchDate": "2019-06-15", "shelves": ["Air"], "soldAs": "single product"},
        ),
    ],
)
def test_a_gw_page_is_read_for_its_own_product(
    fixture: str, code: str, name: str, price: float, hints: dict
) -> None:
    assert _extract_gw_legacy(load_text(fixture)) == {"code": code, "name": name, "priceGbp": price, "hints": hints}


def test_a_gw_page_that_no_longer_sells_its_product_has_no_price() -> None:
    # The next price on the page is that of a product it recommends.
    page = load_text("gw-page-of-an-ebook.html")
    own, sep, rest = page.partition("£29.99")
    assert sep and "£" in rest
    unsold = _extract_gw_legacy(own + rest)
    assert unsold is not None and (unsold["code"], unsold["priceGbp"]) == ("60630101101", None)


def test_a_launch_date_in_milliseconds_is_the_same_day() -> None:
    page = load_text("gw-page-of-a-paint.html")
    assert page.count('"15/06/2019"') == 1
    later = _extract_gw_legacy(page.replace('"15/06/2019"', '"1560592500000"'))
    assert later is not None and later["hints"]["launchDate"] == "2019-06-15"


def test_a_gw_page_that_offers_a_range_of_paints_has_no_product() -> None:
    assert _extract_gw_legacy(load_text("gw-page-of-a-paint-range.html")) is None


def test_a_product_made_to_order_says_so_beside_its_launch_date() -> None:
    # The date is the return's: Vostroyan kits of the 2000s say 2018-12-25.
    drawn, detail = load_text("gw-page-drawn-by-script.html"), load_text("gw-page-with-product-detail.html")
    for page in (
        re.sub(r'("product.isMadeToOrder": \[\s*)"0"', r'\1"1"', drawn),
        detail.replace('"isMadeToOrder": false', '"isMadeToOrder": true'),
    ):
        assert _extract_gw_legacy(page)["hints"]["madeToOrder"] is True


@pytest.mark.parametrize(
    ("text", "size"),
    [
        ("This pot contains 24ml of paint.", 24),
        ("This can contains 400ml.", 400),
        ("Our black primer in a handy 800ml can.", 800),
        ("Thin it with 5ml of water.", None),
    ],
)
def test_a_paints_page_says_what_the_pot_holds(text: str, size: int | None) -> None:
    page = load_text("gw-page-of-a-paint.html") + f"<p>{text}</p>"
    assert _extract_gw_legacy(page)["hints"].get("volumeMl") == size


def test_a_gallery_names_the_product_where_no_other_picture_does() -> None:
    page = load_text("gw-page-of-an-ebook.html").replace("60630101101_", "")
    gallery = 'var productMedia = [{"imgPath":"60630101100_Ipad.jpg"},{"imgPath":"60630101199_Other.jpg"}];'
    record = _extract_gw_legacy(page + gallery)
    assert (record["code"], record["hints"]["codeFrom"]) == ("60630101100", "picture")


def test_a_gw_product_the_page_gives_no_code_for_keeps_its_name() -> None:
    page = load_text("gw-page-of-an-ebook.html").replace("60630101101_", "")
    record = _extract_gw_legacy(page)
    assert (record["code"], record["name"]) == (None, "Codex: Space Marines (eBook)")
    # GW also offered several products at once, under a name and with no number: `An Alliance of Plague`.
    assert _extract_gw_legacy(page.replace("external digital product", "multi product bundle")) is None


@pytest.mark.parametrize(
    "markup, price",
    [("£44", 44.0), ("£20<sup>.50</sup>", 20.5), ("£29.99", 29.99), ("£1,250", 1250.0), ("£0", None)],
)
def test_a_gw_price_is_read_in_each_of_its_spellings(markup: str, price: float | None) -> None:
    page = load_text("gw-legacy-product.html").replace("£44", markup)
    assert _extract_gw_legacy(page)["priceGbp"] == price


@pytest.mark.parametrize("stored_capture, kept", [(GW_TIMESTAMP, False), ("20150101000000", True)])
def test_a_row_read_from_a_capture_that_holds_no_product_is_taken_back(
    tmp_path: Path, stored_capture: str, kept: bool
) -> None:
    paths, store = DataPaths(tmp_path), EvidenceStore(DataPaths(tmp_path).evidence_products)
    key = "arch-gw-legacy:/en-GB/10-man-kill-team"
    store.upsert(
        "arch-gw-legacy",
        Observation(
            key=key,
            manufacturer="games-workshop",
            name="Citadel Dry",
            sku="99100000001",
            hints={"archiveTimestamp": stored_capture},
            firstSeen="2026-07-13",
            lastSeen="2026-07-13",
            archived=True,
            extractor="cdx-archive@1",
        ),
    )
    store.save("arch-gw-legacy")
    archive = gw_transport(
        product_response=httpx.Response(200, text=load_text("gw-page-of-a-paint-range.html"))
    )

    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.path == "/robots.txt":
            return httpx.Response(404)
        return archive.handle_request(request)

    health = run_source(gw_descriptor(), paths, context(), transport=httpx.MockTransport(handler), sleep=lambda s: None)

    assert health.stats["misread_retracted"] == (0 if kept else 1)
    assert (key in EvidenceStore(paths.evidence_products).load("arch-gw-legacy")) is kept


def test_gw_legacy_strategy_extracts_real_code_name_price_from_real_archived_fixture() -> None:
    client = PoliteClient(WAYBACK_BASE, transport=gw_transport(), sleep=lambda s: None)
    result = cdx_archive_strategy(gw_descriptor(), client, {}, context())

    assert result.stats["codes_found"] == 1
    assert result.stats["extraction_failed"] == 0
    assert result.stats["skipped_unknown_manufacturer"] == 0

    by_key = {o.key: o for o in result.observations}
    assert list(by_key) == ["arch-gw-legacy:/en-GB/10-man-kill-team"]
    obs = by_key["arch-gw-legacy:/en-GB/10-man-kill-team"]
    assert obs.name == GW_NAME
    assert obs.sku == GW_CODE
    assert obs.ean is None  # old-GW pages carry no barcode at all -- joined in elsewhere
    assert obs.priceGbp == GW_PRICE_GBP
    assert obs.manufacturer == "games-workshop"
    assert obs.url == GW_ORIGINAL
    assert obs.archived is True
    assert obs.hints["archiveTimestamp"] == GW_TIMESTAMP
    assert obs.availability is None
    assert obs.extractor == "cdx-archive@1"
    assert result.full_sweep is False


def test_gw_legacy_pinned_manufacturer_unresolvable_skips_and_counts() -> None:
    client = PoliteClient(WAYBACK_BASE, transport=gw_transport(), sleep=lambda s: None)
    result = cdx_archive_strategy(gw_descriptor(manufacturer="Nonexistent Brand"), client, {}, context())
    assert result.observations == []
    assert result.stats["skipped_unknown_manufacturer"] == 1


def test_gw_legacy_extraction_failed_when_no_skuid_present() -> None:
    client = PoliteClient(
        WAYBACK_BASE,
        transport=gw_transport(product_response=httpx.Response(200, text="<html><title>Nothing</title></html>")),
        sleep=lambda s: None,
    )
    result = cdx_archive_strategy(gw_descriptor(), client, {}, context())
    assert result.observations == []
    assert result.stats["extraction_failed"] == 1


# --- FetchError continue --------------------------------------------------------------------------


# --- zen-cart ------------------------------------------------------------------------------------

ZEN_SHOP = "https://www.secretweaponminiatures.com"
ZEN_PAINTS = f"{ZEN_SHOP}/index.php?main_page=product_info&cPath=162_143_144&products_id=886"
ZEN_PAVERS = f"{ZEN_SHOP}/index.php?main_page=product_info&products_id=1182"
ZEN_PICTURE = "http://www.secretweaponminiatures.com/images/AcrylicSet-Rust.jpg"


def zen_run(**options: object) -> tuple[dict[str, Observation], dict, list[str]]:
    index = [
        [f"{ZEN_SHOP}/index.php?main_page=product_info&products_id=886", "20120101000000", "200"],
        [ZEN_PAINTS, "20210725210814", "200"],
        [ZEN_PAVERS, "20210120210607", "200"],
        [f"{ZEN_SHOP}/index.php?main_page=product_info&products_id=886&action=notify", "20210801000000", "200"],
        [f"{ZEN_SHOP}/index.php?main_page=index&cPath=114", "20210120210607", "200"],
    ]
    images = [
        [ZEN_PICTURE, "20160101000000", "200", "image/jpeg"],
        [ZEN_PICTURE, "20180101000000", "200", "image/jpeg"],
        [ZEN_PICTURE, "20251204181928", "200", "text/html"],
    ]
    pages = {ZEN_PAINTS: "zen-cart-paint-set.html", ZEN_PAVERS: "zen-cart-another-makers-product.html"}
    calls: list[str] = []

    def handler(request: httpx.Request) -> httpx.Response:
        calls.append(str(request.url))
        params = request.url.params
        if request.url.path == "/cdx/search/cdx":
            if params.get("showNumPages"):
                return httpx.Response(200, text="1")
            rows = images if "images" in params["url"] else index
            return httpx.Response(200, json=[params["fl"].split(","), *rows])
        return httpx.Response(200, text=load_text(pages[str(request.url).split("id_/", 1)[1]]))

    descriptor = SourceDescriptor(
        id="arc-secret-weapon",
        kind="archive",
        strategy="cdx-archive",
        baseUrl=WAYBACK_BASE,
        scope={
            "cdxUrlPattern": "secretweaponminiatures.com/index.php*",
            "urlInclude": r"main_page=product_info&(?:\w+=\w*&)*products_id=\d+$",
            "pageParam": "products_id",
            "everyCapture": True,
            "pictures": "secretweaponminiatures.com/images/*",
            "extractor": "zen-cart",
            "manufacturer": "Secret Weapon Miniatures",
            "contents": "names",
            "contentsOf": r"\bset\b",
        },
        **options,
    )
    taxonomy = Taxonomy(
        manufacturers={
            "secret-weapon-miniatures": Manufacturer(slug="secret-weapon-miniatures", name="Secret Weapon Miniatures"),
            "juweela": Manufacturer(slug="juweela", name="Juweela"),
        }
    )
    client = PoliteClient(WAYBACK_BASE, transport=httpx.MockTransport(handler), sleep=lambda s: None)
    context = AcquireContext(run_date="2026-12-25", taxonomy=taxonomy, mappings={}, budget=None)
    result = cdx_archive_strategy(descriptor, client, {}, context)
    return {row.key: row for row in result.observations}, result.stats, calls


def test_a_zen_cart_shop_is_read_page_by_page_though_all_have_one_path() -> None:
    rows, stats, calls = zen_run()

    assert set(rows) == {
        "arc-secret-weapon:/index.php?products_id=886",
        "arc-secret-weapon:/index.php?products_id=1182",
    }
    assert stats["snapshots_fetched"] == 2
    assert not any("collapse" in call for call in calls), "each capture is listed, and the newest is read"


def test_the_newest_capture_up_to_a_day_is_read_or_else_the_first_after_it() -> None:
    def best(*timestamps: str) -> str:
        return max(timestamps, key=lambda timestamp: _capture_rank(timestamp, "20210731"))

    assert best("20120101000000", "20210731235959", "20210801000000") == "20210731235959"
    assert best("20230324120626", "20211016231639") == "20211016231639"


def test_a_zen_cart_page_says_its_product_shelves_price_and_contents() -> None:
    row = zen_run()[0]["arc-secret-weapon:/index.php?products_id=886"]

    assert (row.manufacturer, row.sku, row.name) == (
        "secret-weapon-miniatures", "A001-A002-A003-A004-A005-A006", "Acrylic Set - Rust",
    )
    assert row.priceUsd == 25.5
    assert row.archived
    assert row.hints == {
        "archiveTimestamp": "20210725210814",
        "shelves": ["Secret Weapon Paints", "Weathering Acrylics", "Paint Sets"],
        "listedDate": "2016-04-05",
        "contentNames": ["Rust Shadow", "Old Rust", "Brown Rust", "Red Rust", "Orange Rust", "Yellow Rust"],
    }


def test_the_newest_copy_of_a_picture_is_linked_where_the_archive_has_one() -> None:
    rows = zen_run()[0]

    assert rows["arc-secret-weapon:/index.php?products_id=886"].imageUrl == (
        f"{WAYBACK_BASE}/web/20180101000000id_/{ZEN_PICTURE}"
    )
    assert rows["arc-secret-weapon:/index.php?products_id=1182"].imageUrl is None


def test_a_zen_cart_page_may_name_another_maker() -> None:
    row = zen_run()[0]["arc-secret-weapon:/index.php?products_id=1182"]

    assert (row.manufacturer, row.sku) == ("juweela", "JU23383")
    assert row.hints["vendor"] == "Juweela"


def test_the_descriptor_may_say_whose_product_a_zen_cart_page_means() -> None:
    row = zen_run(makerByVendor={"Juweela": "secret-weapon-miniatures"})[0]["arc-secret-weapon:/index.php?products_id=1182"]

    assert row.manufacturer == "secret-weapon-miniatures"
    assert row.hints["vendor"] == "Juweela"


def test_fetch_error_on_snapshot_counts_and_continues_and_stays_queued() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        path = request.url.path
        params = request.url.params
        if path == "/cdx/search/cdx":
            if params.get("showNumPages") == "true":
                return httpx.Response(200, text="1")
            return httpx.Response(200, text=load_text("goblin-cdx-page.json"))
        if path == GOBLIN_SNAPSHOT_PATH:
            return httpx.Response(500, text="down")  # retried 3x by PoliteClient, still fails
        raise AssertionError(f"unexpected request: {request.url}")

    client = PoliteClient(WAYBACK_BASE, transport=httpx.MockTransport(handler), sleep=lambda s: None)
    result = cdx_archive_strategy(goblin_descriptor(), client, {}, context())

    assert result.stats["fetch_errors"] == 1
    assert result.observations == []
    assert "/products/1-x-large-flying-stand" not in result.cursor["read"]
    assert result.full_sweep is False


@pytest.mark.parametrize(
    ("leads_to", "timestamps", "moved"),
    [
        (["/products/1-x-large-flying-stand"], ["20200101000000"], 0),
        (["/1-x-large-flying-stand", "/products/1-x-large-flying-stand"], ["20200102000000"], 0),
        (["/collections/all"], [], 1),
        (["/en-us/products/1-x-large-flying-stand"], [], 1),
        (["/products/1-x-large-flying-stand", None], [], 1),
    ],
)
def test_a_capture_the_archive_does_not_serve_is_read_at_the_one_it_names(
    leads_to: list[str | None], timestamps: list[str], moved: int
) -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        path = request.url.path
        if path == "/cdx/search/cdx":
            if request.url.params.get("showNumPages") == "true":
                return httpx.Response(200, text="1")
            return httpx.Response(200, text=load_text("goblin-cdx-page.json"))
        at = 0 if path == GOBLIN_SNAPSHOT_PATH else int(path[len("/web/202001"):][:2])
        if at < len(leads_to) and leads_to[at] is None:
            return httpx.Response(404)
        if at < len(leads_to):
            location = f"{WAYBACK_BASE}/web/202001{at + 1:02}000000id_/https://www.goblingaming.co.uk{leads_to[at]}"
            return httpx.Response(302, headers={"Location": location})
        return httpx.Response(200, text=load_text("goblin-archived-product.html"))

    client = PoliteClient(WAYBACK_BASE, transport=httpx.MockTransport(handler), sleep=lambda s: None)
    result = cdx_archive_strategy(goblin_descriptor(), client, {}, context())

    assert [o.hints["archiveTimestamp"] for o in result.observations] == timestamps
    assert (result.stats["moved"], result.stats["fetch_errors"]) == (moved, 0)
    # Read either way: the index's own capture is what the next run compares.
    index = result.cursor["url_index"]["/products/1-x-large-flying-stand"]
    assert result.cursor["read"]["/products/1-x-large-flying-stand"] == index["timestamp"]


# --- full_sweep always False -----------------------------------------------------------------------


def test_full_sweep_is_always_false() -> None:
    client = PoliteClient(WAYBACK_BASE, transport=goblin_transport(), sleep=lambda s: None)
    result = cdx_archive_strategy(goblin_descriptor(), client, {}, context(budget=None))
    assert result.full_sweep is False


# --- Wayback URL construction (id_ form) ------------------------------------------------------------


def test_snapshot_fetch_uses_id_underscore_raw_form() -> None:
    calls: list[str] = []
    client = PoliteClient(WAYBACK_BASE, transport=goblin_transport(calls), sleep=lambda s: None)
    cdx_archive_strategy(goblin_descriptor(), client, {}, context())
    snapshot_calls = [c for c in calls if "/web/" in c]
    assert snapshot_calls == [f"{WAYBACK_BASE}{GOBLIN_SNAPSHOT_PATH}"]
    assert f"/web/{GOBLIN_TIMESTAMP}id_/" in snapshot_calls[0]
