# tools/acquisition/tests/test_paint_harvest_ranges.py
"""Which range a maker's shop row belongs to, what its paint is called and how much is in it.

These are the rules of scripts/gen_paint_harvest.py that let a row become a new paint. A wrong name
or range is a wrong identity, and an identity is a published contract.
"""
import importlib.util
import json
import sys
from pathlib import Path

import pytest

REPO_ROOT = Path(__file__).resolve().parents[3]
SCRIPT = REPO_ROOT / "tools/acquisition/scripts/gen_paint_harvest.py"


def _load():
    if not SCRIPT.exists():
        pytest.skip("gen_paint_harvest.py not present (package tested outside the monorepo)")
    spec = importlib.util.spec_from_file_location("gen_paint_harvest_ranges", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


harvest = _load()


@pytest.fixture
def evidence(monkeypatch, tmp_path: Path):
    """Synthetic evidence over an empty catalog and an empty prior harvest; the real descriptors."""
    for name in ("EVIDENCE_DIR", "BRANDS_DIR", "STORES_DIR", "LISTS_DIR", "OUT_DIR"):
        directory = tmp_path / name.lower()
        directory.mkdir()
        monkeypatch.setattr(harvest, name, directory)

    def write(source_id: str, *rows: dict) -> None:
        directory = harvest.EVIDENCE_DIR / source_id
        directory.mkdir()
        lines = [json.dumps({"url": f"u{n}", **row}) for n, row in enumerate(rows)]
        (directory / "observations.jsonl").write_text("\n".join(lines), encoding="utf-8")

    return write


def _added(out) -> list[tuple]:
    return [(a["productCode"], a["name"], a["set"], a.get("volumeMl"), a.get("container")) for a in out.additions]


# --- sizes ------------------------------------------------------------------------------------


@pytest.mark.parametrize("row, ml", [
    ({"name": "Dipping ink 60 ml - PAPYRUS DIP", "hints": {"ml": 60}}, 60),
    ({"name": "Airbrush Medium, 100 ml"}, 100),
    ({"name": "PURPLE \u2013 STANDARD", "hints": {"description": "<p>It comes in 18ml bottles.</p>"}}, 18),
    # The title goes before the text, which may describe the paint's other bottle.
    ({"name": "MEDIUM (60ml)", "hints": {"description": "also sold in 18 ml"}}, 60),
    ({"name": "Red", "hints": {"description": "Comes in 18 ml. The set holds 3 x 60 ml."}}, None),
    ({"name": "Red", "hints": {"ml": True}}, None),
    ({"name": "Red 0 ml"}, None),
    ({"name": "Red"}, None),
])
def test_a_size_is_read_only_where_the_maker_gives_one(row: dict, ml: int | None) -> None:
    assert harvest.stated_size(row) == ({"volumeMl": ml} if ml else {})


def test_a_large_size_comes_in_a_bottle_and_a_can_stays_a_can() -> None:
    assert harvest.stated_contents({"name": "Medium 60ml"}) == {"volumeMl": 60, "container": "bottle"}
    assert harvest.stated_contents({"name": "Medium 18ml"}) == {"volumeMl": 18}
    assert harvest.stated_contents({"name": "Primer 400ml"}, "spray") == {"volumeMl": 400, "container": "spray"}
    assert harvest.stated_contents({"name": "Cyan"}, "tube", volume=20) == {"volumeMl": 20, "container": "tube"}


# --- AK Interactive ---------------------------------------------------------------------------


@pytest.mark.parametrize("sku, title, shelf, expected", [
    ("AKABT001", "Titanium White/Snow white", "b2b-oils-single", ("Abteilung 502 Oils", "Titanium White/Snow White")),
    ("ABTP037", "GULF WAR SAND PIGMENT", "abteilung502", ("Abteilung 502 Pigments", "Gulf War Sand")),
    ("AKAD013", "BASIC FLESH \u2013 ARTISTIC DENSE ACRYLIC COLOR", "acrylic-dense-paint",
     ("Artistic Dense Acrylic", "Basic Flesh")),
    ("AKAD051", "MEDIUM for ARTISTIC DENSE ACRYLIC COLOR", "acrylic-dense-paint",
     ("Artistic Dense Acrylic", "Medium For Artistic Dense Acrylic Color")),
    ("AKG04", "EARTH (DRY) \u2013 AK GOUACHE", "ak-gouaches", ("AK Gouache", "Earth (Dry)")),
    ("AK1516", "DUAL EXO 8B \u2013 CHAR\u00b4S PINK 60ml", "b2b-dual-exo-single", ("Dual Exo", "Char's Pink")),
    ("AK1536", "DUAL EXO 18B \u2013 NCC GREY 60ml", "b2b-dual-exo-single", ("Dual Exo", "NCC Grey")),
    ("AK1580", "DUAL EXO SCENERY \u2013 1A \u2013 MUD BROWN 60ml", "b2b-dual-exo-single",
     ("Dual Exo Scenery", "Mud Brown")),
    ("AK1052", "GOLDEN ARMOR SPRAY", "b2b-sprays", ("Spray", "Golden Armor")),
    ("AK17080", "MEDIUM FOR QUICK GEN PAINTS (18ml)", "acrylics-basic-auxiliary",
     ("Quick Gen", "Medium For Quick Gen Paints (18ml)")),
])
def test_ak_ranges_with_a_shape_of_their_own(sku: str, title: str, shelf: str, expected: tuple[str, str]) -> None:
    family, name = harvest.ak_family(sku, title, {shelf})
    assert (family.set, name) == expected


@pytest.mark.parametrize("sku, title, shelf", [
    ("AKABT114", "BRUSH CLEANING GEL", "brush-care"),  # among the oils by code only
    ("AK1550", "DUAL EXO SET 1 \u2013 1A & 1B", "b2b-dual-exo-single"),  # a box names no single bottle
    ("AK11001", "WHITE \u2013 INTENSE", "3rd-acrylics"),  # handled by its suffix
])
def test_what_only_shares_a_code_block_is_no_paint_of_the_range(sku: str, title: str, shelf: str) -> None:
    assert harvest.ak_family(sku, title, {shelf}) is None


def test_ak_rows_become_paints_with_their_size(evidence) -> None:
    evidence("mfr-ak-interactive",
             {"name": "Titanium White/Snow white", "sku": "AKABT001", "hints": {"categorySlugs": ["b2b-oils-single"]}},
             {"name": "FROST EFFECT \u2013 EFECTO ESCARCHA", "sku": "AK11263",
              "hints": {"categorySlugs": ["3rd-acrylics"], "description": "in 18ml bottles"}},
             {"name": "SOME GUIDE", "sku": "AKBOOK1", "hints": {}})
    out = harvest.bridge_ak()
    assert _added(out) == [
        ("AKABT001", "Titanium White/Snow White", "Abteilung 502 Oils", 20, "tube"),
        ("AK11263", "Frost Effect", "Standard (3rd Gen)", 18, None),
    ]
    assert [c["sku"] for c in out.candidates] == ["AKBOOK1"]
    assert out.unreported() == []


# --- The Army Painter -------------------------------------------------------------------------


@pytest.mark.parametrize("title, expected", [
    ("Warpaints Fanatic: Moldy Wine", ("warpaints fanatic", "Moldy Wine")),
    ("Speedpaint, Brazen Copper", ("speedpaint", "Brazen Copper")),
    ("Airbrush Medium, 100 ml", (None, "Airbrush Medium, 100 ml")),
])
def test_army_painter_titles(title: str, expected: tuple) -> None:
    assert harvest.tap_split(title) == expected


def test_army_painter_singles_and_the_rest(evidence) -> None:
    evidence("mfr-armypainter",
             {"name": "Historical: Black Tone", "sku": "WP4038P", "ean": "5713799403802", "hints": {"grams": 90}},
             {"name": "GameMaster: Terrain Primer - Dungeon & Subterrain", "sku": "GM3001P", "hints": {}},
             {"name": "Historical: WWII British", "sku": "WP8084P", "hints": {}},
             {"name": "Speedpaint Marker: Red", "sku": "SM1001P", "hints": {}},
             {"name": "Everything", "sku": "BNDL12", "hints": {}})
    out = harvest.bridge_armypainter()
    assert [(a["productCode"], a["set"]) for a in out.additions] == [
        ("WP4038P", "Warpaints Historical"), ("GM3001P", "GameMaster")]
    assert {c["sku"] for c in out.candidates} == {"WP8084P", "SM1001P", "BNDL12"}
    assert out.unreported() == []


# --- Monument Hobbies and Turbo Dork ----------------------------------------------------------


def test_monument_ranges(evidence) -> None:
    evidence("mfr-monument",
             {"name": "Pro Acryl PRIME 029 - Taupe", "sku": "MPAP-029", "hints": {"productType": "Primers", "sizes": ["120 ml"]}},
             {"name": "Pro Acryl Matte Varnish", "sku": "MPAM-002", "hints": {"productType": "Paint Mediums", "sizes": ["120 ml"]}},
             {"name": "PRO Acryl Spray - Matte Grey Primer", "sku": "MPAR-003", "hints": {"productType": "Spray Paints", "sizes": ["500 ml"]}},
             {"name": "PRO Acryl 1-Step 524 - Dark Golden Brown", "sku": "MPA-524", "hints": {"productType": "Paint Singles"}},
             {"name": "Expert Acrylics 013 - Payne's Grey", "sku": "MEA-013", "hints": {"productType": "Paint Singles", "sizes": ["30 ml"]}},
             {"name": "PRO Acryl Weathering Pigments 01 - Titanium White", "sku": "MWP-01", "hints": {"sizes": ["37 ml"]}})
    assert _added(harvest.bridge_monument()) == [
        ("MPAP-029", "PRIME Taupe", "Monument Pro Acrylic Primer", 120, "bottle"),
        ("MPAM-002", "Matte Varnish", "Pro Acryl Mediums", 120, "bottle"),
        ("MPAR-003", "Matte Grey Primer", "Pro Acryl Spray", 500, "spray"),
        ("MPA-524", "Dark Golden Brown", "Pro Acryl 1-Step", None, None),
        ("MEA-013", "Payne's Grey", "Pro Acryl Expert Acrylics", 30, "tube"),
        ("MWP-01", "Titanium White", "Pro Acryl Weathering Pigments", 37, "bottle"),
    ]


# --- what a shop stops listing ------------------------------------------------------------------


def test_a_paint_the_makers_shop_dropped_is_suspected_discontinued(evidence) -> None:
    """Reaper lists a whole line on one page, so the page alone says nothing about one paint."""
    line = {"url": "core-colors", "hints": {"category": "paint", "line": "Master Series Paints Core Colors"}}
    evidence("mfr-reaper", {**line, "name": "Rose Gold", "sku": "09337", "missStreak": 1},
             {**line, "name": "Black Indigo", "sku": "09328", "missStreak": 0})
    out = harvest.bridge_reaper().to_yaml()
    assert {a["productCode"]: a.get("status") for a in out["additions"]} == {"9337": "suspected-discontinued", "9328": None}


def test_a_renamed_page_is_no_second_paint(evidence) -> None:
    single = {"sku": "MPA-S12", "hints": {"productType": "Paint Singles"}}
    evidence("mfr-monument", {**single, "name": "Ninjon - Red Grey", "missStreak": 1}, {**single, "name": "Signature - Red Grey", "missStreak": 0})
    out = harvest.bridge_monument().to_yaml()
    assert [(a["name"], a["sourceUrl"], a.get("status")) for a in out["additions"]] == [("Red Grey", "u1", None)]
    assert [(c["url"], c["reason"]) for c in out["candidates"]] == [("u0", "old page of a product the shop lists at another address")]


def test_a_sku_cut_from_its_barcode_is_read_as_the_code_it_stands_for(evidence) -> None:
    evidence("mfr-turbodork", {"name": "Draconic Tonic", "sku": "5085781246_1", "ean": "850085781246",
                               "hints": {"productType": "TurboShift"}})
    assert [a["productCode"] for a in harvest.bridge_turbodork().additions] == ["TDK011246_1"]


def test_turbo_dork_cases_are_no_paints_and_its_medium_is_two(evidence) -> None:
    evidence("mfr-turbodork",
             {"name": "Turbo Dork Thinning Medium - 22ml", "sku": "TDK1", "hints": {}},
             {"name": "Turbo Dork Thinning Medium - 120ml", "sku": "TDK2", "hints": {}},
             {"name": "Redrum case of 6", "sku": "TDKR", "ean": "1", "hints": {"productType": "Retail"}},
             {"name": "December Bundle", "sku": "TDKB", "hints": {"productType": "Bundle"}})
    out = harvest.bridge_turbodork()
    assert _added(out) == [
        ("TDK1", "Thinning Medium 22 ml", "Turbo Dork", 22, None),
        ("TDK2", "Thinning Medium 120 ml", "Turbo Dork", 120, "bottle"),
    ]
    assert [c["sku"] for c in out.candidates] == ["TDKR", "TDKB"]
