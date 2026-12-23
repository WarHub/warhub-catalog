"""Unit tests for the Colour Forge bridge in scripts/gen_paint_harvest.py: the maker's cans, the barcodes
two shops state for them, and the cans only a reseller still lists."""
import importlib.util
import sys
from pathlib import Path

import pytest

SCRIPT = Path(__file__).resolve().parents[3] / "tools/acquisition/scripts/gen_paint_harvest.py"


@pytest.fixture
def cans(monkeypatch: pytest.MonkeyPatch) -> dict[str, dict]:
    if not SCRIPT.exists():
        pytest.skip("gen_paint_harvest.py not present (package tested outside the monorepo)")
    spec = importlib.util.spec_from_file_location("gen_paint_harvest", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    monkeypatch.setitem(sys.modules, spec.name, module)
    spec.loader.exec_module(module)

    def rows(source: str, *listed: tuple[str, str]) -> list[dict]:
        return [{"key": f"{source}:{sku}", "sku": sku, "name": name, "url": f"https://example/{source}/{sku}"} for sku, name in listed]

    maker = rows(
        "mfr-colour-forge",
        ("46056", "Colour Forge Spray: Matt Black (500ml)"),
        ("57582", "Colour Forge Spray: Signature Series \u2013 Siege Armour (500ml)"),
        ("49850", "Colour Forge Spray: Convict Orange (500ml)"),
        ("59352", "Colour Forge Spray: Super Glue Activator (200ml)"),
        ("43496", "10x1mm Neodymium Magnets (N40) (20)"),
    )
    mantic = rows(
        "mfr-manticgames",
        ("46056", "Colour Forge Matt Black Spray 500ml UK ONLY (DISCONTINUED)"),
        ("47732", "Colour Forge Vampire Violette Spray 500ml UK ONLY"),
        ("46845", "Colour Forge Precision Glue Application Tips"),
        ("MGKW1", "Elf Army"),
    )
    evidence = {"mfr-colour-forge": maker, "mfr-manticgames": mantic}
    monkeypatch.setattr(module, "read_observations", evidence.__getitem__)
    monkeypatch.setattr(module, "read_store_barcodes", lambda slug: [
        {"sku": "46056", "ean": "5060843100508", "name": "Colour Forge Matt Black Spray - 500ml"},
        {"sku": "57582", "ean": "5060843104309", "name": "CF Signature Series Siege Armour - 500ml"},
        {"sku": "47732", "ean": "5060843101239", "name": "Colour Forge Vampire Violette Spray - 500ml"},
        {"sku": "TCF-SPR-001", "ean": "5060843100508", "name": "Colour Forge Spray Paint: Matt Black (500ml)"},
        {"sku": "TCF-SPR-026", "ean": "5060843101949", "name": "Colour Forge Spray Paint: Convict Orange (500ml)"},
    ])
    out = module.bridge_colourforge()
    assert out.unreported() == []
    return {a["name"]: a for a in out.additions}


def test_only_the_cans_are_paints(cans) -> None:
    assert list(cans) == ["Matt Black", "Siege Armour", "Convict Orange", "Vampire Violette"]


def test_a_can_says_its_series_and_whether_it_is_a_metal(cans) -> None:
    assert (cans["Siege Armour"]["set"], cans["Siege Armour"]["metallic"]) == ("Signature Series", True)
    assert (cans["Matt Black"]["set"], cans["Matt Black"]["metallic"]) == ("Spray", False)


def test_a_barcode_is_found_by_the_article_number_or_the_name(cans) -> None:
    assert (cans["Matt Black"]["ean"], cans["Matt Black"]["itemNumber"]) == ("5060843100508", "TCF-SPR-001")
    assert (cans["Convict Orange"]["ean"], cans["Convict Orange"]["itemNumber"]) == ("5060843101949", "TCF-SPR-026")
    assert "ean" not in cans["Siege Armour"]  # its check digit is wrong


def test_a_can_the_maker_dropped_is_read_from_the_reseller(cans) -> None:
    dropped = cans["Vampire Violette"]
    assert (dropped["productCode"], dropped["source"], dropped["ean"]) == ("47732", "mfr-manticgames", "5060843101239")
    assert cans["Matt Black"]["source"] == "mfr-colour-forge"
