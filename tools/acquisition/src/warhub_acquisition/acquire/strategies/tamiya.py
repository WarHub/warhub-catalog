"""Tamiya strategy: the paint lists of tamiya.com, and nothing behind them.

`/english/products/list.html?genre_item=e_<category>&absolutepage=<n>` lists twenty products a page.
A tile says everything this source keeps: the item number (`81791`), the name the maker prints
(`ACRYLIC MINI XF-91 IJN GRAY (YOKOSUKA ARSENAL)`) and a picture, which for a paint is a flat patch
of its colour. A product page adds prose, a yen price and no barcode, so none is fetched.

The pages are Shift_JIS (cp932) and say so only in a `<meta>` tag, which is why this decodes the bytes
itself. A list ends at the page that links no later one.

- sku: the item number. The colour code is part of the name, and reading it is the harvest's work.
- hints.line: the configured label of the first category that lists the item; hints.lines, all of them.

scope keys: manufacturer (resolved through the taxonomy), categories (list of {id, label}).
"""
import html as html_lib
import re

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

EXTRACTOR = "tamiya@1"
ENCODING = "cp932"
LIST_PATH = "/english/products/list.html"

# Reached only if the pager starts to advertise a next page forever; the longest list has six.
MAX_LISTING_PAGES = 30

_TILE_RE = re.compile(r'<a href="(?P<url>[^"]+)"[^>]*\bdata-article="(?P<item>[^"]+)"[^>]*>(?P<body>.*?)</a>', re.S)
_NAME_RE = re.compile(r"<h3>\s*<span>.*?</span>(.*?)</h3>", re.S)
_IMAGE_RE = re.compile(r'<img\b[^>]*?\bsrc="([^"]+)"', re.S)


def _text(markup: str) -> str:
    return " ".join(html_lib.unescape(re.sub(r"<[^>]+>", " ", markup)).split())


def parse_listing(page: str) -> list[dict]:
    """The page's tiles: item number, name, product page and picture."""
    tiles = []
    for match in _TILE_RE.finditer(page):
        name = _NAME_RE.search(match["body"])
        image = _IMAGE_RE.search(match["body"])
        source = image.group(1).strip() if image else ""
        tiles.append(
            {
                "item": match["item"].strip(),
                "name": _text(name.group(1)) if name else "",
                "url": match["url"].strip(),
                "imageUrl": f"https:{source}" if source.startswith("//") else source or None,
            }
        )
    return tiles


def tamiya_strategy(
    descriptor: SourceDescriptor,
    client: PoliteClient,
    cursor: dict,
    context: AcquireContext,
) -> StrategyResult:
    stats = {"fetched_pages": 0, "products_seen": 0, "skipped_unknown_vendor": 0, "enumeration_capped": 0}
    manufacturer = context.taxonomy.manufacturer_for_vendor(str(descriptor.scope.get("manufacturer") or ""))

    found: dict[str, dict] = {}
    for category in descriptor.scope.get("categories") or []:
        label = str(category["label"])
        for page in range(1, MAX_LISTING_PAGES + 1):
            response = client.get_response(
                LIST_PATH, params={"genre_item": f"e_{category['id']}", "absolutepage": page}
            )
            text = response.content.decode(ENCODING, "replace")
            stats["fetched_pages"] += 1
            for tile in parse_listing(text):
                found.setdefault(tile["item"], {**tile, "lines": []})["lines"].append(label)
            if not re.search(rf"absolutepage={page + 1}\b", text):
                break
        else:
            stats["enumeration_capped"] = 1

    stats["products_seen"] = len(found)
    if manufacturer is None:
        stats["skipped_unknown_vendor"] = len(found)
        found = {}

    observations = [
        Observation(
            key=f"{descriptor.id}:{item}",
            url=tile["url"],
            manufacturer=manufacturer,
            name=tile["name"] or item,
            sku=item,
            imageUrl=tile["imageUrl"],
            hints={
                "category": "paint",
                "line": tile["lines"][0],
                **({"lines": sorted(set(tile["lines"]))} if len(set(tile["lines"])) > 1 else {}),
            },
            firstSeen=context.run_date,
            lastSeen=context.run_date,
            extractor=EXTRACTOR,
        )
        for item, tile in sorted(found.items())
    ]
    return StrategyResult(
        observations=observations, full_sweep=not stats["enumeration_capped"], stats=stats, cursor={}
    )


STRATEGIES["tamiya"] = tamiya_strategy
