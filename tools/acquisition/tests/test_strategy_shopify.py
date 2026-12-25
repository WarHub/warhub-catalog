"""Shopify strategy: bulk enumeration + budgeted per-handle barcode detail fetch."""
import json
from pathlib import Path

import httpx
import pytest

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext
from warhub_acquisition.acquire.strategies.shopify import (
    PLATFORM_MAX_PAGES,
    _price_field,
    list_price,
    shopify_strategy,
)
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

FIXTURES = Path(__file__).parent / "fixtures" / "shopify"


def load_fixture(name: str) -> dict:
    return json.loads((FIXTURES / name).read_text(encoding="utf-8"))


def warlord_taxonomy() -> Taxonomy:
    return Taxonomy(
        {
            "warlord-games": Manufacturer(
                slug="warlord-games", name="Warlord Games", vendorNames=["Warlord Games"]
            )
        }
    )


def descriptor(**scope: object) -> SourceDescriptor:
    return SourceDescriptor(
        id="mfr-warlord-store",
        kind="manufacturer",
        strategy="shopify",
        baseUrl="https://store.warlordgames.com",
        scope=scope,
    )


def context(taxonomy: Taxonomy, budget: int | None = None, mappings: dict | None = None) -> AcquireContext:
    return AcquireContext(
        taxonomy=taxonomy, mappings=mappings or {}, run_date="2026-07-13", budget=budget
    )


def fixture_transport(calls: list[str] | None = None) -> httpx.MockTransport:
    """Routes the captured real fixtures by URL: bulk page1 -> real 2 products (1 known-vendor
    Warlord Games, 1 unknown-vendor Micro Art Studio), page2 -> empty, detail -> real barcode."""

    def handler(request: httpx.Request) -> httpx.Response:
        if calls is not None:
            calls.append(str(request.url))
        path = request.url.path
        if path == "/products.json":
            page = request.url.params.get("page")
            if page == "1":
                return httpx.Response(200, json=load_fixture("warlord-bulk-page1.json"))
            if page == "2":
                return httpx.Response(200, json=load_fixture("warlord-bulk-page2.json"))
            raise AssertionError(f"unexpected page requested: {page}")
        if path == "/products/p40-medium-tank.js":
            return httpx.Response(200, json=load_fixture("warlord-detail.js.json"))
        raise AssertionError(f"unexpected request: {request.url}")

    return httpx.MockTransport(handler)


def test_strategy_is_registered() -> None:
    assert STRATEGIES["shopify"] is shopify_strategy


def test_price_field_maps_currency_to_field() -> None:
    assert _price_field("gbp") == "priceGbp"
    assert _price_field("usd") == "priceUsd"
    assert _price_field("eur") == "priceEur"
    assert _price_field("cad") == "priceCad"
    assert _price_field("CAD") == "priceCad"  # casefolded before lookup
    assert _price_field("xyz") == "priceGbp"  # unknown currency defaults to gbp


def test_cad_scoped_descriptor_populates_price_cad() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.params.get("page") == "1":
            return httpx.Response(200, json=two_known_products_page())
        return httpx.Response(200, json={"products": []})

    client = PoliteClient(
        "https://tistaminis.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    # budget=0: bulk-only observations, no detail fetch -- isolates the currency mapping.
    result = shopify_strategy(descriptor(currency="cad"), client, {}, context(warlord_taxonomy(), budget=0))

    assert len(result.observations) == 2
    by_handle = {o.key.rsplit(":", 1)[1]: o for o in result.observations}
    assert by_handle["alpha"].priceCad == pytest.approx(10.00)
    assert by_handle["bravo"].priceCad == pytest.approx(20.00)
    for observation in result.observations:
        assert observation.priceGbp is None
        assert observation.priceUsd is None
        assert observation.priceEur is None


def test_enumeration_and_detail_fetch_produces_ean_from_fixture() -> None:
    calls: list[str] = []
    client = PoliteClient(
        "https://store.warlordgames.com",
        transport=fixture_transport(calls),
        sleep=lambda s: None,
    )
    result = shopify_strategy(descriptor(currency="gbp"), client, {}, context(warlord_taxonomy()))

    assert result.stats["fetched_pages"] == 2
    assert result.stats["products_seen"] == 2
    assert result.stats["skipped_unknown_vendor"] == 1  # Micro Art Studio has no taxonomy entry
    assert result.stats["details_fetched"] == 1
    assert result.stats["barcodes_found"] == 1
    assert result.stats["detail_fetch_errors"] == 0

    assert len(result.observations) == 1
    observation = result.observations[0]
    assert observation.key == "mfr-warlord-store:p40-medium-tank"
    assert observation.manufacturer == "warlord-games"
    assert observation.name == "P40 medium tank"
    assert observation.sku == "402615803"
    assert observation.ean == "5060917997751"  # the real barcode captured live
    assert observation.priceGbp == pytest.approx(35.50)
    assert observation.url == "https://store.warlordgames.com/products/p40-medium-tank"
    assert observation.imageUrl == (
        "https://cdn.shopify.com/s/files/1/0255/0949/4864/files/402615803_P40mediumtank01.jpg?v=1782916102"
    )
    assert observation.availability == "in_stock"
    assert observation.extractor == "shopify@1"

    assert result.full_sweep is True
    assert result.cursor["pending_details"] == []
    assert result.cursor["updated_at"]["p40-medium-tank"]["ean"] == "5060917997751"
    assert result.cursor["updated_at"]["p40-medium-tank"]["updatedAt"] == "2026-07-13T03:10:32+01:00"

    # exactly 3 requests: page1, page2, one detail fetch (no request for the unknown-vendor product)
    assert len(calls) == 3


def test_unknown_vendor_is_skipped_and_counted() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.params.get("page") == "1":
            return httpx.Response(
                200,
                json={
                    "products": [
                        {
                            "id": 1,
                            "handle": "mystery-item",
                            "title": "Mystery Item",
                            "vendor": "Totally Unknown Brand",
                            "product_type": "",
                            "tags": [],
                            "updated_at": "2026-07-01T00:00:00+00:00",
                            "variants": [{"sku": "X1", "price": "9.99"}],
                            "images": [],
                        }
                    ]
                },
            )
        return httpx.Response(200, json={"products": []})

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(), client, {}, context(warlord_taxonomy()))

    assert result.observations == []
    assert result.stats["skipped_unknown_vendor"] == 1
    assert result.stats["details_fetched"] == 0
    assert result.full_sweep is True
    assert result.listed == {"mfr-warlord-store:mystery-item"}  # still on the store's shelf, so not missed


