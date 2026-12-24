"""Italeri's web shop: shelves whose tiles say all a product's page says.

`/en/risultati?idCategoria=<n>&page=<p>` lists a shelf, 50 tiles a page, and `periodo=<n>` lists what belongs
to one period of history across the shelves. A tile has the article number with the scale after it (`6047 -
Scale 1 : 72`), the title, the start of the text, a price and a picture. No page states a barcode, so none is
fetched.

- sku: the article number; hints.scale: `1:72`.
- hints.shelves: the labels of the configured shelves that hold the product.
- hints.period: the label of the configured period it is filed under. A period lists kits of every shelf, and
  only the products of a configured shelf are kept.
- price: the list price; a product on sale has it struck through.
- availability: `SOLD OUT` is out of stock. A tile without a price says neither.

scope keys: manufacturer (resolved through the taxonomy), shelves (list of {id, label}), periods (likewise).
"""
import html
import re
from urllib.parse import quote

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

EXTRACTOR = "italeri@1"
# The search finds nothing unless each of its filters is in the address.
FILTERS = dict.fromkeys(("idCategoria", "scala", "periodo", "nazione", "decals", "linea", "skill"), 0)

_TILE_RE = re.compile(r"<!-- singolo prodotto -->(.*?)<!-- fine singolo prodotto -->", re.S)
_LINK_RE = re.compile(r'href="([^"]*/product/(\d+))"')
_CODE_RE = re.compile(r'<label class="lighter">\s*(\w+)\s*(?:-\s*Scale\s*(\d+)\s*:\s*(\d+))?', re.S)
_NAME_RE = re.compile(r'<h3 class="card-title[^>]*>(.*?)</h3>', re.S)
_IMAGE_RE = re.compile(r'<img src="([^"]+)"')
_PRICE_RE = re.compile(r"€\s*(\d+(?:\.\d+)?)")
_PAGE_RE = re.compile(r"[;&]page=(\d+)")


def parse_shelf(page: str) -> list[dict]:
    tiles = []
    for match in _TILE_RE.finditer(page):
        body = match.group(1)
        link, code, name = _LINK_RE.search(body), _CODE_RE.search(body), _NAME_RE.search(body)
        if not (link and code and name):
            continue
        image = _IMAGE_RE.search(body)
        prices = [float(price) for price in _PRICE_RE.findall(body)]
        tiles.append(
            {
                "id": link[2],
                "url": link[1],
                "sku": code[1],
                "scale": f"{code[2]}:{code[3]}" if code[2] else None,
                "name": " ".join(html.unescape(name[1]).split()),
                "imageUrl": quote(html.unescape(image[1]), safe=":/%()") if image else None,
                "price": max(prices, default=None),
                "availability": "out_of_stock" if "SOLD OUT" in body else "in_stock" if prices else None,
            }
        )
    return tiles


