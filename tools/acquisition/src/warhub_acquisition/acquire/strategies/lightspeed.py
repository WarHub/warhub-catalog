"""Lightspeed eCom strategy: a shop's whole listing as JSON, a hundred articles a request.

A Lightspeed shop serves any page of its listing as data under `?format=json`. An article there has its
number, barcode, brand, price, stock and picture, so no product page is ever read.

- The listing is read sorted by title. Its default order is by popularity, which changes between two
  requests and would show an article twice and another not at all.
- key: the shop's own id. The address follows the title, and changes with it.
- name: the title without the article number the shop ends it with ("Wet Palette - TL5051"). What the
  title ends in is taken for the number where the article's number ends the same way, or where it is a
  product code of the maker's.
- sku, ean: as the shop states them.
- price: with tax, in the shop's currency.
- hints.vendor: the brand, as the shop writes it.

scope keys: listing (the path of the listing, `/en/collection/`; articles live beside it).
"""
import re
from urllib.parse import urljoin

from warhub_acquisition.acquire.client import FetchError, PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation
from warhub_acquisition.taxonomy import Taxonomy

EXTRACTOR = "lightspeed@1"
PAGE_SIZE = 100
_PRICE_FIELDS = {"gbp": "priceGbp", "usd": "priceUsd", "eur": "priceEur", "cad": "priceCad"}


def _bare(text: str) -> str:
    return re.sub(r"[\W_]", "", text).upper()


def article_name(title: str, number: str, manufacturer: str, taxonomy: Taxonomy) -> str:
    """The title without the article number at its end."""
    title = title.strip()
    ending = re.fullmatch(r"(.*\S)\s+[-–]\s*(\S+(?: \S+)?)", title)
    if ending is None or not _bare(ending[2]):
        return title
    name, tail = ending.groups()
    article = _bare(number)
    # The Army Painter's numbers end in a P for the pack that the title leaves out.
    states_number = article.endswith(_bare(tail)) or article.removesuffix("P").endswith(_bare(tail))
    if states_number or taxonomy.normalize_code(manufacturer, tail):
        return name
    return title


def lightspeed_strategy(
    descriptor: SourceDescriptor,
    client: PoliteClient,
    cursor: dict,
    context: AcquireContext,
) -> StrategyResult:
    listing = str(descriptor.scope["listing"])
    observations: dict[str, Observation] = {}
    listed: set[str] = set()
    stats = {"fetched_pages": 0, "products_seen": 0, "skipped_unknown_vendor": 0}
    page, pages, count = 1, 1, 0
    while page <= pages:
        path = listing if page == 1 else f"{listing}page{page}.html"
        data = client.get_json(path, params={"format": "json", "limit": str(PAGE_SIZE), "sort": "asc"})
        collection = data.get("collection") if isinstance(data, dict) else None
        if not isinstance(collection, dict) or "count" not in collection:
            raise FetchError(f"{path} (not a listing)", None)
        stats["fetched_pages"] += 1
        pages, count = int(collection["pages"]), int(collection["count"])
        shop = data["shop"]
        price_field = _PRICE_FIELDS.get(str(shop.get("currency")).casefold())
        # A page with no article on it has an empty list here, any other an object by id.
        products = collection.get("products") or {}
        for article in products.values() if isinstance(products, dict) else products:
            key = f"{descriptor.id}:{article['id']}"
            if key in listed:
                continue
            listed.add(key)
            stats["products_seen"] += 1
            vendor = str((article.get("brand") or {}).get("title") or "")
            manufacturer = context.taxonomy.manufacturer_for_vendor(vendor)
            if manufacturer is None:
                stats["skipped_unknown_vendor"] += 1
                continue
            number = str(article.get("code") or article.get("sku") or "")
            price = (article.get("price") or {}).get("price_incl")
            observations[key] = Observation(
                key=key,
                url=urljoin(descriptor.baseUrl, urljoin(listing, f"../{article['url']}")),
                manufacturer=manufacturer,
                name=article_name(str(article["title"]), number, manufacturer, context.taxonomy),
                sku=number or None,
                ean=str(article.get("ean") or "").strip() or None,
                availability="in_stock" if article.get("available") else "out_of_stock",
                imageUrl=(
                    f"https://cdn.webshopapp.com/shops/{shop['id']}/files/{article['image']}/image.jpg"
                    if article.get("image") else None
                ),
                hints={"vendor": vendor},
                firstSeen=context.run_date,
                lastSeen=context.run_date,
                extractor=EXTRACTOR,
                **({price_field: float(price)} if price_field and price else {}),
            )
        page += 1
    return StrategyResult(
        observations=[observations[key] for key in sorted(observations)],
        full_sweep=len(listed) >= count,
        stats=stats,
        cursor={},
        listed=frozenset(listed - observations.keys()),
    )


STRATEGIES["lightspeed"] = lightspeed_strategy