def two_known_products_page() -> dict:
    return {
        "products": [
            {
                "id": 1,
                "handle": "alpha",
                "title": "Alpha",
                "vendor": "Warlord Games",
                "product_type": "Bolt Action",
                "tags": ["infantry"],
                "updated_at": "2026-07-01T00:00:00+00:00",
                "variants": [{"sku": "A1", "price": "10.00", "available": True}],
                "images": [{"src": "https://example.test/alpha.jpg"}],
            },
            {
                "id": 2,
                "handle": "bravo",
                "title": "Bravo",
                "vendor": "Warlord Games",
                "product_type": "Bolt Action",
                "tags": ["vehicle"],
                "updated_at": "2026-07-02T00:00:00+00:00",
                "variants": [{"sku": "B1", "price": "20.00", "available": False}],
                "images": [{"src": "https://example.test/bravo.jpg"}],
            },
        ]
    }


def test_budget_zero_upserts_bulk_only_observations_and_queues_details() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.params.get("page") == "1":
            return httpx.Response(200, json=two_known_products_page())
        return httpx.Response(200, json={"products": []})

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(), client, {}, context(warlord_taxonomy(), budget=0))

    assert len(result.observations) == 2
    assert all(observation.ean is None for observation in result.observations)
    assert result.stats["details_fetched"] == 0
    assert result.cursor["pending_details"] == ["alpha", "bravo"]
    assert result.full_sweep is True  # every product was listed; the pages still owed say nothing about that


def test_second_run_with_unchanged_updated_at_and_existing_ean_skips_detail_fetch() -> None:
    first_calls: list[str] = []
    client1 = PoliteClient(
        "https://store.warlordgames.com", transport=fixture_transport(first_calls), sleep=lambda s: None
    )
    first_result = shopify_strategy(descriptor(), client1, {}, context(warlord_taxonomy()))
    assert first_result.cursor["updated_at"]["p40-medium-tank"]["ean"] == "5060917997751"

    second_calls: list[str] = []
    client2 = PoliteClient(
        "https://store.warlordgames.com", transport=fixture_transport(second_calls), sleep=lambda s: None
    )
    second_result = shopify_strategy(
        descriptor(), client2, first_result.cursor, context(warlord_taxonomy())
    )

    # only the two enumeration pages -- no detail fetch, since updated_at is unchanged and an
    # ean is already recorded in the cursor.
    assert len(second_calls) == 2
    assert not any("p40-medium-tank.js" in call for call in second_calls)
    assert second_result.stats["details_fetched"] == 0

    observation = second_result.observations[0]
    assert observation.ean == "5060917997751"  # carried forward from cursor, not re-fetched
    assert second_result.full_sweep is True


