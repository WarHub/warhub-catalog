"""Colour sampling from a PDF colour list drawn as a table of cells.

`pdf_chart.py` finds a label and samples a rectangle at a fixed offset from it. That needs one
layout per chart. Mr Hobby's lists put 1,000 colours on 20 pages in a dozen layouts, and what they
share is the cell: a chip about 14 by 9 mm, the paint's code and its sheen down the chip's left side,
its name underneath. So here the CHIP is found first, by its size, and the label is whatever is
printed to the left of it.

The code is returned as the catalog spells it, when the catalog has it: the list prints `UG02` where
the catalog has `UG2`, `C1` for `1`, and on some pages only the number. `known` maps
`canonical_code` of each catalog code to that code. A code it lacks comes back as printed, so that the
caller can report it.
"""
from __future__ import annotations

import re
from collections import Counter
from dataclasses import dataclass, field

from .pdf_chart import RENDER_DPI, _SCALE, Swatch, _median_rgb, _rgb_hex

# The share of a chip one exact colour has to cover for the chip to be flat. A NEW badge covers up to
# a third of one.
_FLAT_SHARE = 0.4

# The share of a gradient chip its colour is measured on, darkest first. Mr Hobby's 2026 chart draws
# as gradients 63 paints whose flat colour is known from its English list (2026-12-23). Measured on
# the whole chip they are a median 14.7 off it (CIEDE2000), on the darker half 12.7, on the darkest
# tenth 10.5.
_UNLIT_SHARE = 0.1

# How far left of the chip its label may start, and how far the label may reach into the chip, in
# points. The next cell's name ends further away than that.
_LABEL_REACH = 24.0
_LABEL_OVERLAP = 5.0

# The code, then the sheen. Some codes are set so wide that every digit is a word of its own
# (`LAC 1 0 2 M E`). What follows the number is the sheen, which may start with one too: `3/4M`.
_LABEL = re.compile(r"^([A-Z]*) ?(\d(?: ?\d)*)(?=\s*(?:\d/\d|[^\d\s/]|$))")


@dataclass(frozen=True)
class CellChartSpec:
    chart_id: str
    url: str
    pages: tuple[int, ...]
    chip_width: tuple[float, float]
    chip_height: tuple[float, float]
    # Page -> the prefix of the codes it prints as bare numbers.
    bare_prefix: dict[int, str] = field(default_factory=dict)
    # The colour of a badge printed over some chips (NEW), which is not the paint's.
    badge: tuple[int, int, int] | None = None
    # Fraction of the chip's border to discard before measuring.
    inset: float = 0.2


def canonical_code(code: str) -> str:
    """One spelling for `C1` and `1`, `UG02` and `UG2`: the leading zeros go, and so does the C that
    Mr Color's own numbers may carry (`CL01` and `CMC01` are other ranges)."""
    match = re.fullmatch(r"([A-Z]*)0*(\d+)", code)
    if not match:
        return code
    prefix, number = match.groups()
    return ("" if prefix == "C" else prefix) + number


def chip_colour(pixels: list[tuple[int, int, int]],
                badge: tuple[int, int, int] | None = None) -> tuple[tuple[int, int, int], bool]:
    """The paint's colour, and whether the chip is flat.

    A flat chip is one colour, whatever is printed over it (a paint may well be the badge's red). A metallic or a pearl is drawn as a
    gradient with a bright streak across it, often over half the chip, and the streak is the light and
    not the paint: its colour is measured where the chip is darkest.
    """
    colour, count = Counter(pixels).most_common(1)[0]
    if count >= _FLAT_SHARE * len(pixels):
        return colour, True
    by_light = sorted((p for p in pixels if p != badge), key=lambda c: 299 * c[0] + 587 * c[1] + 114 * c[2])
    return _median_rgb(by_light[: max(1, round(len(by_light) * _UNLIT_SHARE))]), False


def _label(words: list[dict], chip: dict) -> str:
    left = [w for w in words
            if chip["x0"] - _LABEL_REACH <= w["x0"] and w["x1"] <= chip["x0"] + _LABEL_OVERLAP
            and chip["top"] - 4 <= w["top"] < chip["bottom"] - 1]
    left.sort(key=lambda w: (round(w["top"] / 2.5), w["x0"]))
    # A word drawn twice in one place is one word.
    return " ".join(text for text, _, _ in dict.fromkeys(
        (w["text"], round(w["x0"] / 2), round(w["top"] / 2)) for w in left))


def read_label(text: str, bare_prefix: str = "") -> str | None:
    """The code a label starts with, as printed; None when it starts with something else."""
    match = _LABEL.match(text)
    if not match:
        return None
    return (match[1] or bare_prefix) + match[2].replace(" ", "")


def find_chips(page, spec: CellChartSpec) -> list[dict]:
    """The page's chips, each once: a chip is a filled shape, a gradient or a picture, and often
    several of them on top of each other."""
    chips: dict[tuple[int, int], dict] = {}
    for shape in [*page.rects, *page.curves, *page.images]:
        width, height = shape["x1"] - shape["x0"], shape["bottom"] - shape["top"]
        if (spec.chip_width[0] < width < spec.chip_width[1]
                and spec.chip_height[0] < height < spec.chip_height[1]):
            chips.setdefault((round(shape["x0"] / 3), round(shape["top"] / 3)), shape)
    return list(chips.values())


def sample_cells(page, page_index: int, spec: CellChartSpec, image, known: dict[str, str]) -> list[Swatch]:
    """Every labelled chip of one pdfplumber page. `image` is the page's render at RENDER_DPI, which
    shows the crop box, while the page's own coordinates count from the media box."""
    left, top = page.cropbox[0] - page.mediabox[0], page.cropbox[1] - page.mediabox[1]
    words = page.extract_words()
    found: dict[str, Swatch] = {}
    for chip in find_chips(page, spec):
        printed = read_label(_label(words, chip), spec.bare_prefix.get(page_index, ""))
        if printed is None:
            continue
        dx = (chip["x1"] - chip["x0"]) * spec.inset
        dy = (chip["bottom"] - chip["top"]) * spec.inset
        box = (round((chip["x0"] + dx - left) * _SCALE), round((chip["top"] + dy - top) * _SCALE),
               round((chip["x1"] - dx - left) * _SCALE), round((chip["bottom"] - dy - top) * _SCALE))
        if box[0] < 0 or box[1] < 0 or box[2] > image.width or box[3] > image.height:
            continue
        rgb, flat = chip_colour(list(image.crop(box).get_flattened_data()), spec.badge)
        code = known.get(canonical_code(printed), printed)
        # The colour a paint lists in its own range comes first; a set repeats it further down.
        found.setdefault(code, Swatch(
            code=code, page=page_index, hex=_rgb_hex(rgb), rgb=rgb,
            confidence="high" if flat else "medium",
            label_x0=chip["x0"], label_top=chip["top"], crop_box_px=box))
    return list(found.values())


def extract_cells(pdf, spec: CellChartSpec, known: dict[str, str]) -> tuple[list[Swatch], dict[int, object]]:
    """The chart's swatches, the first page listed winning, and the rendered pages by index."""
    swatches: dict[str, Swatch] = {}
    renders: dict[int, object] = {}
    for page_index in spec.pages:
        page = pdf.pages[page_index]
        image = page.to_image(resolution=RENDER_DPI).original.convert("RGB")
        renders[page_index] = image
        for swatch in sample_cells(page, page_index, spec, image, known):
            swatches.setdefault(swatch.code, swatch)
    return list(swatches.values()), renders
