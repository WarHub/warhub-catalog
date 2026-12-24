"""OpenCart shelves: a shop whose listing already says what a paint is, and whose pages add nothing.

`<shelf>?limit=100&page=<n>` lists up to a hundred products a page. A tile has the product's id, its
title, which starts with the maker's number (`MRP-026 4BO Russian Green`), a price and a picture. The
shop's product pages repeat the title and have no barcode, so none is fetched.

- sku: what `scope.code` (a regex) finds at the start of the title, or what `scope.codes` gives for a title
  without a number; the title is kept whole, as the name.
- hints.line: the label of the first configured shelf that lists the product; hints.lines, all of them.
- imageUrl: the picture as the shop's owner uploaded it. A tile shows a small copy of it, whose address is
  the original's under /cache/ with the size at the end of the name.

A shelf ends at the page the pager gives as its last. No robots.txt was served on 2026-12-24 (404).

scope keys: manufacturer (resolved through the taxonomy), currency, code, codes (title -> number), shelves
(list of {path, label}).
"""
import html
import re
from urllib.parse import quote, urljoin

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.acquire.strategies.sitemap_sd_paints import _PRICES
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

EXTRACTOR = "opencart-paints@1"
PAGE_SIZE = 100

# The theme draws every tile twice, the second time for a pop-up that repeats the first; the picture's
# own <div> tells them apart.
_TILE_RE = re.compile(r'<div class="product-thumb[^"]*">\s*<div class="image">(.*?)(?=<div class="product-thumb|\Z)', re.S)
_LINK_RE = re.compile(r'href="(?P<url>[^"]*?product_id=(?P<id>\d+)[^"]*)"')
_NAME_RE = re.compile(r'<img\b[^>]*?\balt="([^"]*)"', re.S)
_IMAGE_RE = re.compile(r'\b(?:data-src|src)="([^"]+\.(?:jpe?g|png|webp))"', re.I)
_PRICE_RE = re.compile(r"(\d+(?:\.\d+)?)\s*€")
_SMALL_COPY_RE = re.compile(r"/image/cache/(.+)-\d+x\d+(\.\w+)$")
_PAGES_RE = re.compile(r"\((\d+) Pages\)")


def parse_listing(page: str) -> list[dict]:
    """The page's tiles: product id, title, price and picture."""
    tiles = []
    for match in _TILE_RE.finditer(page):
        body = match.group(1)
        link, name = _LINK_RE.search(body), _NAME_RE.search(body)
        if link is None or name is None:
            continue
        image, price = _IMAGE_RE.search(body), _PRICE_RE.search(body)
        tiles.append(
            {
                "id": link["id"],
                "name": " ".join(html.unescape(name.group(1)).split()),
                "imageUrl": _SMALL_COPY_RE.sub(r"/image/\1\2", html.unescape(image.group(1))) if image else None,
                "price": float(price.group(1)) if price else None,
            }
        )
    return tiles


def opencart_paints_strategy(
    descriptor: SourceDescriptor,
    client: PoliteClient,
    cursor: dict,
    context: AcquireContext,
) -> StrategyResult:
    stats = {"fetched_pages": 0, "products_seen": 0, "skipped_unknown_vendor": 0}
    scope = descriptor.scope
    manufacturer = context.taxonomy.manufacturer_for_vendor(str(scope.get("manufacturer") or ""))

    found: dict[str, dict] = {}
    for shelf in scope.get("shelves") or []:
        page = last = 1
        while page <= last:
            text = client.get_text(f"/{quote(str(shelf['path']))}?limit={PAGE_SIZE}&page={page}")
            stats["fetched_pages"] += 1
            if pages := _PAGES_RE.search(text):
                last = int(pages.group(1))
            for tile in parse_listing(text):
                found.setdefault(tile["id"], {**tile, "lines": []})["lines"].append(str(shelf["label"]))
            page += 1

    stats["products_seen"] = len(found)
    if manufacturer is None:
        stats["skipped_unknown_vendor"] = len(found)
        found = {}

    price_field = _PRICES[str(scope["currency"]).upper()]
    observations = []
    for product_id, tile in sorted(found.items(), key=lambda item: int(item[0])):
        numbered = re.match(str(scope["code"]), tile["name"])
        lines = list(dict.fromkeys(tile["lines"]))
        observations.append(
            Observation(
                key=f"{descriptor.id}:{product_id}",
                url=urljoin(descriptor.baseUrl, f"/index.php?route=product/product&product_id={product_id}"),
                manufacturer=manufacturer,
                name=tile["name"],
                sku=numbered.group(0) if numbered else (scope.get("codes") or {}).get(tile["name"]),
                imageUrl=tile["imageUrl"] and quote(urljoin(descriptor.baseUrl, tile["imageUrl"]), safe=":/%"),
                **({price_field: tile["price"]} if tile["price"] else {}),
                hints={"category": "paint", "line": lines[0], **({"lines": sorted(lines)} if len(lines) > 1 else {})},
                firstSeen=context.run_date,
                lastSeen=context.run_date,
                extractor=EXTRACTOR,
            )
        )
    return StrategyResult(observations=observations, full_sweep=True, stats=stats, cursor={})


STRATEGIES["opencart-paints"] = opencart_paints_strategy