def test_mapping_file_applies_game_system_hint_and_counts_unmapped() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.params.get("page") == "1":
            return httpx.Response(
                200,
                json={
                    "products": [
                        {
                            "id": 1,
                            "handle": "mapped-item",
                            "title": "Mapped Item",
                            "vendor": "Warlord Games",
                            "product_type": "Bolt Action",
                            "tags": [],
                            "updated_at": "2026-07-01T00:00:00+00:00",
                            "variants": [{"sku": "M1", "price": "5.00"}],
                            "images": [],
                        },
                        {
                            "id": 2,
                            "handle": "unmapped-item",
                            "title": "Unmapped Item",
                            "vendor": "Warlord Games",
                            "product_type": "Some New Game System",
                            "tags": [],
                            "updated_at": "2026-07-01T00:00:00+00:00",
                            "variants": [{"sku": "M2", "price": "5.00"}],
                            "images": [],
                        },
                    ]
                },
            )
        return httpx.Response(200, json={"products": []})

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    mappings = {"mfr-warlord-store": {"gameSystem": {"Bolt Action": "bolt-action"}, "faction": {}}}
    result = shopify_strategy(
        descriptor(), client, {}, context(warlord_taxonomy(), budget=0, mappings=mappings)
    )

    by_handle = {obs.key.split(":", 1)[1]: obs for obs in result.observations}
    assert by_handle["mapped-item"].hints == {
        "gameSystem": "bolt-action", "productType": "Bolt Action", "vendor": "Warlord Games",
    }
    # THE POINT OF THE CAPTURE: unmapped for gameSystem, yet the store's own value is now on
    # the record instead of being dropped -- which is what makes the map authorable offline.
    assert by_handle["unmapped-item"].hints == {
        "productType": "Some New Game System", "vendor": "Warlord Games",
    }
    assert result.stats["unmapped_hints"] == 1  # only "Some New Game System" is unmapped


def test_stale_bulk_updated_at_triggers_refresh_despite_existing_ean() -> None:
    """A product that already has a cursor-recorded ean still gets re-fetched when the bulk
    updated_at is newer than what's recorded -- and the refreshed ean wins."""
    stale_cursor = {
        "updated_at": {
            "p40-medium-tank": {"updatedAt": "2020-01-01T00:00:00+00:00", "ean": "0000000000000"}
        },
        "pending_details": [],
    }
    calls: list[str] = []
    client = PoliteClient(
        "https://store.warlordgames.com", transport=fixture_transport(calls), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(), client, stale_cursor, context(warlord_taxonomy()))

    assert result.stats["details_fetched"] == 1  # staleness alone triggers a re-fetch
    assert result.stats["barcodes_found"] == 1
    observation = result.observations[0]
    assert observation.ean == "5060917997751"  # freshly re-fetched, not the stale cursor value
    assert result.cursor["updated_at"]["p40-medium-tank"]["ean"] == "5060917997751"
    assert result.cursor["updated_at"]["p40-medium-tank"]["updatedAt"] == "2026-07-13T03:10:32+01:00"
    assert result.full_sweep is True


def test_detail_fetch_error_does_not_abort_sweep_and_stays_pending() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.path == "/products.json":
            if request.url.params.get("page") == "1":
                return httpx.Response(
                    200,
                    json={
                        "products": [
                            {
                                "id": 1,
                                "handle": "flaky",
                                "title": "Flaky",
                                "vendor": "Warlord Games",
                                "product_type": "",
                                "tags": [],
                                "updated_at": "2026-07-01T00:00:00+00:00",
                                "variants": [{"sku": "F1", "price": "1.00"}],
                                "images": [],
                            }
                        ]
                    },
                )
            return httpx.Response(200, json={"products": []})
        # every detail fetch attempt (retried 3x by PoliteClient) fails
        return httpx.Response(500, text="down")

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(), client, {}, context(warlord_taxonomy()))

    assert len(result.observations) == 1
    assert result.observations[0].ean is None
    assert result.stats["detail_fetch_errors"] == 1
    assert result.stats["barcodes_found"] == 0
    assert result.cursor["pending_details"] == ["flaky"]


def retailer_descriptor(vendors: list[str]) -> SourceDescriptor:
    return SourceDescriptor(
        id="ret-goblingaming",
        kind="retailer",
        strategy="shopify",
        baseUrl="https://goblingaming.co.uk",
        scope={"vendors": vendors, "currency": "gbp"},
    )


def two_manufacturer_taxonomy() -> Taxonomy:
    return Taxonomy(
        {
            "games-workshop": Manufacturer(
                slug="games-workshop", name="Games Workshop", vendorNames=["Games Workshop"]
            ),
            "warlord-games": Manufacturer(
                slug="warlord-games", name="Warlord Games", vendorNames=["Warlord Games"]
            ),
        }
    )


