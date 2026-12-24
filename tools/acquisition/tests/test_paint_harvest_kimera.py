"""Unit tests for the Kimera Kolors bridge in scripts/gen_paint_harvest.py: which range a pot is of."""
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
PURE, SIGNED, VELVET = "PURE pigments: ", "SIGNATURES: ", "VELVET Inks: "


@pytest.fixture
def bridge(monkeypatch: pytest.MonkeyPatch):
    """The bridge over an archive that holds one paint, the base set's Phtalo Green."""
    green = {"name": "Phtalo Green", "productCode": "PG7", "details": {"set": "Kimera Kolors Pure Pigments"}}
    boxes = [
        ("KM-PPS1", ["Phthalo Green \u2013 Series 1", "Violet \u2013 Series 3"]),
        ("KM-PPS3", ["PB16 \u2013 Turquoise Deep", "PB60 \u2013 Indigo"]),
        ("KM-SSDC1", ["Cartacci Red", "Kiwi Brown"]),
        ("KMV-S01", ["PY151 \u2013 Yellow", "PV23 \u2013 Violet"]),
        ("KMV-S06", ["Vanilla", "Melon"]),
    ]

    def run(*pots: str):
        catalog = harvest.Catalog("kimera-kolors", Path("no-such-directory"))
        catalog.paints.append(green)
        monkeypatch.setattr(harvest, "Catalog", lambda slug, brands: catalog)
        monkeypatch.setattr(harvest, "previous_additions", lambda slug: [])
        monkeypatch.setattr(harvest, "read_maker_list", lambda slug: {})
        rows = [{"sku": sku, "name": sku, "url": f"https://x/{sku}", "hints": {"contentNames": names}} for sku, names in boxes]
        rows += [{"name": pot, "url": f"https://x/{pot}", "hints": {"variant": pot.partition(": ")[2]}} for pot in pots]
        monkeypatch.setattr(harvest, "read_observations", lambda source: rows)
        return harvest.bridge_kimera()

    return run


def added(out) -> dict:
    return {(a["name"], a["set"]): a for a in out.additions}


def test_a_pot_the_archive_has_is_enriched_under_the_archives_spelling(bridge) -> None:
    out = bridge(PURE + "Phthalo Green")
    assert out.enrich["Phtalo Green|Kimera Kolors Pure Pigments"]["sourceUrl"] == f"https://x/{PURE}Phthalo Green"


def test_one_name_in_two_ranges_is_told_apart_by_the_product_it_is_a_variant_of(bridge) -> None:
    paints = added(bridge(PURE + "Violet", VELVET + "Violet"))
    pure, ink = paints["Violet", "Kimera Kolors Pure Pigments"], paints["Violet", "Velvet Inks"]
    assert (pure["sourceUrl"], pure.get("type")) == (f"https://x/{PURE}Violet", None)
    assert (ink["sourceUrl"], ink["type"], ink["volumeMl"]) == (f"https://x/{VELVET}Violet", "Ink", 15)


def test_the_artist_is_part_of_a_name_only_where_the_box_prints_it(bridge) -> None:
    paints = added(bridge(SIGNED + "Cartacci Red", SIGNED + "Cartacci Kiwi Brown"))
    assert {n for n, s in paints if "Cartacci" in s} == {"Cartacci Red", "Kiwi Brown"}


def test_the_second_expansion_set_prints_its_pigments_and_the_inks_do_not_give_codes(bridge) -> None:
    paints = added(bridge(PURE + "Indigo", VELVET + "Cold Yellow"))
    assert paints["Indigo", "Kimera Kolors Expansion Set 2"]["productCode"] == "PB60"
    assert "productCode" not in paints["Cold Yellow", "Velvet Inks"]


def test_a_paint_with_no_pot_of_its_own_is_sold_in_its_box_only(bridge) -> None:
    out = bridge(PURE + "Indigo", PURE + "Mauve")
    vanilla = added(out)["Vanilla", "Velvet Light Blender"]
    assert (vanilla["soldSeparately"], vanilla["sourceUrl"]) == (False, "https://x/KMV-S06")
    assert "soldSeparately" not in added(out)["Indigo", "Kimera Kolors Expansion Set 2"]
    assert [c["name"] for c in out.candidates if not c["name"].startswith("KM")] == [PURE + "Mauve"]
