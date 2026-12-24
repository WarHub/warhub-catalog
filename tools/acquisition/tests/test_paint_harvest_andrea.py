"""Unit tests for the Andrea Color bridge in scripts/gen_paint_harvest.py: what the maker's code says."""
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
    """The bridge over an empty archive."""

    def run(*rows: tuple[str, str]):
        monkeypatch.setattr(harvest, "BRANDS_DIR", tmp_path)
        listed = [
            {"sku": sku, "name": name, "url": "https://x", "imageUrl": f"https://x/{sku}.jpg", "hints": {"ml": 17}, "priceEur": 3.1}
            for sku, name in rows
        ]
        monkeypatch.setattr(harvest, "read_observations", lambda source: listed)
        return harvest.bridge_andrea()

    return run


def test_a_pot_and_the_primer_are_filed_by_the_letters_of_their_code(bridge) -> None:
    out = bridge(("XNAC-05", "English Khaki"), ("AMP-01", "Multipurpose Primer Andrea (White)"))
    assert [(a["name"], a["set"], a["productCode"], a["volumeMl"]) for a in out.additions] == [
        ("English Khaki", "Andrea Color", "XNAC-05", 17),
        ("Multipurpose Primer (White)", "Primer", "AMP-01", 17),
    ]


def test_the_five_metals_are_marked_whatever_their_name_says(bridge) -> None:
    out = bridge(("XNAC-53", "Cooper"), ("XNAC-52", "Burnt Sienna"))
    assert [a.get("metallic") for a in out.additions] == [True, None]


def test_a_picture_of_another_paint_is_left_out(bridge) -> None:
    out = bridge(("XNAC-56", "Silver"), ("XNAC-46", "Medium Brown"))
    assert [a.get("imageUrl") for a in out.additions] == [None, "https://x/XNAC-46.jpg"]


def test_a_code_that_is_no_paint_is_refused(bridge) -> None:
    out = bridge(("AAS-01", "Artificial Snow"))
    assert out.additions == [] and len(out.candidates) == 1