def test_scope_vendors_allow_list_keeps_only_listed_vendor_and_counts_the_rest() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.params.get("page") == "1":
            return httpx.Response(
                200,
                json={
                    "products": [
                        {
                            "id": 1,
                            "handle": "gw-item",
                            "title": "GW Item",
                            "vendor": "Games Workshop",
                            "product_type": "",
                            "tags": [],
                            "updated_at": "2026-07-01T00:00:00+00:00",
                            "variants": [{"sku": "G1", "price": "10.00"}],
                            "images": [],
                        },
                        {
                            "id": 2,
                            "handle": "warlord-item",
                            "title": "Warlord Item",
                            # taxonomy-known vendor, but NOT in this retailer's scope -- must be
                            # skipped as out-of-scope, not unknown-vendor.
                            "vendor": "Warlord Games",
                            "product_type": "",
                            "tags": [],
                            "updated_at": "2026-07-01T00:00:00+00:00",
                            "variants": [{"sku": "W1", "price": "20.00"}],
                            "images": [],
                        },
                    ]
                },
            )
        return httpx.Response(200, json={"products": []})

    client = PoliteClient(
        "https://goblingaming.co.uk", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(
        retailer_descriptor(["Games Workshop"]), client, {}, context(two_manufacturer_taxonomy(), budget=0)
    )

    assert result.stats["products_seen"] == 2
    assert result.stats["out_of_scope_vendor"] == 1
    assert result.stats["skipped_unknown_vendor"] == 0
    assert len(result.observations) == 1
    assert result.observations[0].key == "ret-goblingaming:gw-item"
    assert result.observations[0].manufacturer == "games-workshop"


def test_scope_vendors_absent_behaves_unchanged() -> None:
    """No scope.vendors declared (the manufacturer-store case) -- out_of_scope_vendor stays 0
    and taxonomy attribution alone decides inclusion, matching pre-existing behavior."""

    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.params.get("page") == "1":
            return httpx.Response(200, json=two_known_products_page())
        return httpx.Response(200, json={"products": []})

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(), client, {}, context(warlord_taxonomy(), budget=0))

    assert result.stats["out_of_scope_vendor"] == 0
    assert len(result.observations) == 2


def test_detail_fetch_error_on_stale_refresh_preserves_previously_known_ean() -> None:
    """A transient failure while refreshing an already-known ean must not wipe it: the candidate
    observation keeps serving the last-known-good ean, and the handle stays queued for retry."""
    stale_cursor = {
        "updated_at": {"flaky": {"updatedAt": "2020-01-01T00:00:00+00:00", "ean": "1111111111111"}},
        "pending_details": [],
    }

    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.path == "/products.json":
            if request.url.params.get("page") == "1":
                return httpx.Response(
                    200,
                    json={
                        "products": [
                            {
                                "id": 1,
                                "handle": "flaky",
                                "title": "Flaky",
                                "vendor": "Warlord Games",
                                "product_type": "",
                                "tags": [],
                                "updated_at": "2026-07-01T00:00:00+00:00",  # newer -> stale, re-queued
                                "variants": [{"sku": "F1", "price": "1.00"}],
                                "images": [],
                            }
                        ]
                    },
                )
            return httpx.Response(200, json={"products": []})
        return httpx.Response(500, text="down")

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(), client, stale_cursor, context(warlord_taxonomy()))

    assert result.stats["detail_fetch_errors"] == 1
    assert result.observations[0].ean == "1111111111111"  # preserved through the transient failure
    assert result.cursor["updated_at"]["flaky"]["ean"] == "1111111111111"
    assert result.cursor["pending_details"] == ["flaky"]  # still queued for a future retry


def test_a_throttled_store_ends_the_detail_queue_and_loses_no_ean() -> None:
    """Once the client gives up on a 429, asking for the next product is asking the same store too
    soon. The rest of the queue is left for the next run, exactly as the budget leaves its tail:
    still pending, still observed, and every barcode already confirmed is kept."""
    details: list[str] = []

    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.path == "/products.json":
            page = two_known_products_page() if request.url.params.get("page") == "1" else {"products": []}
            return httpx.Response(200, json=page)
        details.append(request.url.path)
        return httpx.Response(429, headers={"Retry-After": "3600"})

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    known = {
        handle: {"updatedAt": "2020-01-01T00:00:00+00:00", "ean": ean}
        for handle, ean in (("alpha", "5060917997751"), ("bravo", "5060572509764"))
    }
    result = shopify_strategy(descriptor(), client, {"updated_at": known}, context(warlord_taxonomy()))

    assert len(details) == 1
    assert result.stats["detail_fetch_errors"] == 1
    assert result.stats["details_throttled"] == 1
    assert {o.key.rsplit(":", 1)[1]: o.ean for o in result.observations} == {
        "alpha": "5060917997751", "bravo": "5060572509764",
    }
    assert result.cursor["updated_at"] == known
    assert result.cursor["pending_details"] == ["alpha", "bravo"]
    assert result.full_sweep is True


