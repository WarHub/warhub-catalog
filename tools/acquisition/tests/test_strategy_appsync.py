"""Corvus Belli's shop (acquire/strategies/appsync.py)."""

import json
from pathlib import Path

import httpx

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.acquire.strategies.appsync import appsync_strategy
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation
from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

FIXTURE = Path(__file__).parent / "fixtures" / "appsync" / "cb-infinity-page.json"
GAME = {"as": "infinity", "type": "infinity", "game": "wargame", "gameSystem": "infinity"}
BOOKS = {"as": "infinity", "type": "books"}


def product(slug: str, reference: str, *languages: tuple[str, str], **more: object) -> dict:
    options = [{"group": "lang", "option": name, "reference": number, "outstock": False} for name, number in languages]
    return {
        "slug": slug, "reference": reference, "shortname": slug.replace("-", " ").title(), "price": 10,
        "outstock": False, "preorder": None, "category": {"type": "infinity", "game": "wargame", "cat": "miniatures"},
        "img": {"front": {"img": f"{slug}.png"}}, "meta": {"options": options},
    } | more


def run(shelves: dict[str, list[list[dict]]], *sections: dict, **scope: object) -> StrategyResult:
    """`shelves`: by a section's `type`, its pages."""

    def answer(request: httpx.Request) -> httpx.Response:
        asked = json.loads(request.content)["variables"]
        pages = shelves.get(asked["category"]["type"], [])
        page = pages[asked["page"] - 1] if pages else []
        # The shop writes the number of pages as `2.0`.
        return httpx.Response(200, json={"data": {"products": {"products": page, "pages": float(len(pages))}}})

    descriptor = SourceDescriptor(
        id="mfr-corvus-belli", kind="manufacturer", strategy="appsync", baseUrl="https://store.corvusbelli.com",
        scope={"manufacturer": "Corvus Belli", "sections": list(sections or [GAME]), **scope},
    )
    taxonomy = Taxonomy({"corvus-belli": Manufacturer(slug="corvus-belli", name="Corvus Belli")})
    client = PoliteClient(transport=httpx.MockTransport(answer), base_url=None, sleep=lambda s: None)
    return appsync_strategy(
        descriptor, client, {}, AcquireContext(taxonomy=taxonomy, budget=None, run_date="2026-12-25", mappings={})
    )


def rows(result: StrategyResult) -> dict[str, Observation]:
    return {o.key.removeprefix("mfr-corvus-belli:"): o for o in result.observations}


def test_the_strategy_is_registered() -> None:
    assert STRATEGIES["appsync"] is appsync_strategy


def test_a_product_as_the_shop_answered_it() -> None:
    found = rows(run({"infinity": [json.loads(FIXTURE.read_text(encoding="utf-8"))["products"]]}))

    pack = found["infinity:steel-phalanx-action-pack"]
    assert (pack.name, pack.sku, pack.priceEur, pack.availability, pack.ean) == (
        "Steel Phalanx Action Pack", "280888-1149", 92.5, "in_stock", None,
    )
    assert pack.url == "https://store.corvusbelli.com/en/wargames/infinity/miniatures/steel-phalanx-action-pack"
    assert pack.imageUrl == (
        "https://assets.corvusbelli.net/store/products/wargames/infinity/front/xl/steel-phalanx-action-pack.png"
    )
    assert pack.hints == {"shelf": "wargames > infinity > miniatures", "gameSystem": "infinity"}
    assert (found["infinity:death-song"].name, found["infinity:death-song"].availability) == (
        "Death Song", "out_of_stock",
    )


def test_every_page_of_every_section_is_read_and_a_product_is_taken_once() -> None:
    novel = product("a-novel", "WHP-1")
    result = run(
        {"infinity": [[product("one", "280001")], [product("two", "280002"), novel]], "books": [[novel]]}, GAME, BOOKS
    )
    assert set(rows(result)) == {"infinity:one", "infinity:two", "infinity:a-novel"}
    assert (result.stats["fetched_pages"], result.full_sweep) == (3, True)


def test_each_language_is_a_product_of_its_own() -> None:
    box = product("sandtrap", "OPSAND", ("Spanish", "280052-1100"), ("English", "280053-1101"))
    box["meta"]["options"][1]["group"] = " lang"  # as the shop has it on seven products
    found = rows(run({"infinity": [[box]]}))
    assert {key: (o.name, o.sku) for key, o in found.items()} == {
        "infinity:sandtrap": ("Sandtrap", "280053-1101"),
        "infinity:sandtrap:spanish": ("Sandtrap (Spanish)", "280052-1100"),
    }


def test_a_bundle_does_not_take_the_number_of_the_book_in_it() -> None:
    languages = (("Spanish", "287601"), ("English", "287603"))
    found = rows(run({"infinity": [[
        product("book", "287600", *languages), product("bundle-a", "HYPER-A", *languages),
        product("bundle-b", "HYPER-B", *languages),
    ]]}))
    assert {key: o.sku for key, o in found.items()} == {
        "infinity:book": "287603", "infinity:book:spanish": "287601",
        "infinity:bundle-a": "HYPER-A", "infinity:bundle-b": "HYPER-B",
    }


def test_the_game_is_that_of_the_products_own_shelf() -> None:
    filed = {"type": "warcrow", "game": "wargame", "cat": "accesories"}
    old = {"type": "wargames", "game": "infinity", "cat": "books"}
    warcrow = {"as": "warcrow", "type": "warcrow", "game": "wargame", "gameSystem": "warcrow"}
    rules = {"type": "books", "game": "rules", "cat": None}
    found = rows(run(
        {"infinity": [[product("feudom-bases", "WW20005-0048", category=filed)]],
         "books": [[product("novel", "WHP-1", category=old), product("warcrow", "WW30003", category=rules)]]},
        GAME, warcrow, BOOKS,
    ))
    assert {key: o.hints.get("gameSystem") for key, o in found.items()} == {
        "infinity:feudom-bases": "warcrow", "infinity:novel": "infinity", "infinity:warcrow": None,
    }


def test_other_makers_goods_and_nameless_products_are_left_out() -> None:
    result = run(
        {"infinity": [[product("figure", "JT5499"), product("blank", "280009", shortname=" "), product("ok", "280001")]]},
        notOurs=r"^JT\d",
    )
    assert set(rows(result)) == {"infinity:ok"}
    assert (result.stats["skipped_not_ours"], result.stats["skipped_missing_name"]) == (1, 1)


def test_what_is_ordered_ahead_is_not_in_stock() -> None:
    found = rows(run({"infinity": [[
        product("soon", "280001", preorder={"from": "2027-01-01"}), product("gone", "280002", outstock=True)
    ]]}))
    assert {o.availability for o in found.values()} == {"out_of_stock"}


def test_an_unknown_maker_is_counted_and_not_guessed() -> None:
    result = run({"infinity": [[product("one", "280001")]]}, manufacturer="Someone Else")
    assert (result.observations, result.stats["skipped_unknown_vendor"]) == ([], 1)
