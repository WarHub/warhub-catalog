"""The web shops North Star Military Figures runs: its own, which sells some ninety makers' goods beside its
own, and those of Artizan Designs, Copplestone Castings and Crusader Miniatures.

`list.php?<shelf>&page=<p>` shows a shelf, 14 products a page with their link and picture;
`multilist.php?<shelf>` lists the whole shelf at once, each product under the heading it has within the
shelf, and says what is out of stock. Both print the article number, the name and the price. No page states
a barcode, so no product's own page is fetched. Crusader's shop has no `multilist.php`: there the parts of a
shelf are read one by one, and nothing says what is out of stock.

- `scope.shelves: ranges` is for a maker's own shop, where every shelf is a range of the one maker in `makes`.
- Else a shelf is read when its name is a maker the taxonomy knows, or is in the descriptor's
  `makerByVendor`. North Star's own goods have a shelf for each game or war.
- hints.vendor (not for a maker's own shop): the shelf. A product on several has the shelf of its maker, as
  another maker's goods also stand on North Star's shelves; then the first one in the order of the
  descriptor's `makerByVendor` and of the shop's menu. hints.shelves: all of the ones read.
- hints.section and hints.theme: the heading above the product, `<part of the shelf> - <theme>`. North Star
  uses its themes across shelves (`Wargames Rules`, `Dice`, `Dark Ages`).
- sku: a maker's own number of a book, or of a set with one, has `BP-` before it here (`BP-WAABW003`), which
  is left out. `BP` and four digits is North Star's number for a book, and other shops use it too.
- priceGbp: the normal price of a product on special offer.
- availability: what is not marked out of stock can be ordered.
"""
import html
import re

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

EXTRACTOR = "north-star@1"

_MENU_RE = re.compile(r'<li[^>]*>\s*<a href="/?list\.php\?((?:man|cat)=\d+)&amp;page=1">([^<]*)</a>')
_PART_RE = re.compile(r'<li[^>]*>\s*<a href="/?list\.php\?(cat=\d+)&amp;(sub=\d+)&amp;page=1">([^<]*)</a>')
_PAGES_RE = re.compile(r"You are on page \d+ of (\d+)")
_TILE_RE = re.compile(
    r'<a href="prod\.php\?prod=(\d+)"><img src="product-images/[^>]*></a>(?:<br />)?\s*'
    r'<a href="prod\.php\?prod=\1">(.*?)</a>.*?<span class="rbp(?:was)?">&pound;([\d.,]+)</span>',
    re.S,
)
_ROW_RE = re.compile(
    r'<h2>(?P<heading>.*?)</h2>|<p class="multi"><span>(?P<sku>.*?)</span><span class="text">(?P<name>.*?)</span>', re.S
)
_SOLD_OUT = "<strong>(Out of Stock)</strong>"
_BOOK_RE = re.compile(r"BP-(?=[A-Z]|\d{5})", re.I)


def _text(markup: str) -> str:
    return " ".join(html.unescape(markup).split())


def parse_menu(page: str) -> list[tuple[str, str]]:
    return list(dict.fromkeys((shelf, _text(label)) for shelf, label in _MENU_RE.findall(page)))


def parse_parts(page: str) -> dict[str, list[tuple[str, str]]]:
    """`{shelf: [(query of its part, name)]}`."""
    parts: dict[str, list[tuple[str, str]]] = {}
    for shelf, part, label in dict.fromkeys(_PART_RE.findall(page)):
        parts.setdefault(shelf, []).append((f"{shelf}&{part}", _text(label)))
    return parts


def parse_tiles(page: str) -> list[dict]:
    """The products of one page of a shelf. A tile's title is `<number> - <name>`, and a number has no
    space in it."""
    tiles = []
    for number, title, price in (row for part in page.split('<p class="prodpara">') for row in _TILE_RE.findall(part)):
        sku, _, name = _text(title).partition(" - ")
        tiles.append({"id": number, "sku": sku, "name": name, "price": float(price.replace(",", ""))})
    return tiles


