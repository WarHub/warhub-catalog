"""Osprey's site: titles reached from the shelves and from one another, within one imprint."""
import httpx

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import AcquireContext
from warhub_acquisition.acquire.strategies.osprey import osprey_strategy
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

BASE = "https://books.test"
TAXONOMY = Taxonomy(manufacturers={"osprey-games": Manufacturer(slug="osprey-games", name="Osprey Games")})
ICE, ICE_EBOOK, ICE_SPECIAL = "9781472834683", "9781472834669", "9781472874351"
RAID, TANKS, SAGA, RONIN = "9781472871015", "9781472864628", "9781472837028", "9781780968469"
EDGE = "9781472826619"


def title(name: str, isbn: str, kind: str, imprint: str = "Osprey Games", formats: str = "", links: str = "",
          series: str = "", stock: str = "in-stock", recommended: str = "") -> str:
    row = f"<tr>\n<th>Series</th>\n<td>{series}</td>\n</tr>" if series else ""
    return (
        '<a href="/uk/on-every-page-9780000000001/">Menu</a>'
        f'<meta property="og:image" content="https://img.test/{isbn}.jpg" />'
        f"<h1>{name}</h1>\n   <h3>Wargames in the &#x2018;Frozen City&#x2019;</h3>"
        f'<a href="javascript:;" class="format-option selected"><span class="format-option__title">{kind}</span></a>{formats}'
        f'<span class="stock-status {stock}">In stock</span><span class="product-detail-price__sell-price{' discounted' * bool(recommended)}">&#xA3;1,025.00</span>'
        f"{recommended}"
        f"<h3>Product details</h3><table><tr>\n<th>Published</th>\n<td>08 Oct 2026</td>\n</tr>"
        f"<tr><th>Format</th><td>{kind}</td></tr><tr><th>ISBN</th><td>{isbn}</td></tr>{row}"
        f"<tr><th>Imprint</th><td>{imprint}</td></tr></table><h3>Related Titles</h3>{links}"
    )


def other_format(slug: str, isbn: str, kind: str) -> str:
    return (f'<a href="/uk/{slug}-{isbn}/" role="checkbox" class="format-option" data-pf-id="1">\n'
            f' <span class="format-option__title">{kind}</span>')


PAGES = {
    "/uk/games/": f'<a href="/uk/on-every-page-9780000000001/">Menu</a><div id="search-header">'
    f'<a href="/uk/ice-{ICE_EBOOK}/">Ice</a>',
    f"/uk/ice-{ICE_EBOOK}/": title("Ice", ICE_EBOOK, "Ebook (PDF)", formats=other_format("ice", ICE, "Hardback"),
                                   links=f'<a href="/uk/raid-{RAID}/">Raid</a><a href="/uk/ice-{ICE_SPECIAL}/">Ice</a>'),
    f"/uk/ice-{ICE}/": title("Ice &amp; Snow", ICE, "Hardback", series="Frostgrave",
                             formats=other_format("ice-special", ICE_SPECIAL, "Hardback")),
    f"/uk/ice-special-{ICE_SPECIAL}/": title("Ice", ICE_SPECIAL, "Hardback", series="Frostgrave", stock="out-of-stock"),
    f"/uk/raid-{RAID}/": title("Raid", RAID, "Game", links=f'<a href="/uk/tanks-{TANKS}/">Tanks</a>'
                               f'<a href="/uk/ronin-{RONIN}/">Ronin</a>'),
    f"/uk/ronin-{RONIN}/": title("Ronin", RONIN, "Paperback", imprint="Osprey Publishing", series="Osprey Wargames",
                                 recommended='<span class="product-detail-price__rrp-price">RRP <b>&#xA3;12.99</b></span>'),
    f"/uk/tanks-{TANKS}/": title("Tanks", TANKS, "Paperback", imprint="Osprey Publishing",
                                 links='<a href="/uk/more-tanks-9781472864635/">More tanks</a>'),
    f"/uk/saga-{SAGA}/": title("Saga", SAGA, "Ebook (Epub)"),
}


def test_the_titles_of_an_imprint_and_of_a_series_are_walked() -> None:
    asked: list[str] = []

    def answer(request: httpx.Request) -> httpx.Response:
        asked.append(request.url.raw_path.decode())
        if EDGE in asked[-1]:
            return httpx.Response(302, headers={"location": "/uk/page-not-found/"})
        return httpx.Response(200, text=PAGES[asked[-1]])

    descriptor = SourceDescriptor(
        id="mfr-osprey", kind="manufacturer", strategy="osprey", baseUrl=BASE,
        scope={"manufacturer": "Osprey Games", "imprint": "Osprey Games", "series": ["Osprey Wargames"],
               "shelves": ["/uk/games/"], "titles": [f"/uk/saga-{SAGA}/", f"/uk/edge-{EDGE}/"]},
    )
    client = PoliteClient(BASE, rps=1000, transport=httpx.MockTransport(answer))
    context = AcquireContext(taxonomy=TAXONOMY, mappings={}, run_date="2026-12-25", budget=10)
    result = osprey_strategy(descriptor, client, {}, context)

    assert sorted(asked) == sorted([*PAGES, f"/uk/edge-{EDGE}/"])  # each page once, none of the menu's, and none past another imprint
    assert result.stats == {"fetched_pages": 8, "products_seen": 4, "other_imprints": 1, "electronic_only": 1, "gone": 1}
    ice, raid, special, ronin = result.observations
    assert (ice.key, ice.name, ice.sku, ice.ean, ice.priceGbp, ice.availability) == (
        f"mfr-osprey:{ICE}", "Ice & Snow", ICE, ICE, 1025, "in_stock")
    assert ice.imageUrl == f"https://img.test/{ICE}.jpg"
    assert ice.hints == {
        "vendor": "Frostgrave", "series": "Frostgrave", "format": "Hardback", "published": "2026-10-08",
        "subtitle": "Wargames in the ‘Frozen City’",
    }
    assert (raid.sku, raid.hints["vendor"], raid.hints["format"]) == (RAID, "Osprey Games", "Game")
    assert (special.url, special.availability) == (f"{BASE}/uk/ice-special-{ICE_SPECIAL}/", "out_of_stock")
    assert (ronin.sku, ronin.hints["vendor"], ronin.priceGbp) == (RONIN, "Osprey Wargames", 12.99)

    # The next run asks for every title it had, also when no shelf leads there.
    del PAGES[f"/uk/ice-{ICE_EBOOK}/"]
    PAGES["/uk/games/"] = ""
    again = osprey_strategy(descriptor, client, result.cursor, context)
    assert [row.sku for row in again.observations] == [ICE, RAID, ICE_SPECIAL, RONIN]
