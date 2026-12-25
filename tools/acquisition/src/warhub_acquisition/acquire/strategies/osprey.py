"""Osprey Publishing's own site, for its games: one imprint, and the series that are older than the imprint.

A title has a page for each format, which states the barcode (the ISBN, for a game as for a book), the format,
the day it came out, the series and the imprint, and links the other formats and the titles related to it. A
shelf shows ten titles, and its further pages are asked for with a query, which robots.txt leaves out. So the
reading starts from the shelves and goes from title to title for as long as the imprint or the series is one
that is wanted.

- One observation a format, and the electronic books are left out: they have no barcode on anything.
- hints: vendor (the series, else the imprint), format, series, published.
- A subtitle is left out of the name; hints.subtitle has it.
- priceGbp: the recommended price where the site states one beside its own.
- availability: a title that can be ordered ahead is `in_stock`, like one that can be bought; hints.published
  has the day.
- The address of a title that the site no longer has leads to its `page not found`: stats.gone.
- The cursor keeps the address of every row, and the next run reads them all again, whatever then links them.

scope keys: manufacturer (resolved through the taxonomy), imprint, series (wanted under any imprint), shelves
(paths), titles (paths of titles that nothing links to).
"""
import html
import re
from collections import deque
from datetime import datetime

from warhub_acquisition.acquire.client import FetchError, PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.ean import normalize_ean
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

EXTRACTOR = "osprey@1"
FORMATS = {"Paperback", "Hardback", "Game"}

_TITLE_RE = re.compile(r"/uk/([a-z0-9-]+)-(97[89]\d{10})/")
_FACT_RE = re.compile(r"<th>(.*?)</th>\s*<td>(.*?)</td>", re.S)
_FORMAT_RE = re.compile(
    r'<a href="/uk/([a-z0-9-]+)-(97[89]\d{10})/"[^>]*class="format-option"[^>]*>\s*'
    r'<span class="format-option__title">(.*?)</span>',
    re.S,
)
_HEADING_RE = re.compile(r"<h1>(.*?)</h1>(?:\s*<h3>(.*?)</h3>)?", re.S)
_STOCK_RE = re.compile(r'<span class="stock-status ([a-z-]+)">')
_PRICE_RE = re.compile(r'__(?:sell-price">|rrp-price">RRP <b>)&#xA3;([\d.,]+)<')
_IMAGE_RE = re.compile(r'<meta property="og:image" content="([^"]+)"')


def _text(markup: str) -> str:
    return " ".join(html.unescape(markup).split())


def parse_title(page: str) -> dict:
    """What the page of one format of a title states."""
    facts = {_text(key): _text(value) for key, value in _FACT_RE.findall(page)}
    heading, stock = _HEADING_RE.search(page), _STOCK_RE.search(page)
    price, image = _PRICE_RE.search(page), _IMAGE_RE.search(page)
    return {
        "facts": facts,
        "name": _text(heading[1]) if heading else None,
        "subtitle": _text(heading[2]) if heading and heading[2] else None,
        "price": float(price[1].replace(",", "")) if price else None,
        "availability": {"in-stock": "in_stock", "out-of-stock": "out_of_stock"}.get(stock[1]) if stock else None,
        "imageUrl": html.unescape(image[1]) if image else None,
        "formats": [(slug, isbn, _text(name)) for slug, isbn, name in _FORMAT_RE.findall(page)],
    }


def osprey_strategy(
    descriptor: SourceDescriptor, client: PoliteClient, cursor: dict, context: AcquireContext
) -> StrategyResult:
    scope = descriptor.scope
    manufacturer = context.taxonomy.manufacturer_for_vendor(str(scope["manufacturer"]))
    if manufacturer is None:
        raise ValueError(f"{descriptor.id}: {scope['manufacturer']!r} is no maker the taxonomy knows")
    stats = {"fetched_pages": 0, "products_seen": 0, "other_imprints": 0, "electronic_only": 0, "gone": 0}
    queue: deque[tuple[str, str]] = deque()
    titles: set[str] = set()
    pages: set[str] = set()

    def follow(text: str) -> None:
        for slug, isbn in _TITLE_RE.findall(text):
            if slug not in titles:
                titles.add(slug)
                queue.append((slug, isbn))

    for path in scope["shelves"]:
        # The menu above the shelf is the same on every page, and links titles of any imprint.
        follow(client.get_text(str(path)).partition('id="search-header"')[2])
        stats["fetched_pages"] += 1
    follow(" ".join(scope.get("titles") or []))
    queue.extend(_TITLE_RE.search(path).groups() for path in cursor.get("titles") or [])

    observations: list[Observation] = []
    while queue:
        slug, isbn = queue.popleft()
        if isbn in pages:
            continue
        pages.add(isbn)
        path = f"/uk/{slug}-{isbn}/"
        try:
            page = client.get_text(path)
        except FetchError as error:
            if "page-not-found" not in (error.location or ""):
                raise
            stats["gone"] += 1
            continue
        stats["fetched_pages"] += 1
        title = parse_title(page)
        facts = title["facts"]
        if facts.get("Imprint") != scope["imprint"] and facts.get("Series") not in scope.get("series", ()):
            stats["other_imprints"] += 1
            continue
        follow(page.partition(">Product details<")[2])
        printed = [(other, number) for other, number, name in title["formats"] if name in FORMATS]
        queue.extend(printed)
        if facts.get("Format") not in FORMATS:
            stats["electronic_only"] += not printed
            continue
        published = datetime.strptime(facts["Published"], "%d %b %Y").date() if facts.get("Published") else None
        hints = {
            "vendor": facts.get("Series") or facts["Imprint"],
            "format": facts["Format"],
            "series": facts.get("Series"),
            "subtitle": title["subtitle"],
            "published": published.isoformat() if published else None,
        }
        observations.append(
            Observation(
                key=f"{descriptor.id}:{isbn}",
                url=f"{descriptor.baseUrl}{path}",
                manufacturer=manufacturer,
                name=title["name"],
                sku=isbn,
                ean=normalize_ean(facts.get("ISBN")),
                priceGbp=title["price"],
                availability=title["availability"],
                imageUrl=title["imageUrl"],
                hints={key: value for key, value in hints.items() if value},
                firstSeen=context.run_date,
                lastSeen=context.run_date,
                extractor=EXTRACTOR,
            )
        )
    observations.sort(key=lambda row: row.key)
    stats["products_seen"] = len(observations)
    return StrategyResult(
        observations=observations, full_sweep=bool(observations), stats=stats,
        cursor={"titles": [row.url.removeprefix(descriptor.baseUrl) for row in observations]},
    )


STRATEGIES["osprey"] = osprey_strategy
