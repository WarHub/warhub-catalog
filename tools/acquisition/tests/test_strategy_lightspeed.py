"""Lightspeed strategy: a shop's listing, a hundred articles a request."""
import httpx
import pytest

from warhub_acquisition.acquire.client import FetchError, PoliteClient
from warhub_acquisition.acquire.runner import AcquireContext
from warhub_acquisition.acquire.strategies.lightspeed import article_name, lightspeed_strategy
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

BASE = "https://shop.example"
TAXONOMY = Taxonomy({
    "army-painter": Manufacturer(
        slug="army-painter", name="The Army Painter", vendorNames=["The Army Painter"],
        codeStrip=["TAP"], codePattern=r"(?P<paint>WP\d{4})P?"),
    "vallejo": Manufacturer(slug="vallejo", name="Vallejo", vendorNames=["Vallejo"], codeStrip=["VAL"], codePattern=r"\d{5}"),
})


def article(ident: int, brand: str | None, code: str, title: str, **more) -> dict:
    return {"id": ident, "brand": {"title": brand} if brand else False, "code": code, "sku": code, "ean": "",
            "title": title, "url": f"article-{ident}.html", "available": True, "image": 0,
            "price": {"price_incl": 0}, **more}


PAGES = {
    "/en/collection/": [
        article(1, "The Army Painter", "TAPWP3175P", "Brush-On Primer - 18ml - WP3175", ean="5713799317505",
                price={"price_incl": 3.75}, image=77),
        article(2, "Woodland Scenics", "WS1", "Grass - WS1"),
    ],
    "/en/collection/page2.html": [
        article(2, "Woodland Scenics", "WS1", "Grass - WS1"),
        article(3, "Vallejo", "VAL 73191", "Pigment Set Mud & Sand - 35ml - 71391", available=False),
    ],
}


def run(count: int = 3):
    asked = []

    def answer(request: httpx.Request) -> httpx.Response:
        asked.append(request.url)
        rows = PAGES[request.url.path]
        return httpx.Response(200, json={
            "shop": {"id": 7221, "currency": "eur"},
            "collection": {"count": count, "pages": 2, "products": {str(r["id"]): r for r in rows}},
        })

    client = PoliteClient(BASE, rps=1000, transport=httpx.MockTransport(answer))
    descriptor = SourceDescriptor(
        id="ret-shop", kind="retailer", strategy="lightspeed", baseUrl=BASE, scope={"listing": "/en/collection/"})
    context = AcquireContext(taxonomy=TAXONOMY, mappings={}, run_date="2026-12-23", budget=None)
    return lightspeed_strategy(descriptor, client, {}, context), asked


def test_an_article_of_the_listing_is_a_row() -> None:
    result, asked = run()
    primer, pigments = result.observations
    assert (primer.key, primer.name, primer.sku, primer.ean) == (
        "ret-shop:1", "Brush-On Primer - 18ml", "TAPWP3175P", "5713799317505")
    assert (primer.url, primer.priceEur, primer.availability) == (f"{BASE}/en/article-1.html", 3.75, "in_stock")
    assert primer.imageUrl == "https://cdn.webshopapp.com/shops/7221/files/77/image.jpg"
    assert primer.hints == {"vendor": "The Army Painter"}
    assert (pigments.ean, pigments.priceEur, pigments.imageUrl, pigments.availability) == (None, None, None, "out_of_stock")
    assert [url.path for url in asked] == list(PAGES) and all(url.params["sort"] == "asc" for url in asked)


def test_an_article_of_a_maker_nobody_tracks_is_listed_and_not_kept() -> None:
    result, _ = run()
    assert result.listed == {"ret-shop:2"} and result.stats["skipped_unknown_vendor"] == 1


def test_a_listing_read_short_is_no_full_sweep() -> None:
    assert run()[0].full_sweep
    assert not run(count=4)[0].full_sweep


@pytest.mark.parametrize(("title", "number", "manufacturer", "name"), [
    ("Wet Palette - TL5051", "TL5051", "army-painter", "Wet Palette"),
    ("Pigment Set Mud & Sand - 35ml - 71391", "VAL 73191", "vallejo", "Pigment Set Mud & Sand - 35ml"),  # a misprint
    ("Model Color Dark Sea Blue - 18ml -70898", "VAL 70898", "vallejo", "Model Color Dark Sea Blue - 18ml"),
    ("Starter Set – 12 colors - Brush – 70266", "VAL-70266", "vallejo", "Starter Set – 12 colors - Brush"),
    ("Agrax Earthshade - Shade Paint - 24-15", "24-15", "games-workshop", "Agrax Earthshade - Shade Paint"),
    ("Master Volume 2 - 154pag", "VAL 75010", "vallejo", "Master Volume 2 - 154pag"),
    ("Drill", "TL5031", "army-painter", "Drill"),
])
def test_the_article_number_is_no_part_of_the_name(title: str, number: str, manufacturer: str, name: str) -> None:
    assert article_name(title, number, manufacturer, TAXONOMY) == name


def test_an_answer_that_is_no_listing_fails() -> None:
    client = PoliteClient(BASE, rps=1000, transport=httpx.MockTransport(lambda _: httpx.Response(200, json={"brands": {}})))
    descriptor = SourceDescriptor(
        id="ret-shop", kind="retailer", strategy="lightspeed", baseUrl=BASE, scope={"listing": "/en/collection/"})
    with pytest.raises(FetchError):
        lightspeed_strategy(
            descriptor, client, {}, AcquireContext(taxonomy=TAXONOMY, mappings={}, run_date="2026-12-23", budget=None))
