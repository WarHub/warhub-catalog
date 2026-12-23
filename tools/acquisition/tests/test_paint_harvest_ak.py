"""Unit tests for what scripts/gen_paint_harvest.py takes from AK's catalogue and from the product
catalog: the Real Colors, the old acrylics each 3rd Gen colour took over from, and the barcodes."""
import importlib.util
import sys
from pathlib import Path

import pytest
import yaml

SCRIPT = Path(__file__).resolve().parents[3] / "tools/acquisition/scripts/gen_paint_harvest.py"


@pytest.fixture
def harvest(monkeypatch: pytest.MonkeyPatch, tmp_path: Path):
    if not SCRIPT.exists():
        pytest.skip("gen_paint_harvest.py not present (package tested outside the monorepo)")
    spec = importlib.util.spec_from_file_location("gen_paint_harvest", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    monkeypatch.setitem(sys.modules, spec.name, module)
    spec.loader.exec_module(module)
    for name in ("BRANDS_DIR", "LISTS_DIR", "OUT_DIR", "PRODUCTS_DIR"):
        monkeypatch.setattr(module, name, tmp_path / name)
        (tmp_path / name).mkdir()
    return module


def write(directory: Path, name: str, data: dict) -> None:
    (directory / f"{name}.yaml").write_text(yaml.safe_dump(data), encoding="utf-8")


def paint(name: str, code: str, range_: str) -> dict:
    return {"name": name, "id": f"ak/{code.lower()}", "productCode": code, "details": {"set": range_}}


def product(code: str, name: str, ean: str, **more) -> dict:
    return {"id": f"ak-interactive/{code}", "productCode": code, "name": name, "ean": ean, **more}


def test_a_bottle_replaces_the_jar_the_catalogue_names_and_every_jar_is_withdrawn(harvest) -> None:
    write(harvest.BRANDS_DIR, "ak-real-color", {"paints": [paint("Buff", "RC014", "Jars"), paint("Ochre", "RC016", "Jars")]})
    write(harvest.LISTS_DIR, "ak-real-color", {"ak-real-color": {
        "lists": [{"url": "https://example/catalogue.pdf"}], "withdrawn": ["Jars"],
        "ranges": [{"set": "Bottles", "volumeMl": 18, "container": "dropper",
                    "paints": {"RC815": {"name": "Buff", "previous": "RC014"}, "RC827": {"name": "Solid White"}}}]}})

    out = harvest.bridge_akrealcolor()

    assert [(a["productCode"], a["name"], a["set"], a["volumeMl"], a["container"]) for a in out.additions] == [
        ("RC815", "Buff", "Bottles", 18, "dropper"), ("RC827", "Solid White", "Bottles", 18, "dropper")]
    assert {k: (e["status"], e.get("supersededBy")) for k, e in out.enrich.items()} == {
        "Buff|Jars": ("discontinued", "Buff|Bottles"), "Ochre|Jars": ("discontinued", None)}


def test_an_old_acrylic_points_at_the_colour_that_took_over_by_its_id(harvest, monkeypatch) -> None:
    write(harvest.BRANDS_DIR, "ak-interactive", {"paints": [
        paint("French Brown", "AK4053", "AFV"), paint("Wwi French Brown", "AK11304", "AFV (3rd Gen)"), paint("Lone Grey", "AK4099", "AFV"),
        paint("Dark Earth", "AK4100", "AFV")]})
    write(harvest.LISTS_DIR, "ak-interactive", {"ak-interactive": {
        "lists": [{"url": "https://example/catalogue.pdf"}], "absent": ["AFV"],
        "replaces": {"AK11304": "AK4053", "AK11342": "AK4231"}}})
    monkeypatch.setattr(harvest, "read_observations", lambda source: [
        {"sku": "AK4100", "name": "DARK EARTH – AFV", "url": "https://example/AK4100"}])

    out = harvest.bridge_ak()

    # The one the shop still lists says nothing of its status; the one nobody lists is only suspected.
    assert {k: (e.get("status"), e.get("supersededBy")) for k, e in out.enrich.items()} == {
        "French Brown|AFV": ("discontinued", "ak/ak11304"),
        "Dark Earth|AFV": (None, None),
        "Lone Grey|AFV": ("suspected-discontinued", None)}
    assert [c["sku"] for c in out.candidates] == ["AK4231"]


def test_the_catalogue_adds_what_the_shop_does_not_list(harvest, monkeypatch) -> None:
    write(harvest.BRANDS_DIR, "ak-interactive", {"paints": []})
    write(harvest.LISTS_DIR, "ak-interactive", {"ak-interactive": {
        "lists": [{"url": "https://example/catalogue.pdf"}],
        "ranges": [{"set": "Xtreme Metal", "volumeMl": 30, "paints": {
                        "AK757": {"name": "Black Primer", "volumeMl": 100, "type": "Primer", "metallic": False},
                        "AK477": {"name": "Chrome"}}},
                   {"set": "Weathering Effects", "volumeMl": 35, "container": "jar", "soldSeparately": False,
                    "paints": {"AK7001": {"name": "Streaking Grime"}}}]}})
    monkeypatch.setattr(harvest, "read_observations", lambda source: [
        {"sku": "AK477", "name": "XTREME METAL CHROME", "url": "https://example/AK477",
         "hints": {"categorySlugs": ["xtreme-metal-paints"]}}])

    added = {a["productCode"]: a for a in harvest.bridge_ak().additions}

    common = {"sourceUrl": "https://example/catalogue.pdf", "source": "ak-catalogue"}
    assert added["AK477"]["source"] == "mfr-ak-interactive"
    assert added["AK757"] == {"name": "Black Primer", "set": "Xtreme Metal", "productCode": "AK757", "volumeMl": 100,
                              "type": "Primer", "metallic": False, **common}
    assert added["AK7001"] == {"name": "Streaking Grime", "set": "Weathering Effects", "productCode": "AK7001",
                               "volumeMl": 35, "container": "jar", "soldSeparately": False, **common}


def test_a_paint_takes_the_barcode_of_the_product_with_its_code(harvest) -> None:
    write(harvest.BRANDS_DIR, "ak-interactive", {"paints": [
        paint("Ochre", "AK11118", "Standard"), paint("Blue Grey", "AK11011", "Standard"), paint("Old Rust", "AK709", "AFV")]})
    write(harvest.PRODUCTS_DIR, "ak-interactive", {"products": [
        product("AK11118", "Ocher 17ml", "8435568303515", additionalEans=["8435568303522", "8435568303513"]),
        product("AK11011", "Paint Handle", "8435568302440"),
        product("RC815", "AK Real Colors Buff 17 ml", "8435568335684"),
        {"id": "ak-interactive/AK709", "productCode": "AK709", "name": "Old Rust"}]})
    out = harvest.BrandHarvest(harvest.Catalog("ak-interactive", harvest.BRANDS_DIR))
    out.additions.append({"name": "Buff", "set": "Bottles", "productCode": "RC815"})

    harvest.fill_barcodes(out, harvest.read_product_barcodes("ak-interactive"))

    assert out.additions[0]["ean"] == "8435568335684"
    assert set(out.enrich) == {"Ochre|Standard"}
    entry = out.enrich["Ochre|Standard"]
    # The second further barcode fails its check digit.
    assert (entry["ean"], entry["additionalEans"], entry["eanFrom"]) == ("8435568303515", ["8435568303522"], "ak-interactive/AK11118")
    assert [(c["sku"], c["reason"]) for c in out.candidates] == [("AK11011", "the product with this code is called Paint Handle")]


def test_a_code_two_products_carry_names_neither(harvest) -> None:
    write(harvest.PRODUCTS_DIR, "ak-interactive", {"products": [product("AK1", "Red", "8435568303515")]})
    write(harvest.PRODUCTS_DIR, "ak-interactive.2", {"products": [product("AK1", "Red", "8435568302440"), product("AK2", "Blue", "8435568335684")]})
    assert set(harvest.read_product_barcodes("ak-interactive")) == {"AK2"}
