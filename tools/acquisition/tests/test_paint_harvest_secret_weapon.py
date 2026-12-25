"""Unit tests for the Secret Weapon bridge in scripts/gen_paint_harvest.py: the paints of a shop that has closed,
and of the one that sells what was left."""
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


@pytest.fixture
def bridge(monkeypatch: pytest.MonkeyPatch, tmp_path: Path):
    def run(*rows: tuple[str | None, str, list[str]], sold: list[dict] | None = None):
        monkeypatch.setattr(harvest, "BRANDS_DIR", tmp_path)
        listed = [{"key": f"arc-secret-weapon:{name}", "sku": sku, "name": name, "url": "https://x/p", "ean": None,
                   "hints": {"shelves": shelves, "archiveTimestamp": "20210725210814"}, "priceUsd": 4.99}
                  for sku, name, shelves in rows]
        monkeypatch.setattr(harvest, "read_observations", lambda source: listed if source.startswith("arc-") else sold or [])
        return harvest.bridge_secret_weapon()

    return run


def test_the_number_and_the_shelf_say_the_range(bridge) -> None:
    out = bridge(
        ("A001", "Acrylics: Rust Shadow", ["Secret Weapon Paints", "Weathering Acrylics", "Individual Paints"]),
        ("A060", "Acrylics: Neo White", ["Secret Weapon Paints", "Mech Acrylics", "Individual Paints"]),
        ("W001", "Acrylic Wash - Soft Body Black", ["Secret Weapon Washes"]),
        ("wp1013", "Weathering Pigment - Rust Red", ["Weathering Pigments", "Individual Pigments"]),
    )
    assert [(a["name"], a["set"], a["productCode"]) for a in out.additions] == [
        ("Rust Shadow", "Weathering Acrylics", "A001"), ("Neo White", "Mech Acrylics", "A060"),
        ("Soft Body Black", "Washes", "W001"), ("Rust Red", "Weathering Pigments", "WP1013"),
    ]


def test_a_finish_after_the_name_is_no_part_of_it(bridge) -> None:
    acrylics = ["Secret Weapon Paints", "Weathering Acrylics"]
    iron, oil = bridge(("A014", "Acrylic: Dark Iron (metallic)", acrylics), ("A016", "Acrylic: Fresh Oil (gloss)", acrylics)).additions
    assert (iron["name"], iron["metallic"], "finish" in iron) == ("Dark Iron", True, False)
    assert (oil["name"], oil["finish"], "metallic" in oil) == ("Fresh Oil", "Gloss", False)


def test_a_paint_nobody_sells_is_discontinued_and_links_the_archived_page(bridge) -> None:
    (paint,) = bridge(("W001", "Acrylic Wash - Soft Body Black", ["Secret Weapon Washes"])).additions
    assert paint["status"] == "discontinued"
    assert paint["sourceUrl"] == "https://web.archive.org/web/20210725210814/https://x/p"
    assert "priceUsd" not in paint


def test_a_paint_the_new_owner_sells_is_current_and_takes_its_facts_from_there(bridge) -> None:
    pigments = ["Weathering Pigments", "Individual Pigments"]
    now = {"key": "mfr-elriks:weathering-pigment-red-brick", "sku": "P1010", "name": "Weathering Pigment - Red Brick",
           "url": "https://y/red-brick", "priceUsd": 5.0, "hints": {}}
    brick, blue = sorted(bridge(
        ("WP1010", "Weathering Pigment - Brick Red", pigments), ("WP1015", "Weathering Pigment - Faded Blue", pigments),
        sold=[now, {**now, "sku": "P1099"}, {**now, "sku": "BE1001"}],
    ).additions, key=lambda a: a["productCode"])
    assert (brick["name"], brick["productCode"], brick["priceUsd"]) == ("Red Brick", "WP1010", 5.0)
    assert (brick["sourceUrl"], brick["source"]) == ("https://y/red-brick", "mfr-elriks")
    assert ("status" in brick, blue["status"]) == (False, "discontinued")


def test_a_paint_the_new_owner_dropped_is_suspected_discontinued(bridge) -> None:
    out = bridge(
        ("W001", "Acrylic Wash - Soft Body Black", ["Secret Weapon Washes"]),
        sold=[{"key": "mfr-elriks:w", "sku": "W001", "name": "Washes - Soft Body Black", "url": "https://y/w", "missStreak": 1, "hints": {}}],
    )
    (paint,) = out.to_yaml()["additions"]
    assert paint["status"] == "suspected-discontinued"


def test_a_number_the_old_shop_did_not_have_is_reported(bridge) -> None:
    out = bridge(sold=[{"key": "mfr-elriks:x", "sku": "P1099", "name": "Weathering Pigment - New", "url": "https://y/n", "hints": {}}])
    assert out.additions == []
    assert [c["name"] for c in out.candidates] == ["Weathering Pigment - New"]


def test_a_set_of_paints_and_a_base_are_no_paint(bridge) -> None:
    out = bridge(
        ("A007-A008-A009", "Acrylic Set - Wheels & Tires", ["Secret Weapon Paints", "Weathering Acrylics", "Paint Sets"]),
        ("WP4001", "Weathering Pigment Set - Rust", ["Weathering Pigments", "Pigment Sets"]),
        ("BTW2501", "Beveled Bases: Trench Works 25mm", ["Resin Bases"]),
        (None, "Acrylic Washes - Complete Set", ["Secret Weapon Washes"]),
    )
    assert out.additions == []


def test_a_number_on_no_known_shelf_is_reported(bridge) -> None:
    out = bridge(("A099", "Acrylics: Something", ["Secret Weapon Paints"]))
    assert out.additions == []
    assert [c["name"] for c in out.candidates] == ["Acrylics: Something"]
