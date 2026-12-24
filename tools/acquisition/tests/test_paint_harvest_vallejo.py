# tools/acquisition/tests/test_paint_harvest_vallejo.py
"""Vallejo's sources in scripts/gen_paint_harvest.py: the former site, its shop, and its catalogue.

The rows are trimmed from the committed evidence of 2026-12-23.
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
    spec = importlib.util.spec_from_file_location("gen_paint_harvest_vallejo", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


harvest = _load()
SHOP = "https://vallejocolors.com/en/products/"
PICTURES = "https://cdn.shopify.com/s/files/1/files/"
CATALOGUE = "https://old.acrylicosvallejo.com/catalogue.pdf"


def former(name: str, sku: str, shelf: str) -> dict:
    return {"name": name, "sku": sku, "url": f"https://acrylicosvallejo.com/en/product/{sku}",
            "imageUrl": f"https://acrylicosvallejo.com/{sku}.jpg",
            "hints": {"category": "paint", "categorySlugs": [shelf]}}


def shop(title: str, sku: str, *shelves: str, sizes: tuple[str, ...] = (), picture: str = "") -> dict:
    return {"name": title, "sku": sku, "url": SHOP + (sku or "bundle"), "imageUrl": PICTURES + (picture or f"{sku}.jpg"),
            "priceEur": 2.95, "hints": {"category": "paint", "collections": list(shelves), "sizes": list(sizes)}}


@pytest.fixture
def bridge(monkeypatch, tmp_path: Path):
    """`bridge_vallejo` over the given rows and archived paints."""
    for name in ("EVIDENCE_DIR", "BRANDS_DIR", "OUT_DIR", "LISTS_DIR"):
        (tmp_path / name).mkdir()
        monkeypatch.setattr(harvest, name, tmp_path / name)

    def run(former_rows: list[dict], shop_rows: list[dict], paints: list[tuple[str, str, str]] = (), maker_list: dict | None = None):
        for source, rows in (("mfr-vallejo", former_rows), ("mfr-vallejo-shop", shop_rows)):
            folder = tmp_path / "EVIDENCE_DIR" / source
            folder.mkdir(exist_ok=True)
            (folder / "observations.jsonl").write_text("\n".join(map(json.dumps, rows)), encoding="utf-8")
        (tmp_path / "BRANDS_DIR/vallejo.yaml").write_text(json.dumps({"paints": [
            {"id": f"vallejo/{c}", "name": n, "productCode": c, "details": {"set": s}} for n, s, c in paints]}), encoding="utf-8")
        if maker_list:
            text = json.dumps({"vallejo": {"lists": [{"id": "catalogue", "url": CATALOGUE}], **maker_list}})
            (tmp_path / "LISTS_DIR/vallejo.yaml").write_text(text, encoding="utf-8")
        return harvest.bridge_vallejo()

    return run


def test_the_former_site_names_a_paint_and_the_shop_supplies_the_rest(bridge) -> None:
    out = bridge(
        [former("Black", "70950", "model-color-en")],
        [shop("Black 18 ml - Model Color", "70950", "model-color", sizes=("18 ml",))],
        [("Black", "Model Color", "70.950")])
    entry = out.enrich["Black|Model Color"]
    assert entry["sourceUrl"] == SHOP + "70950" and entry["imageUrl"] == PICTURES + "70950.jpg"
    assert entry["source"] == "mfr-vallejo-shop" and entry["priceEur"] == 2.95 and entry["volumeMl"] == 18
    assert not out.additions


def test_a_paint_only_the_former_site_shows_gets_no_picture(bridge) -> None:
    """Its pictures are gone."""
    out = bridge([former("Viking Grey", "72483", "game-color-en")], [], [("Viking Grey", "Game Color", "72.483")])
    entry = out.enrich["Viking Grey|Game Color"]
    assert entry["source"] == "mfr-vallejo" and "imageUrl" not in entry


def test_what_the_archive_lacks_is_added_and_the_rest_refused_with_a_reason(bridge) -> None:
    out = bridge([], [
        shop("Metallic paint Godly Steel 18 ml - Squidmar Color", "74249", "squidmar-color", sizes=("18 ml",)),
        shop("Paint I\u2019m Blue 18 ml - Squidmar Color", "74222", "squidmar-color", sizes=("18 ml",)),
        shop("Paint Pitch Black ink 18 ml - Squidmar Color", "74272", "squidmar-color", sizes=("18 ml",)),
        shop("White 200 ml - Primers", "74600", "primers", sizes=("200 ml",)),
        shop("Mauve 200 ml - Primers", "74699", "primers", sizes=("200 ml",)),
        shop("Barniz de poliuretano brillante", "72650"),
        shop("Studio 58 ml", "21001"),
        shop("Everything for skin", "", "squidmar-color"),
    ], [("White", "Surface Primer", "70.600")])
    added = {a["productCode"]: (a["name"], a["set"], a.get("volumeMl"), a.get("metallic")) for a in out.additions}
    assert added == {
        "74.249": ("Godly Steel", "Squidmar Color", 18, True),
        "74.222": ("I'm Blue", "Squidmar Color", 18, None),
        "74.272": ("Pitch Black Ink", "Squidmar Color", 18, None),
        # The large bottle is a paint of its own, named after the small one.
        "74.600": ("White 200 ml", "Surface Primer", 200, None),
        "72.650": ("Gloss Polyurethane Varnish", "Auxiliaries", 18, None),
    }
    assert {c["name"]: c["reason"] for c in out.candidates} == {
        "Mauve 200 ml - Primers": "larger bottle of a paint the catalog lacks",
        "Studio 58 ml": "artists' line, no miniature paint",
        "Everything for skin": "bundle of products sold on their own, without a code",
    }


def test_a_paint_with_another_code_is_another_paint_whatever_its_name(bridge) -> None:
    out = bridge([], [shop("Dark Green 18 ml - Game Air", "76028", "game-air", sizes=("18 ml",))],
                 [("Dark Green", "Game Air", "72.728")])
    assert not out.enrich
    assert [(a["name"], a["set"], a["productCode"]) for a in out.additions] == [("Dark Green", "Game Air", "76.028")]


def test_the_catalogue_adds_what_only_a_set_holds(bridge) -> None:
    wizkids = {"set": "WizKids Premium Paints", "volumeMl": 8, "container": "dropper", "soldSeparately": False,
               "paints": {"80.052": {"name": "Silver", "metallic": True}}}
    assert bridge([], [], maker_list={"ranges": [wizkids]}).additions == [
        {"name": "Silver", "set": "WizKids Premium Paints", "productCode": "80.052", "metallic": True, "volumeMl": 8,
         "container": "dropper", "soldSeparately": False, "sourceUrl": CATALOGUE, "source": "vallejo-catalogue"}]


def test_a_listed_paint_the_shop_sells_is_described_by_the_shop(bridge) -> None:
    varnishes = {"set": "Auxiliaries", "volumeMl": 60, "container": "bottle", "paints": {"26.517": {"name": "Gloss Varnish 60 ml"}}}
    out = bridge([], [shop("Gloss Varnish", "26517", sizes=("60 ml",))], maker_list={"ranges": [varnishes]})
    [added] = out.additions
    assert (added["name"], added["set"], added["volumeMl"]) == ("Gloss Varnish 60 ml", "Auxiliaries", 60)
    assert added["source"] == "mfr-vallejo-shop" and added["priceEur"] == 2.95 and added["imageUrl"] == PICTURES + "26517.jpg"


def test_the_catalogue_gives_a_page_without_a_code_its_code(bridge) -> None:
    row = {**former("Light Green", "", "model-air-en"), "url": "https://acrylicosvallejo.com/en/product/light-green/"}
    other = {**former("Bundle", "", "model-air-en"), "url": "https://acrylicosvallejo.com/en/product/bundle/"}
    gone = {"set": "Model Air", "volumeMl": 17, "status": "suspected-discontinued",
            "paints": {"71.403": {"name": "Light Green", "page": "light-green"}}}
    out = bridge([row, other], [], maker_list={"ranges": [gone]})
    assert [(a["productCode"], a["status"], a["sourceUrl"], a["source"]) for a in out.additions] == [
        ("71.403", "suspected-discontinued", row["url"], "mfr-vallejo")]
    assert [(c["name"], c["reason"]) for c in out.candidates] == [("Bundle", "no catalog code on product slug")]


def test_what_the_catalogue_no_longer_has_is_suspected_gone_unless_the_shop_sells_it(bridge) -> None:
    out = bridge(
        [],
        [shop("Black 60 ml", "73602", "primers", sizes=("60 ml",))],
        [("Yellow", "Panzer Aces", "70.301"), ("Black 60 ml", "Surface Primer", "73.602"), ("Grey 60 ml", "Surface Primer", "73.601"),
         ("White 60 ml", "Surface Primer", "73.600")],
        {"absent": ["Panzer Aces"], "absentPaints": {"Surface Primer": ["73.601", "73.602"]}})
    assert {key: entry.get("status") for key, entry in out.enrich.items()} == {
        "Yellow|Panzer Aces": "suspected-discontinued",
        "Grey 60 ml|Surface Primer": "suspected-discontinued",
        "Black 60 ml|Surface Primer": None,
    }


def test_an_old_game_air_paint_points_to_the_new_one(bridge) -> None:
    out = bridge([], [shop("Dark Green", "76028", "game-air", sizes=("18 ml",))],
                 [("Dark Green", "Game Air", "72.728"), ("Dark Green", "Game Air", "76.028")],
                 {"absentPaints": {"Game Air": ["72.728"]}, "replaces": {"76.028": "72.728"}})
    old = out.enrich["Dark Green|Game Air|72.728"]
    assert (old["status"], old["supersededBy"]) == ("suspected-discontinued", "vallejo/76.028")


@pytest.mark.parametrize(("row", "set_name", "expected"), [
    # Model Color's old bottle: a page that still says 17 ml has not been revised.
    (shop("Black", "70950", sizes=("17 ml",)), "Model Color", {}),
    (shop("Gloss Medium", "28450", picture="vallejo-gloss-medium-500ml-28450.jpg"), "Auxiliaries", {"volumeMl": 500, "container": "bottle"}),
    (shop("Matt Medium", "70540"), "Auxiliaries", {"volumeMl": 18, "container": "dropper"}),
    (shop("Matt Varnish", "28531"), "Auxiliaries", {"volumeMl": 400, "container": "spray"}),
    (shop("Removable Varnish", "28551"), "Auxiliaries", {"container": "bottle"}),
    (shop("Grey Pumice", "26213", sizes=("200 ml",)), "Diorama FX", {"volumeMl": 200, "container": "jar"}),
    (shop("Grey Sand", "26232", sizes=("35 ml", "200 ml")), "Diorama FX", {"volumeMl": 200, "container": "jar"}),
    (shop("Plastic Putty", "26270", sizes=("20 ml",)), "Diorama FX", {"volumeMl": 20, "container": "tube"}),
])
def test_what_a_bottle_holds(row: dict, set_name: str, expected: dict) -> None:
    assert harvest.vallejo_contents(row, set_name) == expected


@pytest.mark.parametrize(("sizes", "expected"), [
    (["18 ml"], {"volumeMl": 18}),
    (["145 g"], {"weightG": 145}),  # a jar of dry texture
    (["18 ml", "8 x 18 ml"], {"volumeMl": 18}),  # the set it also comes in
    (["18 ml", "200 ml"], {}),
    ([], {}),
])
def test_a_size_the_text_prints(sizes: list[str], expected: dict) -> None:
    assert harvest.stated_size({"name": "Black", "hints": {"sizes": sizes}}) == expected


@pytest.mark.parametrize(("title", "picture", "expected"), [
    ("Wash Gold Shade 18 ml - True Metallic Metal", "", {"type": "Wash", "metallic": False}),
    ("Metallic paint Arcane Gold 18 ml - True Metallic Metal Airbrush", "", {"type": "Air", "metallic": True}),
    ("Metallic paint Sterling Silver 18 ml - True Metallic Metal", "", {"metallic": True}),
    ("Turquoise", "vallejo-game-color-ink-72084-1.jpg", {"type": "Ink"}),
    ("Bright Bronze", "vallejo-game-color-metallic-72057-1.jpg", {"metallic": True}),
    ("Parasite Brown", "vallejo-game-color-72042-1.jpg", {}),
])
def test_what_kind_the_shop_says_it_is(title: str, picture: str, expected: dict) -> None:
    assert harvest.stated_kind({"name": title, "imageUrl": PICTURES + picture}, "mfr-vallejo-shop") == expected