def _quiet_product(handle: str = "quiet", updated_at: str = "2026-07-01T00:00:00+00:00") -> dict:
    return {
        "id": 1,
        "handle": handle,
        "title": "Quiet",
        "vendor": "Warlord Games",
        "product_type": "",
        "tags": [],
        "updated_at": updated_at,
        "variants": [{"sku": "Q1", "price": "1.00"}],
        "images": [],
    }


def test_detail_fetch_success_with_no_barcode_increments_detail_misses() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.path == "/products.json":
            if request.url.params.get("page") == "1":
                return httpx.Response(200, json={"products": [_quiet_product()]})
            return httpx.Response(200, json={"products": []})
        if request.url.path == "/products/quiet.js":
            return httpx.Response(200, json={"variants": [{"sku": "Q1"}]})  # no barcode field
        raise AssertionError(f"unexpected request: {request.url}")

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(), client, {}, context(warlord_taxonomy()))

    assert result.stats["details_fetched"] == 1
    assert result.stats["barcodes_found"] == 0
    assert result.observations[0].ean is None
    assert result.cursor["updated_at"]["quiet"]["detailMisses"] == 1
    assert "ean" not in result.cursor["updated_at"]["quiet"]
    assert result.cursor["pending_details"] == ["quiet"]


def test_fetch_error_does_not_increment_detail_misses() -> None:
    cursor_with_misses = {
        "updated_at": {"flaky": {"updatedAt": "2026-07-01T00:00:00+00:00", "detailMisses": 2}},
        "pending_details": ["flaky"],
    }

    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.path == "/products.json":
            if request.url.params.get("page") == "1":
                return httpx.Response(
                    200, json={"products": [_quiet_product("flaky", "2026-07-01T00:00:00+00:00")]}
                )
            return httpx.Response(200, json={"products": []})
        return httpx.Response(500, text="down")  # every detail fetch attempt fails

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(), client, cursor_with_misses, context(warlord_taxonomy()))

    assert result.stats["detail_fetch_errors"] == 1
    assert result.cursor["updated_at"]["flaky"]["detailMisses"] == 2  # unchanged, not incremented
    assert result.cursor["pending_details"] == ["flaky"]


def test_detail_misses_cap_excludes_handle_from_queue() -> None:
    capped_cursor = {
        "updated_at": {"capped": {"updatedAt": "2026-07-01T00:00:00+00:00", "detailMisses": 3}},
        "pending_details": ["capped"],
    }

    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.path == "/products.json":
            if request.url.params.get("page") == "1":
                return httpx.Response(
                    200, json={"products": [_quiet_product("capped", "2026-07-01T00:00:00+00:00")]}
                )
            return httpx.Response(200, json={"products": []})
        raise AssertionError(f"unexpected request: {request.url} (capped handle must never be fetched)")

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(), client, capped_cursor, context(warlord_taxonomy()))

    assert result.stats["details_fetched"] == 0
    assert result.observations[0].ean is None
    assert result.cursor["updated_at"]["capped"]["detailMisses"] == 3  # carried forward unchanged
    assert result.cursor["pending_details"] == []


def test_updated_at_change_resets_detail_misses_and_requeues_despite_cap() -> None:
    capped_cursor = {
        "updated_at": {"changed": {"updatedAt": "2020-01-01T00:00:00+00:00", "detailMisses": 3}},
        "pending_details": [],
    }

    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.path == "/products.json":
            if request.url.params.get("page") == "1":
                # bulk updated_at is newer than what's recorded -> stale, re-queued despite cap
                return httpx.Response(
                    200, json={"products": [_quiet_product("changed", "2026-07-01T00:00:00+00:00")]}
                )
            return httpx.Response(200, json={"products": []})
        if request.url.path == "/products/changed.js":
            return httpx.Response(200, json={"variants": [{"sku": "Q1"}]})  # still no barcode
        raise AssertionError(f"unexpected request: {request.url}")

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(), client, capped_cursor, context(warlord_taxonomy()))

    assert result.stats["details_fetched"] == 1  # the updated_at change re-queued it despite the cap
    assert result.cursor["updated_at"]["changed"]["detailMisses"] == 1  # reset to 0, then this miss -> 1
    assert result.cursor["pending_details"] == ["changed"]


