# tools/acquisition/tests/test_paint_harvest_contested.py
"""One catalog identity, two store products: `add_enrich` in scripts/gen_paint_harvest.py.

`{Name}|{Set}` does not name one paint, and there are two ways it goes wrong:

- TWO PAINTS, ONE KEY. Vallejo's two Game Color blacks, Mr Hobby's two Light Blues. The product code
  tells them apart, so each entry is filed under `{Name}|{Set}|{code}`, which is the spelling
  `HarvestApplier.EntryFor` looks up first. A store product whose code singles out neither is
  withheld.
- TWO PRODUCTS, ONE PAINT. Green Stuff World's dipping inks in 17 ml and 60 ml. Either entry could put
  one bottle's barcode, photo and price on a record that is the other, so both are withheld.

Around that rule stand the two bridges that settle a collision themselves: bridge_monument matches by
code before it matches by name, and bridge_gsw routes its refused rows to `candidates`, because there
a missing match would fall through to the additions and mint a paint.

Imported by path: the bridge scripts are not part of the installed package (they run standalone
under `uv run --with pyyaml`), same as test_paint_harvest_gate.py.
"""
import importlib.util
import json
import sys
from collections import Counter
from pathlib import Path

import pytest
import yaml

REPO_ROOT = Path(__file__).resolve().parents[3]
SCRIPT = REPO_ROOT / "tools/acquisition/scripts/gen_paint_harvest.py"
HARVEST_DIR = REPO_ROOT / "data/paints/harvest"

CONTESTED = "contested identity ("


