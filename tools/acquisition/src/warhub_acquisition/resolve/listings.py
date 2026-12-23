# tools/acquisition/src/warhub_acquisition/resolve/listings.py
"""What a store's row says about its LISTING, taken off before anyone reads it as a product.

The ledger keeps what a store published, word for word. Three things a store publishes describe
its listing and not the thing sold:

A GIFT COPY. The free-gift app some Shopify stores run puts a second listing beside each product a
promotion gives away: the handle gains `-sca_clone_freegift`, the title `» ` and ` (100% off)`, the
price becomes 0, and the sku and barcode are whatever the product had on the day of the copying.
Read as products, they gave Wyrd's catalog a miniature called "» ... (100% off)" that costs nothing,
and joined two products where a copy had kept a number the original has since corrected.

A PRICE OF NOTHING, on something a shop does not have. A maker's 0 is a free download, and a shop's
0 on something in stock is a giveaway (Black Library Celebration). On something it is out of, it is
the price field nobody filled in.

A NOTE IN THE SHOP'S OWN LANGUAGE. radaddel writes `(englisch)` after the title of an English
edition. The makers write `(ENGLISH)`, and only then do the two titles match.
"""
import re
from collections.abc import Mapping

from warhub_acquisition.models.observation import Observation

_GIFT_COPY = "-sca_clone_freegift"
_PRICES = ("priceGbp", "priceUsd", "priceEur", "priceCad")
_NO_PRICE: dict[str, None] = dict.fromkeys(_PRICES)
_IN_ENGLISH = re.compile(r"\(englisch\)", re.IGNORECASE)


def is_gift_copy(key: str) -> bool:
    return key.endswith(_GIFT_COPY)


def _gift_copy(row: Observation, original: Observation | None) -> Observation:
    if original is None:
        name = row.name.removeprefix("»").removesuffix("(100% off)").strip()
        return row.model_copy(update={**_NO_PRICE, "name": name})
    # The original states all of it, and stays right when the store corrects it.
    return row.model_copy(
        update={
            **_NO_PRICE,
            "name": original.name,
            "sku": original.sku,
            "ean": original.ean,
            "availability": None,
            "url": None,
            "imageUrl": None,
        }
    )


def as_products(rows: Mapping[str, Observation], kind: str) -> list[Observation]:
    """One source's rows, keyed by observation key, with what is only about the listing removed."""
    products: list[Observation] = []
    for key, row in rows.items():
        if is_gift_copy(key):
            row = _gift_copy(row, rows.get(key.removesuffix(_GIFT_COPY)))
        elif kind == "retailer":
            update: dict[str, object] = {}
            if row.availability == "out_of_stock":
                update = {field: None for field in _PRICES if getattr(row, field) == 0}
            if _IN_ENGLISH.search(row.name):
                update["name"] = _IN_ENGLISH.sub("(English)", row.name)
            row = row.model_copy(update=update) if update else row
        products.append(row)
    return products
