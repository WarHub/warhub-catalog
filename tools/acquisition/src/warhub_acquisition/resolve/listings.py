# tools/acquisition/src/warhub_acquisition/resolve/listings.py
"""What a store's row says about its LISTING, taken off before anyone reads it as a product.

The ledger keeps what a store published, word for word. Its slips of the keyboard and of its own
software are no part of a name: tabs, doubled and invisible spaces, `&amp;`, and the quotation marks
of the Windows character set, which arrive as control characters (`plain_name`). And six things a
store publishes describe its listing and not the thing sold:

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

A NOTE ON HOW IT SELLS, before or after the title: `(PREORDER)`, `– SOLD OUT`, `UK ONLY`. It
comes and goes while the product stays, and a product with no code takes its id from the title.
`DISCONTINUED` is the one note that says something about the product, so it is kept beside the
title (`says_discontinued`); whose word that is, attributes.py decides.

WHAT THE SHOP ADDS TO THE NAME: its article number after a dash (`Bolt Action Italian Infantry New -
WGB-II-02`), and the words its descriptor lists (`titleAdds`), such as the maker's name as a label in front.

A DAMAGED COPY. Game Nerdz sells dented boxes under the product's own number with `-DING` after it
(taxonomy.py takes that off) and `(Ding & Dent)` after the title. The price and the stock are the
copy's, not the product's.
"""
import html
import re
import unicodedata
from collections.abc import Mapping, Sequence

from warhub_acquisition.models.observation import Observation

_GIFT_COPY = "-sca_clone_freegift"
_PRICES = ("priceGbp", "priceUsd", "priceEur", "priceCad")
_NO_PRICE: dict[str, None] = dict.fromkeys(_PRICES)
_IN_ENGLISH = re.compile(r"\(englisch\)", re.IGNORECASE)
_DISCONTINUED = r"DISCONTIN\w*"
_MONTH = r"(?:(?:JAN|FEB|MAR|APR|MAY|JUN|JUL|AUG|SEP|OCT|NOV|DEC)[A-Z]* \d{4}\s+)"
_NOTE = (
    rf"(?:{_DISCONTINUED}|PRE-?ORDERS? ENDED [^\])]+|{_MONTH}?PRE-?ORDER(?: \(WAVE \d+\))?|SOLD OUT(?: FOR \d{{4}})?|OUT OF STOCK"
    r"|NOT AVAILABLE|LIMITED AVAILABILITY|NEW VERSION AVAILABLE|EARLY ACCESS|FIRST RESTOCK|ON SALE|CLEARANCE"
    r"|FREEZE WARNING|(?:STORE|UK) ONLY)"
)
_NOTE_BEFORE = re.compile(rf"^[(\[*]?(?P<note>{_NOTE})[)\]*]?[\s:–-]+", re.IGNORECASE)
_NOTE_AFTER = re.compile(rf"(?:^|[\s/–-]+|(?<=\W))[(\[*\"]?(?P<note>{_NOTE})[)\]*\"]?$", re.IGNORECASE)
# `[Special Issue – Sold Out for 2026]`: the special issue is the product, the rest is the note.
_NOTE_WITHIN = re.compile(rf"\s*–\s*(?P<note>{_NOTE})(?=\]$)", re.IGNORECASE)
_SAYS = "listedAs"
_DAMAGED = re.compile(r"\s*\(ding (?:&|and) dent\)", re.IGNORECASE)
# U+0080 to U+009F are control characters. In a name each is the Windows character of that number.
_WINDOWS = {n: bytes([n]).decode("cp1252", "ignore") for n in range(0x80, 0xA0)}


def plain_name(name: str) -> str:
    text = html.unescape(name).translate(_WINDOWS)
    # `Cf` is the invisible kind: a soft hyphen, a zero-width space, a byte-order mark. U+FFFC stands for a
    # picture that was pasted with the text.
    text = " ".join("".join(c for c in text if c != "\ufffc" and unicodedata.category(c) != "Cf").split())
    return text.replace("( ", "(").replace(" )", ")")


def _plainly_named(row: Observation) -> Observation:
    name = plain_name(row.name)
    return row if name == row.name else row.model_copy(update={"name": name})


def _without_additions(row: Observation, additions: Sequence[str]) -> Observation:
    name = row.name.removesuffix(f" - {row.sku}")
    for addition in additions:
        name = re.sub(addition if addition.startswith("^") else rf"(?:{addition})$", "", name).strip()
    return row.model_copy(update={"name": name}) if name and name != row.name else row


def is_gift_copy(key: str) -> bool:
    return key.endswith(_GIFT_COPY)


def says_discontinued(row: Observation) -> bool:
    return row.hints.get(_SAYS) == "discontinued"


def page_is_gone(row: Observation) -> bool:
    """The store still has the product in its API and has taken its page down (strategies/woo.py)."""
    return "pageGone" in row.hints


def _without_notes(row: Observation) -> Observation:
    name, notes = row.name, []
    while found := _NOTE_WITHIN.search(name) or _NOTE_AFTER.search(name) or _NOTE_BEFORE.search(name):
        name = (name[: found.start()] + name[found.end() :]).strip()
        notes.append(found["note"])
    if not notes or not name:
        return row
    update: dict[str, object] = {"name": name}
    if any(re.match(_DISCONTINUED, note, re.IGNORECASE) for note in notes):
        update["hints"] = {**row.hints, _SAYS: "discontinued"}
    return row.model_copy(update=update)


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


def as_products(rows: Mapping[str, Observation], kind: str, additions: Sequence[str] = ()) -> list[Observation]:
    """One source's rows, keyed by observation key, with what is only about the listing removed.
    `additions` is the source's `titleAdds`."""
    products: list[Observation] = []
    rows = {key: _without_additions(_plainly_named(row), additions) for key, row in rows.items()}
    for key, row in rows.items():
        if is_gift_copy(key):
            row = _gift_copy(row, rows.get(key.removesuffix(_GIFT_COPY)))
        elif kind == "retailer":
            update: dict[str, object] = {}
            if row.availability == "out_of_stock":
                update = {field: None for field in _PRICES if getattr(row, field) == 0}
            if _IN_ENGLISH.search(row.name):
                update["name"] = _IN_ENGLISH.sub("(English)", row.name)
            if _DAMAGED.search(row.name):
                update |= {**_NO_PRICE, "availability": None, "name": _DAMAGED.sub("", row.name)}
            row = row.model_copy(update=update) if update else row
        products.append(_without_notes(row))
    return products