def _load():
    if not SCRIPT.exists():
        pytest.skip("gen_paint_harvest.py not present (package tested outside the monorepo)")
    spec = importlib.util.spec_from_file_location("gen_paint_harvest_contested", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


harvest = _load()


@pytest.fixture
def evidence(monkeypatch, tmp_path: Path):
    """Synthetic evidence, catalog and prior harvest; the REAL descriptors (see
    test_paint_harvest_gate.py -- `crossover_rule` is lru_cached on the source id, so a
    redirected SOURCES_DIR would leak into every other test in the session)."""
    monkeypatch.setattr(harvest, "EVIDENCE_DIR", tmp_path / "evidence")
    monkeypatch.setattr(harvest, "BRANDS_DIR", tmp_path / "brands")
    monkeypatch.setattr(harvest, "STORES_DIR", tmp_path / "stores")
    monkeypatch.setattr(harvest, "LISTS_DIR", tmp_path / "lists")
    monkeypatch.setattr(harvest, "OUT_DIR", tmp_path / "out")
    for name in ("evidence", "brands", "stores", "out"):
        (tmp_path / name).mkdir()

    def write(source_id: str, rows: list[dict]) -> None:
        directory = tmp_path / "evidence" / source_id
        directory.mkdir(parents=True, exist_ok=True)
        (directory / "observations.jsonl").write_text(
            "\n".join(json.dumps(r) for r in rows), encoding="utf-8"
        )

    def catalog(slug: str, paints: list[dict]) -> None:
        (tmp_path / "brands" / f"{slug}.yaml").write_text(
            yaml.safe_dump({"paints": paints}, sort_keys=False), encoding="utf-8"
        )

    write.catalog = catalog  # type: ignore[attr-defined]
    return write


def _committed(slug: str) -> dict:
    path = HARVEST_DIR / f"{slug}.yaml"
    if not path.exists():
        pytest.skip(f"data/paints/harvest/{slug}.yaml not generated")
    return (yaml.safe_load(path.read_text(encoding="utf-8")) or {}).get(slug) or {}


# --- detection and refusal --------------------------------------------------------------------


class TestASecondProductCannotTakeAnIdentity:
    def test_a_rival_sku_withholds_the_entry_that_had_already_landed(self) -> None:
        """The exact shape of the GSW dipping inks: the 60 ml row files first, the 17 ml row
        arrives second. First-wins kept the 60 ml ean AND left the key looking enriched."""
        out = harvest.BrandHarvest()
        assert out.add_enrich("Papyrus Dip|Dipping Inks", ean="8435646508412", sku="3481") is True
        assert out.add_enrich("Papyrus Dip|Dipping Inks", ean="8435646514208", sku="4214") is False
        assert out.enrich == {}
        assert list(out.contested) == ["Papyrus Dip|Dipping Inks"]

    def test_a_repeat_of_the_same_product_still_fills_blanks(self) -> None:
        """Two ROWS are not two products -- the rule keys on `sku`, not on call count.

        NOT justified by any live caller, and the docstring in add_enrich says so: measured over
        3,217 add_enrich calls across all nine bridges, ZERO keys are claimed twice under one
        sku. bridge_mrhobby does union a manufacturer range with a retailer snapshot, but INSIDE
        a single call (the manufacturer pass fills a `confirmed` dict the retailer pass reads),
        so it never claims a key twice either. This pins the rule that is correct, not a
        mechanism that exists.
        """
        out = harvest.BrandHarvest()
        assert out.add_enrich("Light Blue|Mr Color", sku="C20", sourceUrl="series") is True
        assert out.add_enrich("Light Blue|Mr Color", sku="C20", ean="4973028718201") is True
        assert out.enrich == {
            "Light Blue|Mr Color": {"sku": "C20", "sourceUrl": "series", "ean": "4973028718201"}
        }
        assert out.contested == {}

    def test_a_contested_key_stays_contested(self) -> None:
        """A third claim repeating a sku already seen must not reinstate the key -- `Orange|Fluor
        Metallic` is claimed by four GSW products, and the last of them (`Fluor Paint ORANGE`) is
        the one that would look like a clean single claim."""
        out = harvest.BrandHarvest()
        out.add_enrich("Orange|Fluor Metallic", ean="8435646516332", sku="4273")
        out.add_enrich("Orange|Fluor Metallic", ean="8435646524580", sku="5098")
        assert out.add_enrich("Orange|Fluor Metallic", ean="8435646516332", sku="4273") is False
        assert out.enrich == {}
        assert len(out.contested["Orange|Fluor Metallic"]) == 3

    def test_a_withheld_claim_is_reported_not_dropped(self) -> None:
        """`paint_rows` established the rule for gated rows: refusing and losing are different
        things. A key no bridge could settle still has to say so in the file."""
        out = harvest.BrandHarvest()
        out.add_enrich("Papyrus Dip|Dipping Inks", sku="3481", sourceUrl="a", source="gsw")
        out.add_enrich("Papyrus Dip|Dipping Inks", sku="4214", sourceUrl="b", source="gsw")
        candidates = out.to_yaml()["candidates"]
        assert candidates == [
            {"name": "Papyrus Dip", "sku": "3481", "url": "a", "source": "gsw",
             "reason": "contested identity (Papyrus Dip|Dipping Inks) -- 2 store products claim "
                       "it: 3481, 4214"},
            {"name": "Papyrus Dip", "sku": "4214", "url": "b", "source": "gsw",
             "reason": "contested identity (Papyrus Dip|Dipping Inks) -- 2 store products claim "
                       "it: 3481, 4214"},
        ]

    def test_reporting_is_idempotent(self) -> None:
        """`to_yaml` is called once per run today, and `contested_candidates` is derived rather
        than appended to `self.candidates` so that stays a fact about the design, not about the
        caller."""
        out = harvest.BrandHarvest()
        out.add_enrich("Papyrus Dip|Dipping Inks", sku="3481")
        out.add_enrich("Papyrus Dip|Dipping Inks", sku="4214")
        assert out.to_yaml() == out.to_yaml()
        assert out.candidates == []


# --- mode A vs mode B: whose collision is it, the store's or the catalog's? -------------------


def _catalog(tmp_path: Path, slug: str, paints: list[dict]):
    """A real `Catalog` over a synthetic brand file (BRANDS_DIR is monkeypatched by `evidence`).

    The dir is passed to `Catalog` explicitly: it moved into warhub_acquisition.paints.catalog to
    be shared with gen_set_contents.py, and takes its brands dir as an argument rather than reading
    a module constant that would have to encode the repo layout from inside the package.
    """
    (harvest.BRANDS_DIR / f"{slug}.yaml").write_text(
        yaml.safe_dump({"paints": paints}, sort_keys=False), encoding="utf-8"
    )
    return harvest.Catalog(slug, harvest.BRANDS_DIR)


class TestTheTwoModes:
    """Same collision at the key, opposite verdicts, decided by the CATALOG."""

    BLACKS = [
        {"name": "Black", "productCode": "72.051", "details": {"set": "Game Color"}},
        {"name": "Black", "productCode": "72.094", "details": {"set": "Game Color"}},
    ]

    def test_two_paints_under_one_name_each_get_the_entry_of_their_code(self, evidence, tmp_path: Path) -> None:
        out = harvest.BrandHarvest(_catalog(tmp_path, "vallejo", self.BLACKS))
        assert out.add_enrich("Black|Game Color", sku="72.051", imageUrl="a") is True
        assert out.add_enrich("Black|Game Color", sku="72.094", imageUrl="b") is True
        assert out.enrich == {
            "Black|Game Color|72.051": {"sku": "72.051", "imageUrl": "a"},
            "Black|Game Color|72.094": {"sku": "72.094", "imageUrl": "b"},
        }
        assert out.contested == {}

    def test_the_bridge_can_say_how_the_catalog_spells_the_code(self, evidence, tmp_path: Path) -> None:
        """The shop prints `C20`, the catalog holds `20`."""
        out = harvest.BrandHarvest(_catalog(tmp_path, "mr-hobby", [
            {"name": "Light Blue", "productCode": "20", "details": {"set": "Mr Color"}},
            {"name": "Light Blue", "productCode": "323", "details": {"set": "Mr Color"}},
        ]))
        assert out.add_enrich("Light Blue|Mr Color", code="20", sku="C20", ean="4973028535792") is True
        assert out.enrich == {"Light Blue|Mr Color|20": {"sku": "C20", "ean": "4973028535792"}}

    def test_mode_b_one_paint_two_products_is_refused(self, evidence, tmp_path: Path) -> None:
        """scale75's Titanium Grey: ONE `Titanium Grey|Artist Range` record, carrying no
        productCode, claimed by the Warfront bottle SW-40 and the Artist Range's own SART-60.
        Neither sku names it, so the entry would put one bottle's photo and price on whichever
        paint the C# finds -- the corruption Mode A does not have.

        HISTORICAL AS OF 2026-08-14, and kept deliberately. The committed catalog no longer holds
        this collision -- Warfront's record was spelled `Titanium Gray`, and correcting it gave
        SW-40 an in-set home of its own (see `test_no_bridge_lets_a_contested_key_leave_in_silence`
        and `bridge_scale75`). The catalog here is built by `_catalog` from the two lines below
        rather than read from disk, so this test is unaffected by that and remains the canonical
        worked example of Mode B: it is the MECHANISM being asserted, not the population.
        """
        catalog = _catalog(tmp_path, "scale75", [
            {"name": "Titanium Grey", "details": {"set": "Artist Range"}},
        ])
        out = harvest.BrandHarvest(catalog)
        assert out.add_enrich("Titanium Grey|Artist Range", sku="SW-40", priceEur=2.25) is True
        assert out.add_enrich("Titanium Grey|Artist Range", sku="SART-60", priceEur=3.72) is False
        assert out.enrich == {}
        assert list(out.contested) == ["Titanium Grey|Artist Range"]

    def test_a_code_that_singles_out_neither_paint_is_refused(self, evidence, tmp_path: Path) -> None:
        """And the refusal costs the two paints that are told apart nothing."""
        out = harvest.BrandHarvest(_catalog(tmp_path, "vallejo", self.BLACKS))
        assert out.add_enrich("Black|Game Color", sku="72.999", sourceUrl="u", source="s") is False
        assert out.add_enrich("Black|Game Color", sku="72.051", imageUrl="a") is True
        assert list(out.enrich) == ["Black|Game Color|72.051"]
        assert out.to_yaml()["candidates"] == [
            {"name": "Black", "sku": "72.999", "url": "u", "source": "s",
             "reason": "contested identity (Black|Game Color) -- several paints share it and this "
                       "code singles out none of them"}]

    def test_two_products_under_one_paints_code_are_refused(self, evidence, tmp_path: Path) -> None:
        """The second rule applies to a coded key as it does to a plain one."""
        out = harvest.BrandHarvest(_catalog(tmp_path, "vallejo", self.BLACKS))
        out.add_enrich("Black|Game Color", code="72.051", sku="72.051", imageUrl="17 ml")
        assert out.add_enrich("Black|Game Color", code="72.051", sku="72.051-60", imageUrl="60 ml") is False
        assert out.enrich == {}
        assert list(out.contested) == ["Black|Game Color|72.051"]

    def test_with_no_catalog_every_rival_claim_is_refused(self) -> None:
        """The default a bare `BrandHarvest()` gets. Mode A is a claim ABOUT THE CATALOG, so
        without one there is nothing to vouch that the C# would route these anywhere; refusing
        is the safe direction and the classes above rely on it."""
        out = harvest.BrandHarvest()
        assert out.add_enrich("Black|Game Color", sku="72.051") is True
        assert out.add_enrich("Black|Game Color", sku="72.094") is False
        assert out.enrich == {}

    def test_the_committed_vallejo_paints_that_share_a_name_all_have_their_photo(self) -> None:
        enrich = _committed("vallejo").get("enrich") or {}
        for key in ("Black|Game Color|72.051", "Black|Game Color|72.094",
                    "Green Grey|Model Color|70.886", "Green Grey|Model Color|70.971"):
            assert enrich[key].get("imageUrl"), key


# --- disambiguation: monument's code-first two-pass -------------------------------------------


def test_a_1_step_bottle_cannot_take_a_droppers_identity_by_name(evidence) -> None:
    """The live damage, reduced to two rows in the order the store publishes them.

    MPA-500's code is unknown to the catalog (which spells the 1-Step range MPA-5xx only once a
    harvest has minted it), so the old `match_code(...) or match_code(...) or match_name(name)`
    fell through to the NAME and hit the dropper. First-wins then made it permanent, and
    data/paints/brands/monument-pro-acryl.yaml:405-419 still shows the result: `Blue` carrying
    655368408984, a 22 ml 1-Step bottle's barcode, at the 1-Step's $6.00.
    """
    evidence.catalog("monument-pro-acryl", [
        {"name": "Blue", "productCode": "005",
         "details": {"set": "Monument Pro Acrylic Paints", "hex": "#1F4E9C"}},
    ])
    evidence("mfr-monument", [
        {"name": "PRO Acryl 1-Step 500 - Blue", "sku": "MPA-500", "ean": "655368408984",
         "url": "one-step", "priceUsd": 6.0, "hints": {"productType": "Paint Singles"}},
        {"name": "005-Pro Acryl Blue", "sku": "MPA-005", "ean": "628504411056",
         "url": "dropper", "priceUsd": 5.0, "hints": {"productType": "Paint Singles"}},
    ])
    out = harvest.bridge_monument()
    assert out.enrich == {
        "Blue|Monument Pro Acrylic Paints": {
            "sku": "MPA-005", "ean": "0628504411056", "sourceUrl": "dropper",
            "source": "mfr-monument", "priceUsd": 5.0,
        }
    }
    # And the displaced row is not lost either: it is a real product of a promoted range.
    assert [(a["name"], a["set"], a["productCode"]) for a in out.additions] == [
        ("Blue", "Pro Acryl 1-Step", "MPA-500")
    ]
    assert out.contested == {}


def test_a_code_match_owns_its_identity_even_when_the_ratchet_defers_it(evidence) -> None:
    """`previous_addition_codes` keeps a landed addition an addition, so a coded row can leave
    `enrich` empty for its key. It still OWNS that identity -- a same-named row from another
    range taking the slot it vacated is the same theft with an extra step. (MPA-005 then leaves
    as a candidate rather than an addition: monument promotes only the MPA-5xx and AMP- ranges.)
    """
    evidence.catalog("monument-pro-acryl", [
        {"name": "Blue", "productCode": "005",
         "details": {"set": "Monument Pro Acrylic Paints", "hex": "#1F4E9C"}},
    ])
    (harvest.OUT_DIR / "monument-pro-acryl.yaml").write_text(
        yaml.safe_dump({"monument-pro-acryl": {"additions": [{"productCode": "MPA-005"}]}}),
        encoding="utf-8",
    )
    evidence("mfr-monument", [
        {"name": "PRO Acryl 1-Step 500 - Blue", "sku": "MPA-500", "ean": "655368408984",
         "url": "one-step", "hints": {"productType": "Paint Singles"}},
        {"name": "005-Pro Acryl Blue", "sku": "MPA-005", "ean": "628504411056",
         "url": "dropper", "hints": {"productType": "Paint Singles"}},
    ])
    out = harvest.bridge_monument()
    assert out.enrich == {}
    assert [a["productCode"] for a in out.additions] == ["MPA-500"]
    assert [c["sku"] for c in out.candidates] == ["MPA-005"]


def test_the_committed_monument_entries_name_the_dropper_not_the_1_step() -> None:
    """The three flips, on the committed file -- pinned on the values that ARE the repair.

    `sku` alone is not enough and pinning only `sku` was a real hole: the whole damage is a
    1-Step bottle's EAN, photo and $6.00 price sitting on a dropper, so a regression that put
    0655368408984 back under sku MPA-005 would have passed. The barcode, the price and the image
    are asserted here; `Warm Yellow` is the control that never flipped.
    """
    data = _committed("monument-pro-acryl")
    enrich = data.get("enrich") or {}
    keys = ("Blue|Monument Pro Acrylic Paints", "Orange|Monument Pro Acrylic Paints",
            "Shadow Flesh|Monument Pro Acrylic Paints", "Warm Yellow|Monument Pro Acrylic Paints")
    assert {k: (enrich[k]["sku"], enrich[k]["ean"], enrich[k]["priceUsd"]) for k in keys} == {
        "Blue|Monument Pro Acrylic Paints": ("MPA-005", "0628504411056", 5.0),
        "Orange|Monument Pro Acrylic Paints": ("MPA-007", "0628504411070", 5.0),
        "Shadow Flesh|Monument Pro Acrylic Paints": ("MPA-042", "0628504411421", 5.0),
        "Warm Yellow|Monument Pro Acrylic Paints": ("MPA-072", "0628504411728", 5.0),
    }
    # The photo has to move too -- the dropper record still shows the 22 ml bottle otherwise.
    assert [enrich[k]["imageUrl"].rsplit("/", 1)[-1].split("?")[0] for k in keys] == [
        "MPA-005-Blue.png", "MPA-007-Orange.png", "MPA-042-ShadowFlesh.png",
        "MPA-072-WarmYellow.png",
    ]
    # And the three displaced barcodes are re-homed onto the 1-Step additions, not dropped.
    one_step = {a["productCode"]: a.get("ean") for a in (data.get("additions") or [])
                if a.get("set") == "Pro Acryl 1-Step"}
    assert sorted(one_step) == ["MPA-500", "MPA-501", "MPA-502", "MPA-503", "MPA-504", "MPA-505",
                                "MPA-506", "MPA-507", "MPA-508", "MPA-509", "MPA-510", "MPA-511"]
    assert (one_step["MPA-500"], one_step["MPA-511"], one_step["MPA-506"]) == (
        "0655368408984", "0655368429989", "0655368417375")


# --- routing: a GSW refusal must not mint a paint ---------------------------------------------


def test_each_bottle_of_an_ink_reaches_the_record_of_its_size(evidence) -> None:
    """The title states the size. The record may state it in its name or in `volumeMl`, and a bottle
    with no record yet is a new paint, not a claim on the other bottle."""
    evidence.catalog("green-stuff-world", [
        {"name": "Papyrus Dip", "details": {"set": "Dipping Inks", "hex": "#C9A227", "volumeMl": 60}},
        {"name": "Papyrus Dip 17 ml", "productCode": "4214",
         "details": {"set": "Dipping Inks", "hex": "", "volumeMl": 17}},
        {"name": "Azure Dip", "details": {"set": "Dipping Inks", "hex": "#0080FF", "volumeMl": 60}},
    ])
    evidence("mfr-greenstuffworld", [
        {"name": f"Dipping ink {ml} ml - {name}", "sku": sku, "url": sku, "hints": {"categorySlug": "dipping-inks"}}
        for name, ml, sku in [("PAPYRUS DIP", 60, "3481"), ("Papyrus Dip", 17, "4214"),
                              ("AZURE DIP", 60, "3500"), ("Azure Dip", 17, "4219")]
    ])
    out = harvest.bridge_gsw()
    assert {key: entry["sku"] for key, entry in out.enrich.items()} == {
        "Papyrus Dip|Dipping Inks": "3481", "Papyrus Dip 17 ml|Dipping Inks": "4214", "Azure Dip|Dipping Inks": "3500"}
    assert [(a["name"], a["productCode"]) for a in out.additions] == [("Azure Dip 17 ml", "4219")]
    assert out.candidates == []


def test_two_products_that_reach_one_gsw_paint_are_reported_not_published(evidence) -> None:
    """In bridge_gsw a missing match is not a refusal: it proposes a new paint. So a refusal has to be
    filed as a candidate."""
    evidence.catalog("green-stuff-world", [
        {"name": "Wonka Violet", "details": {"set": "Acrylic Colors", "hex": "#6B2C91"}},
    ])
    evidence("mfr-greenstuffworld", [
        {"name": title, "sku": sku, "url": sku, "hints": {"categorySlug": "opaque-acrylic-paints"}}
        for title, sku in [("Acrylic Color WONKA VIOLET", "1786"), ("Acrylic Paint - Wonka Violet", "9786")]
    ])
    out = harvest.bridge_gsw()
    assert (out.enrich, out.additions, out.contested) == ({}, [], {})
    assert [c["sku"] for c in out.candidates] == ["1786", "9786"]
    assert all(c["reason"].endswith("2 store products claim it: 1786, 9786") for c in out.candidates)


def test_a_gsw_paint_is_recognised_by_its_code_when_the_shop_words_its_name_otherwise(evidence) -> None:
    evidence.catalog("green-stuff-world", [
        {"name": "Gunmetal Grey", "productCode": "1860", "details": {"set": "Metallic Colors", "hex": "#AEB0AE"}},
    ])
    evidence("mfr-greenstuffworld", [
        {"name": "Metallic Paint GUN METAL GREY", "sku": "1860", "url": "u", "hints": {"categorySlug": "metallic-paints"}},
    ])
    out = harvest.bridge_gsw()
    assert (list(out.enrich), out.additions) == (["Gunmetal Grey|Metallic Colors"], [])


def test_an_uncontested_new_colour_still_becomes_an_addition(evidence) -> None:
    """The control. Without it the test above passes just as well with additions switched off,
    and GSW's 161 additions are the reason this bridge has a catalog role at all."""
    evidence.catalog("green-stuff-world", [
        {"name": "Papyrus Dip", "productCode": None,
         "details": {"set": "Dipping Inks", "hex": "#C9A227"}},
    ])
    evidence("mfr-greenstuffworld", [
        {"name": "Dipping ink 17 ml - Nude Skin Dip", "sku": "4230", "ean": "8435646514307",
         "url": "u", "priceEur": 2.125, "hints": {"categorySlug": "dipping-inks"}},
    ])
    out = harvest.bridge_gsw()
    assert out.enrich == {}
    assert [(a["name"], a["set"], a["productCode"]) for a in out.additions] == [
        ("Nude Skin Dip 17 ml", "Dipping Inks", "4230")
    ]


def test_a_refused_gsw_row_is_never_also_published() -> None:
    data = _committed("green-stuff-world")
    published = {str(e.get("sku")) for e in (data.get("enrich") or {}).values()}
    published |= {str(a.get("productCode")) for a in (data.get("additions") or [])}
    refused = [c for c in (data.get("candidates") or []) if str(c.get("reason", "")).startswith(CONTESTED)]
    assert [c for c in refused if str(c.get("sku")) in published] == []


# --- the invariant across every bridge ---------------------------------------------------------


def test_no_bridge_lets_a_contested_key_leave_in_silence() -> None:
    """Whatever a bridge does about a collision, the file must still say it happened: a key
    `add_enrich` withheld is absent from `enrich` and present in the candidates.

    The census is a tripwire. One key is withheld today: Vallejo's Viking Grey 72.483 is recorded
    twice under one code (two formulas, see PaintBuilder.cs), so its page cannot say which of the two
    it shows. A new one is a finding. Look whether the loser's real home is in the catalog under a
    spelling the join cannot see, as scale75's Titanium Grey was, or whether a paint is missing.
    """
    if not (REPO_ROOT / "data/evidence/products").exists():
        pytest.skip("no repo data directory found (package built/tested outside the monorepo)")
    withheld = []
    for slug, bridge in harvest.BRIDGES.items():
        out = bridge()
        data = out.to_yaml()
        reasons = Counter(str(c.get("reason") or "") for c in (data.get("candidates") or []))
        for key in out.contested:
            withheld.append((slug, key))
            assert key not in (data.get("enrich") or {}), f"{slug}: {key} withheld yet emitted"
            assert any(key in reason for reason in reasons), f"{slug}: {key} vanished silently"
    assert withheld == [("vallejo", "Viking Grey|Xpress Color Intense")]


def test_every_row_a_bridge_is_given_is_accounted_for() -> None:
    """A row that becomes neither an entry nor an addition is reported with its reason.

    Skipping one without a word is how 200 AK paints and all of Army Painter's Historical range
    stayed out of the archive unnoticed. p3 is left out because its source is a store of products,
    where the paints are the exception.
    """
    if not (REPO_ROOT / "data/evidence/products").exists():
        pytest.skip("no repo data directory found (package built/tested outside the monorepo)")
    silent = {slug: [(source, row.get("sku"), row.get("name")) for source, row in rows[:5]]
              for slug, bridge in harvest.BRIDGES.items() if slug != "p3"
              if (rows := bridge().unreported())}
    assert silent == {}
