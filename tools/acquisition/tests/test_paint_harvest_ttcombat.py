"""Unit tests for the TTCombat bridge in scripts/gen_paint_harvest.py: which range a number is in, and what a pot is called."""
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
    def run(*rows: tuple[str, str], product_type: str = "Paint"):
        monkeypatch.setattr(harvest, "BRANDS_DIR", tmp_path)
        listed = [{"key": f"mfr-ttcombat:{sku}", "sku": sku, "name": name, "url": "https://x", "ean": "5060000000000",
                   "hints": {"productType": product_type}, "priceGbp": 2.6} for sku, name in rows]
        monkeypatch.setattr(harvest, "read_observations", lambda source: listed)
        return harvest.bridge_ttcombat()

    return run


def test_the_number_says_the_range(bridge) -> None:
    out = bridge(
        ("TTP012", "Warm Green Wash"), ("TTP013", "Black"), ("TTP156", "Frosted Edge"), ("TTP157", "Tarnished Bronze"),
        ("TTP181", "Thinning Medium"), ("TTP188", "Spilled Blood"), ("TTPFX001", "Sphalerite Yellow"),
        ("TTAP-002", "Black V2 Spray Primer"), ("TTAP-005", "Matt Varnish Spray"),
    )
    assert [(a["name"], a["set"]) for a in out.additions] == [
        ("Warm Green Wash", "Washes"), ("Black", "Paints"), ("Frosted Edge", "Paints"), ("Tarnished Bronze", "Metallics"),
        ("Thinning Medium", "Auxiliaries"), ("Spilled Blood", "Effect Paints"), ("Sphalerite Yellow", "Candy Coats"),
        ("Black V2", "Spray Primers"), ("Matt Varnish", "Spray Primers"),
    ]


def test_only_the_candy_coats_have_a_sheen_of_their_own(bridge) -> None:
    out = bridge(("TTPFX001", "Sphalerite Yellow"), ("TTP013", "Black"))
    assert [a.get("finish") for a in out.additions] == ["Satin", None]


def test_a_misspelt_title_and_a_marked_one_give_the_pots_name(bridge) -> None:
    out = bridge(("TTP040", "Dark Elf Blood Red *"), ("TTP046", "Forbidden Fushia"), ("TTP095", "Lavendar"))
    assert [a["name"] for a in out.additions] == ["Dark Elf Blood Red", "Forbidden Fuchsia", "Lavender"]


def test_only_what_goes_in_an_airbrush_comes_in_the_large_bottle(bridge) -> None:
    out = bridge(("TTP181", "Thinning Medium"), ("TTP184", "Airbrush Thinner"))
    assert [a.get("volumeMl") for a in out.additions] == [None, 95]


def test_a_box_of_paints_and_the_rest_of_the_shop_are_no_paint(bridge) -> None:
    assert len(bridge(("TTPX001", "Core Paint Set")).candidates) == 1
    out = bridge(("TTSCW-001", "Some building"), product_type="MDF")
    assert out.additions == [] and out.candidates == []
