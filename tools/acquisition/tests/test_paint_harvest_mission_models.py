"""Unit tests for the Mission Models bridge in scripts/gen_paint_harvest.py: what a page's title and number say."""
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
    """The bridge over an archive that holds one paint, MMP-001."""
    (tmp_path / "mission-models.yaml").write_text(
        "paints: [{name: White, productCode: MMP-001, details: {set: Mission Models}}]", encoding="utf-8"
    )

    def run(*rows: tuple[str, str], ean: str = "0855888007001"):
        monkeypatch.setattr(harvest, "BRANDS_DIR", tmp_path)
        monkeypatch.setattr(harvest, "previous_addition_codes", lambda slug: set())
        listed = [{"sku": sku, "name": name, "url": "https://x", "ean": ean, "hints": {}, "priceUsd": 5.0} for sku, name in rows]
        monkeypatch.setattr(harvest, "read_observations", lambda source: listed)
        return harvest.bridge_mission()

    return run


def test_a_paint_the_archive_has_gets_the_shops_facts_by_its_number(bridge) -> None:
    out = bridge(("MIOMMP-001", "Mission Models - MMP-001 White Base Coat"))
    assert out.additions == []
    assert out.enrich["White|Mission Models"]["ean"] == "0855888007001"


def test_a_new_paint_is_filed_by_the_letters_of_its_number(bridge) -> None:
    out = bridge(
        ("MIOMMRC-003", "Mission Models RC - MMRC-003 Red"),
        ("MIOMMA-004", "Mission Models - MMA-004 Flat Clear Coat"),
        ("MIOMMP-162", "Mission Models - MMP-162 Color Change Purple"),
    )
    assert [(a["name"], a["set"], a["volumeMl"], a.get("container"), a.get("type")) for a in out.additions] == [
        ("Red", "Mission Models RC", 60, "bottle", None),
        ("Flat Clear Coat", "Mission Models Additives", 30, None, None),
        ("Color Change Purple", "Mission Models", 30, None, "Colorshift"),
    ]


def test_a_thinner_sold_in_two_sizes_is_two_paints(bridge) -> None:
    title = "Mission Models - {} Thinner / Airbrush Cleaner {}oz"
    out = bridge(("MIOMMA-002", title.format("MMA-002", 2)), ("MIOMMA-003", title.format("MMA-003", 4)))
    assert [(a["name"], a["volumeMl"]) for a in out.additions] == [
        ("Thinner / Airbrush Cleaner 2 oz", 60),
        ("Thinner / Airbrush Cleaner 4 oz", 120),
    ]


def test_a_barcode_printed_on_two_pages_is_kept_on_one(bridge) -> None:
    out = bridge(
        ("MIOMMRC-018", "Mission Models RC - MMRC-018 Pearl White"),
        ("MIOMMRC-037", "Mission Models RC - MMRC-037 Color Change Blue"),
        ean="0855888007241",
    )
    assert {a["productCode"]: a.get("ean") for a in out.additions} == {"MMRC-018": "0855888007241", "MMRC-037": None}


def test_a_page_that_is_no_paint_is_refused(bridge) -> None:
    out = bridge(("MIOColor Chart", "Mission Models - Color Chart"), ("TAM87034", "Tamiya 10mm Masking Tape 87034"))
    assert out.additions == [] and len(out.candidates) == 2
