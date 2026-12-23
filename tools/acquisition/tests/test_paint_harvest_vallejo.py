# tools/acquisition/tests/test_paint_harvest_vallejo.py
"""Vallejo's two sources in scripts/gen_paint_harvest.py: the former site, and its shop.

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
    for name in ("EVIDENCE_DIR", "BRANDS_DIR", "OUT_DIR"):
        (tmp_path / name).mkdir()
        monkeypatch.setattr(harvest, name, tmp_path / name)

    def run(former_rows: list[dict], shop_rows: list[dict], paints: list[tuple[str, str, str]] = ()):
        for source, rows in (("mfr-vallejo", former_rows), ("mfr-vallejo-shop", shop_rows)):
            folder = tmp_path / "EVIDENCE_DIR" / source
            folder.mkdir(exist_ok=True)
            (folder / "observations.jsonl").write_text("\n".join(map(json.dumps, rows)), encoding="utf-8")
        (tmp_path / "BRANDS_DIR/vallejo.yaml").write_text(json.dumps({"paints": [
            {"name": n, "productCode": c, "details": {"set": s}} for n, s, c in paints]}), encoding="utf-8")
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
