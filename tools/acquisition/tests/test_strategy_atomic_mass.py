"""Atomic Mass Games' product list: its pages, the number in front of a title, and the site's terms."""
import httpx

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import AcquireContext
from warhub_acquisition.acquire.strategies.atomic_mass import atomic_mass_strategy
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

BASE = "https://www.atomicmassgames.com"
TERMS = {
    "game_line": [{"id": 148, "name": "Star Wars: Legion"}, {"id": 147, "name": "Marvel: Crisis Protocol"}],
    "product_type": [{"id": 99, "name": "Unit Expansion"}],
    "faction": [{"id": 140, "name": "Star Wars: Legion Rebel Alliance"}, {"id": 5, "name": "Star Wars: Legion Scum &amp; Villainy"}],
}


def product(slug: str, title: str, code: str | None, button: str = "Buy Now", **terms) -> dict:
    """As the site's interface states it (2026-12-25, shortened)."""
    number = f'<span class="product-code">{code}</span> ' if code else ""
    return {
        "slug": slug, "link": f"{BASE}/character/{slug}/", "title": {"rendered": title},
        "content": {"rendered": (
            f'\n<section>\n<h1>{number}{title}</h1><p>Text.</p><a class="btn btn-style mt-3" href="https://shop"\n'
            f' target="_blank">{button}</a></section><section><a class="btn btn-style" href="/">Buy Now</a></section>'
        )},
        "game_line": [], "product_type": [], "faction": [],
        "yoast_head_json": {"og_image": [{"url": f"https://cdn.example/{slug}.webp"}]}, **terms,
    }


PAGES = {
    1: [product("x-wing-fighter", "X-Wing Fighter", "SWQ164", "Pre-Order Now", game_line=[148], product_type=[99], faction=[140, 5])],
    2: [product("angel-archangel", "Angel &amp; Archangel", "CP152", "Currently Unavailable", game_line=[147]), product("soon", "Soon", None)],
}


def run(manufacturer: str = "Atomic Mass Games"):
    def handler(request: httpx.Request) -> httpx.Response:
        kind, page = request.url.path.rsplit("/", 1)[-1], int(request.url.params["page"])
        rows, pages = (PAGES[page], len(PAGES)) if kind == "character" else (TERMS[kind], 1)
        return httpx.Response(200, json=rows, headers={"X-WP-TotalPages": str(pages)})

    taxonomy = Taxonomy({"atomic-mass-games": Manufacturer(slug="atomic-mass-games", name="Atomic Mass Games", vendorNames=["Atomic Mass Games"])})
    descriptor = SourceDescriptor(id="mfr-test", kind="manufacturer", strategy="atomic-mass", baseUrl=BASE, scope={"manufacturer": manufacturer})
    return atomic_mass_strategy(
        descriptor, PoliteClient(BASE, rps=1000, transport=httpx.MockTransport(handler)), {},
        AcquireContext(taxonomy=taxonomy, mappings={}, run_date="2026-12-25", budget=None),
    )


def test_every_page_is_read_and_the_number_is_the_one_before_the_title() -> None:
    result = run()
    angel, fighter = result.observations
    assert (angel.sku, angel.name, angel.hints) == ("CP152", "Angel & Archangel", {"game": ["Marvel: Crisis Protocol"]})
    assert (fighter.key, fighter.sku, fighter.name) == ("mfr-test:x-wing-fighter", "SWQ164", "X-Wing Fighter")
    assert (fighter.url, fighter.imageUrl) == (f"{BASE}/character/x-wing-fighter/", "https://cdn.example/x-wing-fighter.webp")
    assert result.full_sweep and result.stats["products_seen"] == 3


def test_the_banners_button_says_whether_it_can_be_bought(monkeypatch) -> None:
    assert [row.availability for row in run().observations] == ["out_of_stock", None]
    monkeypatch.setitem(PAGES, 2, [product("angel-archangel", "Angel &amp; Archangel", "CP152", "Buy now")])
    assert run().observations[0].availability == "in_stock"


def test_the_games_name_is_left_out_of_the_faction() -> None:
    fighter = run().observations[1]
    assert fighter.hints == {
        "game": ["Star Wars: Legion"], "type": ["Unit Expansion"], "factions": ["Rebel Alliance", "Scum & Villainy"],
    }


def test_a_page_without_a_number_is_counted_and_left_out() -> None:
    assert run().stats["skipped_no_code"] == 1


def test_a_maker_the_taxonomy_does_not_know_is_refused() -> None:
    result = run("Someone Else")
    assert result.observations == [] and result.stats["skipped_unknown_vendor"] == 3