def test_enumeration_stops_at_platform_cap_without_requesting_beyond() -> None:
    """Shopify's /products.json 400s once page * limit exceeds 25000 (verified live against
    ret-tistaminis). A store with no natural empty page before that boundary must never be
    asked for page PLATFORM_MAX_PAGES + 1."""
    calls: list[str] = []

    def handler(request: httpx.Request) -> httpx.Response:
        calls.append(str(request.url))
        page = int(request.url.params.get("page"))
        assert page <= PLATFORM_MAX_PAGES, f"requested page {page} beyond the platform cap"
        return httpx.Response(
            200, json={"products": [_quiet_product(f"item-{page}", "2026-07-01T00:00:00+00:00")]}
        )

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(), client, {}, context(warlord_taxonomy(), budget=0))

    assert len(calls) == PLATFORM_MAX_PAGES == 100
    assert result.stats["fetched_pages"] == PLATFORM_MAX_PAGES
    assert result.stats["products_seen"] == PLATFORM_MAX_PAGES
    assert result.stats["enumeration_capped"] == 1
    assert result.stats["enumeration_capped_by_400"] == 0
    assert result.full_sweep is False


def test_scope_max_enumeration_pages_lowers_platform_cap() -> None:
    """`scope.maxEnumerationPages` narrows the bound further -- never raises it."""
    calls: list[str] = []

    def handler(request: httpx.Request) -> httpx.Response:
        calls.append(str(request.url))
        page = request.url.params.get("page")
        assert page == "1", f"requested page {page}, must never go past the scoped bound of 1"
        return httpx.Response(
            200, json={"products": [_quiet_product("known", "2026-07-01T00:00:00+00:00")]}
        )

    # "known" already carries a confirmed ean at the current bulk updated_at -- nothing left
    # to (re)fetch, so pending_details would naturally end up empty.
    cursor = {
        "updated_at": {"known": {"updatedAt": "2026-07-01T00:00:00+00:00", "ean": "1234567890123"}},
        "pending_details": [],
    }
    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(
        descriptor(maxEnumerationPages=1), client, cursor, context(warlord_taxonomy())
    )

    assert len(calls) == 1  # stopped after page 1, never requested page 2
    assert result.stats["fetched_pages"] == 1
    assert result.stats["enumeration_capped"] == 1
    assert result.cursor["pending_details"] == []
    # this store's remainder past page 1 was never observed, not confirmed absent.
    assert result.full_sweep is False


def test_400_mid_enumeration_treated_as_cap_end_not_source_error() -> None:
    """Defensive: if the platform's cap boundary ever moves and a 400 arrives mid-enumeration,
    treat it as a clean cap-end rather than letting FetchError kill the whole source."""
    calls: list[str] = []

    def handler(request: httpx.Request) -> httpx.Response:
        calls.append(str(request.url))
        page = int(request.url.params.get("page"))
        if page <= 3:
            return httpx.Response(
                200, json={"products": [_quiet_product(f"item-{page}", "2026-07-01T00:00:00+00:00")]}
            )
        return httpx.Response(400, json={"errors": "Page 4 Limit exceeds the 25000 limit."})

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(), client, {}, context(warlord_taxonomy(), budget=0))

    assert result.stats["fetched_pages"] == 3
    assert result.stats["products_seen"] == 3
    assert result.stats["enumeration_capped_by_400"] == 1
    assert result.stats["enumeration_capped"] == 1
    assert result.full_sweep is False
    # exactly 4 requests: 3 successful pages + the one that 400'd -- no exception propagated,
    # and no retry storm on the 400 (PoliteClient only retries 429/5xx/transport errors).
    assert len(calls) == 4


def test_400_on_first_page_yields_zero_observations_not_a_crash() -> None:
    """A store that already exceeds the cap on page 1 (e.g. limit itself misconfigured) must
    still complete cleanly -- zero observations lets the minCount contract fire loudly instead
    of a strategy crash masking the real signal."""

    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(400, json={"errors": "Page 1 Limit exceeds the 25000 limit."})

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(), client, {}, context(warlord_taxonomy()))

    assert result.observations == []
    assert result.stats["fetched_pages"] == 0
    assert result.stats["enumeration_capped_by_400"] == 1
    assert result.full_sweep is False


def test_barcode_success_clears_detail_misses_counter() -> None:
    cursor_with_misses = {
        "updated_at": {"p40-medium-tank": {"updatedAt": "2020-01-01T00:00:00+00:00", "detailMisses": 2}},
        "pending_details": ["p40-medium-tank"],
    }
    calls: list[str] = []
    client = PoliteClient(
        "https://store.warlordgames.com", transport=fixture_transport(calls), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(), client, cursor_with_misses, context(warlord_taxonomy()))

    assert result.stats["barcodes_found"] == 1
    assert result.cursor["updated_at"]["p40-medium-tank"]["ean"] == "5060917997751"
    assert "detailMisses" not in result.cursor["updated_at"]["p40-medium-tank"]
    assert result.cursor["pending_details"] == []
    assert result.full_sweep is True


