"""Unit tests for the barcodes scripts/gen_paint_harvest.py takes from shops (data/paints/stores/):
which paint one lands on, which are refused, and what The Army Painter says of its former ranges."""
import importlib.util
import sys
from pathlib import Path

import pytest
import yaml

SCRIPT = Path(__file__).resolve().parents[3] / "tools/acquisition/scripts/gen_paint_harvest.py"


def _load():
    if not SCRIPT.exists():
        pytest.skip("gen_paint_harvest.py not present (package tested outside the monorepo)")
    spec = importlib.util.spec_from_file_location("gen_paint_harvest_store_barcodes", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


harvest = _load()


def paint(name: str, set_name: str, code: str | None = None, **fields: object) -> dict:
    slug = f"{name}-{set_name}".lower().replace(" ", "-").replace(".", "-")
    return {"id": f"brand/{slug}", "name": name, "productCode": code, "details": {"set": set_name}, **fields}


@pytest.fixture
def brand(monkeypatch: pytest.MonkeyPatch, tmp_path: Path):
    """A brand of its own: its paints, what shops state, and its maker's list."""
    for attribute, name in (("BRANDS_DIR", "brands"), ("STORES_DIR", "stores"), ("LISTS_DIR", "lists"), ("OUT_DIR", "out")):
        (tmp_path / name).mkdir()
        monkeypatch.setattr(harvest, attribute, tmp_path / name)

    def make(slug: str, paints: list[dict], rows: list[tuple[str, str]], maker_list: dict | None = None):
        items = [{"sku": sku, "ean": ean, "name": f"Paint {sku}", "url": f"https://shop/{sku}", "store": "shop"} for sku, ean in rows]
        for folder, content in (("brands", {"paints": paints}), ("stores", {slug: {"items": items}}), ("lists", {slug: maker_list or {}})):
            (tmp_path / folder / f"{slug}.yaml").write_text(yaml.safe_dump(content, sort_keys=False), encoding="utf-8")
        return harvest.BrandHarvest(harvest.Catalog(slug, tmp_path / "brands"))

    return make


def test_the_article_is_the_makers_code(brand) -> None:
    out = brand("scale75", [paint("Black", "Scalecolor", "SC-00"), paint("White", "Scalecolor", "SC-01"), paint("Sunset", "Scalecolor", "SC-33")],
                [("SCA-SC-00", "8412548245591"), ("SC-SC-00", "8412548245591"), ("SC-SC-99", "8412548245607"),
                 # The number of another maker, a wrong check digit, and the barcode of Black on White.
                 ("SCA-SC-33", "8841254825207"), ("SCA-SC-01", "8412548245608"), ("SC-SC-01", "8412548245591")])
    harvest.fill_store_barcodes(out, "scale75", harvest.BARCODE_RULES["scale75"])
    assert out.enrich == {"Black|Scalecolor": {"ean": "8412548245591", "sourceUrl": "https://shop/SCA-SC-00", "source": "shop"}}
    assert [(c["sku"], c["reason"]) for c in out.candidates] == [
        ("SC-SC-99", "no paint of the catalog has this code"),
        ("SCA-SC-33", "rejected barcode 8841254825207"),
        ("SCA-SC-01", "rejected barcode 8412548245608"),
        ("SC-SC-01", "rejected barcode 8412548245591: SC-00 has it"),
    ]


def test_two_brands_share_a_shops_shelf(brand) -> None:
    """AK's shelf holds its acrylics, its Abteilung 502 oils and its Real Colors, under two spellings."""
    paints = [paint("Rust Streaks", "Weathering", "AK045"), paint("Sepia", "Abteilung 502", "AKABT002")]
    rows = [("AK-045", "8436535570459"), ("ABT-002", "8436535579018"), ("AKI-RC827", "8435568335806"), ("AKI-AK045", "8436535570459")]
    out = brand("ak-interactive", paints, rows)
    harvest.fill_store_barcodes(out, "ak-interactive", harvest.BARCODE_RULES["ak-interactive"])
    assert {key: entry["ean"] for key, entry in out.enrich.items()} == {
        "Rust Streaks|Weathering": "8436535570459",
        "Sepia|Abteilung 502": "8436535579018",
    }
    assert out.candidates == []


def test_two_shops_confirm_a_number_outside_the_makers_block(brand) -> None:
    """Scale75's SC-33 reads 8841254825207 where its neighbours have 84125482502xx."""
    scale75 = [paint("Sunset Purple", "Scalecolor", "SC-33"), paint("Games Red", "Scalecolor Games", "SFG-02")]
    out = brand("scale75", scale75, [("SCA-SC-33", "8841254825207")])
    path = harvest.STORES_DIR / "scale75.yaml"
    items = yaml.safe_load(path.read_text(encoding="utf-8"))["scale75"]["items"]
    items += [{**items[0], "sku": "SC-33", "store": "other"}, {**items[0], "sku": "SC-SFG-02", "ean": "1500207", "store": "other"}]
    path.write_text(yaml.safe_dump({"scale75": {"items": items}}), encoding="utf-8")
    harvest.fill_store_barcodes(out, "scale75", harvest.BARCODE_RULES["scale75"])
    assert {key: entry["ean"] for key, entry in out.enrich.items()} == {"Sunset Purple|Scalecolor": "8841254825207"}
    # A shop's own number for an article it has no barcode of.
    assert [c["reason"] for c in out.candidates] == ["rejected barcode 1500207"]


def test_the_barcode_a_paint_is_published_under_stays_its_first(brand) -> None:
    out = brand("scale75", [paint("Black", "Scalecolor", "SC-00", ean="8412548245607")], [("SCA-SC-00", "8412548245591")])
    harvest.fill_store_barcodes(out, "scale75", harvest.BARCODE_RULES["scale75"])
    assert out.enrich["Black|Scalecolor"] == {"additionalEans": ["8412548245591"], "sourceUrl": "https://shop/SCA-SC-00", "source": "shop"}


def test_a_barcode_that_is_the_makers_number_is_known_without_a_shop(brand) -> None:
    out = brand("reaper", [paint("Deep Red", "Core", "9002"), paint("Red Brick", "Core", "9001"), paint("Set only", "Core")],
                [("09002", "762486090028")])
    harvest.fill_store_barcodes(out, "reaper", harvest.BARCODE_RULES["reaper"])
    assert out.enrich == {
        "Deep Red|Core": {"ean": "0762486090028", "sourceUrl": "https://shop/09002", "source": "shop"},
        "Red Brick|Core": {"ean": "0762486090011", "eanFrom": "code"},
    }


def test_a_renamed_paints_barcode_goes_to_its_present_name(brand) -> None:
    out = brand("reaper", [paint("Tawny Flesh", "Bones", "9444"), paint("Scholar Flesh", "Bones", "9444", supersededBy="reaper/tawny-flesh")], [])
    harvest.fill_store_barcodes(out, "reaper", harvest.BARCODE_RULES["reaper"])
    assert out.enrich == {"Tawny Flesh|Bones": {"ean": "0762486094446", "eanFrom": "code"}}


def test_two_paints_of_one_name_each_get_their_own(brand) -> None:
    out = brand("reaper", [paint("Black", "Core", "9037"), paint("Black", "Core", "9137")], [])
    # A paint an earlier run brought in is stated as an addition, and takes its barcode there.
    out.additions.append({"name": "Black", "set": "Core", "productCode": "9137"})
    harvest.fill_store_barcodes(out, "reaper", harvest.BARCODE_RULES["reaper"])
    assert out.enrich == {"Black|Core|9037": {"ean": "0762486090370", "eanFrom": "code"}}
    assert out.additions[0]["ean"] == "0762486091377"


@pytest.mark.parametrize("slug", sorted(slug for slug, rule in harvest.BARCODE_RULES.items() if rule.is_code))
def test_every_shop_states_the_barcode_the_code_gives(slug: str) -> None:
    """The barcode of a paint no shop states is built, so one shop with another number for a paint
    shows that the maker does not number its barcodes this way after all."""
    rule = harvest.BARCODE_RULES[slug]
    catalog = harvest.Catalog(slug, harvest.BRANDS_DIR)
    present = [p for p in catalog.paints if p.get("productCode") and not p.get("supersededBy")]
    assert len({harvest.code_number(str(p["productCode"])) for p in present}) == len(present), "two paints would get one barcode"
    rows = harvest.read_store_barcodes(slug)
    assert len(rows) >= 30
    for row in rows:
        article = harvest.re.fullmatch(rule.article, row["sku"])
        assert article and str(row["ean"]).zfill(13).startswith(rule.block + harvest.code_number(article[1])), row


def test_a_shop_confirms_the_barcodes_built_for_vallejo() -> None:
    """The paint tool builds a Vallejo barcode from the paint's code (EanComputer.WithVallejoEan). The shop's page states
    the one on the bottle."""
    published = {
        ean
        for p in harvest.Catalog("vallejo", harvest.BRANDS_DIR).paints
        for ean in (p.get("ean"), *(p.get("additionalEans") or []))
    }
    stated = [row for row in harvest.read_store_barcodes("vallejo") if harvest.ean13_ok(str(row["ean"]))]
    # A boxed set (`sada`) and a putty (`tmel`) are products, not paints of a range.
    unknown = [r["name"] for r in stated if r["ean"] not in published and not harvest.re.search(r"(?i)\bsada\b|^Tmel ", r["name"])]
    assert len(stated) >= 300 and unknown == []


ARMY_PAINTER_LIST = {"lists": [{"title": "Chart", "url": "https://maker/chart"}],
                     "withdrawn": {"Warpaints": "Warpaints Fanatic"}, "absent": {"Speedpaint Set": "Speedpaint Set 2.0"}}


def test_a_replaced_range_is_withdrawn_and_names_its_successors(brand, monkeypatch: pytest.MonkeyPatch) -> None:
    brand("army-painter", [
        paint("Angel Green", "Warpaints", "WP1112"), paint("Angel Green", "Warpaints Fanatic", "WP3052P"),
        paint("Skin Tone", "Warpaints"), paint("Gloss Varnish", "Warpaints", "WP1473"),
        paint("Grim Black", "Speedpaint Set"), paint("Grim Black", "Speedpaint Set 2.0", "WP2001P"),
    ], [("AP-WP1112", "2561112111117"), ("AP 00094", "5713799111202"), ("AP-WP1405", "5713799140502")], ARMY_PAINTER_LIST)
    # The shop still sells the varnish of the first range.
    monkeypatch.setattr(harvest, "paint_rows", lambda source, out: [
        {"name": "Warpaints Effects: Gloss Varnish", "sku": "WP1473P", "url": "https://maker/wp1473", "hints": {}}])
    out = harvest.bridge_armypainter()
    old = {"sourceUrl": "https://maker/chart", "source": "mfr-armypainter"}
    assert out.enrich["Angel Green|Warpaints"] == {
        "sku": "WP1112", "status": "discontinued", "supersededBy": "brand/angel-green-warpaints-fanatic", **old,
        "ean": "5713799111202", "additionalEans": ["2561112111117"]}
    assert out.enrich["Skin Tone|Warpaints"] == {"status": "discontinued", **old}
    assert out.enrich["Grim Black|Speedpaint Set"] == {
        "status": "suspected-discontinued", "supersededBy": "brand/grim-black-speedpaint-set-2-0", **old}
    assert "status" not in out.enrich["Gloss Varnish|Warpaints"]
    assert "Angel Green|Warpaints Fanatic" not in out.enrich


def test_a_first_warpaint_has_its_code_in_its_barcode(brand) -> None:
    out = brand("army-painter", [], [
        ("AP-WP1101", "2561101111111"), ("AP 00094", "5713799110106"), ("AP-WP1112", "2561101111111"), ("AP-WP1405", "5713799140502")])
    assert harvest.tap_warpaint_barcodes(out) == {"WP1101": ["5713799110106", "2561101111111"]}
    # The barcode of WP1101 on WP1112, and one with a wrong check digit.
    assert [(c["sku"], c["reason"]) for c in out.candidates] == [
        ("AP-WP1112", "rejected barcode 2561101111111"), ("AP-WP1405", "rejected barcode 5713799140502")]
