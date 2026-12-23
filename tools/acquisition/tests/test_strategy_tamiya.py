"""Tamiya strategy: cp932 lists, their pager, and one observation per item number."""
import httpx

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import AcquireContext
from warhub_acquisition.acquire.strategies.tamiya import parse_listing, tamiya_strategy
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

BASE = "https://www.tamiya.com"


def tile(item: str, name: str) -> str:
    return (
        f'<li><a href="{BASE}/english/products/{item}/index.html" class="c" data-article="{item}" data-x="1">\n'
        f'<div><img class="lazy" src="//d7z22c0gz59ng.cloudfront.net/{item}/top.jpg"></div>'
        f"<h3><span>ITEM {item}</span>{name}</h3></a></li>"
    )


PAGES = {
    ("e_1", 1): tile("81301", "ACRYLIC XF-1 FLAT BLACK") + '<a href="?absolutepage=2">2</a>',
    ("e_1", 2): tile("81371", "ACRYLIC XF-71 COCKPIT GREEN (IJN) \u2161 &amp; MORE") + '<a href="?absolutepage=1">1</a>',
    ("e_2", 1): tile("81301", "ACRYLIC XF-1 FLAT BLACK") + tile("87102", "MARK FIT"),
}


def run(slug: str = "tamiya"):
    def handler(request: httpx.Request) -> httpx.Response:
        key = (request.url.params["genre_item"], int(request.url.params["absolutepage"]))
        return httpx.Response(200, content=PAGES[key].encode("cp932"), headers={"content-type": "text/html"})

    descriptor = SourceDescriptor(
        id="mfr-tamiya", kind="manufacturer", strategy="tamiya", baseUrl=BASE,
        scope={"manufacturer": "Tamiya", "categories": [{"id": 1, "label": "Acrylic Paint"}, {"id": 2, "label": "Other"}]},
    )
    taxonomy = Taxonomy({slug: Manufacturer(slug=slug, name=slug, vendorNames=["Tamiya"] if slug == "tamiya" else [])})
    client = PoliteClient(BASE, rps=1000, transport=httpx.MockTransport(handler))
    return tamiya_strategy(
        descriptor, client, {}, AcquireContext(taxonomy=taxonomy, mappings={}, run_date="2026-12-23", budget=None)
    )


def test_a_list_is_read_to_its_last_page_and_an_item_is_kept_once() -> None:
    result = run()
    assert [o.key for o in result.observations] == ["mfr-tamiya:81301", "mfr-tamiya:81371", "mfr-tamiya:87102"]
    assert result.stats["fetched_pages"] == 3 and result.full_sweep
    first, second, _ = result.observations
    assert first.hints["line"] == "Acrylic Paint" and first.hints["lines"] == ["Acrylic Paint", "Other"]
    assert "lines" not in second.hints


def test_a_name_is_decoded_from_the_sites_own_encoding() -> None:
    assert run().observations[1].name == "ACRYLIC XF-71 COCKPIT GREEN (IJN) \u2161 & MORE"


def test_a_picture_gets_its_scheme() -> None:
    (found,) = parse_listing(tile("87102", "MARK FIT"))
    assert found["imageUrl"] == "https://d7z22c0gz59ng.cloudfront.net/87102/top.jpg"


def test_an_unknown_maker_leaves_nothing_behind() -> None:
    result = run(slug="someone-else")
    assert result.observations == [] and result.stats["skipped_unknown_vendor"] == 3
