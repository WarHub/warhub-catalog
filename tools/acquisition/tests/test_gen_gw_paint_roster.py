# tools/acquisition/tests/test_gen_gw_paint_roster.py
"""scripts/gen_gw_paint_roster.py: the GW paint roster, one rule of spec #252 at a time.

Every test builds a few rows of SYNTHETIC evidence -- trade observations, register events and
storefront rows shaped like the committed ones -- and asks the generator what it makes of them. The
codes and barcodes are made up (`991...` ROW/unsplit, `561...` JUC, `802...` ROE; barcodes start
`000`, or lie far above any GW has used, `barcode`) and no row carries a price. The last test is the other half: the committed rosters, when
they exist, are exactly what the generator writes from the committed evidence.

Imported by path: the script runs standalone under `uv run --with pyyaml` and is not part of the
installed package (tests/test_paint_harvest_gate.py is the canonical example of the pattern).
"""
import importlib.util
import json
import random
import sys
from pathlib import Path

import pytest
import yaml

REPO_ROOT = Path(__file__).resolve().parents[3]
REPO_DATA = REPO_ROOT / "data"
SCRIPT = REPO_ROOT / "tools/acquisition/scripts/gen_gw_paint_roster.py"

CITADEL = "citadel-colour"
WARHAMMER = "warhammer-colour"


