"""Corvus Belli's shop: a page drawn by script from a public GraphQL interface (AWS AppSync).

`listProducts` answers for one part of the shop's menu at a time, and each answer is complete: name,
number, price, stock, picture. So a run reads every part named in the descriptor (`scope.sections`)
and is always a full sweep; there are no pages to fetch and no budget to spend. The shop states no
barcode.

ONE ROW FOR EACH LANGUAGE. The shop sells a book or a boxed game as one product with a choice of
language, and every language has its own number (`OPSAND`: `280053-1101` in English, `280052-1100` in
Spanish). The English one keeps the product's own key and name. A bundle offers the languages of the
book inside it, whose numbers are the book's, so a number offered by several products belongs to the
one whose own number starts the same (`287600` and `287603`), or to none.

THE NUMBER IS KEPT AS THE SHOP WRITES IT. `280034-0837` and `280034-0878` are two products; what of it
is the code is for the taxonomy to say.

`scope.notOurs` names the numbers of other makers' goods on the same shelves.
"""

import html
import re
from collections import Counter

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

EXTRACTOR = "appsync@2"

GRAPHQL_ENDPOINT = "https://aiscbwsb6vb3xbysk57tnk3miy.appsync-api.eu-west-1.amazonaws.com/graphql"
#: The key the shop's own page sends for every visitor.
API_HEADERS = {"x-api-key": "da2-xxsxwilwsvhuhauw4d7e3qhocy"}

SITE = "https://store.corvusbelli.com/en"
PICTURES = "https://assets.corvusbelli.net/store/products"

PRODUCTS_QUERY = """query products($category: ICategory!, $lang: LANG!, $filters: [INameValue], $page: Int, $sort: PRODUCT_SORT, $rating: Int) {
    products: listProducts(category: $category, lang: $lang, filters: $filters, page: $page, sort: $sort, rating: $rating) {
        products {
            price
            shortname
            reference
            outstock
            slug
            preorder
            category { cat, game, type }
            img { front { img } }
            meta { options { group, option, outstock, reference } }
        }
        pages
    }
}"""


def _read(client: PoliteClient, part: dict, stats: dict[str, int]) -> list[dict]:
    found: list[dict] = []
    page = pages = 1
    while page <= pages:
        answer = client.post_json(
            GRAPHQL_ENDPOINT,
            {
                "query": PRODUCTS_QUERY,
                "variables": {
                    "category": {key: part[key] for key in ("type", "game") if key in part},
                    "lang": "en",
                    "filters": [],
                    "page": page,
                },
            },
            headers=API_HEADERS,
        )
        stats["fetched_pages"] += 1
        listed = ((answer or {}).get("data") or {}).get("products") or {}
        if not listed.get("products"):
            break
        found += listed["products"]
        pages = int(float(listed.get("pages") or 0))
        page += 1
    return found


def _text(value: object) -> str:
    return html.unescape(str(value or "")).strip()


def _languages(product: dict) -> list[dict]:
    options = (product.get("meta") or {}).get("options") or []
    return [o for o in options if _text(o.get("group")) == "lang" and _text(o.get("reference"))]


def _editions(product: dict, offered: Counter[str]) -> list[tuple[str, str, str | None, bool]]:
    """`(key ending, name ending, number, sold out)` of each thing the product's page sells."""
    own = _text(product.get("reference"))
    languages = [
        o for o in _languages(product)
        if offered[_text(o["reference"])] == 1 or _text(o["reference"])[:5] == own[:5]
    ]
    if not languages:
        return [("", "", own or None, bool(product.get("outstock")))]
    main = next((o for o in languages if o["option"] == "English"), languages[0])
    return [
        ("" if o is main else f":{o['option'].lower()}", "" if o["option"] == "English" else f" ({o['option']})",
         _text(o["reference"]), bool(o.get("outstock")))
        for o in languages
    ]


def appsync_strategy(
    descriptor: SourceDescriptor, client: PoliteClient, cursor: dict, context: AcquireContext
) -> StrategyResult:
    stats = {"fetched_pages": 0, "products_seen": 0, "skipped_unknown_vendor": 0, "skipped_not_ours": 0,
             "skipped_missing_name": 0}
    manufacturer = context.taxonomy.manufacturer_for_vendor(str(descriptor.scope["manufacturer"]))
    not_ours = re.compile(descriptor.scope.get("notOurs") or r"(?!)")

    # A product on several shelves belongs to the first of them.
    shelved: dict[str, tuple[dict, dict]] = {}
    for part in descriptor.scope["sections"]:
        for product in _read(client, part, stats):
            if slug := _text(product.get("slug")):
                shelved.setdefault(slug, (part, product))
    stats["products_seen"] = len(shelved)
    if manufacturer is None:
        stats["skipped_unknown_vendor"] = len(shelved)
        return StrategyResult(observations=[], full_sweep=True, stats=stats, cursor={})

    games = {part["gameSystem"] for part in descriptor.scope["sections"] if "gameSystem" in part}
    offered = Counter(_text(o["reference"]) for _, product in shelved.values() for o in _languages(product))
    observations = []
    for slug, (part, product) in sorted(shelved.items()):
        name = _text(product.get("shortname"))
        if not name or not_ours.search(_text(product.get("reference"))):
            stats["skipped_not_ours" if name else "skipped_missing_name"] += 1
            continue
        # Its page, its picture and its game go by the product's own shelf, not by the one it was found on:
        # some of Warcrow's bases are on Infinity's too.
        filed = product.get("category") or {}
        shelf = [str(filed[key]) for key in ("type", "game", "cat") if filed.get(key)]
        game = next((word for word in reversed(shelf[:2]) if word in games), part.get("gameSystem"))
        picture = _text(((product.get("img") or {}).get("front") or {}).get("img"))
        price = product.get("price")
        for key, ending, number, sold_out in _editions(product, offered):
            observations.append(
                Observation(
                    key=f"{descriptor.id}:{part['as']}:{slug}{key}",
                    url="/".join([SITE, *shelf, slug]),
                    manufacturer=manufacturer,
                    name=name + ending,
                    sku=number,
                    imageUrl="/".join([PICTURES, *shelf[:2], "front/xl", picture]) if picture else None,
                    priceEur=float(price) if price else None,
                    availability="out_of_stock" if sold_out or product.get("preorder") else "in_stock",
                    hints={"shelf": " > ".join(shelf)} | ({"gameSystem": game} if game else {}),
                    firstSeen=context.run_date,
                    lastSeen=context.run_date,
                    extractor=EXTRACTOR,
                )
            )
    return StrategyResult(observations=observations, full_sweep=True, stats=stats, cursor={})


STRATEGIES["appsync"] = appsync_strategy
