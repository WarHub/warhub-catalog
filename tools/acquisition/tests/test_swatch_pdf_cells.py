"""Colours from a PDF list drawn as a table of cells: the chip first, then the label beside it."""
from types import SimpleNamespace

import pytest

Image = pytest.importorskip("PIL.Image")

from warhub_acquisition.swatch.pdf_cells import (  # noqa: E402
    CellChartSpec,
    canonical_code,
    chip_colour,
    read_label,
    sample_cells,
)
from warhub_acquisition.swatch.pdf_chart import _SCALE  # noqa: E402

RED, GREEN, BADGE = (200, 30, 40), (0, 120, 60), (238, 29, 35)
SPEC = CellChartSpec("list", "file://list", (0,), (28, 46), (18, 30), {5: "H"}, badge=BADGE)


@pytest.mark.parametrize(
    ("label", "prefix", "code"),
    [
        ("UG 02 SG", "", "UG02"),
        ("LAC 1 0 1 S G", "", "LAC101"),  # set so wide that every glyph is a word
        ("NF 0 1 M", "", "NF01"),
        ("NGA 01 3/4M", "", "NGA01"),  # three-quarter matt is a sheen, not more of the number
        ("12 M", "H", "H12"),  # a page that prints the numbers alone
        ("12", "", "12"),
        ("CL104（光沢）", "", "CL104"),
        ("NEW", "", None),
    ],
)
def test_the_label_starts_with_the_code(label: str, prefix: str, code: str | None) -> None:
    assert read_label(label, prefix) == code


def test_one_paint_has_one_canonical_code() -> None:
    assert canonical_code("C1") == canonical_code("1") == "1"
    assert canonical_code("UG02") == canonical_code("UG2") == "UG2"
    assert canonical_code("CL01") == "CL1" != canonical_code("1")  # another range, not Mr Color 1


def test_a_flat_chip_is_its_colour_even_under_a_badge() -> None:
    assert chip_colour([GREEN] * 60 + [BADGE] * 40, BADGE) == (GREEN, True)
    assert chip_colour([BADGE] * 100, BADGE) == (BADGE, True)  # a paint of the badge's own red


def test_a_gradient_is_measured_where_it_is_unlit_and_never_on_the_badge() -> None:
    gradient = [(100 + i, 60 + i, 80 + i) for i in range(150)]
    colour, flat = chip_colour(gradient + [(20, 0, 0)] * 30, badge=(20, 0, 0))
    assert not flat
    assert colour == (107, 67, 87)


def _page(chips: list[dict], words: list[dict], cropbox=(0, 0, 200, 100)):
    return SimpleNamespace(rects=chips, curves=[], images=[], mediabox=(0, 0, 400, 100),
                           cropbox=cropbox, extract_words=lambda: words)


def _chip(x0: float, top: float) -> dict:
    return {"x0": x0, "x1": x0 + 36, "top": top, "bottom": top + 24}


def _word(text: str, x0: float, top: float) -> dict:
    return {"text": text, "x0": x0, "x1": x0 + 8, "top": top}


def test_a_chip_takes_the_code_to_its_left_in_the_catalogs_spelling() -> None:
    """The render shows the crop box, and the page's coordinates count from the media box: on a
    spread's right-hand page they are half a sheet apart."""
    image = Image.new("RGB", (round(200 * _SCALE), round(100 * _SCALE)), "white")
    for x0, colour in ((30, RED), (100, GREEN)):
        image.paste(colour, tuple(round(v * _SCALE) for v in (x0, 20, x0 + 36, 44)))
    chips = [_chip(230, 20), _chip(230.4, 20.4), _chip(300, 20), _chip(300, 70),
             {"x0": 210, "x1": 390, "top": 0, "bottom": 90}]  # drawn twice; no label; a frame
    words = [_word("UG", 212, 20), _word("02", 212, 29), _word("SG", 212, 38),
             _word("MS", 232, 46), _word("99", 282, 20)]
    page = _page(chips, words, cropbox=(200, 0, 400, 100))

    found = sample_cells(page, 0, SPEC, image, {"UG2": "UG2"})

    assert [(s.code, s.rgb, s.confidence) for s in found] == [("UG2", RED, "high"), ("99", GREEN, "high")]
