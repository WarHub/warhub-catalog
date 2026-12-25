"""PrestaShop: a shop whose shelves come as data.

Asked the way its own page asks when a visitor changes a filter (`X-Requested-With: XMLHttpRequest`), a
PrestaShop 1.7 or 8 shelf answers in JSON: the products with their article number (`reference`), name, link,
picture and price, and how many pages there are. The front shelf (`/en/2-strona-glowna`) holds every product, so
the whole listing is one shelf of a few dozen pages.

- hints.categories: the shelf the shop files the product under, as it names it.
- price: the list price; a product on sale has its own in `price_amount`. Only where the descriptor names a
  currency the catalog has a field for: a shop shows each country another one.

scope keys: manufacturer (resolved through the taxonomy), shelf (the path), currency (optional).
"""
import html
from urllib.parse import urlsplit

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, StrategyResult
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

EXTRACTOR = "prestashop@1"
AS_DATA = {"X-Requested-With": "XMLHttpRequest", "Accept": "application/json"}


def _picture(product: dict) -> str | None:
    cover = product.get("cover") or {}
    return next((size["url"] for size in (cover.get("large"), cover.get("medium")) if size and size.get("url")), None)


def prestashop_strategy(
    descriptor: SourceDescriptor, client: PoliteClient, cursor: dict, context: AcquireContext
) -> StrategyResult:
    stats = {"fetched_pages": 0, "products_seen": 0, "skipped_unknown_vendor": 0}
    scope = descriptor.scope

    products: dict[str, dict] = {}
    page = last = 1
    while page <= last:
        answer, _ = client.get_json_response(str(scope["shelf"]), params={"page": page}, headers=AS_DATA)
        stats["fetched_pages"] += 1
        last = int(answer["pagination"]["pages_count"])
        products |= {str(product["id_product"]): product for product in answer["products"]}
        page += 1

    stats["products_seen"] = len(products)
    manufacturer = context.taxonomy.manufacturer_for_vendor(str(scope.get("manufacturer") or ""))
    if manufacturer is None:
        stats["skipped_unknown_vendor"] = len(products)
        products = {}
    currency = scope.get("currency")
    price_field = f"price{str(currency).capitalize()}" if currency else None
    observations = [
        Observation(
            key=f"{descriptor.id}:{product_id}",
            url=f"{descriptor.baseUrl}{urlsplit(product['url']).path}",
            manufacturer=manufacturer,
            name=" ".join(html.unescape(product["name"]).split()),
            sku=product.get("reference") or None,
            imageUrl=_picture(product),
            hints={"categories": [html.unescape(product["category_name"])]} if product.get("category_name") else {},
            firstSeen=context.run_date,
            lastSeen=context.run_date,
            extractor=EXTRACTOR,
            **({price_field: product.get("regular_price_amount")} if price_field else {}),
        )
        for product_id, product in sorted(products.items(), key=lambda item: int(item[0]))
    ]
    return StrategyResult(observations=observations, full_sweep=manufacturer is not None, stats=stats, cursor={})


STRATEGIES["prestashop"] = prestashop_strategy
