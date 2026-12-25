"""North Star's shop, with shelves by maker and a list of each whole shelf, and the shops of single makers."""
import httpx

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import AcquireContext, StrategyResult
from warhub_acquisition.acquire.strategies.north_star import north_star_strategy, parse_tiles, parse_whole_shelf
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

BASE = "https://shop.test"
TAXONOMY = Taxonomy(
    manufacturers={
        "north-star": Manufacturer(slug="north-star", name="North Star"),
        "renedra": Manufacturer(slug="renedra", name="Renedra", vendorNames=["Renedra"]),
    }
)


def menu(*shelves: tuple[int, str]) -> str:
    return "".join(
        f'<li class="menuman">\n<a href="/list.php?man={number}&amp;page=1">{label}</a></li>' for number, label in shelves
    )


def tile(number: int, title: str, price: str) -> str:
    return (
        f'<p class="prodpara"><a href="prod.php?prod={number}"><img src="product-images/{number}/th/1.webp" '
        f'alt="Photo" width="100" height="100" class="smallimg" loading="lazy"></a><br />\n'
        f'  <a href="prod.php?prod={number}">{title}</a><br /><br />\n\n'
        f'  Our Price:<span class="rbp">&pound;{price}</span><br /></p>'
    )


def row(sku: str, name: str) -> str:
    return f'<p class="multi"><span>{sku}</span><span class="text">{name}</span><span>&pound;1.00</span></p>'


def multibuy(number: int) -> str:
    return f'<p class="multibuy"><a href="multilist.php?man={number}">Multi-buy</a></p>'


def read(pages: dict[str, str], descriptor: SourceDescriptor) -> StrategyResult:
    """The result, once every page has been asked for."""
    asked: list[str] = []

    def answer(request: httpx.Request) -> httpx.Response:
        asked.append(request.url.raw_path.decode())
        return httpx.Response(200, text=pages[asked[-1]])

    client = PoliteClient(BASE, rps=1000, transport=httpx.MockTransport(answer))
    context = AcquireContext(taxonomy=TAXONOMY, mappings={}, run_date="2026-12-25", budget=10)
    result = north_star_strategy(descriptor, client, {}, context)
    assert set(asked) == set(pages)
    assert result.stats["fetched_pages"] == len(asked)
    return result


PAGES = {
    "/list.php?man=1&page=1": menu((1, "Osprey"), (2, "Rangers &amp; Co"), (3, "Renedra"), (4, "Frostgrave")),
    "/multilist.php?man=4": "<h1>Frostgrave</h1><h2>Frostgrave Soldiers - Frostgrave</h2>"
    + row("FGVP03", "Frostgrave Gnolls")
    + "<h2>Frostgrave Soldiers - Frostgrave (CONTINUED...)</h2>"
    + row("BP1753 ", "Hero&#039;s Guide <strong>(Out of Stock)</strong>"),
    "/list.php?man=4&page=1": "<h2>You are on page 1 of 2</h2>" + tile(11, "FGVP03 - Frostgrave Gnolls", "22.00"),
    "/list.php?man=4&page=2": "<h2>You are on page 2 of 2</h2>" + multibuy(4) + tile(12, "BP1753 - Hero&#039;s Guide - II ", "1,240.00"),
    "/multilist.php?man=2": "<h2> - </h2>" + row("FGVP03", "Frostgrave Gnolls"),
    "/list.php?man=2&page=1": multibuy(2) + tile(11, "FGVP03 - Frostgrave Gnolls", "22.00") + tile(13, "BP-BASE10 - Bases", "4.00"),
    "/multilist.php?man=3": "",
    "/list.php?man=3&page=1": multibuy(3) + tile(13, "BP-BASE10 - Bases", "4.00"),
}


