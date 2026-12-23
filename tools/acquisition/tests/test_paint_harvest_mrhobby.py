"""Unit tests for the Mr Hobby range parser in scripts/gen_paint_harvest.py.

The bridge scripts are not part of the installed package (they run standalone under
`uv run --with pyyaml`), so they are imported by path. Only the fiddly part is pinned here:
mr-hobby.com prints its product numbers as free-text ranges typed by a CMS in two scripts,
and every barcode this bridge plants depends on expanding them correctly.
"""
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
    ("raw", "expected"),
    [
        # The plain case, and the one that carries 189 paints.
        ("C1~C189", ["C1", "C2", "C3"]),
        ("MC211~219", ["MC211", "MC212", "MC213", "MC214", "MC215", "MC216", "MC217", "MC218", "MC219"]),
        # Padding follows the range's own lower bound, per range.
        ("WP01-05", ["WP01", "WP02", "WP03", "WP04", "WP05"]),
        ("HCR1~3", ["HCR1", "HCR2", "HCR3"]),
        # Fullwidth tilde, ideographic comma, katakana middle dot, slash -- all real CMS input.
        ("CV01～03", ["CV01", "CV02", "CV03"]),
        ("T106・T108", ["T106", "T108"]),
        ("WCT101/WCT102", ["WCT101", "WCT102"]),
        # The prefix carries across groups once the site stops repeating it.
        ("XAC01,02", ["XAC01", "XAC02"]),
        ("NGA01～20、201～204", ["NGA01", "NGA20", "NGA201", "NGA204"]),
        # A group may reintroduce its own prefix mid-string.
        ("S1~151・SJ01・02", ["S1", "S151", "SJ01", "SJ02"]),
    ],
)
def test_expand_covers_the_site_formats(raw: str, expected: list[str]) -> None:
    codes = harvest.mrhobby_expand(raw)
    assert codes is not None
    assert set(expected) <= set(codes)


def test_expand_spans_are_complete_and_ordered() -> None:
    codes = harvest.mrhobby_expand("H1~110,151,301~340,511~515")
    assert len(codes) == 110 + 1 + 40 + 5
    assert codes[:2] == ["H1", "H2"] and codes[-1] == "H515"


@pytest.mark.parametrize("raw", ["LG", "GGX", "", None, "C1~D5"])
def test_expand_refuses_what_is_not_a_code_range(raw: str | None) -> None:
    """Letter-only product numbers and mixed-prefix spans must fail, not guess -- an unparsed
    row becomes a candidate a human reads, a wrongly-parsed one becomes a wrong barcode."""
    assert harvest.mrhobby_expand(raw) is None


def test_code_forms_prefer_the_alias() -> None:
    """C38 is Mr.COLOR 38. The base also keeps a "Mr Color Modulation Set" copy under C38, so
    the bare form must be tried first or the barcode lands on the set copy."""
    assert harvest.mrhobby_code_forms("C38")[0] == "38"
    assert "C38" in harvest.mrhobby_code_forms("C38")


def test_code_forms_drop_the_alias_when_uncorroborated() -> None:
    """A retailer sku alone cannot justify dropping a prefix: aztoyhobby lists MC124 but the
    manufacturer publishes only MC211~219, and bare 124 is an unrelated Mr Color paint."""
    assert harvest.mrhobby_code_forms("MC124", alias_ok=False) == ["MC124"]
    assert "124" in harvest.mrhobby_code_forms("MC124", alias_ok=True)


def test_canonical_ignores_padding() -> None:
    assert harvest.mrhobby_canonical("NGA01") == harvest.mrhobby_canonical("NGA1") == "NGA1"


@pytest.mark.parametrize(
    ("value", "ok"),
    [
        ("4973028535600", True),   # Mr.COLOR C1, live-verified JAN
        ("4973028535601", False),  # last digit off by one
        ("497302853560", False),   # 12 digits
        ("49730285356OO", False),
        (None, False),
    ],
)
def test_ean13_check_digit(value: str | None, ok: bool) -> None:
    assert harvest.ean13_ok(value) is ok