def test_mapping_file_applies_category_hint_from_product_type() -> None:
    """A store whose product_type names the FORMAT ("Paint") rather than a game line.

    Without this, resolve/attributes.py defaults `category` to "miniatures" and warmachine.gg's
    222 P3 pots publish as miniatures. `category` reads the SAME product_type value as gameSystem
    but from an independent map, because one store's product_type cannot answer both questions --
    and a product_type that answers only the category one must still count as unmapped for
    gameSystem exactly once, which is what keeps the unmapped_hints signal honest.
    """
    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.params.get("page") == "1":
            return httpx.Response(
                200,
                json={
                    "products": [
                        {
                            "id": 1,
                            "handle": "p3-paints-arcane-blue",
                            "title": "P3 Paints: Arcane Blue",
                            "vendor": "Warlord Games",
                            "product_type": "Paint",
                            "tags": [],
                            "updated_at": "2026-07-01T00:00:00+00:00",
                            "variants": [{"sku": "SFP3-N136-S", "price": "5.00"}],
                            "images": [],
                        },
                        {
                            "id": 2,
                            "handle": "some-model",
                            "title": "Some Model",
                            "vendor": "Warlord Games",
                            "product_type": "Miniatures",
                            "tags": [],
                            "updated_at": "2026-07-01T00:00:00+00:00",
                            "variants": [{"sku": "SF1", "price": "5.00"}],
                            "images": [],
                        },
                    ]
                },
            )
        return httpx.Response(200, json={"products": []})

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    mappings = {"mfr-warlord-store": {"gameSystem": {}, "faction": {}, "category": {"Paint": "paint"}}}
    result = shopify_strategy(
        descriptor(), client, {}, context(warlord_taxonomy(), budget=0, mappings=mappings)
    )

    by_handle = {obs.key.split(":", 1)[1]: obs for obs in result.observations}
    assert by_handle["p3-paints-arcane-blue"].hints == {
        "category": "paint", "productType": "Paint", "vendor": "Warlord Games",
    }
    # "Miniatures" is deliberately NOT mapped -- it is what the resolver already defaults to.
    assert by_handle["some-model"].hints == {
        "productType": "Miniatures", "vendor": "Warlord Games",
    }
    # Both product_types are unmapped for gameSystem; a category hit does not mask that.
    assert result.stats["unmapped_hints"] == 2


