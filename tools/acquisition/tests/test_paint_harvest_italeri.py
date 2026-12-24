"""Unit tests for the Italeri bridge in scripts/gen_paint_harvest.py: the maker's colour list, as paints."""
import importlib.util
import sys
from pathlib import Path

import pytest

SCRIPT = Path(__file__).resolve().parents[3] / "tools/acquisition/scripts/gen_paint_harvest.py"


@pytest.fixture
def paints(monkeypatch: pytest.MonkeyPatch, tmp_path: Path):
    if not SCRIPT.exists():
        pytest.skip("gen_paint_harvest.py not present (package tested outside the monorepo)")
    spec = importlib.util.spec_from_file_location("gen_paint_harvest", SCRIPT)
    harvest = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = harvest
    spec.loader.exec_module(harvest)

    def run(*rows: tuple[str, str, str]) -> dict[str, dict]:
        monkeypatch.setattr(harvest, "BRANDS_DIR", tmp_path)
        listed = [{"sku": code, "name": name, "url": f"https://x#{code}", "priceEur": 3.6, "hints": {"sheen": sheen, "ml": 20}}
                  for code, name, sheen in rows]
        monkeypatch.setattr(harvest, "read_observations", lambda source: listed)
        return {a["productCode"]: a for a in harvest.bridge_italeri().additions}

    return run


def test_the_sheen_is_in_the_name_only_where_two_paints_share_it(paints) -> None:
    out = paints(("4768AP", "Black", "F"), ("4695AP", "Black", "G"), ("4303AP", "Dark Earth", "F"), ("4862AP", "Flat Green", "F"),
                 ("4669AP", "Green", "G"), ("4637AP", "Clear Acryl", "SG"), ("4636AP", "Clear Acryl", "F"))
    assert {code: out[code]["name"] for code in ("4768AP", "4695AP", "4303AP", "4862AP", "4669AP", "4637AP")} == {
        "4768AP": "Flat Black", "4695AP": "Gloss Black", "4303AP": "Dark Earth", "4862AP": "Flat Green", "4669AP": "Gloss Green",
        "4637AP": "Semi Gloss Clear Acryl",
    }
    assert (out["4303AP"]["finish"], out["4637AP"]["finish"], out["4303AP"]["volumeMl"]) == ("Matte", "Satin", 20)


def test_a_metal_is_metallic_and_a_colour_without_a_sheen_says_nothing(paints) -> None:
    out = paints(("4678AP", "Silver", "MG"), ("4770AP", "Grau RLM 02", ""), ("4846AP", "Dark Earth Ana 617", ""))
    assert out["4678AP"]["metallic"] is True and "finish" not in out["4678AP"]
    assert "finish" not in out["4770AP"] and "metallic" not in out["4770AP"]
    # The box of 438AP prints "Flat" beside this one.
    assert (out["4846AP"]["name"], out["4846AP"]["finish"]) == ("Dark Earth ANA 617", "Matte")


def test_the_six_washes_come_from_their_box(paints) -> None:
    out = paints(("4303AP", "Dark Earth", "F"))
    assert {a["name"] for a in out.values() if a["set"] == "Model Wash"} == {
        "Dark Brown", "Black", "Oiled Earth", "Rust", "Grey", "Dark Green"}
