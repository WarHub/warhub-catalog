"""Unit tests for the Two Thin Coats bridge in scripts/gen_paint_harvest.py, a brand that is nothing but
its maker's guide and one chart."""
import importlib.util
import sys
from pathlib import Path

import pytest

SCRIPT = Path(__file__).resolve().parents[3] / "tools/acquisition/scripts/gen_paint_harvest.py"


@pytest.fixture
def harvest(monkeypatch: pytest.MonkeyPatch):
    if not SCRIPT.exists():
        pytest.skip("gen_paint_harvest.py not present (package tested outside the monorepo)")
    spec = importlib.util.spec_from_file_location("gen_paint_harvest", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    monkeypatch.setitem(sys.modules, spec.name, module)
    spec.loader.exec_module(module)
    guide = [
        ("10044", "Dragon\u2019s Gold", "5060951920432", "Metallic"),
        ("10053", "Vambrace brown", "5060951920433", "Highlight"),
        ("10057", "Flesh Wash", "5060951920562", "Wash"),
        ("36001", "Blood Red Sky", "", "Shadow"),
    ]
    monkeypatch.setattr(module, "paint_rows", lambda source, out: [
        {"sku": sku, "name": name, "ean": ean, "url": "https://example/guide", "hints": {"line": line}}
        for sku, name, ean, line in guide])
    monkeypatch.setattr(module, "read_maker_list", lambda slug: {
        "lists": [{"page": "https://example/chart"}],
        "ranges": [{"set": "Dark Arts", "paints": [{"name": "Blood Red Sky"}, {"name": "Black Ink", "type": "Ink"}]}]})
    return module


def test_every_bottle_of_the_guide_is_a_paint(harvest) -> None:
    gold, vambrace, wash, *_ = harvest.bridge_twothincoats().additions
    assert (gold["name"], gold["set"], gold["productCode"], gold["metallic"]) == ("Dragon's Gold", "Acrylic", "10044", True)
    assert vambrace["name"] == "Vambrace Brown" and vambrace["metallic"] is False
    assert wash["type"] == "Wash"


def test_a_barcode_that_fails_its_check_digit_is_left_out(harvest) -> None:
    gold, vambrace, *_ = harvest.bridge_twothincoats().additions
    assert gold["ean"] == "5060951920432" and "ean" not in vambrace


def test_the_chart_adds_only_what_the_guide_does_not_list(harvest) -> None:
    from_chart = [a for a in harvest.bridge_twothincoats().additions if a["source"] == "two-thin-coats-chart"]
    assert [(a["name"], a["set"], a["type"], a["sourceUrl"]) for a in from_chart] == [
        ("Black Ink", "Dark Arts", "Ink", "https://example/chart")]