def _load():
    if not SCRIPT.exists():
        pytest.skip("gen_gw_paint_roster.py not present (package tested outside the monorepo)")
    spec = importlib.util.spec_from_file_location("gen_gw_paint_roster_under_test", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


roster = _load()


# --- synthetic evidence --------------------------------------------------------------------------


def trade(code, name, ssc, *, ean=None, archived=False, **hints):
    """One mfr-gw-trade observation."""
    row = {"key": f"mfr-gw-trade:{code}", "sku": code, "name": name, "archived": archived, "hints": {"sscCode": ssc, **hints}}
    if ean:
        row["ean"] = ean
    return row


def code_map(code, name, ssc, region, *, supersedes=(), **kwargs):
    """A new SKU of the Warhammer Colour code map: sheet `Paint`, GW's `Type`, the `Original SKU`."""
    hints = {"sheets": ["Paint"], "tradeType": region}
    if supersedes:
        hints["supersedes"] = [{"productCode": old} for old in supersedes]
    return trade(code, name, ssc, **hints, **kwargs)


def tone_pro_row(code, name, ssc, **kwargs):
    """A row of the Tone Pro codes workbook: sheet `Paint`, no `Type`, no `Original SKU`."""
    return trade(code, name, ssc, sheets=["Paint"], **kwargs)


def event(kind, date, code, description="", *, ssc=None, old=None, old_ssc=None, ean=None):
    """One register.jsonl event. A code change keeps its SSC unless told otherwise, as GW's do
    (159 of 159 paint code changes, 2020-2026)."""
    row = {"event": kind, "date": date, "unitCode": code, "description": description, "workbook": "InsertDelete_test.xlsx"}
    if ssc:
        row["ssc"] = ssc
    if old:
        row["oldUnitCode"] = old
        if old_ssc or ssc:
            row["oldSsc"] = old_ssc or ssc
    if ean:
        row["ean"] = ean
    return row


def listing(pim, name, line, *, miss=0, family="Red", first_seen="2026-12-05", last_seen="2026-12-19", **hints):
    """One mfr-gw-webstore-paints observation (no price: the roster never reads one)."""
    lines = [line] if isinstance(line, str) else list(line)
    h = {"category": "paint", "line": lines[0], "lines": lines, **hints}
    if family:
        h["colourFamily"] = family
    return {
        "key": f"mfr-gw-webstore-paints:{pim}",
        "sku": pim,
        "name": name,
        "missStreak": miss,
        "firstSeen": first_seen,
        "lastSeen": last_seen,
        "imageUrl": f"https://example.invalid/{pim}.jpg",
        "hints": h,
    }


def run(trade_rows=(), register=(), storefront=(), shops=(), archive=()):
    return roster.build(roster.Evidence(list(trade_rows), list(register), list(storefront), list(shops), list(archive)))


def barcode(number):
    """A valid barcode in GW's block, far above any GW has used: `barcode(1) < barcode(2)`."""
    digits = f"501192199{number:03d}"
    return digits + str(-sum(int(d) * (3 if i % 2 else 1) for i, d in enumerate(digits)) % 10)


def shop(source, name, ean, sku=None):
    """One GW row of a shop's product ledger."""
    return {"key": f"{source}:{name}", "manufacturer": "games-workshop", "name": name, "sku": sku, "ean": ean}


def page(code, name, *, path="page", **hints):
    """A page of GW's former webstore, as the archive has it."""
    return {"key": f"arc-gw-webstore:/en-GB/{path}", "sku": code, "name": name, "url": f"https://example.invalid/en-GB/{path}", "hints": hints}


def release(result, brand, key):
    found = [r for r in result.releases if r.brand == brand and r.key == key]
    assert len(found) == 1, f"{brand} {key} not in {[(r.brand, r.key) for r in result.releases]}"
    return found[0]


def keys(result):
    return sorted((r.brand, r.key) for r in result.releases)


def rendered(result) -> dict:
    return {slug: yaml.safe_load(text) for slug, text in roster.render(result).items()}


def rendered_release(result, brand, key) -> dict:
    return next(r for r in rendered(result)[brand]["releases"] if r["releaseKey"] == key)


def lines(result, key) -> list[str]:
    return result.report.as_dict()["lines"].get(key, [])


# An unrelated storefront row: "storefront evidence exists" without listing the paint under test.
ELSEWHERE = listing("99100009999", "Base: Somewhere Else", "Base", ean=None)
ELSEWHERE_TRADE = trade("99100009999", "BASE: SOMEWHERE ELSE (12ML) (6-PACK)", "21-99", volumeMl=12)

RED = "99100000101"
RED_ROW = "99100000201"
RED_JUC = "56100000201"


def red_relabel(**storefront_hints):
    """Test Red (Layer 22-01): a Citadel code and its Warhammer Colour ROW + JUC relabel."""
    trade_rows = [
        trade(RED, "LAYER: TEST RED (12ML) (6-PACK)", "22-01", ean="0000000000101", volumeMl=12),
        code_map(RED_ROW, "L: TEST RED 12ML ROW X6", "22-01", "ROW", supersedes=[RED], ean="0000000000201", volumeMl=12),
        code_map(RED_JUC, "L: TEST RED 12ML JUC X6", "22-01", "JUC", supersedes=[RED], ean="0000000000202", volumeMl=12),
    ]
    storefront = [listing(RED_ROW, "Layer: Test Red", "Layer", imageCodes={"row": RED_ROW, "juc": RED_JUC}, **storefront_hints)]
    return trade_rows, storefront


# --- the script's contract -----------------------------------------------------------------------


def test_the_script_declares_the_evidence_it_reads(tmp_path: Path) -> None:
    assert roster.EVIDENCE_SOURCES == ("mfr-gw-trade", "mfr-gw-webstore-paints")
    products = tmp_path / "evidence" / "products"
    for source, name in (("mfr-gw-trade", "observations.jsonl"), ("mfr-gw-trade", "register.jsonl"), ("mfr-gw-webstore-paints", "observations.jsonl")):
        (products / source).mkdir(parents=True, exist_ok=True)
        (products / source / name).write_text(json.dumps({"source": source, "file": name}) + "\n", encoding="utf-8")
    evidence = roster.load_evidence(tmp_path)
    assert evidence.trade == [{"source": "mfr-gw-trade", "file": "observations.jsonl"}]
    assert evidence.register == [{"source": "mfr-gw-trade", "file": "register.jsonl"}]
    assert evidence.storefront == [{"source": "mfr-gw-webstore-paints", "file": "observations.jsonl"}]
    assert roster.load_evidence(tmp_path / "nowhere") == roster.Evidence([], [], [])


# --- SKU universe and set ------------------------------------------------------------------------


def test_only_codes_with_a_paint_ssc_prefix_are_paints() -> None:
    result = run(
        trade_rows=[
            trade("99100000301", "BASE: TEST BLUE (12ML) (6-PACK)", "21-02", volumeMl=12),
            trade("99100000302", "PAINT SET: TEST STARTER SET", "60-10"),
            trade("99100000303", "TEST BRUSH (M)", "63-04"),
            trade("1234", "NOT A UNIT CODE", "21-03"),
        ],
        register=[event("insert", "2021-01-11", "99100000304", "CONTRAST: TEST GREEN (18ML) (6-PACK)", ssc="29-70")],
    )
    assert keys(result) == [(CITADEL, "gw:21-02/base/12ml"), (CITADEL, "gw:29-70/contrast/18ml")]


def test_a_suffixed_ssc_is_its_colours_and_the_code_joins_that_release() -> None:
    """GW's register gives Retributor Armour spray's 6-pack 99209999044 (deleted 2020-11-30) the
    SSC 62-25-99: a code-only variant of 62-25's spray (spec #252 decision 0.3), not a lineage of
    its own."""
    result = run(
        trade_rows=[trade("99200005501", "TEST ARMOUR SPRAY (UK/ROW) (6-PK)", "62-55", volumeMl=400)],
        register=[event("delete", "2020-11-30", "99200005500", "TEST ARMOUR SPRAY (6-PACK)", ssc="62-55-99")],
    )
    (only,) = result.releases
    assert (only.key, only.lineage, [s.code for s in only.skus]) == ("gw:62-55/spray/400ml", "gw:62-55", ["99200005500", "99200005501"])
    assert lines(result, "ssc_suffix_dropped") == ["99200005500: 62-55-99 -> 62-55"]
    assert lines(result, "ssc_unusual_shape") == []


def test_a_code_stated_with_its_colours_ssc_and_a_suffixed_one_is_placed_but_two_colours_are_refused() -> None:
    result = run(
        trade_rows=[
            trade("99200005601", "TEST GOLD SPRAY (6-PACK)", "62-56", volumeMl=400),
            trade("99200005602", "TEST SILVER SPRAY (6-PACK)", "62-57", volumeMl=400),
        ],
        register=[
            event("delete", "2020-11-30", "99200005601", "TEST GOLD SPRAY (6-PACK)", ssc="62-56-99"),
            event("delete", "2020-11-30", "99200005602", "TEST SILVER SPRAY (6-PACK)", ssc="62-58"),
        ],
    )
    assert keys(result) == [(CITADEL, "gw:62-56/spray/400ml")]
    assert lines(result, "ssc_conflicts") == ["99200005602: 62-57, 62-58"]


def test_an_ssc_of_any_other_shape_is_kept_as_gw_wrote_it_and_reported() -> None:
    result = run(trade_rows=[trade("99200005701", "TEST BRONZE SPRAY (6-PACK)", "62-5A", volumeMl=400)])
    assert keys(result) == [(CITADEL, "gw:62-5A/spray/400ml")]
    assert lines(result, "ssc_unusual_shape") == ["99200005701: 62-5A"]


@pytest.mark.parametrize(
    ("prefix", "expected"),
    [("20", "Tone Pro"), ("21", "Base"), ("22", "Layer"), ("23", "Dry"), ("24", "Shade"), ("27", "Technical"), ("28", "Air"), ("29", "Contrast"), ("62", "Spray")],
)
def test_a_code_that_states_no_range_takes_its_set_from_the_ssc_prefix(prefix: str, expected: str) -> None:
    result = run(trade_rows=[trade("99100000401", "TEST COLOUR (6-PACK)", f"{prefix}-01")])
    (only,) = result.releases
    assert only.set == expected


def test_a_codes_own_range_statement_beats_its_ssc_prefix() -> None:
    """Hexwraith Flame kept its Technical SSC (27-20) when it moved to Contrast in July 2022."""
    result = run(
        trade_rows=[
            code_map("99100000502", "C: HEXWRAITH FLAME 18ML ROW X6", "27-20", "ROW", supersedes=["99100000501"], volumeMl=18),
        ],
        register=[
            event("delete", "2022-06-13", "99100000500", "TECHNICAL: HEXWRAITH FLAME (24ML) (6-PACK)", ssc="27-20"),
            event("insert", "2022-07-04", "99100000501", "CONTRAST: HEXWRAITH FLAME (18ML) (6-PACK)", ssc="27-20"),
        ],
        storefront=[listing("99100000502", "Contrast: Hexwraith Flame", "Contrast")],
    )
    assert keys(result) == [
        (CITADEL, "gw:27-20/contrast/18ml"),
        (CITADEL, "gw:27-20/technical/24ml"),
        (WARHAMMER, "gw:27-20/contrast/18ml"),
    ]
    assert lines(result, "set_differs_from_ssc_prefix") == ["99100000501 27-20: Contrast", "99100000502 27-20: Contrast"]


def test_the_trade_category_states_a_range_and_never_a_brand() -> None:
    """GW's April 2025 unit-barcode list says `Paint - WH Colour - <Range>` on Citadel codes."""
    result = run(
        trade_rows=[
            trade("99100000601", "HEXOS PALESUN (6-PACK)", "23-01", tradeCategory="Paint - WH Colour - Dry", volumeMl=12),
            trade("99100000602", "TEST VARNISH (UK/ROW) (6-PK)", "62-03", tradeCategory="Spray - Technical", volumeMl=400),
        ]
    )
    assert keys(result) == [(CITADEL, "gw:23-01/dry/12ml"), (CITADEL, "gw:62-03/spray/400ml")]


def test_disagreeing_range_statements_are_reported_and_the_storefront_wins() -> None:
    result = run(
        trade_rows=[trade("99100000701", "BASE: TEST ORANGE (12ML) (6-PACK)", "22-07", volumeMl=12)],
        storefront=[listing("99100000701", "Layer: Test Orange", "Layer")],
    )
    assert keys(result) == [(CITADEL, "gw:22-07/layer/12ml")]
    assert lines(result, "set_statement_conflicts") == [
        "99100000701 22-07: [('description', 'Base'), ('storefront', 'Layer')]"
    ]


@pytest.mark.parametrize(
    "rows",
    [
        pytest.param([tone_pro_row("99100000801", "TN: TEST VOID 1 12ML ROW", "20-001", volumeMl=12)], id="ssc-prefix-and-workbook"),
        pytest.param([tone_pro_row("99100000802", "TE:BLENDING MEDIUM 18ML ROW", "27-37", volumeMl=18)], id="workbook-row-with-a-technical-ssc"),
    ],
)
def test_tone_pro_is_a_set_of_warhammer_colour(rows) -> None:
    (only,) = run(trade_rows=rows).releases
    assert (only.brand, only.set) == (WARHAMMER, "Tone Pro")


def test_a_storefront_row_filed_under_tone_pro_makes_its_code_tone_pro() -> None:
    """The two Tech Pro mediums: storefront lines [Technical, Tone Pro], SSC 27-."""
    result = run(
        trade_rows=[trade("99100000803", "TE:SHADING MEDIUM 18ML ROW", "27-40", volumeMl=18)],
        storefront=[listing("99100000803", "Tech Pro: Shading Medium", ["Technical", "Tone Pro"], family=None)],
    )
    (only,) = result.releases
    assert (only.brand, only.key, only.name) == (WARHAMMER, "gw:27-40/tone-pro/18ml", "Shading Medium")


# --- brand ---------------------------------------------------------------------------------------


def test_brand_follows_the_code_map_the_tone_pro_workbook_and_the_2026_label() -> None:
    result = run(
        trade_rows=[
            trade("99100000901", "LAYER: TEST TAN (12ML) (6-PACK)", "22-09", volumeMl=12),
            code_map("99100000902", "Shade: Test Green (18Ml) (6 Pack)", "24-09", "ROW", volumeMl=18),  # old-style text, code-map row
            tone_pro_row("99100000903", "TN: TEST SKIN 2 12ML ROW", "20-002", volumeMl=12),
            # a code-map row whose `Type` was not captured (the 2026-12-17 evidence): its `Original SKU` is enough
            trade("99100000905", "Shade: Test Kroak (18Ml) (6 Pack)", "24-05", sheets=["Paint"], supersedes=[{"productCode": "99100000906"}], volumeMl=18),
        ],
        register=[event("insert", "2026-04-20", "99100000904", "L: TEST FUR 12ML ROW X6", ssc="22-10")],
    )
    assert {s.code: r.brand for r in result.releases for s in r.skus} == {
        "99100000901": CITADEL,
        "99100000902": WARHAMMER,
        "99100000903": WARHAMMER,
        "99100000904": WARHAMMER,
        "99100000905": WARHAMMER,
    }


def test_a_code_map_row_with_an_original_sku_and_no_type_is_a_relabel_not_tone_pro() -> None:
    """The 2026-12-17 evidence carried no `Type`: a `Paint`-sheet row that names its Original SKU is
    still a new SKU of the Warhammer Colour code map, and keeps the range it states."""
    result = run(
        trade_rows=[
            trade("99100000951", "SHADE: TEST KROAK (18ML) (6-PACK)", "24-51", volumeMl=18),
            trade("99100000952", "Shade: Test Kroak (18Ml) (6 Pack)", "24-51", sheets=["Paint"], supersedes=[{"productCode": "99100000951"}], volumeMl=18),
        ]
    )
    wh = release(result, WARHAMMER, "gw:24-51/shade/18ml")
    assert [(s.code, s.set, s.region) for s in wh.skus] == [("99100000952", "Shade", None)]
    assert wh.supersedes == [(release(result, CITADEL, "gw:24-51/shade/18ml"), "relabel")]


def test_a_tone_pro_label_on_a_description_makes_the_code_tone_pro_whatever_else_is_stated() -> None:
    result = run(
        trade_rows=[trade("99100000961", "TN: TEST SKIN 3 12ML ROW", "27-61", volumeMl=12)],
        storefront=[listing("99100000961", "Technical: Test Skin 3", "Technical")],
    )
    (only,) = result.releases
    assert (only.brand, only.key) == (WARHAMMER, "gw:27-61/tone-pro/12ml")


def test_a_bracketed_regional_edition_is_citadel_and_reported_as_what_a_bare_token_would_misfile() -> None:
    """The 2020-2022 regional sprays: `(UK/ROW)`, and White Scar's `(6-PACK) (ROW)`."""
    result = run(
        trade_rows=[
            trade("99100001001", "TEST BLACK SPRAY PAINT (UK/ROW) (6-PK)", "62-02", volumeMl=400),
            trade("99100001002", "TEST WHITE SPRAY PAINT (6-PACK) (ROW)", "62-36", volumeMl=400),
        ]
    )
    assert [(r.brand, r.skus[0].region) for r in result.releases] == [(CITADEL, "ROW"), (CITADEL, "ROW")]
    assert lines(result, "brand_rule_bare_token_would_misfile") == [
        "99100001001 62-02: TEST BLACK SPRAY PAINT (UK/ROW) (6-PK)",
        "99100001002 62-36: TEST WHITE SPRAY PAINT (6-PACK) (ROW)",
    ]


def test_every_code_the_brand_rule_files_against_other_evidence_is_reported() -> None:
    """A tile showing a ROW/JUC pair shows a Warhammer Colour pot; a code GW started before the
    rebrand was announced is not one. The rule is what gets fixed, so each is listed."""
    result = run(
        trade_rows=[
            trade("99100001101", "LAYER: TEST PINK (12ML) (6-PACK)", "22-11", volumeMl=12),
            code_map("99100001102", "L: TEST LIME 12ML ROW X6", "22-12", "ROW", volumeMl=12),
        ],
        register=[event("insert", "2025-01-06", "99100001102", "L: TEST LIME 12ML ROW X6", ssc="22-12")],
        storefront=[listing("99100001101", "Layer: Test Pink", "Layer", imageCodes={"row": "99100001101", "juc": "56100001101"})],
    )
    assert lines(result, "brand_rule_exceptions") == [
        "99100001101 Layer: Test Pink: rule says citadel-colour, the storefront tile shows warhammer-colour",
        "99100001102: rule says warhammer-colour, GW started it on 2025-01-06",
    ]


# --- release grouping, volume and region ---------------------------------------------------------


def test_volume_comes_from_the_trade_hint_the_description_or_the_storefront() -> None:
    result = run(
        trade_rows=[
            trade("99100001201", "BASE: TEST ONE", "21-12", volumeMl=12),
            trade("99100001202", "SHADE: TEST TWO (24ML) (6-PACK)", "24-12"),
            trade("99100001203", "TEST THREE", "28-12"),
        ],
        storefront=[listing("99100001203", "Air: Test Three", "Air", volumeMl=24, volumeSource="image")],
    )
    assert keys(result) == [(CITADEL, "gw:21-12/base/12ml"), (CITADEL, "gw:24-12/shade/24ml"), (CITADEL, "gw:28-12/air/24ml")]


def test_a_storefront_row_whose_own_statements_disagree_gives_no_volume() -> None:
    """volumeClaims (spec #252 section 1.5): GW's spec line, description and tile state different
    pot sizes."""
    result = run(
        trade_rows=[trade("99100001301", "TEST FOUR", "28-13")],
        storefront=[listing("99100001301", "Air: Test Four", "Air", volumeClaims={"features": 24, "description": 12})],
    )
    assert keys(result) == [(CITADEL, "gw:28-13/air")]
    assert lines(result, "storefront_volume_claims_refused") == [
        "99100001301 Air: Test Four: {'features': 24, 'description': 12}"
    ]


def test_a_code_whose_sources_disagree_on_its_volume_has_none_and_is_reported() -> None:
    result = run(trade_rows=[trade("99100001401", "BASE: TEST FIVE (24ML)", "21-14", volumeMl=12)])
    assert keys(result) == [(CITADEL, "gw:21-14/base")]
    assert lines(result, "volume_conflicts") == ["99100001401 21-14: [12, 24] ml"]


def test_a_code_with_no_volume_joins_the_only_release_of_its_group() -> None:
    result = run(
        trade_rows=[trade("99100001501", "LAYER: TEST SIX (12ML) (6-PACK)", "22-15")],
        register=[event("delete", "2022-06-20", "99100001500", "LAYER: TEST SIX (6-PACK)", ssc="22-15")],
    )
    (only,) = result.releases
    assert (only.key, [s.code for s in only.skus]) == ("gw:22-15/layer/12ml", ["99100001500", "99100001501"])


def test_a_code_with_no_volume_is_refused_when_its_group_has_two() -> None:
    result = run(
        register=[
            event("delete", "2022-06-13", "99100001600", "SHADE: TEST SEVEN (24ML) (6-PACK)", ssc="24-16"),
            event("insert", "2022-07-04", "99100001601", "SHADE: TEST SEVEN (18ML) (6-PACK)", ssc="24-16"),
            event("delete", "2020-11-30", "99100001602", "SHADE: TEST SEVEN (6-PACK)", ssc="24-16"),
        ]
    )
    assert keys(result) == [(CITADEL, "gw:24-16/shade/18ml"), (CITADEL, "gw:24-16/shade/24ml")]
    assert "99100001602" not in {s.code for r in result.releases for s in r.skus}
    assert lines(result, "volume_refusals") == [
        "99100001602 (citadel-colour 24-16 Shade): no attested volume, and the group has 18 ml, 24 ml"
    ]


def test_a_group_no_code_states_a_volume_for_is_one_release_without_a_volume() -> None:
    """The seven Dry colours GW deleted on 2022-06-13 state no size anywhere."""
    result = run(register=[event("delete", "2022-06-13", "99100001701", "KINDLEFLAME (6-PACK)", ssc="23-02")])
    assert keys(result) == [(CITADEL, "gw:23-02/dry")]
    row = rendered_release(result, CITADEL, "gw:23-02/dry")
    assert "volumeMl" not in row


def test_region_comes_from_the_label_the_code_prefix_or_the_bracket_and_is_omitted_for_unsplit_codes() -> None:
    result = run(
        trade_rows=[
            code_map("99100001801", "B: TEST EIGHT 12ML ROW X6", "21-18", "ROW", volumeMl=12),
            code_map("56100001801", "B: TEST EIGHT 12ML JUC X6", "21-18", "JUC", volumeMl=12),
            trade("80200001802", "TEST NINE SPRAY (R/O EUROPE) (6-PACK)", "62-18", volumeMl=400),
            trade("99200001802", "TEST NINE SPRAY (UK/ROW) (6-PK)", "62-18", volumeMl=400),
            trade("99100001803", "BASE: TEST TEN (12ML) (6-PACK)", "21-19", volumeMl=12),
        ]
    )
    regions = {s.code: s.region for r in result.releases for s in r.skus}
    assert regions == {
        "56100001801": "JUC",
        "99100001801": "ROW",
        "80200001802": "ROE",
        "99200001802": "ROW",
        "99100001803": None,
    }
    assert rendered_release(result, CITADEL, "gw:21-19/base/12ml")["skus"] == [{"code": "99100001803"}]


def test_a_code_change_description_never_gives_the_new_code_a_region() -> None:
    """GW's Code Changes rows carry one description, and for a regional code change it is of the OLD
    side: Retributor Armour's R/O Europe 80209999082 onto 99209999071 (2021-09-20) reads
    `RETRIBUTOR ARMOUR SPRAY (ROE) (6-PK)`, and every such `99...` code with a row of its own says
    `(UK/ROW)`, `(ROW)` or `(GLOBAL)` there. A code nothing of its own places has no region."""
    result = run(
        trade_rows=[trade("99200001902", "TEST BLACK SPRAY PAINT (UK/ROW) (6-PK)", "62-19", volumeMl=400)],
        register=[
            event("recode", "2022-04-04", "99200001902", "TEST BLACK SPRAY (R/O EUROPE)", ssc="62-19", old="80200001901"),
            event("recode", "2022-04-04", "99200001903", "TEST BLACK SPRAY (ROE) (6-PK)", ssc="62-19", old="80200001904"),
        ],
    )
    regions = {s.code: s.region for r in result.releases for s in r.skus}
    assert regions == {"80200001901": "ROE", "80200001904": "ROE", "99200001902": "ROW", "99200001903": None}
    assert lines(result, "region_conflicts") == []


# --- dates ---------------------------------------------------------------------------------------


def test_sku_dates_come_from_the_register() -> None:
    result = run(
        register=[
            event("recode-to", "2021-01-11", "99100002001", "LAYER: TEST CODE (12ML)", ssc="22-20"),
            event("insert", "2022-03-14", "99100002001", "LAYER: TEST CODE (12ML)", ssc="22-20"),
            event("recode-from", "2023-01-09", "99100002001", "LAYER: TEST CODE (12ML)", ssc="22-20"),
            event("recode", "2024-02-05", "99100002003", "LAYER: TEST CODE (12ML)", ssc="22-20", old="99100002002"),
            event("insert", "2023-06-05", "99100002002", "LAYER: TEST CODE (12ML)", ssc="22-20"),
        ]
    )
    skus = {s["code"]: s for s in rendered_release(result, CITADEL, "gw:22-20/layer/12ml")["skus"]}
    assert skus["99100002001"] == {"code": "99100002001", "introduced": "2021-01-11", "withdrawn": "2023-01-09"}
    assert skus["99100002002"] == {"code": "99100002002", "introduced": "2023-06-05", "withdrawn": "2024-02-05"}
    assert skus["99100002003"] == {"code": "99100002003", "introduced": "2024-02-05"}


def test_a_code_withdrawn_twice_is_withdrawn_on_the_later_date() -> None:
    """The later withdrawal counts: GW re-coded 80209999087 away on 2021-09-20 and again on 2022-07-04."""
    result = run(
        register=[
            event("insert", "2019-06-15", "80200002051", "TEST BLUE SPRAY (ROE) (6-PK)", ssc="62-51"),
            event("delete", "2021-09-20", "80200002051", "TEST BLUE SPRAY (ROE) (6-PK)", ssc="62-51"),
            event("recode-from", "2022-07-04", "80200002051", "TEST BLUE SPRAY (ROE) (6-PK)", ssc="62-51"),
        ]
    )
    (only,) = result.releases
    assert only.skus[0].withdrawn == "2022-07-04"
    assert (only.status, only.status_basis, only.status_date) == ("discontinued", "gw-register", "2022-07-04")


def test_a_code_deleted_and_inserted_on_one_day_is_not_withdrawn() -> None:
    """The latest withdrawal must be LATER than the latest start; and a code whose first recorded
    start comes no earlier than a withdrawal was live before it, so it has no introduced date."""
    result = run(
        register=[
            event("insert", "2019-06-15", "99100002061", "LAYER: TEST SAME DAY (12ML) (6-PACK)", ssc="22-61"),
            event("delete", "2023-10-02", "99100002061", "LAYER: TEST SAME DAY (12ML) (6-PACK)", ssc="22-61"),
            event("insert", "2023-10-02", "99100002061", "LAYER: TEST SAME DAY (12ML) (6-PACK)", ssc="22-61"),
            event("delete", "2023-10-02", "99100002062", "LAYER: TEST RESTATED (12ML) (6-PACK)", ssc="22-62"),
            event("insert", "2023-10-02", "99100002062", "LAYER: TEST RESTATED (12ML) (6-PACK)", ssc="22-62"),
        ]
    )
    for key, introduced in (("gw:22-61/layer/12ml", "2019-06-15"), ("gw:22-62/layer/12ml", None)):
        r = release(result, CITADEL, key)
        assert (r.skus[0].withdrawn, r.status, r.status_basis) == (None, "current", "gw-trade")
        assert (r.skus[0].introduced, r.introduced) == (introduced, introduced)


def test_a_code_withdrawn_before_its_first_recorded_start_has_no_introduced_date() -> None:
    """GW withdrew ten R/O Europe spray codes in 2021-2022 and inserted them again on 2026-09-04
    (80209999077: deleted 2021-12-13, re-coded away 2022-04-04, inserted 2026-09-04)."""
    result = run(
        trade_rows=[trade("80200002071", "TEST BLACK SPRAY (R/O EUROPE) (6-PACK)", "62-71", ean="0000000002071", volumeMl=400)],
        register=[
            event("delete", "2021-12-13", "80200002071", "TEST BLACK SPRAY (R/O EUROPE) (6-PACK)", ssc="62-71"),
            event("recode", "2022-04-04", "99200002072", "TEST BLACK SPRAY (R/O EUROPE) (6-PACK)", ssc="62-71", old="80200002071"),
            event("insert", "2026-09-04", "80200002071", "TEST BLACK SPRAY (R/O EUROPE) (6-PACK)", ssc="62-71"),
        ],
    )
    skus = {s["code"]: s for s in rendered_release(result, CITADEL, "gw:62-71/spray/400ml")["skus"]}
    assert skus["80200002071"] == {"code": "80200002071", "ean": "0000000002071", "region": "ROE"}
    assert skus["99200002072"] == {"code": "99200002072", "introduced": "2022-04-04"}
    assert lines(result, "sku_introduced_withheld_pre_register") == [
        "citadel-colour gw:62-71/spray/400ml 80200002071: starts 2026-09-04, withdrawn 2021-12-13"
    ]
    assert release(result, CITADEL, "gw:62-71/spray/400ml").introduced is None


def test_a_price_list_release_date_dates_a_code_only_when_no_withdrawal_precedes_it() -> None:
    """With no register start, GW's own release date is the code's start: an introduction when the
    register withdraws the code later, and not one when it withdrew the code before."""
    result = run(
        trade_rows=[
            trade("99100002081", "AIR: TEST EARLY (24ML) (6-PACK)", "28-81", volumeMl=24, releaseDate="2019-06-15"),
            trade("99100002082", "AIR: TEST LATE (24ML) (6-PACK)", "28-82", volumeMl=24, releaseDate="2026-10-24"),
        ],
        register=[
            event("delete", "2022-06-13", "99100002081", "AIR: TEST EARLY (24ML) (6-PACK)", ssc="28-81"),
            event("delete", "2022-06-13", "99100002082", "AIR: TEST LATE (24ML) (6-PACK)", ssc="28-82"),
        ],
    )
    early = release(result, CITADEL, "gw:28-81/air/24ml")
    assert (early.skus[0].introduced, early.introduced, early.skus[0].withdrawn) == ("2019-06-15", "2019-06-15", "2022-06-13")
    late = release(result, CITADEL, "gw:28-82/air/24ml")
    assert (late.skus[0].introduced, late.introduced) == (None, None)


def test_a_code_re_inserted_after_its_deletion_is_not_withdrawn() -> None:
    """Munitorum Varnish 99209999093: deleted 2022-11-21, inserted again 2023-10-02."""
    result = run(
        register=[
            event("insert", "2022-07-04", "99100002101", "TEST VARNISH (UK/ROW) (6-PK)", ssc="62-21"),
            event("delete", "2022-11-21", "99100002101", "TEST VARNISH (UK/ROW) (6-PK)", ssc="62-21"),
            event("insert", "2023-10-02", "99100002101", "TEST VARNISH (UK/ROW) (6-PK)", ssc="62-21"),
        ]
    )
    (only,) = result.releases
    assert only.skus[0].withdrawn is None
    assert only.status == "current"


def test_a_price_list_release_date_dates_a_code_the_register_does_not() -> None:
    result = run(trade_rows=[tone_pro_row("99100002201", "TN: TEST STONE 3 12ML ROW", "20-003", volumeMl=12, releaseDate="2026-10-24")])
    (only,) = result.releases
    assert (only.introduced, only.skus[0].introduced) == ("2026-10-24", "2026-10-24")


def test_a_release_is_introduced_on_its_earliest_sku_start() -> None:
    result = run(
        register=[
            event("insert", "2020-12-21", "80200002301", "TEST GOLD SPRAY (N/EUROPE) (6-PACK)", ssc="62-23"),
            event("insert", "2022-10-10", "99200002302", "TEST GOLD SPRAY PAINT (UK/ROW) 6-PK", ssc="62-23"),
        ]
    )
    (only,) = result.releases
    assert only.introduced == "2020-12-21"


def test_a_release_live_before_the_register_began_has_no_introduced_date() -> None:
    """GW re-coded nearly every paint in April-June 2022 (Lupercal Green 99189950127 ->
    99189950250 on 2022-04-04): that code change is not the colour's introduction."""
    result = run(
        register=[event("recode", "2022-04-04", "99100002402", "BASE: TEST GREEN (12ML) (6-PACK)", ssc="21-24", old="99100002401")]
    )
    (only,) = result.releases
    assert only.introduced is None
    assert only.skus[1].introduced == "2022-04-04"  # the code's own date stays
    assert lines(result, "introduced_withheld_pre_register") == ["citadel-colour gw:21-24/base/12ml: 2022-04-04"]


def test_the_storefront_launch_date_dates_only_the_first_release_of_a_lineage() -> None:
    """Air Abaddon Black: the row keyed by the Citadel code says launchDate 2019-06-15, its tile
    shows the Warhammer Colour pair."""
    result = run(
        trade_rows=[
            trade("99100002501", "AIR: TEST BLACK (24ML) (6-PACK)", "28-15", volumeMl=24),
            code_map("99100002502", "A: TEST BLACK 24ML ROW X6", "28-15", "ROW", supersedes=["99100002501"], volumeMl=24),
            code_map("56100002502", "A: TEST BLACK 24ML JUC X6", "28-15", "JUC", supersedes=["99100002501"], volumeMl=24),
        ],
        storefront=[
            listing("99100002501", "Air: Test Black", "Air", launchDate="2019-06-15", imageCodes={"row": "99100002502", "juc": "56100002502"})
        ],
    )
    assert release(result, CITADEL, "gw:28-15/air/24ml").introduced == "2019-06-15"
    assert release(result, WARHAMMER, "gw:28-15/air/24ml").introduced is None


def test_a_launch_date_later_than_the_releases_first_evidence_dates_nothing() -> None:
    """A release GW's register already shows on 2017-05-01 did not launch on 2019-06-15."""
    result = run(
        trade_rows=[trade("99100002592", "AIR: TEST RED (24ML) (6-PACK)", "28-59", volumeMl=24)],
        register=[event("delete", "2017-05-01", "99100002591", "AIR: TEST RED (24ML) (6-PACK)", ssc="28-59")],
        storefront=[listing("99100002592", "Air: Test Red", "Air", launchDate="2019-06-15")],
    )
    assert release(result, CITADEL, "gw:28-59/air/24ml").introduced is None
    assert lines(result, "introduced_from_launch_date") == []


# --- status --------------------------------------------------------------------------------------


def test_status_rule_1_a_code_on_the_latest_sweep_is_current_whatever_the_register_says() -> None:
    result = run(
        trade_rows=[trade("99100002601", "LAYER: TEST LISTED (12ML) (6-PACK)", "22-26", volumeMl=12)],
        register=[event("insert", "2022-06-20", "99100002601"), event("delete", "2024-01-08", "99100002601")],
        storefront=[listing("99100002601", "Layer: Test Listed", "Layer")],
    )
    (only,) = result.releases
    assert (only.status, only.status_basis, only.status_date) == ("current", "gw-storefront", None)


def test_status_rule_2_every_code_withdrawn_is_discontinued_on_the_latest_withdrawal() -> None:
    result = run(
        register=[
            event("insert", "2019-06-15", "99100002701", "TECHNICAL: TEST DUNES (24ML) (6PK)", ssc="27-27"),
            event("delete", "2022-06-13", "99100002701", "TECHNICAL: TEST DUNES (24ML) (6PK)", ssc="27-27"),
            event("insert", "2022-06-13", "99100002702", "TECHNICAL: TEST DUNES 24ML 6PK", ssc="27-27"),
            event("delete", "2023-10-16", "99100002702", "TECHNICAL: TEST DUNES 24ML 6PK", ssc="27-27"),
        ],
        storefront=[ELSEWHERE],
    )
    only = release(result, CITADEL, "gw:27-27/technical/24ml")
    assert (only.status, only.status_basis, only.status_date) == ("discontinued", "gw-register", "2023-10-16")


def test_status_rule_2_a_withdrawn_release_with_a_successor_is_discontinued_as_superseded() -> None:
    result = run(
        register=[
            event("insert", "2019-06-15", "99100002801", "SHADE: TEST OIL (24ML) (6-PACK)", ssc="24-28"),
            event("delete", "2022-06-13", "99100002801", "SHADE: TEST OIL (24ML) (6-PACK)", ssc="24-28"),
            event("insert", "2022-07-04", "99100002802", "SHADE: TEST OIL (18ML) (6-PACK)", ssc="24-28"),
        ]
    )
    old = release(result, CITADEL, "gw:24-28/shade/24ml")
    assert (old.status, old.status_basis, old.status_date) == ("discontinued", "superseded", "2022-06-13")


def test_status_rule_2_every_trade_row_archived_is_discontinued_on_trade_evidence() -> None:
    result = run(
        trade_rows=[
            trade("99100002901", "BASE: TEST OLD (12ML) (6-PACK)", "21-29", volumeMl=12, archived=True),
            trade("99100002902", "BASE: TEST OLD (12ML) (6-PACK)", "21-29", volumeMl=12, archived=True),
            ELSEWHERE_TRADE,
        ],
        storefront=[ELSEWHERE],
    )
    only = release(result, CITADEL, "gw:21-29/base/12ml")
    assert (only.status, only.status_basis, only.status_date) == ("discontinued", "gw-trade", None)


def test_status_rule_2_reads_withdrawn_and_archived_separately() -> None:
    """Spec #252 section 1.6, status rule 2: every SKU withdrawn, OR every SKU's trade row archived
    -- not a mix."""
    result = run(
        trade_rows=[trade("99100003002", "BASE: TEST MIX (12ML) (6-PACK)", "21-30", volumeMl=12, archived=True), ELSEWHERE_TRADE],
        register=[event("delete", "2022-06-13", "99100003001", "BASE: TEST MIX (12ML) (6-PACK)", ssc="21-30")],
        storefront=[ELSEWHERE],
    )
    only = release(result, CITADEL, "gw:21-30/base/12ml")
    assert (only.status, only.status_basis) == ("suspected-discontinued", "absent-from-gw-storefront")


def test_a_register_that_ends_with_a_withdrawal_is_enough_when_no_trade_row_is_left() -> None:
    """Corax White spray: its last code deleted on 2022-06-20, the two before it never."""
    register = [
        event("insert", "2020-12-21", "99100003011", "TEST WHITE SPRAY (GLOBAL) (6-PACK)", ssc="62-91"),
        event("delete", "2022-06-20", "99100003012", "TEST WHITE SPRAY PAINT (UK/ROW) (6-PK)", ssc="62-91"),
    ]
    gone = release(run(register=register, trade_rows=[ELSEWHERE_TRADE], storefront=[ELSEWHERE]), CITADEL, "gw:62-91/spray")
    assert (gone.status, gone.status_basis, gone.status_date) == ("discontinued", "gw-register", "2022-06-20")

    returned = [*register, event("insert", "2026-09-04", "99100003013", "TEST WHITE SPRAY PAINT (UK/ROW) (6-PK)", ssc="62-91")]
    back = release(run(register=returned, trade_rows=[ELSEWHERE_TRADE], storefront=[ELSEWHERE]), CITADEL, "gw:62-91/spray")
    assert back.status == "suspected-discontinued"


def forms_range(*, second_sold_on_forms: bool = True):
    """A Dry range on GW's order forms: two paints its storefront lists, one it does not."""
    form = ["Paints", "30.11.2026", "07.12.2026"]
    return run(
        trade_rows=[
            trade("99100003021", "DRY: TEST ONE (6-PACK)", "23-91", volumeMl=12, sheets=form),
            trade("99100003022", "DRY: TEST TWO (6-PACK)", "23-92", volumeMl=12, sheets=form if second_sold_on_forms else ["Paints"]),
            trade("99100003023", "DRY: TEST GONE (6-PACK)", "23-93", volumeMl=12, sheets=["Paints"]),
        ],
        storefront=[listing("99100003021", "Dry: Test One", "Dry"), listing("99100003022", "Dry: Test Two", "Dry")],
    )


def test_a_paint_left_off_the_order_forms_its_range_is_on_is_discontinued() -> None:
    result = forms_range()
    gone = release(result, CITADEL, "gw:23-93/dry/12ml")
    assert (gone.status, gone.status_basis, gone.status_date) == ("discontinued", "gw-trade", None)
    assert release(result, CITADEL, "gw:23-91/dry/12ml").status == "current"
    assert lines(result, "left_off_the_order_forms") == ["citadel-colour gw:23-93/dry/12ml"]


def test_order_forms_without_the_whole_range_say_nothing_about_a_missing_paint() -> None:
    result = forms_range(second_sold_on_forms=False)
    assert release(result, CITADEL, "gw:23-93/dry/12ml").status == "suspected-discontinued"
    assert lines(result, "left_off_the_order_forms") == []


@pytest.mark.parametrize("miss", [1, 2])
def test_a_code_missing_from_one_or_two_sweeps_is_still_current(miss: int) -> None:
    result = run(
        trade_rows=[trade("99100003101", "LAYER: TEST GRACE (12ML) (6-PACK)", "22-31", volumeMl=12)],
        storefront=[listing("99100003101", "Layer: Test Grace", "Layer", miss=miss, last_seen="2026-12-05")],
    )
    (only,) = result.releases
    assert (only.status, only.status_basis) == ("current", "gw-storefront")
    assert "listed" not in rendered_release(result, CITADEL, "gw:22-31/layer/12ml")["skus"][0]


def test_a_withdrawn_code_missing_from_the_last_sweep_is_discontinued_not_in_grace() -> None:
    result = run(
        trade_rows=[trade("99100003201", "LAYER: TEST GONE (12ML) (6-PACK)", "22-32", volumeMl=12)],
        register=[event("delete", "2026-12-07", "99100003201", "LAYER: TEST GONE (12ML) (6-PACK)", ssc="22-32")],
        storefront=[listing("99100003201", "Layer: Test Gone", "Layer", miss=1, last_seen="2026-12-05")],
    )
    (only,) = result.releases
    assert (only.status, only.status_basis, only.status_date) == ("discontinued", "gw-register", "2026-12-07")


def test_status_rule_3_a_code_map_code_never_on_sale_is_upcoming() -> None:
    result = run(
        trade_rows=[
            code_map("99100003301", "C: TEST FIST 18ML ROW X6", "29-33", "ROW", volumeMl=18),
            code_map("56100003301", "C: TEST FIST 18ML JUC X6", "29-33", "JUC", volumeMl=18),
            tone_pro_row("99100003302", "TN: TEST NEW 4 12ML ROW", "20-004", volumeMl=12),
            ELSEWHERE_TRADE,
        ],
        storefront=[ELSEWHERE],
    )
    for key in ("gw:29-33/contrast/18ml", "gw:20-004/tone-pro/12ml"):
        r = release(result, WARHAMMER, key)
        assert (r.status, r.status_basis) == ("upcoming", "gw-code-map")


def test_status_rule_3_a_code_map_code_with_a_register_start_was_on_sale() -> None:
    result = run(
        trade_rows=[code_map("99100003401", "L: TEST FLESH 12ML ROW X6", "22-34", "ROW", volumeMl=12), ELSEWHERE_TRADE],
        register=[event("recode", "2026-09-04", "99100003401", "L: TEST FLESH 12ML ROW X6", ssc="22-34", old="99100003400")],
        storefront=[ELSEWHERE],
    )
    r = release(result, WARHAMMER, "gw:22-34/layer/12ml")
    assert (r.status, r.status_basis) == ("suspected-discontinued", "absent-from-gw-storefront")


@pytest.mark.parametrize(
    "on_sale",
    [
        pytest.param({"hints": {"releaseDate": "2026-09-25"}}, id="price-list-release-date"),
        pytest.param({"hints": {"sheets": ["Paint", "09.11.2026"]}}, id="china-order-form"),
        pytest.param({"listing": 5}, id="storefront-row-five-sweeps-ago"),
    ],
)
def test_status_rule_3_a_code_map_code_gw_shows_on_sale_is_not_upcoming(on_sale: dict) -> None:
    """On sale: a register start, a GW price list's release date, a dated China Order Form (537 paint
    codes are on one in the 41-file trade evidence, 2026-12-20), or any storefront row."""
    row = code_map("99100003451", "C: TEST YELLOW 18ML ROW X6", "29-45", "ROW", volumeMl=18)
    row["hints"].update(on_sale.get("hints", {}))
    storefront = [ELSEWHERE]
    if "listing" in on_sale:
        storefront.append(listing("99100003451", "Contrast: Test Yellow", "Contrast", miss=on_sale["listing"], last_seen="2026-11-14"))
    result = run(trade_rows=[row, ELSEWHERE_TRADE], storefront=storefront)
    r = release(result, WARHAMMER, "gw:29-45/contrast/18ml")
    assert (r.status, r.status_basis) == ("suspected-discontinued", "absent-from-gw-storefront")


def test_status_rule_3_one_sku_on_sale_puts_its_release_on_sale() -> None:
    """Rule 3 needs NO SKU of the release on sale: a JUC code GW never sold does not make a release
    whose ROW code it re-coded onto upcoming."""
    result = run(
        trade_rows=[
            code_map("99100003461", "L: TEST FUR 12ML ROW X6", "22-46", "ROW", volumeMl=12),
            code_map("56100003461", "L: TEST FUR 12ML JUC X6", "22-46", "JUC", volumeMl=12),
            ELSEWHERE_TRADE,
        ],
        register=[event("recode", "2026-03-09", "99100003461", "L: TEST FUR 12ML ROW X6", ssc="22-46", old="99100003460")],
        storefront=[ELSEWHERE],
    )
    r = release(result, WARHAMMER, "gw:22-46/layer/12ml")
    assert (r.status, r.status_basis) == ("suspected-discontinued", "absent-from-gw-storefront")


def test_status_rule_3_one_code_map_sku_is_enough_when_nothing_is_on_sale() -> None:
    """A release whose ROW code GW's code map assigned and whose JUC code only a unit-barcode list
    names, neither ever on sale, is upcoming."""
    result = run(
        trade_rows=[
            code_map("99100003471", "C: TEST GLOOM 18ML ROW X6", "29-47", "ROW", volumeMl=18),
            trade("56100003471", "C: TEST GLOOM 18ML JUC X6", "29-47", sheets=["Paints"], volumeMl=18),
            ELSEWHERE_TRADE,
        ],
        storefront=[ELSEWHERE],
    )
    r = release(result, WARHAMMER, "gw:29-47/contrast/18ml")
    assert (r.status, r.status_basis) == ("upcoming", "gw-code-map")


def test_status_rule_4_a_release_the_storefront_does_not_list_is_suspected_discontinued() -> None:
    result = run(
        trade_rows=[
            trade("99100003501", "AIR: TEST SAND (24ML) (6-PACK)", "28-35", volumeMl=24),
            trade("99100003502", "AIR: TEST GOLD (24ML) (6-PACK)", "28-36", volumeMl=24),
            ELSEWHERE_TRADE,
        ],
        storefront=[ELSEWHERE, listing("99100003502", "Air: Test Gold", "Air", miss=3, last_seen="2026-11-28")],
    )
    never = release(result, CITADEL, "gw:28-35/air/24ml")
    assert (never.status, never.status_basis, never.status_date) == ("suspected-discontinued", "absent-from-gw-storefront", "2026-12-05")
    gone = release(result, CITADEL, "gw:28-36/air/24ml")
    assert (gone.status, gone.status_basis, gone.status_date) == ("suspected-discontinued", "absent-from-gw-storefront", "2026-11-28")


def test_status_rule_4_dates_a_release_by_the_latest_sighting_of_any_of_its_rows() -> None:
    result = run(
        trade_rows=[
            trade("99100003551", "AIR: TEST CASTE (24ML) (6-PACK)", "28-55", volumeMl=24),
            trade("99100003552", "AIR: TEST CASTE (24ML) (6-PACK)", "28-55", volumeMl=24),
            ELSEWHERE_TRADE,
        ],
        storefront=[
            ELSEWHERE,
            listing("99100003551", "Air: Test Caste", "Air", miss=4, last_seen="2026-11-28"),
            listing("99100003552", "Air: Test Caste", "Air", miss=9, last_seen="2026-10-03"),
        ],
    )
    r = release(result, CITADEL, "gw:28-55/air/24ml")
    assert (r.status, r.status_date) == ("suspected-discontinued", "2026-11-28")


def test_status_rule_5_without_storefront_evidence_a_release_is_current_on_trade_evidence() -> None:
    result = run(trade_rows=[trade("99100003601", "AIR: TEST SAND (24ML) (6-PACK)", "28-36", volumeMl=24)])
    (only,) = result.releases
    assert (only.status, only.status_basis, only.status_date) == ("current", "gw-trade", None)


# --- listed SKU ----------------------------------------------------------------------------------


def test_a_storefront_row_lists_its_pimkey_and_only_it() -> None:
    trade_rows, storefront = red_relabel()
    result = run(trade_rows=trade_rows, storefront=storefront)
    skus = rendered_release(result, WARHAMMER, "gw:22-01/layer/12ml")["skus"]
    assert [(s["code"], s.get("listed")) for s in skus] == [(RED_JUC, None), (RED_ROW, True)]


def test_a_tile_showing_a_code_pair_gw_links_to_the_pimkey_lists_the_pair() -> None:
    """Lupercal Green: the row keyed by 99189950127 shows 99189950307's pot; GW links the two
    through a 2022 code change (127 -> 250) and the code map (250 -> 307)."""
    result = run(
        trade_rows=[
            code_map("99100003703", "B: TEST LUPERCAL 12ML ROW X6", "21-37", "ROW", supersedes=["99100003702"], volumeMl=12),
            code_map("56100003703", "B: TEST LUPERCAL 12ML JUC X6", "21-37", "JUC", supersedes=["99100003702"], volumeMl=12),
        ],
        register=[event("recode", "2022-04-04", "99100003702", "BASE: TEST LUPERCAL (12ML) (6-PACK)", ssc="21-37", old="99100003701")],
        storefront=[listing("99100003701", "Base: Test Lupercal", "Base", imageCodes={"row": "99100003703", "juc": "56100003703"})],
    )
    wh = release(result, WARHAMMER, "gw:21-37/base/12ml")
    assert (wh.status, wh.product_code) == ("current", "99100003703")
    assert [(s["code"], s.get("listed")) for s in rendered_release(result, WARHAMMER, "gw:21-37/base/12ml")["skus"]] == [
        ("56100003703", True),
        ("99100003703", True),
    ]
    citadel = release(result, CITADEL, "gw:21-37/base/12ml")
    assert (citadel.status, citadel.status_basis) == ("suspected-discontinued", "absent-from-gw-storefront")
    assert result.report.counts["listed_sku_switches.Base"] == 1


def test_a_tile_code_gw_does_not_link_is_reported_and_the_pimkey_stands() -> None:
    result = run(
        trade_rows=[
            trade("99100003801", "BASE: TEST BROWN (12ML) (6-PACK)", "21-38", volumeMl=12),
            code_map("99100003802", "B: TEST BROWN 12ML ROW X6", "21-38", "ROW", volumeMl=12),
        ],
        storefront=[listing("99100003801", "Base: Test Brown", "Base", imageCodes={"row": "99100003802", "juc": "56100003802"})],
    )
    assert release(result, CITADEL, "gw:21-38/base/12ml").status == "current"
    assert lines(result, "listed_sku_tile_unlinked") == ["99100003801 Base: Test Brown: tile 99100003802 has no GW link"]


# --- supersession --------------------------------------------------------------------------------


def test_a_code_map_row_links_its_original_sku_as_a_relabel_in_both_directions() -> None:
    trade_rows, storefront = red_relabel()
    result = run(trade_rows=trade_rows, storefront=storefront)
    assert rendered_release(result, CITADEL, "gw:22-01/layer/12ml")["supersededBy"] == {
        "brandSlug": WARHAMMER,
        "releaseKey": "gw:22-01/layer/12ml",
        "reason": "relabel",
    }
    assert rendered_release(result, WARHAMMER, "gw:22-01/layer/12ml")["supersedes"] == [
        {"brandSlug": CITADEL, "releaseKey": "gw:22-01/layer/12ml", "reason": "relabel"}
    ]


def test_a_register_code_change_across_ranges_is_a_range_link_and_one_within_a_range_a_resize() -> None:
    """The reason is the first difference of brand, range and volume: a Technical 24 ml re-coded
    onto a Contrast 18 ml is `range`, a 24 ml Shade re-coded onto an 18 ml one `resize`."""
    result = run(
        register=[
            event("recode", "2022-07-04", "99100003902", "CONTRAST: TEST FLAME (18ML) (6-PACK)", ssc="27-39", old="99100003901"),
            event("delete", "2022-06-13", "99100003901", "TECHNICAL: TEST FLAME (24ML) (6-PACK)", ssc="27-39"),
            event("recode", "2022-07-04", "99100003904", "SHADE: TEST WASH (18ML) (6-PACK)", ssc="24-39", old="99100003903"),
            event("delete", "2022-06-13", "99100003903", "SHADE: TEST WASH (24ML) (6-PACK)", ssc="24-39"),
        ]
    )
    links = {(r.key, r.superseded_by[0].key, r.superseded_by[1]) for r in result.releases if r.superseded_by}
    assert links == {
        ("gw:27-39/technical/24ml", "gw:27-39/contrast/18ml", "range"),
        ("gw:24-39/shade/24ml", "gw:24-39/shade/18ml", "resize"),
    }


def test_a_range_change_made_by_a_deletion_and_an_insertion_is_a_range_link() -> None:
    """Hexwraith Flame: GW deleted the Technical 24 ml 99189956026 on 2022-06-13 and inserted the
    Contrast 18 ml 99189960060 on 2022-07-04, with no code change between them."""
    result = run(
        register=[
            event("delete", "2022-06-13", "99100003951", "TECHNICAL: TEST FLAME (24ML) (6-PACK)", ssc="27-95"),
            event("insert", "2022-07-04", "99100003952", "CONTRAST: TEST FLAME (18ML) (6-PACK)", ssc="27-95"),
        ]
    )
    old = release(result, CITADEL, "gw:27-95/technical/24ml")
    new = release(result, CITADEL, "gw:27-95/contrast/18ml")
    assert old.superseded_by == (new, "range") and new.supersedes == [(old, "range")]
    assert (old.status, old.status_basis, old.status_date) == ("discontinued", "superseded", "2022-06-13")
    assert lines(result, "range_order_ambiguous") == []


@pytest.mark.parametrize(
    ("register", "expected"),
    [
        pytest.param(
            [
                event("insert", "2019-06-15", "99100003961", "TECHNICAL: TEST GLOOM (24ML) (6-PACK)", ssc="27-96"),
                event("delete", "2023-01-09", "99100003961", "TECHNICAL: TEST GLOOM (24ML) (6-PACK)", ssc="27-96"),
                event("insert", "2022-07-04", "99100003962", "CONTRAST: TEST GLOOM (18ML) (6-PACK)", ssc="27-96"),
            ],
            "citadel-colour gw:27-96: gw:27-96/contrast/18ml (2022-07-04 to not withdrawn), "
            "gw:27-96/technical/24ml (2019-06-15 to 2023-01-09)",
            id="the-ranges-overlap",
        ),
        pytest.param(
            [
                event("delete", "2022-06-13", "99100003961", "TECHNICAL: TEST GLOOM (24ML) (6-PACK)", ssc="27-96"),
                event("delete", "2024-01-08", "99100003962", "CONTRAST: TEST GLOOM (18ML) (6-PACK)", ssc="27-96"),
            ],
            "citadel-colour gw:27-96: gw:27-96/contrast/18ml (? to 2024-01-08), gw:27-96/technical/24ml (? to 2022-06-13)",
            id="the-newer-range-has-no-known-start",
        ),
        pytest.param(
            [
                event("insert", "2019-06-15", "99100003961", "TECHNICAL: TEST GLOOM (24ML) (6-PACK)", ssc="27-96"),
                event("insert", "2019-06-15", "99100003963", "TECHNICAL: TEST GLOOM (12ML) (6-PACK)", ssc="27-96"),
                event("delete", "2022-06-13", "99100003961", "TECHNICAL: TEST GLOOM (24ML) (6-PACK)", ssc="27-96"),
                event("delete", "2022-06-13", "99100003963", "TECHNICAL: TEST GLOOM (12ML) (6-PACK)", ssc="27-96"),
                event("insert", "2022-07-04", "99100003962", "CONTRAST: TEST GLOOM (18ML) (6-PACK)", ssc="27-96"),
            ],
            "citadel-colour gw:27-96: gw:27-96/contrast/18ml (2022-07-04 to not withdrawn), "
            "gw:27-96/technical/12ml (2019-06-15 to 2022-06-13), gw:27-96/technical/24ml (2019-06-15 to 2022-06-13)",
            id="the-older-range-has-two-sizes-in-no-order",
        ),
    ],
)
def test_ranges_the_register_does_not_order_are_not_linked_and_are_reported(register, expected) -> None:
    result = run(register=register)
    assert all(r.superseded_by is None for r in result.releases)
    assert lines(result, "range_order_ambiguous") == [expected]


def test_a_range_follows_a_chain_of_sizes_from_its_last_size() -> None:
    result = run(
        register=[
            event("insert", "2019-06-15", "99100003971", "TECHNICAL: TEST SHADE (24ML) (6-PACK)", ssc="27-97"),
            event("delete", "2020-11-30", "99100003971", "TECHNICAL: TEST SHADE (24ML) (6-PACK)", ssc="27-97"),
            event("insert", "2020-11-30", "99100003972", "TECHNICAL: TEST SHADE (12ML) (6-PACK)", ssc="27-97"),
            event("delete", "2022-06-13", "99100003972", "TECHNICAL: TEST SHADE (12ML) (6-PACK)", ssc="27-97"),
            event("insert", "2022-07-04", "99100003973", "CONTRAST: TEST SHADE (18ML) (6-PACK)", ssc="27-97"),
        ]
    )
    links = {(r.key, r.superseded_by[0].key, r.superseded_by[1]) for r in result.releases if r.superseded_by}
    assert links == {
        ("gw:27-97/technical/24ml", "gw:27-97/technical/12ml", "resize"),
        ("gw:27-97/technical/12ml", "gw:27-97/contrast/18ml", "range"),
    }


def test_releases_of_one_range_and_lineage_are_linked_by_their_dates_when_unambiguous() -> None:
    result = run(
        register=[
            event("insert", "2019-06-15", "99100004001", "SHADE: TEST SKIN (24ML) (6-PACK)", ssc="24-40"),
            event("delete", "2022-06-13", "99100004001", "SHADE: TEST SKIN (24ML) (6-PACK)", ssc="24-40"),
            event("insert", "2022-07-04", "99100004002", "SHADE: TEST SKIN (18ML) (6-PACK)", ssc="24-40"),
        ]
    )
    old = release(result, CITADEL, "gw:24-40/shade/24ml")
    new = release(result, CITADEL, "gw:24-40/shade/18ml")
    assert old.superseded_by == (new, "resize")
    assert new.supersedes == [(old, "resize")]


def test_two_live_sizes_are_not_linked_and_the_ambiguity_is_reported() -> None:
    result = run(
        register=[
            event("insert", "2019-06-15", "99100004101", "AIR: TEST CLEANER (24ML)", ssc="28-41"),
            event("insert", "2021-06-14", "99100004102", "AIR: TEST CLEANER (250ML)", ssc="28-41"),
        ]
    )
    assert all(r.superseded_by is None for r in result.releases)
    assert lines(result, "resize_order_ambiguous") == [
        "citadel-colour gw:28-41 Air: gw:28-41/air/24ml (2019-06-15), gw:28-41/air/250ml (2021-06-14)"
    ]


def test_a_release_re_coded_onto_two_releases_is_a_reported_conflict_with_no_successor() -> None:
    result = run(
        register=[
            event("insert", "2020-01-06", "99100004201", "LAYER: TEST SPLIT (12ML)", ssc="22-42"),
            event("recode", "2022-04-04", "99100004202", "LAYER: TEST SPLIT (18ML)", ssc="22-42", old="99100004201"),
            event("recode", "2022-04-04", "99100004203", "L: TEST SPLIT 12ML ROW X6", ssc="22-42", old="99100004201"),
        ]
    )
    assert release(result, CITADEL, "gw:22-42/layer/12ml").superseded_by is None
    assert lines(result, "supersession_conflicts") == [
        "citadel-colour gw:22-42/layer/12ml -> citadel-colour gw:22-42/layer/18ml, warhammer-colour gw:22-42/layer/12ml"
    ]


def test_a_re_code_wins_over_a_date_order_link_and_the_disagreement_is_reported() -> None:
    result = run(
        register=[
            event("insert", "2019-06-15", "99100004301", "SHADE: TEST TONE (24ML) (6-PACK)", ssc="24-43"),
            event("recode", "2022-06-13", "99100004302", "S: TEST TONE 24ML ROW X6", ssc="24-43", old="99100004301"),
            event("insert", "2022-07-04", "99100004303", "SHADE: TEST TONE (18ML) (6-PACK)", ssc="24-43"),
        ]
    )
    old = release(result, CITADEL, "gw:24-43/shade/24ml")
    assert old.superseded_by[0].key == "gw:24-43/shade/24ml" and old.superseded_by[0].brand == WARHAMMER
    assert lines(result, "supersession_conflicts") == [
        "citadel-colour gw:24-43/shade/24ml: GW re-codes it to warhammer-colour gw:24-43/shade/24ml, its dates "
        "order it before citadel-colour gw:24-43/shade/18ml; the re-code is kept"
    ]


def test_going_back_to_the_old_label_does_not_undo_the_relabel() -> None:
    """Bestigor Flesh: 99189951243 -> 99189951336 on 2026-09-04, back again on 2026-09-18."""
    result = run(
        trade_rows=[code_map("99100004402", "L: TEST BEAST 12ML ROW X6", "22-44", "ROW", supersedes=["99100004401"], volumeMl=12)],
        register=[
            event("insert", "2022-06-27", "99100004401", "LAYER: TEST BEAST (12ML) (6-PACK)", ssc="22-44"),
            event("recode", "2026-09-04", "99100004402", "L: TEST BEAST 12ML ROW X6", ssc="22-44", old="99100004401"),
            event("recode", "2026-09-18", "99100004401", "LAYER: TEST BEAST (12ML) (6-PACK)", ssc="22-44", old="99100004402"),
        ],
    )
    old = release(result, CITADEL, "gw:22-44/layer/12ml")
    new = release(result, WARHAMMER, "gw:22-44/layer/12ml")
    assert old.superseded_by == (new, "relabel") and new.superseded_by is None
    assert lines(result, "supersession_cycles") == []
    assert lines(result, "recode_back_to_the_old_label") == ["gw:22-44/layer/12ml: 99100004402->99100004401"]


def test_a_code_change_and_its_reversal_under_one_label_link_nothing_and_are_reported() -> None:
    result = run(
        register=[
            event("insert", "2019-06-15", "99100004411", "SHADE: TEST LOOP (24ML) (6-PACK)", ssc="24-45"),
            event("recode", "2022-06-13", "99100004412", "SHADE: TEST LOOP (18ML) (6-PACK)", ssc="24-45", old="99100004411"),
            event("recode", "2022-07-13", "99100004411", "SHADE: TEST LOOP (24ML) (6-PACK)", ssc="24-45", old="99100004412"),
        ],
    )
    assert all(r.superseded_by is None and not r.supersedes for r in result.releases)
    assert lines(result, "supersession_cycles") == [
        "citadel-colour gw:24-45/shade/18ml -> citadel-colour gw:24-45/shade/24ml (99100004412->99100004411); "
        "citadel-colour gw:24-45/shade/24ml -> citadel-colour gw:24-45/shade/18ml (99100004411->99100004412): "
        "neither link kept"
    ]


# --- product code and barcodes -------------------------------------------------------------------


def test_the_product_code_is_the_listed_row_sku_and_the_other_barcodes_are_additional() -> None:
    trade_rows, storefront = red_relabel()
    result = run(trade_rows=trade_rows, storefront=storefront)
    row = rendered_release(result, WARHAMMER, "gw:22-01/layer/12ml")
    assert (row["productCode"], row["ean"], row["additionalEans"]) == (RED_ROW, "0000000000201", ["0000000000202"])


def test_unlisted_the_product_code_is_the_newest_row_or_unsplit_sku() -> None:
    """Newest = the latest dated GW event, then the higher code: Orruk Flesh's 99189950262 has
    only a 2026 code change away, and replaced 99189950205 (inserted 2021-06-14)."""
    result = run(
        trade_rows=[
            trade("99100004502", "BASE: TEST FLESH (12ML) (6-PACK)", "21-45", ean="0000000004502", volumeMl=12),
            trade("80200004503", "BASE: TEST FLESH (12ML) (R/O EUROPE)", "21-45", ean="0000000004503", volumeMl=12),
        ],
        register=[
            event("insert", "2021-06-14", "99100004501", "BASE: TEST FLESH (12ML) (6-PACK)", ssc="21-45", ean="0000000004501"),
            event("recode-from", "2026-03-20", "99100004502", "BASE: TEST FLESH (12ML) (6-PACK)", ssc="21-45"),
        ],
    )
    (only,) = result.releases
    assert (only.product_code, only.ean, only.additional_eans) == ("99100004502", "0000000004502", ["0000000004501", "0000000004503"])


def test_unlisted_the_newest_sku_is_the_one_with_the_latest_event_even_with_the_lower_code() -> None:
    result = run(
        register=[
            event("insert", "2019-06-15", "99100004552", "BASE: TEST STONE (12ML) (6-PACK)", ssc="21-55", ean="0000000004552"),
            event("insert", "2023-01-09", "99100004551", "BASE: TEST STONE (12ML) (6-PACK)", ssc="21-55", ean="0000000004551"),
        ]
    )
    (only,) = result.releases
    assert (only.product_code, only.ean, only.additional_eans) == ("99100004551", "0000000004551", ["0000000004552"])


def test_with_no_row_or_unsplit_sku_the_product_code_is_the_lowest_code() -> None:
    result = run(
        trade_rows=[
            trade("80200004602", "TEST SPRAY (ROE) (6-PK)", "62-46", volumeMl=400),
            trade("56100004601", "B: TEST JUC 12ML JUC X6", "21-46", volumeMl=12),
            trade("80200004601", "TEST JUC (R/O EUROPE)", "21-46", volumeMl=12),
        ]
    )
    assert {r.key: r.product_code for r in result.releases} == {"gw:62-46/spray/400ml": "80200004602", "gw:21-46/base/12ml": "56100004601"}


def test_a_barcode_two_releases_claim_belongs_to_neither_and_is_reported() -> None:
    result = run(
        trade_rows=[
            trade("99100004701", "LAYER: TEST TWIN (12ML) (6-PACK)", "22-47", ean="0000000004700", volumeMl=12),
            trade("99100004702", "LAYER: TEST OTHER (12ML) (6-PACK)", "22-48", ean="0000000004700", volumeMl=12),
            trade("99100004703", "LAYER: TEST OTHER (12ML) (6-PACK)", "22-48", ean="0000000004799", volumeMl=12),
        ]
    )
    twin = rendered_release(result, CITADEL, "gw:22-47/layer/12ml")
    assert "ean" not in twin and "additionalEans" not in twin and twin["skus"] == [{"code": "99100004701"}]
    other = rendered_release(result, CITADEL, "gw:22-48/layer/12ml")
    assert (other["productCode"], other["ean"], "additionalEans" in other) == ("99100004703", "0000000004799", False)
    assert other["skus"] == [{"code": "99100004702"}, {"code": "99100004703", "ean": "0000000004799"}]
    assert lines(result, "barcode_conflicts") == [
        "0000000004700: gw:22-47/layer/12ml@citadel-colour, gw:22-48/layer/12ml@citadel-colour"
    ]


# --- names ---------------------------------------------------------------------------------------


@pytest.mark.parametrize("prefix", roster.STOREFRONT_PREFIXES)
def test_every_storefront_range_prefix_is_stripped(prefix: str) -> None:
    parsed = roster._listing(listing("99100004801", f"{prefix}:  Test   Colour", "Base"), roster._Links(), roster.Report())
    assert roster._storefront_name(parsed) == "Test Colour"


@pytest.mark.parametrize("name", ["Hexos Palesun", "Chaos Black", "Air Caste Thinner"])
def test_a_storefront_name_without_a_prefix_is_kept(name: str) -> None:
    parsed = roster._listing(listing("99100004802", name, "Dry"), roster._Links(), roster.Report())
    assert roster._storefront_name(parsed) == name


@pytest.mark.parametrize(
    ("description", "set_name", "expected"),
    [
        ("C: GARAGHAK'S SEWER 18ML ROW X6", "Contrast", "Garaghak's Sewer"),
        ("SHADE: CRYPTEK ARMOURSHADE (18ML) (6-PK)", "Shade", "Cryptek Armourshade"),
        ("KINDLEFLAME (6-PACK)", "Dry", "Kindleflame"),
        ("T: BLOOD FOR THE BLOOD GOD (12ML) 6-PACK", "Technical", "Blood for the Blood God"),
        ("AIR: XV-88 (24ML) (6-PACK)", "Air", "XV-88"),
        ("AIR: SONS OF HORUS GREEN (24ML) (6-PACK)", "Air", "Sons of Horus Green"),
        ("CITADEL MUNITORUM VARNISH (ROE) (X6)", "Spray", "Munitorum Varnish"),
        ("CORAX WHITE SPRAY PAINT (UK/ROW) (6-PK)", "Spray", "Corax White"),
        ("WHITE SCAR SPRAY PAINT (6-PACK) (ROW)", "Spray", "White Scar"),
        ("MECH.STANDARD GREY SPRAY (UK/ROW) (6-PK)", "Spray", "Mech.Standard Grey"),
        ("CORAX WHITE SPRAY (GLOBAL) (6-PACK)", "Spray", "Corax White"),
        ("TN: GNARLWOOD 1 12ML ROW", "Tone Pro", "Gnarlwood 1"),
        ("TE:BLENDING MEDIUM 18ML ROW", "Tone Pro", "Blending Medium"),
        ("Te: Lahmian Medium 24Ml Juc X6", "Technical", "Lahmian Medium"),
        ("B: Ratskin Flesh 12Ml Row X6", "Base", "Ratskin Flesh"),
        ("Shade: Kroak Green (18Ml) (6 Pack)", "Shade", "Kroak Green"),
        ("CONTRAST: GORE-GRUNTA FUR (18ML) (6 PCK)", "Contrast", "Gore-grunta Fur"),
    ],
)
def test_a_trade_description_becomes_a_name(description: str, set_name: str, expected: str) -> None:
    assert roster._trade_name(description, set_name) == expected


def test_a_release_takes_the_storefront_name_of_the_code_it_lists() -> None:
    trade_rows, storefront = red_relabel()
    result = run(trade_rows=trade_rows, storefront=storefront)
    row = rendered_release(result, WARHAMMER, "gw:22-01/layer/12ml")
    assert (row["name"], row["nameSource"]) == ("Test Red", "storefront")


def test_an_unlisted_release_takes_the_storefront_name_of_its_lineages_listed_release() -> None:
    trade_rows, storefront = red_relabel()
    result = run(trade_rows=trade_rows, storefront=[listing(RED_ROW, "Layer: Test Red Renamed", "Layer")])
    row = rendered_release(result, CITADEL, "gw:22-01/layer/12ml")
    assert (row["name"], row["nameSource"]) == ("Test Red Renamed", "storefront")


def test_with_no_storefront_name_in_the_lineage_a_release_is_named_from_its_trade_rows() -> None:
    result = run(trade_rows=[trade("99100004901", "LAYER: TEST UNSEEN (12ML) (6-PACK)", "22-49", volumeMl=12)])
    row = rendered_release(result, CITADEL, "gw:22-49/layer/12ml")
    assert (row["name"], row["nameSource"]) == ("Test Unseen", "trade")


def test_other_storefront_names_of_a_release_are_former_names() -> None:
    """GW renamed 'Ardcoat to Ardcoat Gloss Varnish; an older row for another code of the release
    still says the old name."""
    result = run(
        trade_rows=[
            trade("99100005001", "TECHNICAL: 'ARDCOAT (24ML) (6-PACK)", "27-03", volumeMl=24),
            trade("99100005002", "TECHNICAL: ARDCOAT GLOSS VARNISH (24ML) (6-PACK)", "27-03", volumeMl=24),
        ],
        storefront=[
            listing("99100005002", "Technical: Ardcoat Gloss Varnish", "Technical", family=None),
            listing("99100005001", "Technical: 'Ardcoat", "Technical", family=None, miss=9, last_seen="2026-10-03"),
        ],
    )
    row = rendered_release(result, CITADEL, "gw:27-03/technical/24ml")
    assert (row["name"], row["formerNames"]) == ("Ardcoat Gloss Varnish", ["'Ardcoat"])


# --- colour --------------------------------------------------------------------------------------


def test_colour_family_comes_from_the_release_else_from_its_lineage() -> None:
    trade_rows, storefront = red_relabel(family="Pink")
    result = run(trade_rows=trade_rows, storefront=storefront)
    assert release(result, WARHAMMER, "gw:22-01/layer/12ml").colour_family == "Pink"
    assert release(result, CITADEL, "gw:22-01/layer/12ml").colour_family == "Pink"


def test_a_lineage_whose_storefront_rows_carry_no_colour_family_is_colourless() -> None:
    result = run(
        trade_rows=[
            trade("99100005101", "TECHNICAL: TEST MEDIUM (24ML) (6-PACK)", "27-51", volumeMl=24),
            code_map("99100005102", "TE: TEST MEDIUM 24ML ROW X6", "27-51", "ROW", supersedes=["99100005101"], volumeMl=24),
            trade("99100005103", "TECHNICAL: TEST UNSEEN (24ML) (6-PACK)", "27-52", volumeMl=24),
        ],
        storefront=[listing("99100005102", "Technical: Test Medium", "Technical", family=None)],
    )
    for brand in (CITADEL, WARHAMMER):
        row = rendered_release(result, brand, "gw:27-51/technical/24ml")
        assert row.get("colourless") is True and "colourFamily" not in row
    unseen = rendered_release(result, CITADEL, "gw:27-52/technical/24ml")
    assert "colourless" not in unseen and "colourFamily" not in unseen


def test_a_lineage_with_one_coloured_storefront_row_is_not_colourless() -> None:
    trade_rows, _storefront = red_relabel()
    result = run(
        trade_rows=trade_rows,
        storefront=[
            listing(RED_ROW, "Layer: Test Red", "Layer", family="Red"),
            listing(RED, "Layer: Test Red", "Layer", family=None, miss=9, last_seen="2026-10-03"),
        ],
    )
    for brand in (CITADEL, WARHAMMER):
        row = rendered_release(result, brand, "gw:22-01/layer/12ml")
        assert (row.get("colourFamily"), "colourless" in row) == ("Red", False)


def test_tone_pro_group_and_tone_come_from_the_storefront() -> None:
    result = run(
        trade_rows=[tone_pro_row("99100005201", "TN: TEST VOID 1 12ML ROW", "20-021", volumeMl=12, releaseDate="2026-10-24")],
        storefront=[listing("99100005201", "Tone Pro: Test Void 1", "Tone Pro", family="Black", toneGroup="Test Void", tone=1)],
    )
    row = rendered_release(result, WARHAMMER, "gw:20-021/tone-pro/12ml")
    assert (row["name"], row["colourGroup"], row["tone"], row["colourFamily"]) == ("Test Void 1", "Test Void", 1, "Black")


def test_the_image_comes_from_the_listing_of_the_release() -> None:
    trade_rows, storefront = red_relabel()
    result = run(trade_rows=trade_rows, storefront=storefront)
    assert rendered_release(result, WARHAMMER, "gw:22-01/layer/12ml")["imageUrl"] == f"https://example.invalid/{RED_ROW}.jpg"
    assert "imageUrl" not in rendered_release(result, CITADEL, "gw:22-01/layer/12ml")


# --- the file ------------------------------------------------------------------------------------


def _full_example():
    trade_rows, storefront = red_relabel()
    register = [
        event("insert", "2022-06-27", RED, "LAYER: TEST RED (12ML) (6-PACK)", ssc="22-01"),
        event("recode", "2026-09-25", RED_ROW, "L: TEST RED 12ML ROW X6", ssc="22-01", old=RED),
        event("delete", "2022-06-13", "99100005301", "KINDLEFLAME (6-PACK)", ssc="23-02"),
    ]
    return trade_rows, register, storefront


def test_the_file_is_sorted_lf_and_omits_every_empty_key() -> None:
    trade_rows, register, storefront = _full_example()
    texts = roster.render(run(trade_rows, register, storefront))
    assert sorted(texts) == [CITADEL, WARHAMMER]
    text = texts[WARHAMMER]
    assert text.startswith(
        "# Generated by tools/acquisition/scripts/gen_gw_paint_roster.py from GW evidence, and the barcodes\n"
        "# shops state for GW's pots (shopBarcodes). Do not edit:\n"
        "# correct the evidence or data/paints/overrides.yaml instead.\n"
        "brand: Warhammer Colour\nbrandSlug: warhammer-colour\nreleases:\n"
    )
    assert "\r" not in text and "  - code: '99100000201'" in text
    documents = {slug: yaml.safe_load(t) for slug, t in texts.items()}

    def walk(value):
        if isinstance(value, dict):
            for item in value.values():
                assert item is not None and item != [] and item != {}
                walk(item)
        elif isinstance(value, list):
            for item in value:
                walk(item)

    for slug, document in documents.items():
        walk(document)
        release_keys = [r["releaseKey"] for r in document["releases"]]
        assert release_keys == sorted(release_keys)
        for r in document["releases"]:
            assert [s["code"] for s in r["skus"]] == sorted(s["code"] for s in r["skus"])
    assert documents[WARHAMMER]["releases"] == [
        {
            "releaseKey": "gw:22-01/layer/12ml",
            "lineage": "gw:22-01",
            "name": "Test Red",
            "nameSource": "storefront",
            "set": "Layer",
            "volumeMl": 12,
            "status": "current",
            "statusBasis": "gw-storefront",
            "introduced": "2026-09-25",
            "productCode": RED_ROW,
            "ean": "0000000000201",
            "additionalEans": ["0000000000202"],
            "skus": [
                {"code": RED_JUC, "ean": "0000000000202", "region": "JUC"},
                {"code": RED_ROW, "ean": "0000000000201", "region": "ROW", "introduced": "2026-09-25", "listed": True},
            ],
            "colourFamily": "Red",
            "imageUrl": f"https://example.invalid/{RED_ROW}.jpg",
            "supersedes": [{"brandSlug": CITADEL, "releaseKey": "gw:22-01/layer/12ml", "reason": "relabel"}],
        }
    ]


def test_the_output_depends_on_the_evidence_and_not_on_its_order() -> None:
    trade_rows, register, storefront = _full_example()
    first = roster.render(run(trade_rows, register, storefront))
    shuffled = random.Random(252)
    for rows in (trade_rows, register, storefront):
        shuffled.shuffle(rows)
    assert roster.render(run(trade_rows, register, storefront)) == first


def test_main_writes_the_rosters_under_the_data_root_it_is_given(tmp_path: Path) -> None:
    trade_rows, register, storefront = _full_example()
    products = tmp_path / "evidence" / "products"
    for source, name, rows in (
        ("mfr-gw-trade", "observations.jsonl", trade_rows),
        ("mfr-gw-trade", "register.jsonl", register),
        ("mfr-gw-webstore-paints", "observations.jsonl", storefront),
    ):
        (products / source).mkdir(parents=True, exist_ok=True)
        (products / source / name).write_text("".join(json.dumps(r) + "\n" for r in rows), encoding="utf-8")
    report = tmp_path / "report.json"
    assert roster.main(["--data", str(tmp_path), "--report", str(report)]) == 0
    written = {p.name: p.read_bytes().decode("utf-8") for p in (tmp_path / "paints" / "rosters").iterdir()}
    assert written == {f"{slug}.yaml": text for slug, text in roster.render(run(trade_rows, register, storefront)).items()}
    assert json.loads(report.read_text(encoding="utf-8"))["counts"]["releases.warhammer-colour"] == 1


def test_main_writes_nothing_without_trade_evidence(tmp_path: Path) -> None:
    assert roster.main(["--data", str(tmp_path)]) == 1
    assert not (tmp_path / "paints").exists()


def test_a_brand_without_a_release_gets_no_file(tmp_path: Path) -> None:
    result = run(register=[event("delete", "2022-06-13", "99100005401", "KINDLEFLAME (6-PACK)", ssc="23-02")])
    assert sorted(roster.render(result)) == [CITADEL]


# --- the barcodes shops state --------------------------------------------------------------------


def two_reds(*shops, old=10, new=20):
    """Test Red's Citadel pot and its Warhammer Colour relabel, with the barcodes GW gives each."""
    rows = [
        trade(RED, "LAYER: TEST RED (12ML) (6-PACK)", "22-01", ean=barcode(old), volumeMl=12),
        code_map(RED_ROW, "L: TEST RED 12ML ROW X6", "22-01", "ROW", supersedes=[RED], ean=barcode(new), volumeMl=12),
    ]
    result = run(rows, shops=shops)
    return result, release(result, CITADEL, "gw:22-01/layer/12ml"), release(result, WARHAMMER, "gw:22-01/layer/12ml")


def refused(result) -> list[str]:
    return lines(result, "shop_barcodes_refused")


def test_a_shops_barcode_joins_the_pot_gws_barcodes_place_it_on() -> None:
    result, old, new = two_reds(
        shop("ret-a", "Layer: Test Red (12ml) 22-01", barcode(5)),
        shop("ret-b", "Citadel Layer Paint - Test Red", barcode(5), sku="22-01"),
        shop("ret-a", "Test Red new pot", barcode(25), sku="GWS22-01"),
    )
    assert (old.ean, old.additional_eans) == (barcode(10), [barcode(5)])
    assert (new.ean, new.additional_eans) == (barcode(20), [barcode(25)])
    row = rendered_release(result, CITADEL, "gw:22-01/layer/12ml")
    assert row["shopBarcodes"] == [{"ean": barcode(5), "statedBy": ["ret-a", "ret-b"]}]
    # Nobody says which of the release's codes it is on.
    assert [sku["ean"] for sku in row["skus"]] == [barcode(10)]
    assert not refused(result)


def test_a_barcode_between_the_two_pots_is_refused() -> None:
    result, old, new = two_reds(shop("ret-a", "Test Red 12ml", barcode(15), sku="22-01"))
    assert not old.additional_eans and not new.additional_eans
    assert len(refused(result)) == 1 and "do not tell whether it is the Citadel pot" in refused(result)[0]
    # GW giving the two in the other order would tell nothing either.
    result, *_ = two_reds(shop("ret-a", "Test Red 12ml", barcode(5), sku="22-01"), old=20, new=10)
    assert len(refused(result)) == 1


def test_a_barcode_gw_states_too_is_gws() -> None:
    result, old, _new = two_reds(shop("ret-a", "Test Red", barcode(10), sku="22-01"))
    assert (old.ean, old.shop_barcodes, refused(result)) == (barcode(10), {}, [])


@pytest.mark.parametrize("row", [
    {"sku": "22-01"},
    {"sku": "GWS22-01"},
    {"sku": "GWS22-01-12ML"},
    {"sku": "GW-22-01"},
    {"sku": "GW-22-01-80"},
    {"sku": RED},
    {"sku": RED + "06"},  # the code and the pack it came in
    {"name": "Layer: Test Red - 22-01"},
])
def test_the_ways_a_shop_writes_the_hobby_number(row: dict) -> None:
    _result, old, _new = two_reds(shop("ret-a", row.get("name", "Test Red"), barcode(5), sku=row.get("sku")))
    assert old.additional_eans == [barcode(5)]


def test_a_row_without_a_hobby_number_or_with_two_is_not_a_pots() -> None:
    for name in ("Test Red 12ml", "Test Red 22-01 / 22-02"):
        result, old, _new = two_reds(shop("ret-a", name, barcode(5)))
        assert not old.additional_eans and not refused(result)


@pytest.mark.parametrize("title, agrees", [
    ("Warhammer Layer Paint: Grey Knight Armour (12ml)", True),
    ("GRAY KNIGHT ARMOR", True),
    ("Grey Night Armour", True),  # misspelt
    ("Grey Knight", True),
    ("Caledor Blue", False),
    ("Layer Paint", False),  # says nothing
    ("Grey Knight Armour 2", False),  # a tone's number is part of its name
])
def test_the_title_has_to_name_the_paint(title: str, agrees: bool) -> None:
    result = run([trade(RED, "LAYER: GREY KNIGHT ARMOUR (12ML)", "22-01", volumeMl=12)], shops=[shop("ret-a", title, barcode(5), sku="22-01")])
    assert bool(release(result, CITADEL, "gw:22-01/layer/12ml").ean) is agrees
    assert bool(refused(result)) is not agrees


def test_a_release_gw_gives_no_barcode_takes_the_newest_a_shop_states() -> None:
    result = run(
        [trade(RED, "LAYER: TEST RED (12ML)", "22-01", volumeMl=12)],
        shops=[shop("ret-a", "Test Red", barcode(n), sku="22-01") for n in (3, 7, 5)],
    )
    found = release(result, CITADEL, "gw:22-01/layer/12ml")
    assert (found.ean, found.additional_eans) == (barcode(7), [barcode(3), barcode(5)])


def test_of_two_sizes_the_title_says_which() -> None:
    rows = [
        trade(RED, "SHADE: TEST WASH (24ML)", "24-01", volumeMl=24),
        trade("99100000102", "SHADE: TEST WASH (18ML)", "24-01", volumeMl=18),
    ]
    result = run(rows, shops=[shop("ret-a", "Test Wash 18 ml", barcode(1), sku="24-01"), shop("ret-b", "Test Wash", barcode(2), sku="24-01")])
    assert release(result, CITADEL, "gw:24-01/shade/18ml").ean == barcode(1)
    assert release(result, CITADEL, "gw:24-01/shade/24ml").ean is None
    assert len(refused(result)) == 1 and "2 releases of that name" in refused(result)[0]
    # Of a wash that went from one range to another, the shop's title may say which it has.
    rows[1] = trade("99100000102", "TECHNICAL: TEST WASH (24ML)", "24-01", volumeMl=24)
    result = run(rows, shops=[shop("ret-a", "TECHNICAL: TEST WASH", barcode(1), sku="24-01")])
    assert [r.set for r in result.releases if r.shop_barcodes] == ["Technical"]


def test_a_value_that_is_not_a_barcode_of_this_paint_is_refused() -> None:
    wrong_digit = barcode(5)[:-1] + str((int(barcode(5)[-1]) + 1) % 10)
    others = [
        trade("99100000109", "LAYER: TEST BLUE (12ML)", "22-09", ean=barcode(8), volumeMl=12),
        trade("99120000001", "TEST SQUAD", "48-01", ean=barcode(9)),
        trade(RED, "LAYER: TEST RED (12ML)", "22-01", volumeMl=12),
    ]
    for value in (wrong_digit, "99100000101069", "4006381333931", barcode(8), barcode(9)):
        result = run(others, shops=[shop("ret-a", "Test Red", value, sku="22-01")])
        assert release(result, CITADEL, "gw:22-01/layer/12ml").ean is None, value
        assert len(refused(result)) == 1, value


def test_a_barcode_two_shops_give_two_paints_goes_to_neither() -> None:
    rows = [trade(RED, "LAYER: TEST RED (12ML)", "22-01", volumeMl=12), trade("99100000109", "LAYER: TEST BLUE (12ML)", "22-09", volumeMl=12)]
    result = run(rows, shops=[shop("ret-a", "Test Red", barcode(5), sku="22-01"), shop("ret-b", "Test Blue", barcode(5), sku="22-09")])
    assert not any(r.ean for r in result.releases)
    assert refused(result) == [f"{barcode(5)}: shops give it to gw:22-01/layer/12ml and gw:22-09/layer/12ml"]


def test_the_shops_are_every_other_ledger_less_what_is_disbelieved(tmp_path: Path) -> None:
    kept, disbelieved = shop("ret-a", "Test Red", barcode(5), sku="22-01"), shop("ret-a", "Test Blue", barcode(6), sku="22-09")
    ledgers = {
        "ret-a": [kept, disbelieved, {**kept, "key": "ret-a:x", "ean": None}, {**kept, "key": "ret-a:y", "manufacturer": "vallejo"}],
        "mfr-gw-trade": [kept],
        "mfr-gw-webstore-paints": [kept],
    }
    for source, rows in ledgers.items():
        directory = tmp_path / "evidence" / "products" / source
        directory.mkdir(parents=True)
        (directory / "observations.jsonl").write_text("".join(json.dumps(r) + "\n" for r in rows), encoding="utf-8")
    (tmp_path / "catalog").mkdir()
    (tmp_path / "catalog" / "matches.yaml").write_text(f"rejectEans:\n  'ret-a:Test Blue': ['{barcode(6)}']\n", encoding="utf-8")
    assert roster.load_evidence(tmp_path).shops == [kept]

    item = {"sku": "GW-22-01", "ean": f"{barcode(7)};{barcode(8)}", "name": "Test Red", "url": "https://s.example/en/test-red/", "store": "s"}
    (tmp_path / "paints" / "stores").mkdir(parents=True)
    (tmp_path / "paints" / "stores" / "citadel-colour.yaml").write_text(json.dumps({"citadel-colour": {"items": [item]}}), encoding="utf-8")
    old_pot = {"key": "s:test-red", "sku": "GW-22-01", "name": "Test Red"}
    assert roster.load_evidence(tmp_path).shops == [kept, {**old_pot, "ean": barcode(7)}, {**old_pot, "ean": barcode(8)}]


# --- the pots of GW's former webstore ------------------------------------------------------------


def old_red(**hints):
    return trade(RED, "LAYER: TEST RED (12ML) (6-PACK)", "22-01", volumeMl=12, **hints)


@pytest.mark.parametrize(
    "archived",
    [
        page("99189900001", "Layer: Test Red"),
        page("99189900001", "Test Red", shelves=["Layer"]),
        page("99189900001", "Citadel Layer: Test Red (UK)", shelves=["GW: Painting and Modelling - Browse Paint by Type - Layer"]),
        page("99189900001", "Test Red", volumeMl=12),
        page("99189900001", "Layer: Test Red (12ml)"),
        page("99189900001", "Test Red", path="Layer-Test-Red-12ML"),
    ],
)
def test_an_archived_code_joins_the_pot_its_page_describes(archived: dict) -> None:
    result = run([old_red()], archive=[archived])
    (only,) = result.releases
    assert [s.code for s in only.skus] == [RED, "99189900001"]
    assert (only.product_code, only.name_source) == (RED, "trade")


def test_an_archived_size_no_trade_file_has_is_a_release_the_later_size_replaced() -> None:
    result = run([trade(RED, "TECHNICAL: TEST EARTH (24ML)", "27-01", volumeMl=24)], archive=[page("99189900001", "Technical: Test Earth", volumeMl=12)])
    old, new = release(result, CITADEL, "gw:27-01/technical/12ml"), release(result, CITADEL, "gw:27-01/technical/24ml")
    assert (old.status, old.status_basis, old.superseded_by) == ("discontinued", "superseded", (new, "resize"))
    assert (old.name, old.product_code) == ("Test Earth", "99189900001")
    assert new.status == "current"


def test_a_pot_gw_stopped_making_before_its_trade_files_is_a_release_under_its_code() -> None:
    result = run(archive=[page("99209900001", "Citadel Test White Spray", volumeMl=400), page("99209900002", "Test White Spray", volumeMl=400)])
    only = release(result, CITADEL, "gw:99209900001/spray/400ml")
    assert (only.status, only.status_basis, only.superseded_by) == ("discontinued", "gw-trade", None)
    assert (only.name, only.set, only.product_code) == ("Test White", "Spray", "99209900002")
    text = rendered_release(result, CITADEL, "gw:99209900001/spray/400ml")
    assert text["nameSource"] == "archive" and "statusDate" not in text and "introduced" not in text


def test_an_archived_short_name_finds_the_paint_it_begins() -> None:
    rows = [trade("99200000001", "TEST SHIELD SATIN VARNISH SPRAY", "62-01", volumeMl=400)]
    result = run(rows, archive=[page("99209900001", "Test Shield", volumeMl=400)])
    assert [s.code for s in release(result, CITADEL, "gw:62-01/spray/400ml").skus] == ["99200000001", "99209900001"]


def test_an_archived_pot_that_could_be_two_or_states_no_range_is_reported() -> None:
    rows = [old_red(), trade("99100000109", "BASE: TEST RED (12ML)", "21-09", volumeMl=12)]
    result = run(rows, archive=[page("99189900001", "Test Red"), page("99189900002", "Test Gone")])
    assert len(result.releases) == 2
    assert lines(result, "archived_pots_unplaced") == [
        "99189900001 Test Red: fits gw:21-09/base/12ml, gw:22-01/layer/12ml",
        "99189900002 Test Gone: fits no release",
    ]


def test_an_archived_page_says_nothing_about_a_code_the_trade_files_have() -> None:
    rows = [trade("99189900001", "LAYER: TEST RED (12ML)", "22-01", volumeMl=12)]
    result = run(rows, archive=[page("99189900001", "Layer: Test Crimson", volumeMl=24), page("99120000001", "Test Squad")])
    assert keys(result) == [(CITADEL, "gw:22-01/layer/12ml")]
    assert lines(result, "archived_names_that_differ") == ["99189900001 Layer: Test Crimson: Test Red"]


# --- the committed rosters -----------------------------------------------------------------------


def test_the_committed_rosters_are_what_the_committed_evidence_generates() -> None:
    """A roster is never edited by hand: regenerate it from the committed evidence and it must come
    out byte for byte. Skips until data/paints/rosters/ is committed."""
    rosters_dir = REPO_DATA / "paints" / "rosters"
    if not rosters_dir.exists():
        pytest.skip("data/paints/rosters/ is not committed yet")
    expected = roster.render(roster.build(roster.load_evidence(REPO_DATA)))
    committed = {p.stem: p.read_bytes().decode("utf-8").replace("\r\n", "\n") for p in sorted(rosters_dir.glob("*.yaml"))}
    assert sorted(committed) == sorted(expected), "a roster file no brand produces, or a brand without its file"
    for slug, text in expected.items():
        assert committed[slug] == text, (
            f"data/paints/rosters/{slug}.yaml differs from what the committed evidence generates: run "
            "`uv run --with pyyaml python tools/acquisition/scripts/gen_gw_paint_roster.py` from the repo root"
        )
