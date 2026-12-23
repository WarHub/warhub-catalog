"""scripts/gen_paint_store_barcodes.py: which of a shop's products are read, and what their pages state."""
import importlib.util
import json
import sys
from pathlib import Path

import pytest

from warhub_acquisition.acquire.client import FetchError

SCRIPT = Path(__file__).resolve().parents[3] / "tools/acquisition/scripts/gen_paint_store_barcodes.py"


@pytest.fixture
def module(monkeypatch: pytest.MonkeyPatch):
    if not SCRIPT.exists():
        pytest.skip("gen_paint_store_barcodes.py not present (package tested outside the monorepo)")
    spec = importlib.util.spec_from_file_location("gen_paint_store_barcodes", SCRIPT)
    loaded = importlib.util.module_from_spec(spec)
    monkeypatch.setitem(sys.modules, spec.name, loaded)
    spec.loader.exec_module(loaded)
    return loaded


def test_only_a_brands_paints_are_asked_for_a_barcode(module) -> None:
    listed = [
        {"handle": "black", "title": "Matt Black Spray - 500ml", "vendor": "Colour Forge"},
        {"handle": "magnets", "title": "Magnets 5x1mm", "vendor": "Colour Forge"},
        {"handle": "other", "title": "Grey Primer 500ml", "vendor": "Somebody Else"},
    ]
    asked = []

    class Shop:
        def get_json(self, path: str, params: dict | None = None) -> dict:
            asked.append(path)
            if path.endswith("/products.json"):
                return {"products": listed if params["page"] == 1 else []}
            return {"title": "Matt Black Spray - 500ml", "variants": [{"sku": "46056", "barcode": "5060843100508"}]}

    rows, scanned = module.scan_shopify(Shop(), {
        "id": "shop", "baseUrl": "https://shop.example", "collections": ["forge"], "vendors": ["Colour Forge"],
        "titleMatches": r"(?i)500\s?ml"})
    assert scanned == 3 and asked == ["/collections/forge/products.json"] * 2 + ["/products/black.js"]
    assert rows == [{"sku": "46056", "ean": "5060843100508", "name": "Matt Black Spray - 500ml",
                     "url": "https://shop.example/products/black", "store": "shop"}]


def _json_ld(data: object) -> str:
    return f'<h1>Heading</h1><script type="application/ld+json">{json.dumps(data)}</script>'


BLACK = _json_ld({"@type": "Product", "name": "Scale75 - Black", "sku": "SCA-SC-00", "gtin13": "8412548245591"})


class Pages:
    """A shop as its pages, by path. A number is the status it answers with instead."""

    def __init__(self, pages: dict[str, str | int]) -> None:
        self.pages, self.asked = pages, []

    def get_text(self, path: str) -> str:
        self.asked.append(path)
        page = self.pages.get(path, 404)
        if isinstance(page, int):
            raise FetchError(path, page)
        return page


STORE = {"id": "shop", "baseUrl": "https://shop.example", "listings": ["/scale75/"], "nextPage": "page-{n}/",
         "urlMatches": r"^/[a-z]+-17ml/$"}


def test_a_page_without_a_wanted_product_does_not_end_the_shelf(module) -> None:
    """Tamiya's shelf begins with forty pages of tanks."""
    shop = Pages({
        "/scale75/": '<a href="/tank/">Tank</a>', "/scale75/page-2/": '<a href="/black-17ml/">Black</a>', "/scale75/page-3/": 404,
        "/black-17ml/": BLACK,
    })
    rows, scanned = module.scan_pages(shop, STORE)
    assert ([row["sku"] for row in rows], scanned) == (["SCA-SC-00"], 1)


def test_a_shelf_is_read_page_by_page_and_each_product_on_its_own(module) -> None:
    shop = Pages({
        "/scale75/": '<a href="/black-17ml/">Black</a> <a href="/basket/">Basket</a> <a href="https://shop.example/gone-17ml/">',
        "/scale75/page-2/": '<a href="/black-17ml/">Black</a> <a href="/white-17ml/">White</a>',
        # A shop answers a page past the last with its last one, or sends the reader back to the first.
        "/scale75/page-3/": '<a href="/white-17ml/">White</a>',
        "/black-17ml/": BLACK, "/white-17ml/": "<h1>White, no barcode</h1>", "/gone-17ml/": 302,
    })
    rows, scanned = module.scan_pages(shop, STORE)
    assert rows == [{"sku": "SCA-SC-00", "ean": "8412548245591", "name": "Scale75 - Black",
                     "url": "https://shop.example/black-17ml/", "store": "shop"}]
    assert scanned == 3
    assert shop.asked == ["/scale75/", "/scale75/page-2/", "/scale75/page-3/", "/black-17ml/", "/gone-17ml/", "/white-17ml/"]


