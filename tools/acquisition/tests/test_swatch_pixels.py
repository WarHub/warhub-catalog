"""The swatch samplers read pixels with Pillow's `get_flattened_data` (12.1+), the replacement for
the deprecated `getdata`. These pin what it returns: every pixel, row by row, in each image mode
the samplers accept and in a pdfplumber page render.

The reference is `getpixel`, which is not deprecated, so the pin outlives `getdata`. While Pillow
still has `getdata`, the two are compared as well.
"""
import warnings
from pathlib import Path

import pytest

pytest.importorskip("PIL")

from PIL import Image  # noqa: E402

FIXTURE = Path(__file__).parent / "fixtures" / "swatch" / "chip-chart.pdf"
SIZE = (5, 4)  # not square, so a column-by-column read cannot pass
BANDS = {"RGB": 3, "RGBA": 4, "L": 1, "P": 1}


def assert_reads_every_pixel(image) -> None:
    width, height = image.size
    pixels = list(image.get_flattened_data())
    assert pixels == [image.getpixel((x, y)) for y in range(height) for x in range(width)]
    legacy = getattr(image, "getdata", None)  # removed in Pillow 14
    if legacy is not None:
        with warnings.catch_warnings():
            warnings.simplefilter("ignore", DeprecationWarning)
            assert pixels == list(legacy())


def fixture_image(mode: str):
    """Every byte differs, so no two pixels are alike. A `P` pixel is an index into a palette that
    reverses the channels' order, so reading indices and reading colours cannot be confused."""
    image = Image.frombytes(mode, SIZE, bytes(range(SIZE[0] * SIZE[1] * BANDS[mode])))
    if mode == "P":
        image.putpalette([channel for i in range(256) for channel in (i, 255 - i, i // 2)])
    return image


@pytest.mark.parametrize("mode", BANDS)
def test_every_mode_reads_as_stored_and_as_the_samplers_convert_it(mode: str) -> None:
    image = fixture_image(mode)
    rgb = image.convert("RGB")  # what every sampler reads
    for candidate in (image, rgb, rgb.crop((1, 1, 4, 3))):
        assert_reads_every_pixel(candidate)


def test_a_pdfplumber_render_is_rgb_and_reads_the_same() -> None:
    pdfplumber = pytest.importorskip("pdfplumber")
    with pdfplumber.open(FIXTURE) as pdf:
        render = pdf.pages[0].to_image(resolution=150).original
    assert render.mode == "RGB"
    # The fixture's chip and the paper around it.
    crop = render.crop((30, 90, 150, 180))
    assert {(204, 51, 51), (255, 255, 255)} <= set(crop.get_flattened_data())
    assert_reads_every_pixel(crop)
