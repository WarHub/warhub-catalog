"""OpenCart shelves: tiles, their pager, and one observation per product."""
import httpx

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import AcquireContext
from warhub_acquisition.acquire.strategies.opencart_paints import opencart_paints_strategy, parse_listing
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

BASE = "https://mrpaint.sk"


def tile(product_id: int, name: str, picture: str = "MRP-Lac./web_swatch_MRP_026a-228x228.jpg") -> str:
    """As the shop's theme draws it (2026-12-24, shortened): a pop-up first, then the tile."""
    small = f"{BASE}/image/cache/catalog/{picture}"
    return (
        f'<div class="product-thumb transition "><div class="quick_info"><a href="{BASE}/x?product_id={product_id}">'
        f'<img alt="{name}" src="{small}"/></a> 9.99€</div></div>'
        f'<div class="product-thumb transition ">\n <div class="image">\n'
        f'<a class="lazy" href="{BASE}/farby?product_id={product_id}&amp;limit=100">\n'
        f'<img alt="{name}"\n title="{name}" data-src="{small}"/></a></div>'
        f'<p class="price">5.54€ <span class="price-tax">Ex Tax: 4.50€</span></p></div>'
    )


PAGES = {
    ("/farby/Clear", 1): tile(351, "MRP-270 VIOLET clear") + "Showing 1 to 1 of 1 (1 Pages)",
    ("/farby", 1): tile(26, "MRP-026  4BO Russian &quot;Green&quot;") + tile(351, "MRP-270 VIOLET clear")
    + "Showing 1 to 2 of 3 (2 Pages)",
    ("/farby", 2): tile(260, "MR. WELDER ", "web swatch-1-228x228.jpg") + "Showing 3 to 3 of 3 (2 Pages)",
}


def run(vendor: str = "MR. Paint"):
    def handler(request: httpx.Request) -> httpx.Response:
        assert request.url.params["limit"] == "100"
        return httpx.Response(200, text=PAGES[request.url.path, int(request.url.params["page"])])

    descriptor = SourceDescriptor(
        id="mfr-test", kind="manufacturer", strategy="opencart-paints", baseUrl=BASE,
        scope={
            "manufacturer": vendor, "currency": "eur", "code": r"MRP-(?:[A-Z]+\d*|\d+)(?= )", "codes": {"MR. WELDER": "MRP-W"},
            "shelves": [{"path": "farby/Clear", "label": "Clear"}, {"path": "farby", "label": "Paints"}],
        },
    )
    taxonomy = Taxonomy({"mr-paint": Manufacturer(slug="mr-paint", name="MR. Paint", vendorNames=[])})
    client = PoliteClient(BASE, rps=1000, transport=httpx.MockTransport(handler))
    return opencart_paints_strategy(
        descriptor, client, {}, AcquireContext(taxonomy=taxonomy, mappings={}, run_date="2026-12-24", budget=None)
    )


def test_every_page_of_a_shelf_is_read_and_a_product_is_kept_once() -> None:
    result = run()
    assert [(o.key, o.sku, o.name) for o in result.observations] == [
        ("mfr-test:26", "MRP-026", 'MRP-026 4BO Russian "Green"'),
        ("mfr-test:260", "MRP-W", "MR. WELDER"),
        ("mfr-test:351", "MRP-270", "MRP-270 VIOLET clear"),
    ]
    assert result.stats["fetched_pages"] == 3 and result.full_sweep
    assert result.observations[0].hints == {"category": "paint", "line": "Paints"}
    assert result.observations[2].hints == {"category": "paint", "line": "Clear", "lines": ["Clear", "Paints"]}


def test_the_price_is_the_tiles_and_the_picture_is_the_original() -> None:
    green, welder, _ = run().observations
    assert green.priceEur == 5.54
    assert green.imageUrl == f"{BASE}/image/catalog/MRP-Lac./web_swatch_MRP_026a.jpg"
    assert welder.imageUrl == f"{BASE}/image/catalog/web%20swatch-1.jpg"


def test_a_tile_without_a_link_is_no_product() -> None:
    assert parse_listing('<div class="product-thumb"><div class="image"><img alt="x" src="x.jpg"></div></div>') == []


def test_an_unknown_maker_observes_nothing() -> None:
    result = run("Somebody Else")
    assert result.observations == [] and result.stats["skipped_unknown_vendor"] == 3
