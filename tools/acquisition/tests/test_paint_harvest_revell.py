"""Unit tests for the Revell bridge in scripts/gen_paint_harvest.py: what an article number and a title say."""
import importlib.util
import sys
from pathlib import Path

import pytest

SCRIPT = Path(__file__).resolve().parents[3] / "tools/acquisition/scripts/gen_paint_harvest.py"


@pytest.fixture
def bridge(monkeypatch: pytest.MonkeyPatch, tmp_path: Path):
    """The bridge over an empty archive."""
    if not SCRIPT.exists():
        pytest.skip("gen_paint_harvest.py not present (package tested outside the monorepo)")
    spec = importlib.util.spec_from_file_location("gen_paint_harvest", SCRIPT)
    harvest = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = harvest
    spec.loader.exec_module(harvest)

    def run(*rows: tuple[str, str]):
        monkeypatch.setattr(harvest, "BRANDS_DIR", tmp_path)
        listed = [{"sku": sku, "name": name, "url": "https://x", "imageUrl": "https://x/a.jpg", "priceEur": 2.99} for sku, name in rows]
        monkeypatch.setattr(harvest, "read_observations", lambda source: listed)
        return harvest.bridge_revell()

    return run


def test_the_article_number_tells_the_range_and_the_title_the_sheen(bridge) -> None:
    out = bridge(
        ("321159090", 'Matt "Yellow" Email Color Enamel - 14ml'),
        ("363019090", 'Silk "White" Aqua Color Acrylic - 18ml'),
        ("341909090", 'Met. "Silver" Spray Color Acrylic Aerosol - 100ml'),
    )
    assert [(a["productCode"], a["name"], a["set"], a["finish"]) for a in out.additions] == [
        ("32115", "Yellow", "Email Color - Matt", "Matte"),
        ("36301", "White", "Aqua Color - Silk", "Satin"),
        ("34190", "Silver", "Spray Color - Metallic", "Metallic"),
    ]


def test_a_clear_coat_and_a_clear_colour(bridge) -> None:
    out = bridge(
        ("321029090", '"Clear Matt" Email Color Enamel - 14ml'),
        ("341019090", 'Clear "Gloss" Spray Color Acrylic Aerosol - 100ml'),
        ("367319090", '"Clear Red" Aqua Color Acrylic - 18ml'),
    )
    assert [(a["name"], a["set"], a.get("type")) for a in out.additions] == [
        ("Clear Matt", "Email Color - Matt", None),
        ("Clear Gloss", "Spray Color - Gloss", None),
        ("Clear Red", "Aqua Color - Gloss", "Transparent"),
    ]


def test_the_one_mistitled_paint_has_the_name_its_number_has_elsewhere(bridge) -> None:
    (olive,) = bridge(("321469090", 'Matt "Bluish Grey" Email Color Enamel - 14ml')).additions
    assert olive["name"] == "NATO Olive"


def test_a_thinner_has_the_name_and_size_of_its_label(bridge) -> None:
    (mix,) = bridge(("396129090", 'Revell "Color Mix" Email Enamel Thinner - 100ml')).additions
    assert (mix["name"], mix["set"], mix["volumeMl"]) == ("Color Mix", "Auxiliaries", 100)


def test_what_is_no_paint_is_refused(bridge) -> None:
    out = bridge(("396019090", 'Revell "Contacta Liquid" Glue w/Brush - 18g'))
    assert out.additions == [] and len(out.candidates) == 1