def _bridge(tmp_path, monkeypatch):
    """The bridge over a small catalog, list, shop and site."""
    for name in ("brands", "lists", "stores"):
        (tmp_path / name).mkdir()
    (tmp_path / "brands" / "mr-hobby.yaml").write_text(
        "paints:\n"
        "- {name: MS Red, productCode: UG4, details: {set: Mr Color Gundam Color}}\n"
        "- {name: Rosy Peach, productCode: CL07, details: {set: Mr Color Lascivus}}\n", encoding="utf-8")
    (tmp_path / "lists" / "mr-hobby.yaml").write_text(
        "mr-hobby:\n"
        "  lists: [{title: List, url: 'https://maker/list'}]\n"
        "  ranges:\n"
        "  - {set: Mr Color Lascivus, volumeMl: 18, paints: {CL07: {name: Rosy Peach, finish: Gloss}}}\n"
        "  - {set: Acrysion Classy, volumeMl: 18, paints: {NF06: {name: Cassis Pink, finish: Matte}}}\n"
        "  - {set: Flesh Set, volumeMl: 18, soldSeparately: false, paints: {BC01: {name: Pale Orange}}}\n"
        "  finishes: {Satin: [UG4, UG99]}\n", encoding="utf-8")
    (tmp_path / "stores" / "mr-hobby.yaml").write_text(
        "mr-hobby:\n"
        "  items:\n"
        "  - {sku: GUNZE-UG-04, ean: '4973028716009', name: Červená, url: 'https://other/ug04', store: other}\n"
        "  - {sku: UG04, ean: '4973028935684', name: MS Red, url: 'https://shop/ug04', store: aztoyhobby}\n"
        "  - {sku: NH06, ean: '4973028507645', name: Cassis Pink, url: 'https://shop/nf06', store: shop}\n"
        "  - {sku: CL07, ean: '4973028505697', name: Rosy Peach, url: 'https://shop/cl07', store: shop}\n"
        "  - {sku: GM01, ean: '4973028635270', name: A marker, url: 'https://shop/gm01', store: shop}\n", encoding="utf-8")
    monkeypatch.setattr(harvest, "BRANDS_DIR", tmp_path / "brands")
    monkeypatch.setattr(harvest, "LISTS_DIR", tmp_path / "lists")
    monkeypatch.setattr(harvest, "STORES_DIR", tmp_path / "stores")
    monkeypatch.setattr(harvest, "paint_rows", lambda source_id, out: [
        {"name": "G COLOR", "sku": "UG01-04", "url": "https://maker/ug"},
        {"name": "ACRYSION", "sku": "NF06", "url": "https://maker/nf"}])
    return harvest.bridge_mrhobby()


def test_the_makers_list_adds_paints_and_states_finishes(tmp_path, monkeypatch) -> None:
    out = _bridge(tmp_path, monkeypatch)

    # A paint the catalog has: the sheen from the list and the barcode from the shop are one claim,
    # and a code the catalog lacks states nothing.
    assert list(out.enrich) == ["MS Red|Mr Color Gundam Color"]
    entry = out.enrich["MS Red|Mr Color Gundam Color"]
    assert (entry["finish"], entry["ean"], entry["sourceUrl"]) == ("Satin", "4973028935684", "https://maker/ug")
    # The bottle sold in Europe has a barcode of its own.
    assert entry["additionalEans"] == ["4973028716009"]

    # Every listed paint is an addition each run, also one an earlier run brought in; the shop's own
    # number for Cassis Pink is wrong, and a barcode with a bad check digit is refused.
    added = {a["productCode"]: a for a in out.additions}
    assert set(added) == {"CL07", "NF06", "BC01"}
    assert added["NF06"] == {"name": "Cassis Pink", "set": "Acrysion Classy", "productCode": "NF06",
                             "ean": "4973028507645", "volumeMl": 18, "finish": "Matte",
                             "sourceUrl": "https://maker/nf", "source": "mr-hobby-colour-list"}
    assert "ean" not in added["CL07"]
    assert added["BC01"]["soldSeparately"] is False

    assert {c["sku"]: c["reason"].split(" (")[0] for c in out.candidates} == {
        "UG01-04": "codes of a known range absent from catalog: UG01, UG02, UG03",
        "CL07": "rejected barcode 4973028505697",
        "GM01": "store-only code",
    }


def test_the_committed_list_names_each_paint_once() -> None:
    """data/paints/lists/mr-hobby.yaml is typed by hand, and one code in two places would be two paints,
    or one paint with two finishes."""
    listed = harvest.read_maker_list("mr-hobby")
    codes = [code for group in listed["ranges"] for code in group["paints"]]
    codes += [code for group in listed["finishes"].values() for code in group]
    canonical = [harvest.mrhobby_canonical(code) for code in codes]
    assert sorted(c for c in set(canonical) if canonical.count(c) > 1) == []

    finishes = {paint.get("finish") for group in listed["ranges"] for paint in group["paints"].values()}
    assert finishes | set(listed["finishes"]) == {None, "Gloss", "Satin", "Matte", "Metallic"}