@pytest.mark.parametrize("past_the_end", [301, 302, 404])
def test_a_shelf_ends_where_the_shop_has_no_further_page(module, past_the_end: int) -> None:
    shop = Pages({"/scale75/": '<a href="/black-17ml/">', "/scale75/page-2/": past_the_end, "/black-17ml/": BLACK})
    assert len(module.scan_pages(shop, STORE)[0]) == 1


@pytest.mark.parametrize("path", ["/scale75/", "/scale75/page-2/", "/black-17ml/"])
def test_a_refusal_is_no_end_of_a_shelf(module, path: str) -> None:
    shop = Pages({"/scale75/": '<a href="/black-17ml/">', "/black-17ml/": BLACK} | {path: 429})
    with pytest.raises(FetchError):
        module.scan_pages(shop, STORE)


def test_a_shelf_may_mark_its_products_and_a_sitemap_lists_them(module) -> None:
    shelf = '<a href="/other-17ml/">See also</a> <a href="/black-17ml/" class="name">Black</a>'
    shop = Pages({"/scale75/": shelf, "/black-17ml/": BLACK})
    assert module.scan_pages(shop, STORE | {"productLink": '<a href="([^"]+)" class="name"'})[1] == 1

    shop = Pages({"/sitemap.xml": "<loc>https://shop.example/black-17ml/</loc><loc>https://shop.example/about/</loc>",
                  "/black-17ml/": BLACK})
    one_page = {k: v for k, v in STORE.items() if k != "nextPage"} | {"listings": ["/sitemap.xml"]}
    assert [r["sku"] for r in module.scan_pages(shop, one_page)[0]] == ["SCA-SC-00"]
    assert shop.asked == ["/sitemap.xml", "/black-17ml/"]


@pytest.mark.parametrize(("page", "expected"), [
    (BLACK, ("SCA-SC-00", "8412548245591", "Scale75 - Black")),
    # The maker's own number, where the shop states one beside its own; a barcode of the United States.
    (_json_ld({"@graph": [{"@type": "WebPage"}, {"@type": "Product", "name": "Red Brick", "sku": "71", "mpn": "09001",
                                                 "gtin12": "762486090011"}]}), ("09001", "762486090011", "Red Brick")),
    ('<h1 class="x">Azure <b>Blue</b></h1><meta itemprop="sku" content="3210257"><meta itemprop="gtin13" content="8432074002574">',
     ("3210257", "8432074002574", "Azure Blue")),
    ('<script type="application/ld+json">{broken</script>', ("", "", None)),
    (_json_ld({"@type": "Product", "name": "No barcode", "sku": "1"}), ("", "", "Heading")),
])
def test_a_product_page_states_its_article_and_barcode(module, page: str, expected: tuple) -> None:
    stated = module._stated_product(page)
    assert (stated["sku"], stated["ean"], stated["name"]) == expected


def test_one_store_is_read_and_the_others_keep_their_rows(module, monkeypatch: pytest.MonkeyPatch, tmp_path: Path) -> None:
    config = tmp_path / "store-sources.yaml"
    config.write_text(json.dumps({"scale75": {"stores": [
        {"id": "first", "baseUrl": "https://first.example", "platform": "fake"},
        {"id": "second", "baseUrl": "https://second.example", "platform": "fake"},
    ]}, "reaper": {"stores": [{"id": "first", "baseUrl": "https://first.example", "platform": "fake"}]}}), encoding="utf-8")
    stated = {"first": "old", "second": "old"}

    class Client:
        def __init__(self, *args: object, **kwargs: object) -> None:
            pass

    class Policy:
        def crawl_delay(self, agent: str) -> None:
            return None

    monkeypatch.setattr(module, "CONFIG", config)
    monkeypatch.setattr(module, "OUT_DIR", tmp_path / "stores")
    monkeypatch.setattr(module, "PoliteClient", Client)
    monkeypatch.setattr(module, "fetch_policy", lambda probe, base: Policy())
    monkeypatch.setitem(module.SCANNERS, "fake", lambda client, store: ([
        {"sku": store["id"], "ean": "1", "name": stated[store["id"]], "url": "u", "store": store["id"]}], 1))

    def run(*args: str) -> dict[str, str]:
        monkeypatch.setattr(sys, "argv", ["gen_paint_store_barcodes.py", *args])
        module.main()
        return {row["store"]: row["name"] for row in module.committed("scale75")[1]}

    assert run("scale75") == {"first": "old", "second": "old"}
    assert not (tmp_path / "stores/reaper.yaml").exists()
    stated |= {"first": "new", "second": "new"}
    assert run("scale75/second") == {"first": "old", "second": "new"}
    assert list(module.committed("scale75")[0]) == ["first", "second"]
    assert run("scale75") == {"first": "new", "second": "new"}
