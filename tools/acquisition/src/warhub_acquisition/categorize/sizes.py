"""How much is in it: the net contents of a paint or a hobby supply, where no source states it as data.

Few shops have a field for the size, and most write it in the title ("White Grey 17ml", "AK
Professional Plastic Glue 30g"). Three places can answer, the first that does decides, and it
decides for both fields:

1. a size a source stated as data. The resolver has already folded it, so it is on the record.
2. the paint catalog, for a product on a paint's barcode. It reads the maker's own page or label. A
   shop's title is often behind it: AK prints 18 ml on bottles that five shops still call 17 ml.
3. the titles of the listings, if every title that gives a size gives the same one.

ONLY WHAT IS SOLD BY MEASURE GETS ONE, so this runs after the category is known: a paint or a hobby
supply, and not a set or bundle, whose members have sizes of their own. That is also what keeps a
Messerschmitt "Bf 109 g" from weighing anything. A case of one paint does get one, the size of the
single pot, as Games Workshop's order forms state it for theirs.
"""
import re
from collections.abc import Iterable, Mapping
from pathlib import Path
from typing import NamedTuple

from warhub_acquisition.yamlio import read_yaml


class Size(NamedTuple):
    volume_ml: int | None = None
    weight_g: int | None = None


#: The categories sold by measure, and the packagings whose contents are one thing.
MEASURED_CATEGORIES = frozenset({"paint", "hobby-auxiliary"})
MEASURED_PACKAGING = frozenset({None, "single", "multipack"})

_VOLUME = re.compile(r"(?<![\w.,])(\d+)\s*ml\b", re.IGNORECASE)

# (1) No letter or digit before the number (`Bf109G`, `3G`), (2) no letter after the unit, accented
# ones included (`Ral 6007 Grün`), and in `mass_g`: (3) the figure ends the title or a bracket
# (`Bf 109G Ace`), (4) a one-letter unit is a small `g` (`JOSEDAVINCI 3G`), and (5) the article is
# not paper, whose grams say how heavy the stock is (`30 sheets of Moisture Paper (60gr)`).
_MASS = re.compile(r"(?<![A-Za-z0-9])(\d+)\s*(g|gr|gram|grams)(?![^\W\d_])", re.IGNORECASE)
_PAPER = re.compile(r"\b(?:papers?|sheets?)\b", re.IGNORECASE)

# A title that counts its contents gives the size of one of them: `16 x 18 ml`, `4 colors - 17ml`.
_COUNTED = re.compile(
    r"\d\s*[x×](?![a-z])|(?<![a-z])[x×]\s*\d|\b\d+\s*(?:colou?rs?|paints?|tubes?|bottles?|units?|pieces?|pcs)\b|\b(?:sets?|packs?)\b",
    re.IGNORECASE,
)
# An article that HOLDS paint is sized by what fits in it: `Modular Organizer 18ml`, `Pipettes 3 ml`.
_HOLDS = re.compile(
    r"\b(?:racks?|organi[sz]ers?|pipettes?|dispensers?|empty|bottles|jars|pots|cups?|syringes?|holders?|stands?"
    r"|cases?|displays?|capacity)\b",
    re.IGNORECASE,
)


def volume_ml(title: str) -> int | None:
    """The millilitres a title gives, or None where it gives none, or more than one figure."""
    found = {int(value) for value in _VOLUME.findall(title)} - {0}
    return found.pop() if len(found) == 1 else None


def mass_g(title: str) -> int | None:
    """The net mass in grams a title gives, or None."""
    if _PAPER.search(title):
        return None
    for match in _MASS.finditer(title):
        unit, tail = match.group(2), title[match.end():].strip()
        if (len(unit) == 1 and unit != "g") or (tail and not tail.startswith((")", "]", "}"))):
            continue
        return int(match.group(1)) or None
    return None


def size_from_titles(titles: Iterable[str]) -> tuple[Size, bool]:
    """The size the titles agree on, and whether they disagree.

    A title that counts, or names something that holds paint, says nothing about any title: one shop's
    `Paint Rack (Large Pots 30ml)` is enough to know what the number means in the other's.
    """
    titles = [title for title in titles if title]
    if any(_HOLDS.search(title) for title in titles):
        return Size(), False
    counted = [title for title in titles if _COUNTED.search(title)]
    if any(volume_ml(title) or mass_g(title) for title in counted):
        return Size(), False
    volumes = {value for title in titles if (value := volume_ml(title))}
    masses = {value for title in titles if (value := mass_g(title))}
    if len(volumes) > 1 or len(masses) > 1:
        return Size(), True
    return Size(next(iter(volumes), None), next(iter(masses), None)), False


def load_paint_sizes(paints_root: Path) -> dict[str, Size]:
    """`{barcode: size}` over every committed paint that has one, read live as paints.py explains."""
    brands = paints_root / "brands"
    if not brands.exists():
        return {}
    sizes: dict[str, Size] = {}
    for path in sorted(brands.glob("*.yaml")):
        for paint in (read_yaml(path) or {}).get("paints") or []:
            details = paint.get("details") or {}
            size = Size(details.get("volumeMl"), details.get("weightG"))
            if size == Size():
                continue
            for value in (paint.get("ean"), *(paint.get("additionalEans") or [])):
                if value:
                    sizes[str(value)] = size
    return sizes


def decide_size(
    barcodes: Iterable[str], titles: Iterable[str], paint_sizes: Mapping[str, Size]
) -> tuple[Size, str | None, bool]:
    """`(size, where it came from, whether the titles disagree)` for a product no source sized."""
    for barcode in barcodes:
        if barcode in paint_sizes:
            return paint_sizes[barcode], "paint-archive", False
    size, disagree = size_from_titles(titles)
    return size, ("title" if size != Size() else None), disagree
