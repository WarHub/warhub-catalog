"""Unit tests for the MR. Paint bridge in scripts/gen_paint_harvest.py: what a title of the shop says."""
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


@pytest.mark.parametrize("title, name", [
    ("RUSSIA TURQUOISE COCKPIT", "Russia Turquoise Cockpit"),
    ("Red Engine covers for aircraft", "Red Engine Covers for Aircraft"),
    ("DARK SEA GREY BS 638", "Dark Sea Grey BS 638"),
    ("SEA Camouflage FS34079", "SEA Camouflage FS34079"),
    ("SEA Blue FS15042", "Sea Blue FS15042"),
    ("U.S.NAVY MODERN FS35237", "U.S. Navy Modern FS35237"),
    ("P.R.U. BLUE", "P.R.U. Blue"),
    ("BROWN L-29 DELFÍN", "Brown L-29 Delfín"),
    ("COCPIT LIGHT BLUE MiG 29 SMT", "Cockpit Light Blue MiG 29 SMT"),
    ("RICHTHOFENS RED", "Richthofen's Red"),
    ("TERRA DOMBRA", "Terra d'Ombra"),
    ("LIGHT GREEN - BLUE SU-34", "Light Green-Blue Su-34"),
    ("Grabber Blue - FORD Mustang", "Grabber Blue - Ford Mustang"),
    ("BLAUGRÜN. RLM 76", "Blaugrün RLM 76"),
    ("4BO Russian Green", "4BO Russian Green"),
    ("FORD GT GULF Blue {Heritage Edition}", "Ford GT Gulf Blue (Heritage Edition)"),
    ("Dark Gray Radio antenna SU-27....", "Dark Gray Radio Antenna Su-27"),
])
def test_a_title_in_capitals_becomes_a_name(title: str, name: str) -> None:
    assert harvest.mrp_name(title) == name


@pytest.fixture
def bridge(monkeypatch: pytest.MonkeyPatch, tmp_path: Path):
    """The bridge over an empty archive."""

    def run(*rows: tuple[str, str | None, list[str]]):
        monkeypatch.setattr(harvest, "BRANDS_DIR", tmp_path)
        listed = [
            {"sku": sku, "name": name, "url": "https://x", "imageUrl": "https://x/a.jpg", "hints": {"lines": lines}, "priceEur": 5.54}
            for name, sku, lines in rows
        ]
        monkeypatch.setattr(harvest, "read_observations", lambda source: listed)
        return harvest.bridge_mr_paint()

    return run


def test_the_letters_of_the_number_tell_the_range(bridge) -> None:
    out = bridge(
        ("MRP-77 NATO BLACK RAL 9021-F9", "MRP-77", []),
        ("MRP-A001 BLACK", "MRP-A001", []),
        ("MRP-C013 PORSCHE GULF BLUE", "MRP-C013", []),
        ("MRP-LPB FINE SURFACE PRIMER-BLACK", "MRP-LPB", []),
        ("MRP-APB / Aqua Primer BLACK", "MRP-APB", []),
        ("MRP-266 RED clear", "MRP-266", ["Clear", "Paints"]),
        ("MRP-180 EXHAUST SOOT", "MRP-180", ["Clear", "Paints"]),
        ("MRP-048 Super Clear Gloss", "MRP-048", ["Clear", "Paints"]),
    )
    assert [(a["productCode"], a["name"], a["set"]) for a in out.additions] == [
        ("MRP-077", "NATO Black RAL 9021-F9", "Lacquer"),
        ("MRP-A001", "Black", "Aqua Colors"),
        ("MRP-C013", "Porsche Gulf Blue", "Cars"),
        ("MRP-LPB", "Fine Surface Primer Black", "Fine Surface Primer"),
        ("MRP-APB", "Aqua Primer Black", "Aqua Primer"),
        ("MRP-266", "Red Clear", "Clear"),
        ("MRP-180", "Exhaust Soot", "Clear"),
        ("MRP-048", "Super Clear Gloss", "Lacquer"),
    ]


def test_a_metal_is_told_by_its_shelf_and_a_chameleon_by_its_name(bridge) -> None:
    out = bridge(("MRP-030 Steel", "MRP-030", ["Metallic", "Paints"]), ("MRP-C029 Chameleon Purple-Green", "MRP-C029", []))
    assert [(a.get("metallic"), a.get("type")) for a in out.additions] == [(True, None), (True, "Colorshift")]


def test_a_thinner_has_the_name_and_size_of_its_label(bridge) -> None:
    (thinner,) = bridge(("MRP- Aqua THINNER 125ml", "MRP-AT", [])).additions
    assert (thinner["name"], thinner["volumeMl"], thinner["set"]) == ("Aqua Thinner & Cleaner", 125, "Auxiliaries")


def test_what_is_no_paint_is_refused(bridge) -> None:
    out = bridge(("Something else", None, []))
    assert out.additions == [] and len(out.candidates) == 1
