"""Trans Atlantis Games strategy: the product guide of the Two Thin Coats paints, one page.

`/product-list/` holds one table (WordPress' TablePress) with a row per paint: a 50 px picture of the
colour, the SKU (`10001`), the name, the category (Shadow, Midtone, Highlight, Bright, Metallic, Wash,
Glaze, Effect) and the barcode. The site has no shop, so nothing else states a code or a barcode.

- ean: as printed. The harvest checks its digits.
- imageUrl: as printed. A few are another paint's (Dwarven Skin and Boar Hide show Berserker Red), so
  the harvest takes no picture and no colour from here.
- hints.line: the category.

scope keys: manufacturer (resolved through the taxonomy), page (the guide's path).
"""
import html as html_lib
import re
from urllib.parse import urljoin

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

EXTRACTOR = "trans-atlantis@1"

_ROW_RE = re.compile(r"<tr\b[^>]*>(.*?)</tr>", re.S)
_CELL_RE = re.compile(r'<td\b[^>]*\bclass="column-(\d+)"[^>]*>(.*?)</td>', re.S)
_IMAGE_RE = re.compile(r'<img\b[^>]*?\bsrc="([^"]+)"', re.S)


def _text(markup: str) -> str:
    return " ".join(html_lib.unescape(re.sub(r"<[^>]+>", " ", markup)).split())


def parse_guide(page: str) -> list[dict]:
    """The rows of the table. The header has `th` cells, so it is not one."""
    rows = []
    for row in _ROW_RE.findall(page):
        cells = dict(_CELL_RE.findall(row))
        if not {"2", "3", "4", "5"} <= set(cells):
            continue
        image = _IMAGE_RE.search(cells.get("1", ""))
        rows.append(
            {
                "sku": _text(cells["2"]),
                "name": _text(cells["3"]),
                "category": _text(cells["4"]),
                "barcode": _text(cells["5"]),
                "imageUrl": html_lib.unescape(image.group(1)) if image else None,
            }
        )
    return rows


def trans_atlantis_strategy(
    descriptor: SourceDescriptor,
    client: PoliteClient,
    cursor: dict,
    context: AcquireContext,
) -> StrategyResult:
    path = str(descriptor.scope["page"])
    url = urljoin(descriptor.baseUrl, path)
    manufacturer = context.taxonomy.manufacturer_for_vendor(str(descriptor.scope.get("manufacturer") or ""))
    rows = parse_guide(client.get_response(path).text)
    stats = {"fetched_pages": 1, "products_seen": len(rows), "skipped_unknown_vendor": 0 if manufacturer else len(rows)}

    observations = []
    for row in rows if manufacturer else []:
        observations.append(
            Observation(
                key=f"{descriptor.id}:{row['sku']}",
                url=url,
                manufacturer=manufacturer,
                name=row["name"],
                sku=row["sku"],
                ean=row["barcode"] or None,
                imageUrl=urljoin(url, row["imageUrl"]) if row["imageUrl"] else None,
                hints={"category": "paint", "line": row["category"]},
                firstSeen=context.run_date,
                lastSeen=context.run_date,
                extractor=EXTRACTOR,
            )
        )
    observations.sort(key=lambda o: o.key)
    return StrategyResult(observations=observations, full_sweep=True, stats=stats, cursor={})


STRATEGIES["trans-atlantis"] = trans_atlantis_strategy
