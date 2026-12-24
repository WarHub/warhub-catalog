# tools/acquisition/tests/test_paint_volume_gsw.py
"""Green Stuff World's sizes and containers, re-derived from its own shop.

One brand-wide rule (17 ml, dropper) was once stamped on every record, cans of 400 ml included. The
harvest now brings each size with it, and this module joins each record's own barcode to the page that
sells it, whichever mechanism wrote the value.
"""
import json
import re
from pathlib import Path

import pytest
import yaml

REPO_ROOT = Path(__file__).resolve().parents[3]
OBSERVATIONS = REPO_ROOT / "data/evidence/products/mfr-greenstuffworld/observations.jsonl"
ARCHIVE = REPO_ROOT / "data/paints/brands/green-stuff-world.yaml"
OVERRIDES = REPO_ROOT / "data/paints/overrides.yaml"

SPRAY_SHELVES = {"colour-primers-spray", "colorshift-chameleon-spray", "chrome-spray-paint",
                 "hobby-paint-spray", "protective-varnish-spray"}


@pytest.fixture(scope="module")
def sold() -> list[tuple[dict, dict]]:
    """(record, the row that sells it), joined on the record's own barcode."""
    if not OBSERVATIONS.exists() or not ARCHIVE.exists():
        pytest.skip("green-stuff-world data not present")
    rows = [json.loads(line) for line in OBSERVATIONS.read_text(encoding="utf-8").splitlines() if line.strip()]
    by_ean = {str(o["ean"]): o for o in rows if o.get("ean")}
    paints = yaml.safe_load(ARCHIVE.read_text(encoding="utf-8"))["paints"]
    return [(p, by_ean[p["ean"]]) for p in paints if p.get("ean") in by_ean]


def test_every_record_publishes_the_size_its_page_states(sold) -> None:
    stated = [(p["name"], p["details"].get("volumeMl"), o["hints"]["ml"]) for p, o in sold if o["hints"].get("ml")]
    assert len(stated) >= 440  # 2026-12-23; the shop leaves the size out of about a third of its titles
    assert [row for row in stated if row[1] != row[2]] == []


def test_a_size_in_a_name_is_the_one_its_page_states(sold) -> None:
    disagree = []
    for p, o in sold:
        said = re.findall(r"(\d+)\s*ml\b", p["name"], flags=re.IGNORECASE)
        if said and o["hints"].get("ml") and int(said[-1]) != o["hints"]["ml"]:
            disagree.append((p["name"], o["hints"]["ml"]))
    assert disagree == []


def test_the_cans_and_only_the_cans_are_sprays(sold) -> None:
    wrong = [(p["name"], p["details"].get("container")) for p, o in sold
             if (p["details"].get("container") == "spray") != (o["hints"]["categorySlug"] in SPRAY_SHELVES)]
    assert wrong == []


def test_no_override_states_what_the_shop_states() -> None:
    """A hand-typed size or barcode has one asserter, and nothing would renew it."""
    section = yaml.safe_load(OVERRIDES.read_text(encoding="utf-8")).get("green-stuff-world") or {}
    assert {k: v for k, v in section.items() if v.keys() & {"volumeMl", "ean", "additionalEans"}} == {}
