"""Unit tests for the Humbrol bridge in scripts/gen_paint_harvest.py: what a title says, and how one colour
number in several forms becomes several paints."""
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


@pytest.mark.parametrize(
    ("title", "expected"),
    [
        ("Acrylic Paint - 240 (RLM 02): Grau - Matt - (14ml)", ("240", "RLM 02 Grau", "Matt")),
        ("Acrylic Paint: 251 - RLM 81: Dunkelbraun - Matt - (14ml + 30% Extra Free Pot)", ("251", "RLM 81 Dunkelbraun", "Matt")),
        ("Enamel Varnish - 35: Gloss - 14ml", ("35", "Gloss Varnish", "Gloss")),
    ],
)
def test_a_title_is_a_number_a_name_and_a_finish(title: str, expected: tuple) -> None:
    assert harvest.humbrol_title(title) == expected


def test_a_title_without_a_number_is_none() -> None:
    assert harvest.humbrol_title("Enamel Wash - Rust - 28ml") is None


@pytest.fixture
def bridge(monkeypatch: pytest.MonkeyPatch):
    """The bridge over an archive that holds one dropper, Matt 33 Black."""
    black = {"name": "Black", "id": "humbrol/black", "productCode": "33", "details": {"set": "Humbrol Acrylics - Matt"}}

    def run(*rows: tuple[str, str]):
        catalog = harvest.Catalog("humbrol", Path("no-such-directory"))
        catalog.paints.append(black)
        monkeypatch.setattr(harvest, "Catalog", lambda slug, brands: catalog)
        monkeypatch.setattr(harvest, "previous_additions", lambda slug: [])
        monkeypatch.setattr(
            harvest, "paint_rows",
            lambda source, out: [{"sku": sku, "name": name, "url": f"https://x/{sku}", "key": sku, "sourceHints": {}} for sku, name in rows],
        )
        return harvest.bridge_humbrol()

    return run


def test_a_dropper_the_archive_has_is_enriched_and_its_pot_points_at_it(bridge) -> None:
    out = bridge(("AB0033EP", "Acrylic Paint - 33: Black - Matt - (14ml)"), ("DB0033", "Acrylic Paint - 33: Black - Matt - (14ml)"))
    assert [e["itemNumber"] for e in out.enrich.values()] == ["DB0033"]
    [pot] = out.additions
    assert (pot["set"], pot["status"], pot["supersededBy"]) == ("Humbrol Acrylics (Pot) - Matt", "discontinued", "humbrol/black")


def test_a_pot_points_at_a_dropper_that_is_new_too(bridge) -> None:
    out = bridge(("AB0230", "Acrylic Paint - 230: PRU Blue - Matt - (14ml)"), ("DB0230", "Acrylic Paint - 230: PRU Blue - Matt - (14ml)"))
    pot = next(a for a in out.additions if a["itemNumber"] == "AB0230")
    assert pot["supersededBy"] == "PRU Blue|Humbrol Acrylics - Matt"


def test_a_pot_with_more_in_it_is_the_same_pot(bridge) -> None:
    out = bridge(("AB0099", "Acrylic Paint - 99: Lemon - Matt - (14ml)"), ("AB0099EP", "Acrylic Paint - 99: Lemon - Matt - (14ml + 30% Extra Free Pot)"))
    [pot] = out.additions
    assert (pot["itemNumber"], pot["additionalItemNumbers"]) == ("AB0099", ["AB0099EP"])


def test_one_number_is_a_paint_of_its_own_in_each_form(bridge) -> None:
    out = bridge(
        ("AA0237", "Enamel Paint - 21: Black - Gloss - 14ml"), ("AQ0021", "Enamel Paint - 21: Black - Gloss - 50ml"),
        ("AD6021", "Acrylic Spray Paint - 21: Black - Gloss - 150ml"), ("AV0201", "Enamel Wash - Black - 28ml"),
        ("AV0011", "Weathering Powder - Black - 45ml"),
    )
    assert sorted((a["set"], a["productCode"], a["container"]) for a in out.additions) == [
        ("Humbrol Aerosol Sprays", "S21", "spray"),
        ("Humbrol Enamel Washes", "AV0201", "pot"),
        ("Humbrol Enamels (50 ml) - Gloss", "21", "tin"),
        ("Humbrol Enamels - Gloss", "21", "tin"),
        ("Humbrol Weathering Powders", "AV0011", "pot"),
    ]