def test_a_shelf_is_read_where_its_maker_is_known() -> None:
    descriptor = SourceDescriptor(
        id="mfr-ns",
        kind="manufacturer",
        strategy="north-star",
        baseUrl=BASE,
        scope={"shelf": "/list.php?man=1&page=1"},
        makes=["north-star"],
        makerByVendor={"Frostgrave": "north-star", "Rangers & Co": "north-star"},
    )
    result = read(PAGES, descriptor)
    assert result.stats == {
        "fetched_pages": 8, "products_seen": 3, "skipped_unknown_vendor": 0, "skipped_shelves": 1,
    }
    gnolls, guide, bases = result.observations
    assert (gnolls.key, gnolls.sku, gnolls.name, gnolls.priceGbp) == ("mfr-ns:11", "FGVP03", "Frostgrave Gnolls", 22)
    assert gnolls.hints == {
        "vendor": "Frostgrave", "shelves": ["Frostgrave", "Rangers & Co"], "section": "Frostgrave Soldiers",
        "theme": "Frostgrave",
    }
    assert gnolls.imageUrl == "https://shop.test/product-images/11/lg/1.webp"
    assert (guide.name, guide.sku, guide.priceGbp, guide.availability) == ("Hero's Guide - II", "BP1753", 1240, "out_of_stock")
    assert (guide.hints["section"], guide.hints["theme"]) == ("Frostgrave Soldiers", "Frostgrave")
    # Another maker's product on one of North Star's shelves. The whole shelf did not list it, so nothing says
    # whether it can be ordered.
    assert (bases.manufacturer, bases.sku, bases.hints["vendor"], bases.availability) == (
        "renedra", "BASE10", "Renedra", None)


def test_a_heading_may_have_no_theme_or_no_name() -> None:
    page = "<h2> - </h2>" + row("A1", "One") + "<h2>Paint Set - </h2>" + row("A2", "Two") + "<h2>Fantasy - Halflings - Metal</h2>"
    headings = {sku: (found["section"], found["theme"]) for sku, found in parse_whole_shelf(page + row("A3", "Three")).items()}
    assert headings == {"A1": ("", ""), "A2": ("Paint Set", ""), "A3": ("Fantasy", "Halflings - Metal")}


def test_every_shelf_of_a_makers_own_shop_is_a_range_of_it() -> None:
    """This shop has no list of a whole shelf, so the parts of a shelf say what a product is part of."""
    pages = {
        "/": '<li class="menucat"><a href="list.php?cat=1&amp;page=1">Ancients </a></li>'
        '<li class="subcat"><a href="list.php?cat=1&amp;sub=59&amp;page=1">Ancient Celts</a></li>',
        "/list.php?cat=1&page=1": tile(1, "ANC001 - Celts", "9.00") + tile(2, "AAU001 - Unit Deal", "36.00"),
        "/list.php?cat=1&sub=59&page=1": tile(1, "ANC001 - Celts", "9.00"),
    }
    result = read(pages, SourceDescriptor(
        id="mfr-ns", kind="manufacturer", strategy="north-star", baseUrl=BASE, makes=["north-star"],
        scope={"shelf": "/", "shelves": "ranges"},
    ))
    assert [(o.manufacturer, o.sku, o.hints, o.availability) for o in result.observations] == [
        ("north-star", "ANC001", {"shelves": ["Ancients"], "section": "Ancient Celts"}, None),
        ("north-star", "AAU001", {"shelves": ["Ancients"]}, None),
    ]


def test_a_special_offer_keeps_its_normal_price_and_the_next_product_its_own() -> None:
    offer = tile(1, "AAU001 - Unit Deal", "32.00").replace(
        'Our Price:<span class="rbp">&pound;32.00</span>',
        'Our Price was:<span class="rbpwas">&pound;36.00</span><br /><span class="soptext">Special Offer Price</span>:'
        '<span class="sop">&pound;32.00</span>',
    )
    assert [(found["sku"], found["price"]) for found in parse_tiles(offer + tile(2, "ANC001 - Celts", "9.00"))] == [
        ("AAU001", 36.0), ("ANC001", 9.0)]