def parse_whole_shelf(page: str) -> dict[str, dict]:
    """`{article number: {section, theme, soldOut}}`. A long section is cut in two, the second one
    `(CONTINUED...)`."""
    rows: dict[str, dict] = {}
    section = theme = ""
    for row in _ROW_RE.finditer(page):
        if row["heading"] is not None:
            heading = _text(row["heading"]).removesuffix("(CONTINUED...)").strip()
            section, theme = (part.strip() for part in f" {heading} ".partition(" - ")[::2])
        else:
            rows.setdefault(
                _text(row["sku"]), {"section": section, "theme": theme, "soldOut": _SOLD_OUT in row["name"]}
            )
    return rows


def _read_shelf(client: PoliteClient, query: str, stats: dict) -> tuple[list[dict], str]:
    """The products on a shelf or a part of one, and its last page."""
    tiles: list[dict] = []
    page = last = 1
    while page <= last:
        text = client.get_text(f"/list.php?{query}&page={page}")
        pages = _PAGES_RE.search(text)
        last = int(pages[1]) if pages else 1
        tiles += parse_tiles(text)
        page += 1
    stats["fetched_pages"] += last
    return tiles, text


def north_star_strategy(
    descriptor: SourceDescriptor, client: PoliteClient, cursor: dict, context: AcquireContext
) -> StrategyResult:
    stats = {"fetched_pages": 1, "products_seen": 0, "skipped_unknown_vendor": 0, "skipped_shelves": 0}
    ranges = descriptor.scope.get("shelves") == "ranges"
    menu = client.get_text(str(descriptor.scope["shelf"]))
    parts = parse_parts(menu)
    shelves: list[tuple[str, str, str]] = []
    for shelf, label in parse_menu(menu):
        maker = descriptor.makes[0] if ranges else (
            descriptor.makerByVendor.get(label) or context.taxonomy.manufacturer_for_vendor(label)
        )
        if maker is None:
            stats["skipped_shelves"] += 1
        else:
            shelves.append((shelf, label, maker))
    if not ranges:
        order = list(descriptor.makerByVendor)
        shelves.sort(key=lambda shelf: (
            shelf[2] in descriptor.makes, order.index(shelf[1]) if shelf[1] in order else len(order)
        ))

    products: dict[str, dict] = {}
    for shelf, label, maker in shelves:
        tiles, page = _read_shelf(client, shelf, stats)
        whole: dict[str, dict] = {}
        if "multilist.php?" in page:
            whole = parse_whole_shelf(client.get_text(f"/multilist.php?{shelf}"))
            stats["fetched_pages"] += 1
        else:
            for query, part in parts.get(shelf, []):
                for tile in _read_shelf(client, query, stats)[0]:
                    whole.setdefault(tile["sku"], {"section": part})
        for tile in tiles:
            known = products.setdefault(
                tile["id"], tile | whole.get(tile["sku"], {}) | {"maker": maker, "shelves": []}
            )
            if label not in known["shelves"]:
                known["shelves"].append(label)

    stats["products_seen"] = len(products)
    observations = [
        Observation(
            key=f"{descriptor.id}:{number}",
            url=f"{descriptor.baseUrl}/prod.php?prod={number}",
            manufacturer=product["maker"],
            name=product["name"],
            sku=_BOOK_RE.sub("", product["sku"]) or None,
            priceGbp=product["price"],
            availability=(
                None if "soldOut" not in product else "out_of_stock" if product["soldOut"] else "in_stock"
            ),
            imageUrl=f"{descriptor.baseUrl}/product-images/{number}/lg/1.webp",
            hints=({} if ranges else {"vendor": product["shelves"][0]}) | {"shelves": product["shelves"]}
            | {hint: product[hint] for hint in ("section", "theme") if product.get(hint)},
            firstSeen=context.run_date,
            lastSeen=context.run_date,
            extractor=EXTRACTOR,
        )
        for number, product in sorted(products.items(), key=lambda item: int(item[0]))
    ]
    return StrategyResult(observations=observations, full_sweep=bool(observations), stats=stats, cursor={})


STRATEGIES["north-star"] = north_star_strategy