def italeri_strategy(
    descriptor: SourceDescriptor, client: PoliteClient, cursor: dict, context: AcquireContext
) -> StrategyResult:
    stats = {"fetched_pages": 0, "products_seen": 0, "skipped_unknown_vendor": 0}
    scope = descriptor.scope

    def shelf(field: str, number: int) -> list[dict]:
        tiles, page, last = [], 1, 1
        while page <= last:
            query = "&".join(f"{key}={value}" for key, value in {**FILTERS, field: number, "page": page}.items())
            text = client.get_text(f"/en/risultati?{query}")
            stats["fetched_pages"] += 1
            last = max([last, *(int(n) for n in _PAGE_RE.findall(text))])
            tiles += parse_shelf(text)
            page += 1
        return tiles

    found: dict[str, dict] = {}
    for entry in scope.get("shelves") or []:
        for tile in shelf("idCategoria", entry["id"]):
            found.setdefault(tile["id"], {**tile, "shelves": []})["shelves"].append(str(entry["label"]))
    for entry in scope.get("periods") or []:
        for tile in shelf("periodo", entry["id"]):
            if tile["id"] in found:
                found[tile["id"]].setdefault("period", str(entry["label"]))

    stats["products_seen"] = len(found)
    manufacturer = context.taxonomy.manufacturer_for_vendor(str(scope.get("manufacturer") or ""))
    if manufacturer is None:
        stats["skipped_unknown_vendor"] = len(found)
        found = {}
    observations = [
        Observation(
            key=f"{descriptor.id}:{product_id}",
            url=tile["url"],
            manufacturer=manufacturer,
            name=tile["name"],
            sku=tile["sku"],
            priceEur=tile["price"],
            imageUrl=tile["imageUrl"],
            availability=tile["availability"],
            hints={
                "shelves": tile["shelves"],
                **({"period": tile["period"]} if "period" in tile else {}),
                **({"scale": tile["scale"]} if tile["scale"] else {}),
            },
            firstSeen=context.run_date,
            lastSeen=context.run_date,
            extractor=EXTRACTOR,
        )
        for product_id, tile in sorted(found.items(), key=lambda item: int(item[0]))
    ]
    return StrategyResult(observations=observations, full_sweep=True, stats=stats, cursor={})


STRATEGIES["italeri"] = italeri_strategy


COLOURS_EXTRACTOR = "italeri-colours@1"

_COLOUR_RE = re.compile(r'<tr id="color(\d+)".*?</tr>', re.S)
_CELL_RE = re.compile(r'<td class="(\w+)[^"]*"[^>]*>(.*?)</td>', re.S)
_DOT_RE = re.compile(r"background-color:\s*#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{3})\b")


def italeri_colours_strategy(
    descriptor: SourceDescriptor, client: PoliteClient, cursor: dict, context: AcquireContext
) -> StrategyResult:
    """The colour list: one page, a row a paint, with everything the maker says about it.

    hints: `sheen` as the list's legend abbreviates it (F, G, SG, MF, MG), `hex` of the dot in front of the
    name, `ml`, `federalStandard`, and `reference`, the force that used the colour.

    scope keys: manufacturer, page.
    """
    page = str(descriptor.scope["page"])
    text = client.get_text(page)
    manufacturer = context.taxonomy.manufacturer_for_vendor(str(descriptor.scope.get("manufacturer") or ""))
    rows = _COLOUR_RE.findall(text)
    observations = []
    for match in _COLOUR_RE.finditer(text):
        cells: dict[str, list[str]] = {}
        for kind, body in _CELL_RE.findall(match[0]):
            cells.setdefault(kind, []).append(" ".join(html.unescape(re.sub(r"<[^>]+>", "", body)).split()))
        dot = _DOT_RE.search(match[0])
        digits = dot[1].upper() if dot else ""
        size, price = cells["cc"]
        hints = {
            "sheen": cells["proprieta"][0],
            "hex": "#" + (digits if len(digits) == 6 else "".join(d * 2 for d in digits)) if digits else "",
            "ml": int(size),
            "federalStandard": cells["federal"][0],
            "reference": cells["referenza"][0],
        }
        observations.append(
            Observation(
                key=f"{descriptor.id}:{match[1]}",
                url=f"{descriptor.baseUrl}{page}#color{match[1]}",
                manufacturer=manufacturer,
                name=cells["nome"][0],
                sku=cells["art"][0],
                priceEur=float(_PRICE_RE.search(price)[1]),
                hints={key: value for key, value in hints.items() if value},
                firstSeen=context.run_date,
                lastSeen=context.run_date,
                extractor=COLOURS_EXTRACTOR,
            )
        )
    stats = {
        "fetched_pages": 1,
        "products_seen": len(rows),
        "skipped_unknown_vendor": 0 if manufacturer else len(rows),
    }
    return StrategyResult(
        observations=observations if manufacturer else [], full_sweep=True, stats=stats, cursor={}
    )


STRATEGIES["italeri-colours"] = italeri_colours_strategy
