"""PrestaShop: a shelf read as data, page by page."""
import httpx

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import AcquireContext
from warhub_acquisition.acquire.strategies.prestashop import prestashop_strategy
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

TAXONOMY = Taxonomy(manufacturers={"micro-art-studio": Manufacturer(slug="micro-art-studio", name="Micro Art Studio")})


def product(number: int, **kw) -> dict:
    return {
        "id_product": number,
        "reference": f"B{number:05}",
        "name": f"Ruins Bases {number}",
        "url": f"https://shop.test/en/ruins/{number}-ruins-bases.html?from=shelf",
        "category_name": "Ruins",
        "cover": {"large": {"url": f"https://shop.test/{number}-large_default/ruins.jpg"}},
        "regular_price_amount": 24.9,
        "price_amount": 19.9,
    } | kw


def shelf(*products: dict, pages: int = 1) -> httpx.Response:
    return httpx.Response(200, json={"products": list(products), "pagination": {"pages_count": pages}})


def run(pages: list[httpx.Response], **scope):
    asked: list[httpx.Request] = []

    def answer(request: httpx.Request) -> httpx.Response:
        asked.append(request)
        return pages[len(asked) - 1]

    descriptor = SourceDescriptor(
        id="mfr-microart",
        kind="manufacturer",
        strategy="prestashop",
        baseUrl="https://shop.test",
        scope={"manufacturer": "Micro Art Studio", "shelf": "/en/2-home"} | scope,
    )
    client = PoliteClient("https://shop.test", rps=1000, transport=httpx.MockTransport(answer))
    context = AcquireContext(taxonomy=TAXONOMY, mappings={}, run_date="2026-12-25", budget=10)
    return prestashop_strategy(descriptor, client, {}, context), asked


def test_every_page_of_the_shelf_is_read() -> None:
    result, asked = run(
        [
            shelf(product(2, name="Discworld Death &amp; Death of Rats"), pages=2),
            shelf(product(1, reference="", cover=None, category_name=""), pages=2),
        ]
    )
    assert [request.url.params["page"] for request in asked] == ["1", "2"]
    assert asked[0].headers["x-requested-with"] == "XMLHttpRequest"
    assert result.full_sweep
    bare, full = result.observations
    assert (bare.key, bare.sku, bare.imageUrl, bare.hints) == ("mfr-microart:1", None, None, {})
    assert (full.name, full.sku, full.hints) == ("Discworld Death & Death of Rats", "B00002", {"categories": ["Ruins"]})
    assert full.url == "https://shop.test/en/ruins/2-ruins-bases.html"
    assert full.priceEur is None


def test_the_list_price_is_read_where_the_shop_has_one_currency() -> None:
    result, _ = run([shelf(product(1))], currency="eur")
    assert float(result.observations[0].priceEur) == 24.9


def test_an_unknown_maker_stores_nothing() -> None:
    result, _ = run([shelf(product(1))], manufacturer="Somebody Else")
    assert not result.observations
    assert not result.full_sweep
