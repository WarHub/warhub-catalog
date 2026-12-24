"""Trans Atlantis Games strategy: one table, one observation per bottle."""
import httpx

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import AcquireContext
from warhub_acquisition.acquire.strategies.trans_atlantis import trans_atlantis_strategy
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

BASE = "https://transatlantisgames.com"


def row(sku: str, name: str, category: str, barcode: str, image: str) -> str:
    return (
        f'<tr class="row-2">\n\t<td class="column-1"><img decoding="async" src="{image}" width="50" /></td>'
        f'<td class="column-2">{sku}</td><td class="column-3">{name}</td><td class="column-4">{category}</td>'
        f'<td class="column-5">{barcode}</td>\n</tr>'
    )


PAGE = (
    "<table><thead><tr><th class='column-1'>Swatch</th><th class='column-2'>SKU #</th></tr></thead><tbody>"
    + row("10044", "Dragon&#8217;s Gold", "Metallic", "5060951920432", "/wp-content/uploads/a.png")
    + row("10001", "Berserker Red", "Shadow", "", "https://i0.wp.com/x.png?resize=50%2C50&#038;ssl=1")
    + "</tbody></table>"
)


def run(slug: str = "trans-atlantis-games"):
    descriptor = SourceDescriptor(
        id="mfr-trans-atlantis", kind="manufacturer", strategy="trans-atlantis", baseUrl=BASE,
        scope={"manufacturer": "Trans Atlantis Games", "page": "/product-list/"},
    )
    vendors = ["Trans Atlantis Games"] if slug == "trans-atlantis-games" else []
    taxonomy = Taxonomy({slug: Manufacturer(slug=slug, name=slug, vendorNames=vendors)})
    client = PoliteClient(BASE, rps=1000, transport=httpx.MockTransport(lambda _: httpx.Response(200, text=PAGE)))
    return trans_atlantis_strategy(
        descriptor, client, {}, AcquireContext(taxonomy=taxonomy, mappings={}, run_date="2026-12-23", budget=None)
    )


def test_a_row_is_a_bottle() -> None:
    red, gold = run().observations
    assert (red.sku, red.name, red.ean, red.hints["line"]) == ("10001", "Berserker Red", None, "Shadow")
    assert (gold.key, gold.name, gold.ean) == ("mfr-trans-atlantis:10044", "Dragon\u2019s Gold", "5060951920432")
    assert gold.url == f"{BASE}/product-list/"


def test_a_picture_is_an_address() -> None:
    red, gold = run().observations
    assert red.imageUrl == "https://i0.wp.com/x.png?resize=50%2C50&ssl=1"
    assert gold.imageUrl == f"{BASE}/wp-content/uploads/a.png"


def test_an_unknown_maker_leaves_nothing_behind() -> None:
    result = run(slug="someone-else")
    assert result.observations == [] and result.stats["skipped_unknown_vendor"] == 2