def test_category_map_is_absent_by_default_and_maps_nothing() -> None:
    """No `category` map means no `category` hint -- the mapping half stays inert.

    The RAW half does not: `productType` and `vendor` are recorded whether or not any map matches,
    and that is the whole point. A source with no table is exactly the source whose values nobody
    can see, so it is the one that most needs them stored. Before this, a store could publish
    `product_type: Paint` on every pot for a year and the repo would hold no trace of it.
    """
    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.params.get("page") == "1":
            return httpx.Response(
                200,
                json={
                    "products": [
                        {
                            "id": 1,
                            "handle": "item",
                            "title": "Item",
                            "vendor": "Warlord Games",
                            "product_type": "Paint",
                            "tags": [],
                            "updated_at": "2026-07-01T00:00:00+00:00",
                            "variants": [{"sku": "M1", "price": "5.00"}],
                            "images": [],
                        }
                    ]
                },
            )
        return httpx.Response(200, json={"products": []})

    client = PoliteClient(
        "https://store.warlordgames.com", transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(
        descriptor(), client, {}, context(warlord_taxonomy(), budget=0, mappings={})
    )

    assert result.observations[0].hints == {"productType": "Paint", "vendor": "Warlord Games"}
    assert "category" not in result.observations[0].hints


@pytest.mark.parametrize("variant, price", [
    ({"price": "17.00", "compare_at_price": "20.00"}, 20.0),  # on sale
    ({"price": "20.00", "compare_at_price": None}, 20.0),
    ({"price": "20.00", "compare_at_price": ""}, 20.0),
    ({"price": "35.00", "compare_at_price": "30.00"}, 35.0),  # the shop's mistake
    ({"price": "", "compare_at_price": "30.00"}, None),
    ({}, None),
])
def test_the_price_is_the_one_without_a_sale(variant: dict, price: float | None) -> None:
    assert list_price(variant) == price


def _gang() -> dict:
    """TTCombat's shape: the vendor is the game, and one product holds a miniature to choose."""
    return {
        "handle": "single-miniature",
        "title": "Gang Single Miniature",
        "vendor": "Rumbleslam",
        "updated_at": "2026-12-01T00:00:00+00:00",
        "images": [{"src": "https://cdn.example/gang.jpg"}],
        "variants": [
            {"id": 11, "title": "Brawler", "sku": "G-1", "price": "5.00", "available": True,
             "featured_image": {"src": "https://cdn.example/brawler.jpg"}},
            {"id": 12, "title": "Golem", "sku": "G-2", "price": "7.00", "available": False},
        ],
    }


def _run_shop(products: list[dict], barcodes: dict[str, str], *, budget: int | None = None, cursor: dict | None = None, **scope):
    calls: list[str] = []

    def handler(request: httpx.Request) -> httpx.Response:
        calls.append(request.url.path)
        if request.url.path == "/products.json":
            return httpx.Response(200, json={"products": products if request.url.params["page"] == "1" else []})
        handle = request.url.path.removeprefix("/products/").removesuffix(".js")
        product = next(p for p in products if p["handle"] == handle)
        return httpx.Response(200, json={"variants": [{**v, "barcode": barcodes.get(v["sku"])} for v in product["variants"]]})

    client = PoliteClient(
        base_url="https://store.warlordgames.com", rps=1000.0, transport=httpx.MockTransport(handler), sleep=lambda s: None
    )
    result = shopify_strategy(descriptor(**scope), client, cursor or {}, context(warlord_taxonomy(), budget=budget))
    return result, calls


def test_a_product_sold_in_variants_is_a_row_for_each_with_its_own_facts() -> None:
    result, calls = _run_shop(
        [_gang()], {"G-1": "5060000000011", "G-2": "5060000000028"}, variants=True, manufacturer="Warlord Games"
    )

    rows = {o.sku: o for o in result.observations}
    assert {(o.key, o.name, o.ean, o.priceGbp) for o in rows.values()} == {
        ("mfr-warlord-store:single-miniature?variant=11", "Gang Single Miniature: Brawler", "5060000000011", 5.0),
        ("mfr-warlord-store:single-miniature?variant=12", "Gang Single Miniature: Golem", "5060000000028", 7.0),
    }
    assert rows["G-1"].imageUrl == "https://cdn.example/brawler.jpg"
    assert rows["G-2"].imageUrl == "https://cdn.example/gang.jpg"  # none of its own
    assert (rows["G-1"].availability, rows["G-2"].availability) == ("in_stock", "out_of_stock")
    assert calls.count("/products/single-miniature.js") == 1  # one page states both barcodes
    assert result.full_sweep and result.cursor["pending_details"] == []


def test_a_paint_set_keeps_the_names_its_page_lists() -> None:
    product = {
        "handle": "set", "title": "Core Paint Set", "vendor": "Hobby Accessories", "variants": [{"id": 1, "sku": "S-1"}],
        "body_html": "<p>Our paints are made for miniatures.</p><p>Contains 2 paints:</p><ul><li>Old Rust</li>"
                     "<li>Port Red</li></ul><p>Each paint bottle contains 17ML of the specified colour and conforms to a standard.</p>",
    }
    scope = {"contents": "names", "contentsOf": "Paint Set$", "contentsAfter": r"^contains \d+ paints"}

    boxed, _ = _run_shop([product], {}, manufacturer="Warlord Games", **scope)
    other, _ = _run_shop([{**product, "title": "Paint Rack"}], {}, manufacturer="Warlord Games", **scope)

    assert boxed.observations[0].hints["contentNames"] == ["Old Rust", "Port Red"]
    assert "contentNames" not in other.observations[0].hints


def test_variants_that_share_one_number_are_one_row() -> None:
    product = _gang()
    product["variants"][1]["sku"] = "G-1"

    result, _ = _run_shop([product], {}, variants=True, manufacturer="Warlord Games")

    assert [(o.key, o.name) for o in result.observations] == [
        ("mfr-warlord-store:single-miniature", "Gang Single Miniature")
    ]


def test_a_shop_can_be_read_for_the_listings_with_a_tag_and_its_own_numbers_are_no_barcodes() -> None:
    def listing(handle: str, vendor: str, tags: list[str]) -> dict:
        return {"handle": handle, "title": handle, "vendor": vendor, "tags": tags, "variants": [{"id": 1, "sku": handle}]}

    result, _ = _run_shop(
        [listing("P1001", "Owner_INV", ["Pigment", "SWM"]), listing("TER017", "Owner_ROY", []), listing("TWIX", "Owner", ["Snack"])],
        {"P1001": "700646491742", "TER017": "54626863"},
        manufacturer="Warlord Games", tags=["SWM"], vendors=["Owner_ROY"], barcodeOf=r"\d{12}",
    )

    assert {(o.sku, o.ean) for o in result.observations} == {("P1001", "700646491742"), ("TER017", None)}
    assert (result.stats["out_of_scope_vendor"], result.stats["barcodes_not_taken"]) == (1, 1)


def test_without_the_option_a_product_stays_one_row_and_its_vendor_must_be_known() -> None:
    assert _run_shop([_gang()], {})[0].observations == []

    result, _ = _run_shop([_gang()], {}, manufacturer="Warlord Games")

    assert [(o.sku, o.manufacturer, o.hints["vendor"]) for o in result.observations] == [
        ("G-1", "warlord-games", "Rumbleslam")
    ]
