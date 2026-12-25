"""Atomic Mass Games' list of its products: the site is WordPress, and its interface hands the list out a hundred
at a time, with the page's text and picture.

- sku: the number in front of the title (`<span class="product-code">SWQ164</span>`). A product with none is refused.
- hints.game: the site's game line. hints.type: what kind of pack it is, as the site files it.
- hints.factions: the site's faction without the game in front (`Galactic Empire`).
- availability: the button in the banner, `Buy Now` or `Currently Unavailable`. A pre-order says neither.
- A price and a barcode are only in the shops the page links to.

scope keys: manufacturer (resolved through the taxonomy).
"""
import html
import re

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

EXTRACTOR = "atomic-mass@1"
API = "/wp-json/wp/v2"
TERMS = ("game_line", "product_type", "faction")
FIELDS = ",".join(("slug", "link", "title", "content", "yoast_head_json.og_image", *TERMS))

_CODE_RE = re.compile(r'<span class="product-code">\s*([^<\s]+)\s*</span>')
_BUTTON_RE = re.compile(r'<a class="btn btn-style[^"]*"[^>]*>\s*(?:((?:buy|order|available) now)|(currently unavailable))', re.I)


def atomic_mass_strategy(
    descriptor: SourceDescriptor, client: PoliteClient, cursor: dict, context: AcquireContext
) -> StrategyResult:
    stats = {"fetched_pages": 0, "products_seen": 0, "skipped_no_code": 0, "skipped_unknown_vendor": 0}

    def listed(kind: str, **params: object) -> list[dict]:
        rows, page, pages = [], 1, 1
        while page <= pages:
            body, headers = client.get_json_response(f"{API}/{kind}", {"per_page": 100, "page": page, **params})
            stats["fetched_pages"] += 1
            pages = int(headers["x-wp-totalpages"])
            rows += body
            page += 1
        return rows

    names = {term: {row["id"]: html.unescape(row["name"]) for row in listed(term, _fields="id,name")} for term in TERMS}
    products = listed("character", _fields=FIELDS)
    stats["products_seen"] = len(products)
    manufacturer = context.taxonomy.manufacturer_for_vendor(str(descriptor.scope.get("manufacturer") or ""))
    if manufacturer is None:
        stats["skipped_unknown_vendor"] = len(products)
        products = []

    observations = []
    for product in sorted(products, key=lambda row: row["slug"]):
        banner = product["content"]["rendered"].split("</section>", 1)[0]
        code, button = _CODE_RE.search(banner), _BUTTON_RE.search(banner)
        if code is None:
            stats["skipped_no_code"] += 1
            continue
        said = {term: sorted(names[term][n] for n in product[term]) for term in TERMS}
        games = said["game_line"]
        factions = {
            next((name.removeprefix(game).strip() for game in games if name.startswith(game)), name)
            for name in said["faction"]
        }
        picture = (product.get("yoast_head_json") or {}).get("og_image") or []
        hints = {"game": games, "type": said["product_type"], "factions": sorted(factions)}
        observations.append(
            Observation(
                key=f"{descriptor.id}:{product['slug']}",
                url=product["link"],
                manufacturer=manufacturer,
                name=" ".join(html.unescape(product["title"]["rendered"]).split()),
                sku=code[1],
                imageUrl=picture[0]["url"] if picture else None,
                availability=("in_stock" if button[1] else "out_of_stock") if button else None,
                hints={key: value for key, value in hints.items() if value},
                firstSeen=context.run_date,
                lastSeen=context.run_date,
                extractor=EXTRACTOR,
            )
        )
    return StrategyResult(observations=observations, full_sweep=True, stats=stats, cursor={})


STRATEGIES["atomic-mass"] = atomic_mass_strategy
