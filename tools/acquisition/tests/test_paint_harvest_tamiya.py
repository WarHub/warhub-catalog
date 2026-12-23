"""Unit tests for the Tamiya bridge in scripts/gen_paint_harvest.py: what a title says, and which
barcode of a jar is its present one."""
import importlib.util
import sys
from pathlib import Path

import pytest

SCRIPT = Path(__file__).resolve().parents[3] / "tools/acquisition/scripts/gen_paint_harvest.py"


def _load():
    if not SCRIPT.exists():
        pytest.skip("gen_paint_harvest.py not present (package tested outside the monorepo)")
    spec = importlib.util.spec_from_file_location("gen_paint_harvest", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


harvest = _load()


@pytest.mark.parametrize(
    ("title", "expected"),
    [
        ("ACRYLIC MINI XF-1 FLAT BLACK", ("XF", "XF-1", "Flat black", None)),
        ("ACRYLIC PAINT MINI XF-91 IJN GRAY (YOKOSUKA ARSENAL)", ("XF", "XF-91", "IJN gray (Yokosuka Arsenal)", None)),
        ("ACRYLIC PAINT XF-14 J. A. GRREY", ("XF", "XF-14", "J.A. grey", None)),
        ("TS-67 IJN GRAY(SASEBO ARSENAL)", ("TS", "TS-67", "IJN gray (Sasebo Arsenal)", None)),
        ("LP-24 SEMI GLOSS CLEAR", ("LP", "LP-24", "Semi-gloss clear", None)),
        ("X-20 ENAMEL THINNER (40ml)", ("X", "X-20", "Enamel thinner", 40)),
        ("DECORATION COLOR D-8 BLUE HAWAII", ("D", "D-8", "Blue Hawaii", None)),
    ],
)
def test_a_title_is_a_code_and_a_name(title: str, expected: tuple) -> None:
    assert harvest.tamiya_title(title) == expected


@pytest.mark.parametrize("title", ["MARK FIT", "TAMIYA WEATHERING MASTER A SET (SAND/LIGHT SAND/MUD)", "PIPETTE SET (SHORT & LONG/3PCS. EACH)"])
def test_a_tool_has_no_code(title: str) -> None:
    assert harvest.tamiya_title(title) is None


@pytest.mark.parametrize(
    ("barcode", "good"),
    [("4950344069507", True), ("49376319", True), ("49376318", False), ("4950344069508", False), ("715657950344", False), ("", False), (None, False)],
)
def test_a_barcode_is_checked_at_the_length_it_is_printed(barcode: str | None, good: bool) -> None:
    assert harvest.barcode_ok(barcode) is good


def test_the_present_barcode_comes_first(monkeypatch: pytest.MonkeyPatch) -> None:
    rows = [
        {"sku": "TAM81311", "name": "Tamiya 81311 XF-11 J.N. Green 23ml", "ean": "49376319"},
        {"sku": "TAM81311", "name": "MINI ACRYLIC", "ean": "4950344069507"},
        # The colour code stands where the article should; the title has the number.
        {"sku": "PS-1", "name": "Tamiya 86001 PS-1 White 100ml", "ean": "4950344860012"},
        # Another maker's barcode, and one with a wrong digit.
        {"sku": "TAM81701", "name": "x", "ean": "4973028635584"},
        {"sku": "TAM81701", "name": "x", "ean": "4950344069508"},
        {"sku": "TAM-85065", "name": "Lak v spreji Tamiya - TS-65", "ean": "4950344073429"},
        # The barcode of TS-66 on TS-67, by the shop that is read second.
        {"sku": "TAM85067", "name": "TS-67", "ean": "4950344073443", "store": "centralhobbies"},
        {"sku": "TAM85066", "name": "TS-66", "ean": "4950344073443", "store": "aztoyhobby"},
    ]
    monkeypatch.setattr(harvest, "read_store_barcodes", lambda slug: rows)
    assert harvest.tamiya_barcodes() == {
        "81311": ["4950344069507", "49376319"],
        "85065": ["4950344073429"],
        "85066": ["4950344073443"],
        "86001": ["4950344860012"],
    }
