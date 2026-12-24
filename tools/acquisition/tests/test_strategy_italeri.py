"""Italeri's shelves and its colour list: tiles, pages, periods, and one observation per product or paint."""
import httpx

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import AcquireContext
from warhub_acquisition.acquire.strategies.italeri import italeri_colours_strategy, italeri_strategy
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

BASE = "https://www.italeri.com"


def tile(product_id: int, label: str, name: str, price: str = "<strong>€ 14.00</strong>") -> str:
    """As the shop draws it (2026-12-24, shortened)."""
    return (
        f'<!-- singolo prodotto --><div class="col articolo" data-categories="[34,4]"><a href="{BASE}/en/product/{product_id}">'
        f'<img src="{BASE}/uploads/products/{product_id} box.jpg"></a><label class="lighter">{label}</label>'
        f'<h3 class="card-title fs-6">{name}</h3>{price}</div><!-- fine singolo prodotto -->'
    )


PAGER = '<div class="pagination paging" id="paging-bottom"><a href="/en/risultati?vis=1&amp;page=2">2</a></div>'
SALE = '<strong class="error-color">SOLD OUT</strong><strong><strike>€ 14.00</strike> € 9.80</strong>'
PAGES = {
    ("idCategoria", "34", 1): tile(100, "6047\n - Scale 1 : 72", "Roman  Infantry &amp; Archers") + PAGER,
    ("idCategoria", "34", 2): tile(101, "6114 - Scale 1 : 72", "RORKE 's DRIFT", SALE),
    ("idCategoria", "47", 1): tile(9, "444AP ", "R.A.F. Royal Navy II", ""),
    ("periodo", "2", 1): tile(100, "6047 - Scale 1 : 72", "Roman Infantry") + tile(555, "2507 - Scale 1 : 32", "A KIT"),
}


def context() -> AcquireContext:
    taxonomy = Taxonomy({"italeri": Manufacturer(slug="italeri", name="Italeri", vendorNames=["Italeri"])})
    return AcquireContext(taxonomy=taxonomy, mappings={}, run_date="2026-12-24", budget=None)


def descriptor(**scope) -> SourceDescriptor:
    return SourceDescriptor(
        id="mfr-test", kind="manufacturer", strategy="italeri", baseUrl=BASE, scope={"manufacturer": "Italeri", **scope}
    )


def test_every_page_of_a_shelf_is_read_and_a_period_only_marks_what_a_shelf_holds() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        params = request.url.params
        assert {"scala", "nazione", "decals", "linea", "skill"} <= set(params)  # it finds nothing without them all
        field = "idCategoria" if params["idCategoria"] != "0" else "periodo"
        return httpx.Response(200, text=PAGES[field, params[field], int(params["page"])])

    result = italeri_strategy(
        descriptor(shelves=[{"id": 34, "label": "Historics"}, {"id": 47, "label": "Acrylic Set"}],
                   periods=[{"id": 2, "label": "Rome"}]),
        PoliteClient(BASE, rps=1000, transport=httpx.MockTransport(handler)), {}, context(),
    )
    paint, romans, rorke = result.observations
    assert (paint.sku, paint.priceEur, paint.availability, paint.hints) == ("444AP", None, None, {"shelves": ["Acrylic Set"]})
    assert (romans.sku, romans.name) == ("6047", "Roman Infantry & Archers")
    assert romans.hints == {"shelves": ["Historics"], "period": "Rome", "scale": "1:72"}
    assert romans.imageUrl == f"{BASE}/uploads/products/100%20box.jpg"
    # The list price, not what it is sold for this week.
    assert (rorke.priceEur, rorke.availability) == (14.0, "out_of_stock")
    assert result.stats["fetched_pages"] == 4 and result.full_sweep


def row(number: int, dot: str, sheen: str, name: str, code: str, standard: str, size: int) -> str:
    cell = lambda kind, text: f'<td class="{kind}"  onclick="x();" >  {text}  </td>\n'  # noqa: E731
    return (
        f'<tr id="color{number}" class=" rigaPari  ">\n<td class="compra"><a href="#"></a></td>'
        f'<td class="anteprima" ><span class="circle-color" style="background-color:{dot}"></span></td>'
        + cell("proprieta", sheen) + cell("nome", name) + cell("referenza no-mob", "RAF") + cell("art", code)
        + cell("federal", standard) + cell("cc", str(size)) + cell("cc", "€ 3.60") + "</tr>"
    )


def test_a_row_of_the_colour_list_is_a_paint() -> None:
    text = "<table><tr><th>Nome</th></tr>" + row(6, "#325E2F", "F", "Interior Grey Green", "4301AP", "F.S. 34151", 20) + row(
        70, "#000", "", "Black", "4768AP", "", 20) + "</table>"
    client = PoliteClient(BASE, rps=1000, transport=httpx.MockTransport(lambda request: httpx.Response(200, text=text)))
    green, black = italeri_colours_strategy(descriptor(page="/colori/9"), client, {}, context()).observations
    assert (green.key, green.sku, green.name, green.priceEur) == ("mfr-test:6", "4301AP", "Interior Grey Green", 3.6)
    assert green.url == f"{BASE}/colori/9#color6"
    assert green.hints == {"sheen": "F", "hex": "#325E2F", "ml": 20, "federalStandard": "F.S. 34151", "reference": "RAF"}
    assert black.hints == {"hex": "#000000", "ml": 20, "reference": "RAF"}
