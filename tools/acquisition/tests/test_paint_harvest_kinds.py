# tools/acquisition/tests/test_paint_harvest_kinds.py
"""`stated_kind` in scripts/gen_paint_harvest.py: what a maker says kind of paint it sells.

Each maker files its metallics its own way, and only Reaper's silence means "not one". The rows
are trimmed from the committed evidence of 2026-12-23.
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
    spec = importlib.util.spec_from_file_location("gen_paint_harvest_kinds", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


harvest = _load()


@pytest.mark.parametrize(("source", "row", "expected"), [
    # Reaper tags the colours of every paint it files, so an untagged metallic is not one.
    ("mfr-reaper", {"name": "Ruby Red", "hints": {"colorTags": ["Red", "Metallic"]}}, {"metallic": True}),
    ("mfr-reaper", {"name": "Tarnished Copper", "hints": {"colorTags": ["Brown"]}}, {"metallic": False}),
    ("mfr-reaper", {"name": "New Paint", "hints": {}}, {}),
    ("mfr-turbodork", {"name": "Redrum", "hints": {"productType": "Metallic"}}, {"type": "Metallic", "metallic": True}),
    ("mfr-turbodork", {"name": "Pucker", "hints": {"productType": "TurboShift"}}, {"type": "Colorshift", "metallic": True}),
    ("mfr-turbodork", {"name": "Trade pack", "hints": {"productType": "Retail"}}, {}),
    ("mfr-armypainter", {"name": "Warpaints Fanatic Metallic: Gemstone Red"}, {"metallic": True}),
    # It leaves some of its metallics unmarked, so saying nothing is no statement.
    ("mfr-armypainter", {"name": "Speedpaint: Golden Armour", "hints": {"tags": ["speedpaint"]}}, {}),
    ("mfr-monument", {"name": "007-Silver", "hints": {"tags": ["Metallics"]}}, {"metallic": True}),
    ("mfr-vallejo", {"name": "Metallic Gold", "hints": {"tags": ["metallic"]}}, {}),
])
def test_what_each_maker_states(source: str, row: dict, expected: dict) -> None:
    assert harvest.stated_kind(row, source) == expected


def test_a_p3_pot_takes_its_kind_from_its_trade_case(monkeypatch, tmp_path: Path) -> None:
    """The store tags the case of six and leaves the single pot untagged."""
    for name, folder in (("EVIDENCE_DIR", "evidence"), ("BRANDS_DIR", "brands"), ("OUT_DIR", "out")):
        (tmp_path / folder).mkdir()
        monkeypatch.setattr(harvest, name, tmp_path / folder)

    def row(name: str, sku: str, tags: list[str]) -> dict:
        return {"name": f"P3 Paints: {name}", "sku": sku, "url": f"https://warmachine.gg/products/{sku}",
                "hints": {"category": "paint", "tags": tags}}

    rows = [row("Boiler Black", "SFP3-N201-S", []), row("Boiler Black (Pack of 6)", "SFP3-N201", ["p3-metallic"]),
            row("Cygnar Blue", "SFP3-N158-S", []), row("Cygnar Blue (Pack of 6)", "SFP3-N158", ["p3"])]
    (tmp_path / "evidence/mfr-warmachine").mkdir()
    (tmp_path / "evidence/mfr-warmachine/observations.jsonl").write_text("\n".join(map(json.dumps, rows)), encoding="utf-8")
    (tmp_path / "brands/p3.yaml").write_text("paints: []\n", encoding="utf-8")

    out = harvest.bridge_p3()
    assert {a["name"]: a.get("metallic") for a in out.additions} == {"Boiler Black": True, "Cygnar Blue": None}
    assert {k: e.get("metallic") for k, e in out.enrich.items()} == {"Boiler Black|P3 Paints": True, "Cygnar Blue|P3 Paints": None}
