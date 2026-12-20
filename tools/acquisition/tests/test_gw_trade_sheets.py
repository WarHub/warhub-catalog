"""gw-trade-sheets strategy: the parsing gates that keep bad barcodes out of the catalog.

The three hazards under test are the ones measured in
`docs/research/2026-07-22-gw-trade-barcode-retrieval.md` SS4.2 -- each would silently corrupt data
rather than fail loudly, which is why they get dedicated tests:

1. GW's 12-digit INTERNAL codes parse as valid UPC-A and would be stored as retail barcodes.
2. 14-digit `Barcode (6-Pack)` values are GTIN-14 case codes, not retail barcodes.
3. The media API degrades to an empty-assets HTTP 200 under load instead of returning 429, which
   makes a paginator silently under-report and still pass its contract.
"""
import collections
import datetime as dt

import pytest

from warhub_acquisition.acquire.client import FetchError
from warhub_acquisition.acquire.strategies.gw_trade_sheets import (
    _clean_ean,
    _fetch_page,
    _volume_ml,
    _is_discontinued,
    _merge,
    _read_sheet,
    _release_date_is_future,
    _select_workbooks,
    _sheet_role,
)
from warhub_acquisition.models.observation import Observation


def _obs(**kwargs):
    base = dict(
        key="mfr-gw-trade:99120202075",
        manufacturer="Games Workshop",
        name="CITIES OF SIGMAR: MALLUS",
        sku="99120202075",
        ean="5011921252848",
        firstSeen="2026-07-22",
        lastSeen="2026-07-22",
        extractor="gw-trade-sheets",
    )
    base.update(kwargs)
    return Observation(**base)


class _FakeSheet:
    def __init__(self, title, rows):
        self.title = title
        self._rows = rows

    def iter_rows(self, values_only=True):
        yield from self._rows


# --- hazard 1: GW internal codes must never become barcodes ------------------------------------


def test_gw_internal_12_digit_code_is_rejected():
    """`608899990183` is product code 60889999018 + a check digit -- NOT a retail barcode.

    It is a valid UPC-A, so `ean.canonical_ean` zero-pads it to `0608899990183` and returns it
    happily. Only the GS1-prefix allowlist stops it. ~85 such rows exist in the live register.
    """
    assert _clean_ean("608899990183") is None


def test_real_gw_ean13_is_accepted():
    assert _clean_ean("5011921185917") == "5011921185917"


def test_hyphenated_ean_is_accepted():
    """Trade Direct Range and the paint sheets present barcodes hyphenated before the check digit."""
    assert _clean_ean("501192118591-7") == "5011921185917"


def test_black_library_isbn13_is_accepted():
    """Bookland 978/979 prefixes are legitimate EAN-13s and already first-class in the catalog."""
    assert _clean_ean("9781836092940") == "9781836092940"


def test_foreign_prefix_ean_is_rejected():
    """A checksum-valid EAN-13 outside GW's GS1 prefix is not a GW barcode -- reject rather than
    trust a sheet cell that has drifted into the wrong column."""
    assert _clean_ean("4006381333931") is None


def test_bad_checksum_is_rejected():
    assert _clean_ean("5011921185918") is None


# --- hazard 2: case codes are not retail barcodes ----------------------------------------------


def test_gtin14_six_pack_case_code_is_rejected():
    """`Barcode (6-Pack)` carries a 14-digit trade/case code for the outer, not the unit EAN."""
    assert _clean_ean("99189950208064") is None


@pytest.mark.parametrize("raw", [None, "", "   ", "n/a", "0"])
def test_empty_and_junk_values_are_rejected(raw):
    assert _clean_ean(raw) is None


# --- hazard 3: silent throttle must not read as end-of-results ---------------------------------


class _FakeClient:
    def __init__(self, payload):
        self._payload = payload

    def get_json_response(self, url, params=None, headers=None):
        return self._payload, {}


def test_empty_assets_while_items_outstanding_raises_rate_limited():
    """GW returns HTTP 200 + `assets: []` under load rather than 429.

    Accepting that as end-of-results is how a run collects a fraction of the data and still passes
    its contract. It must surface as a rate-limited FetchError so the run is marked degraded.
    """
    client = _FakeClient({"page": 5, "total_items": 468, "assets": []})
    with pytest.raises(FetchError) as excinfo:
        _fetch_page(client, "https://x", "nonce", 220, 5, expect_more=True)
    assert excinfo.value.rate_limited is True


def test_empty_assets_at_genuine_end_is_not_an_error():
    """The same empty page IS end-of-results once the caller has all `total_items` -- no error."""
    client = _FakeClient({"page": 6, "total_items": 468, "assets": []})
    payload = _fetch_page(client, "https://x", "nonce", 220, 6, expect_more=False)
    assert payload["assets"] == []


# --- unreleased-product policy gate ------------------------------------------------------------


def test_future_release_date_is_dropped():
    """Policy, not data quality: GW's Trade Terms name product release dates and unreleased product
    info as Confidential Information, so not-yet-released rows never enter the catalog."""
    row = {"Release Date": dt.datetime(2026, 8, 8)}
    assert _release_date_is_future(row, "2026-07-22") is True


def test_past_release_date_is_kept():
    row = {"Release Date": dt.datetime(2026, 5, 30)}
    assert _release_date_is_future(row, "2026-07-22") is False


def test_row_without_release_date_is_kept():
    """Most rows (the whole InsertDelete register) have no release-date column at all."""
    assert _release_date_is_future({"Product Code": "99120202075"}, "2026-07-22") is False


# --- header handling ---------------------------------------------------------------------------


def test_rows_skips_leading_banner_row():
    """AU/NZ price files put a paragraph of RRP small print in row 1 and the header in row 2."""
    sheet = _FakeSheet(
        "Australia Price Change",
        [
            ("Note: Recommended Retail prices (RRPs) are not binding...", None, None, None),
            ("Range", "Code", "Barcode", "Product Description"),
            ("Best Sellers", "60010199059", "5011921199280", "40K Introductory Set"),
        ],
    )
    header, rows = _read_sheet(sheet)
    assert header == ["Range", "Code", "Barcode", "Product Description"]
    assert len(rows) == 1
    assert rows[0]["Barcode"] == "5011921199280"
    assert rows[0]["Code"] == "60010199059"


@pytest.mark.parametrize(
    "size,name,expected",
    [
        ("12ml", "BASE: AVERLAND SUNSET (12ML) (6-PACK)", 12),
        ("400ml", "CHAOS BLACK SPRAY (6-PK)", 400),
        ("-", "MEPHISTON RED 12ML (6-PACK)", 12),          # size column blank -> parse from name
        (None, "SHADE: NULN OIL (18ML) (6 PACK)", 18),
        ("-", "SYNTHETIC BASE BRUSH (SMALL) (X3)", None),  # a brush has no ml
        (None, "COMBAT PATROL: SPACE MARINES", None),
    ],
)
def test_volume_ml(size, name, expected):
    assert _volume_ml(size, name) == expected


def test_rows_finds_china_header_under_multi_cell_banner():
    """The China Order Form's row 1 is a label banner with >=3 non-empty cells -- a naive
    "first substantial row" detector picks it and every real row zips against the wrong keys,
    silently yielding zero observations. The header must be found by column token instead."""
    sheet = _FakeSheet(
        "20.07.2026",
        [
            ("Releases For Next Week", None, "Releases For This Week", None, None, "Order Total:", "0"),
            ("下周新品", None, "这周新品", None, None, "订单总额：", None),
            (None, None, None, None, None, None, None),
            ("Release Date (China)", "Product Code", "Short Code", "Description (ENG)",
             "Category (ENG)", "Barcode", "Release Date (Global)"),
            ("2026-08-08", "99120199169", "73-401", "COMBAT PATROL: BATTLEZONE",
             "40K - Generic", "5011921274604", "2026-08-08"),
        ],
    )
    _header, rows = _read_sheet(sheet)
    assert len(rows) == 1
    assert rows[0]["Product Code"] == "99120199169"
    assert rows[0]["Barcode"] == "5011921274604"
    assert rows[0]["Category (ENG)"] == "40K - Generic"


# --- workbook selection ------------------------------------------------------------------------


EXCLUDE = ["(?i)price", "价格", "(?i)planogram", "(?i)packaging"]


def test_select_workbooks_takes_every_spreadsheet_a_title_pattern_does_not_exclude():
    """Selection is by EXCLUSION now. The allow-list it replaced missed `Insert_Delete_25.09.2026`
    (no longer `InsertDelete`), the Tone Pro workbook (no pattern named it) and every
    Chinese-titled re-upload -- each skipped without a sound. A non-spreadsheet is not listed."""
    assets = {
        "https://x/assets/2025/04/Individual Barcodes April 2025__1.xlsx": {
            "file_name": "Individual Barcodes April 2025__1.xlsx"
        },
        "https://x/assets/2026/05/InsertDelete18.05.2026.xlsx": {
            "file_name": "InsertDelete18.05.2026.xlsx"
        },
        "https://x/assets/2026/06/P20 Planogram.xlsx": {"file_name": "P20 Planogram.xlsx"},
        "https://x/assets/2026/06/Trade Terms.pdf": {"file_name": "Trade Terms.pdf"},
        "https://x/assets/2026/06/独立条形码 2025年4月_1.xlsx": {"file_name": "独立条形码 2025年4月_1.xlsx"},
        "https://x/assets/2026/08/中国价格调整 - 2026年9月__1.xlsx": {"file_name": "中国价格调整 - 2026年9月__1.xlsx"},
        "https://x/assets/2026/09/Warhammer Tone Pro Codes and Barcodes (individual, RoW).xlsx": {
            "file_name": "Warhammer Tone Pro Codes and Barcodes (individual, RoW).xlsx"
        },
        "https://x/assets/2026/10/Insert_Delete_25.09.2026.xlsx": {"file_name": "Insert_Delete_25.09.2026.xlsx"},
        "https://x/assets/2026/10/WARHAMMER TONE PRO PRICES UK.xlsx": {"file_name": "WARHAMMER TONE PRO PRICES UK.xlsx"},
    }
    selected, inventory = _select_workbooks(assets, EXCLUDE)

    assert [a["file_name"] for _u, a in selected] == [
        "Individual Barcodes April 2025__1.xlsx",
        "InsertDelete18.05.2026.xlsx",
        "独立条形码 2025年4月_1.xlsx",
        "Warhammer Tone Pro Codes and Barcodes (individual, RoW).xlsx",
        "Insert_Delete_25.09.2026.xlsx",
    ]  # file_url order: the upload month decides which workbook a first-wins merge keeps
    excluded = {e["fileName"]: e["reason"] for e in inventory.values() if e.get("status") == "excluded"}
    assert excluded == {
        "P20 Planogram.xlsx": "title matches (?i)planogram",
        "中国价格调整 - 2026年9月__1.xlsx": "title matches 价格",
        "WARHAMMER TONE PRO PRICES UK.xlsx": "title matches (?i)price",
    }
    assert "https://x/assets/2026/06/Trade Terms.pdf" not in inventory
    assert list(inventory) == sorted(inventory)


def test_title_exclusion_reads_the_asset_title_and_ignores_case():
    """A file name can hide what the listing's title says, and `PRICES` must not slip past a
    pattern written in lower case: an exclusion names a kind of file, however GW spells it."""
    assets = {
        "https://x/assets/2026/10/export_1.xlsx": {"file_name": "export_1.xlsx", "title": "ANZ Price Changes"},
        "https://x/assets/2026/10/PRICES.xlsx": {"file_name": "PRICES.xlsx"},
    }
    selected, inventory = _select_workbooks(assets, ["price"])

    assert selected == []
    assert inventory["https://x/assets/2026/10/export_1.xlsx"]["title"] == "ANZ Price Changes"


# --- cross-workbook merge ----------------------------------------------------------------------


def test_merge_keeps_price_from_the_workbook_that_has_one():
    """Regression: the same code appears in InsertDelete (no price column) and Trade Direct Range
    (the RRP). Last-wins assignment blanked priceGbp for every product depending on filename sort
    order -- caught only by inspecting a real harvest, where every priceGbp came back null."""
    priced = _obs(priceGbp=25.0)
    unpriced = _obs(priceGbp=None)
    assert _merge(priced, unpriced).priceGbp == 25.0
    assert _merge(unpriced, priced).priceGbp == 25.0


def test_insertions_row_does_not_revive_a_deleted_product():
    """The trap: `Insertions` means "entered the range on date X", NOT "currently sold".

    1,683 codes (measured 2026-07-22) appear in BOTH Insertions and Deletions -- added, later
    withdrawn, genuinely discontinued. An earlier version of this strategy treated any
    non-archived sighting as evidence of currency and silently revived all of them, halving the
    discontinued count from 2,658 to 1,216.
    """
    assert _is_discontinued({"withdrawn", "historical"}) is True


def test_current_range_listing_does_revive_a_deleted_product():
    """Presence in a CURRENT range sheet (Trade Direct Range, paint sheets) legitimately overrides
    a stale Deletions row -- that is a genuine re-introduction."""
    assert _is_discontinued({"withdrawn", "current"}) is False


def test_never_deleted_is_not_discontinued():
    assert _is_discontinued({"historical"}) is False
    assert _is_discontinued({"current"}) is False
    assert _is_discontinued(set()) is False


def test_unknown_vendor_name_fails_loudly():
    """Emitting the raw vendor NAME instead of the taxonomy SLUG mints a parallel manufacturer and
    duplicates the entire GW catalog (+7,999 products, +7,157 conflicts when this regressed). The
    lookup must therefore fail loudly rather than pass an unresolved string through."""
    from warhub_acquisition.acquire.runner import AcquireContext
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import gw_trade_sheets_strategy
    from warhub_acquisition.models.descriptor import SourceDescriptor
    from warhub_acquisition.taxonomy import Taxonomy

    descriptor = SourceDescriptor(
        id="mfr-gw-trade",
        kind="manufacturer",
        strategy="gw-trade-sheets",
        baseUrl="https://trade.games-workshop.com",
        scope={"manufacturer": "Not A Real Vendor", "excludeTitlePatterns": EXCLUDE},
    )
    context = AcquireContext(taxonomy=Taxonomy(manufacturers={}), mappings={}, run_date="2026-07-22")
    with pytest.raises(ValueError, match="not a known vendor name"):
        gw_trade_sheets_strategy(descriptor, _FakeClient({}), {}, context)


@pytest.mark.parametrize(
    "title,role",
    [
        ("Deletions", "withdrawn"),
        ("deletions", "withdrawn"),
        ("Insertions", "historical"),
        ("Code Changes", "historical"),
        ("Sheet1", "current"),
        ("Paints", "current"),
        ("Brushes", "current"),
    ],
)
def test_sheet_roles(title, role):
    assert _sheet_role(title) == role


def test_merge_unions_hints():
    merged = _merge(_obs(hints={"sscCode": "70-863"}), _obs(hints={"tradeCategory": "BS:A"}))
    assert merged.hints == {"sscCode": "70-863", "tradeCategory": "BS:A"}


# --- re-coding lineage (Code Changes sheet) ---------------------------------------------------


def _lineage(pairs):
    """Run _attach_lineage over (key, old_code, raw_old_barcode[, changed_on[, old_ssc]]) rows."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _attach_lineage

    observations = {"mfr-gw-trade:99120202075": _obs()}
    stats = collections.defaultdict(int)
    _attach_lineage([tuple(p) + (None,) * (5 - len(p)) for p in pairs], observations, stats)
    return observations["mfr-gw-trade:99120202075"], stats


def test_code_change_records_predecessor_code_and_barcode():
    obs, stats = _lineage([("mfr-gw-trade:99120202075", "99120202012", "5011921062164")])
    assert obs.hints["supersedes"] == [{"productCode": "99120202012", "ean": "5011921062164"}]
    assert stats["lineage_links"] == 1
    assert stats["lineage_with_barcode"] == 1


def test_wh_colour_rebrand_row_yields_new_sku_plus_its_predecessor():
    """The WH Colour workbook is the rebrand register: `Original SKU` -> `New SKU` with the NEW
    barcode. Its rows used to die unread because none of the accepted code columns existed in it,
    silently losing 604 barcodes the catalog has never seen."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _first, _predecessor

    row = {
        "Original SKU": "99189960061",
        "Original Pack SKU": "9918996006106",
        "New SKU": "99189960262",
        "SSC": "27-19",
        "Product Description": "C:NIGHTHAUNT GLOOM 18ML ROW X6",
        "New Individual barcode": "501192126251-9",
        "Range": "BS:A",
    }
    assert _first(row, "Product Code", "New Product Code", "Unit Code", "Individual Code",
                  "New SKU") == "99189960262"
    assert _clean_ean(row["New Individual barcode"]) == "5011921262519"
    # no Old Barcode column in this workbook -> the link carries the code alone, never a guess
    assert _predecessor(row, "2026-07-30") == ("99189960061", None, None, None)


def test_row_hints_are_verbatim_and_carry_no_category_stamp():
    """The judgement that a `Paint -` range or a `Paint` tab means `paint` lives in
    data/catalog/taxonomy/category-rules/mfr-gw-trade.yaml since 2026-09-02, not here: a stamp
    written by a harvester is a `stated` claim no table can correct. The strategy records what the
    sheet says and nothing more."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _row_hints

    hints = _row_hints(
        {"SSC": "27-19", "Range": "BS:A", "SIZE": "18ml"}, "Paint", "C:NIGHTHAUNT GLOOM 18ML ROW X6"
    )
    assert hints == {"sscCode": "27-19", "tradeCategory": "BS:A", "sheets": ["Paint"], "volumeMl": 18}
    assert "category" not in _row_hints({"Trade range": "Paint - WH Colour - Base"}, "Sheet1", "X")
    assert "sheets" not in _row_hints({"Trade range": "Spray - Colour"}, "  ", "X")


def test_merge_unions_list_hints():
    """A product seen on the rebrand workbook's `Paint` tab and on the Trade Direct `Sheet1` keeps
    both tabs; scalar hints keep the first value as before."""
    merged = _merge(
        _obs(hints={"sheets": ["Sheet1"], "tradeCategory": "Paint - WH Colour - Base"}),
        _obs(hints={"sheets": ["Paint", "Sheet1"], "tradeCategory": "BS:A"}),
    )
    assert merged.hints == {"sheets": ["Sheet1", "Paint"], "tradeCategory": "Paint - WH Colour - Base"}


def test_cumulative_restatement_does_not_look_like_a_placeholder():
    """REGRESSION. The InsertDelete register is cumulative: each workbook generation restates every
    past code change, so a genuine old barcode is seen many times -- always against the SAME old
    code. An occurrence-count filter therefore rejects EVERY barcode (measured live: 2,729 rows for
    919 real edges, 0 barcodes surviving). The test is 'claimed by more than one distinct old
    code', not 'seen more than once'."""
    rows = [("mfr-gw-trade:99120202075", "99120202012", "5011921062164")] * 3
    obs, stats = _lineage(rows)
    assert obs.hints["supersedes"] == [{"productCode": "99120202012", "ean": "5011921062164"}]
    assert stats["lineage_with_barcode"] == 1
    assert stats["lineage_placeholder_barcodes"] == 0


def test_placeholder_old_barcode_is_dropped_but_the_code_link_survives():
    """GW reuses filler values in `Old Barcode` across unrelated products -- 14 of them, one on 29
    rows (measured 2026-07-22). Asserting those would invent barcode links between unrelated
    products; the renumbering itself is still real, so only the barcode is dropped."""
    filler = "5011921182312"
    obs, stats = _lineage(
        [
            ("mfr-gw-trade:99120202075", "99120202012", filler),
            ("mfr-gw-trade:99120202075", "99120202013", filler),
        ]
    )
    assert obs.hints["supersedes"] == [
        {"productCode": "99120202012"},
        {"productCode": "99120202013"},
    ]
    assert stats["lineage_placeholder_barcodes"] == 2
    assert stats["lineage_with_barcode"] == 0


def test_lineage_old_barcode_obeys_the_gs1_prefix_gate():
    """A 12-digit GW internal code parses as a valid UPC-A -- it must never become a barcode here
    either, exactly as on the primary column."""
    obs, _ = _lineage([("mfr-gw-trade:99120202075", "99120202012", "608899990183")])
    assert obs.hints["supersedes"] == [{"productCode": "99120202012"}]


def test_repeated_code_change_rows_dedup_and_prefer_the_one_with_a_barcode():
    obs, stats = _lineage(
        [
            ("mfr-gw-trade:99120202075", "99120202012", None),
            ("mfr-gw-trade:99120202075", "99120202012", "5011921062164"),
        ]
    )
    assert obs.hints["supersedes"] == [{"productCode": "99120202012", "ean": "5011921062164"}]
    assert stats["lineage_links"] == 1


def test_lineage_for_a_code_with_no_observation_is_counted_not_invented():
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _attach_lineage

    stats = collections.defaultdict(int)
    _attach_lineage([("mfr-gw-trade:missing", "99120202012", "5011921062164", None, None)], {}, stats)
    assert stats["lineage_unmatched"] == 1
    assert stats["lineage_links"] == 0


def test_predecessor_is_absent_on_sheets_without_old_columns():
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _predecessor

    assert _predecessor({"Product Code": "99120202075", "Barcode": "5011921252848"}) == (
        None,
        None,
        None,
        None,
    )
    # The real header, verified live against InsertDelete18.05.2026.xlsx sheet `Code Changes`:
    # New Product Code | Old Product Code | Description | New SS Code | Old SSC Code |
    # New Barcode | Old Barcode | Trade Range | Date
    assert _predecessor(
        {
            "New Product Code": "52170299004",
            "Old Product Code": " 5217 0299003 ",
            "Old Barcode": "5011921219254",
            "Date": dt.datetime(2026, 3, 30),
        },
        "2026-07-22",
    ) == ("52170299003", "5011921219254", "2026-03-30", None)


def test_future_dated_code_change_keeps_the_pair_but_drops_the_date():
    """Dates are ingestable EXCEPT forward-looking ones -- the same policy gate that excludes
    unreleased products. The renumbering itself is still a fact; only the date is withheld."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _predecessor

    code, barcode, changed, _ = _predecessor(
        {
            "Old Product Code": "52170299003",
            "Old Barcode": "5011921219254",
            "Date": dt.datetime(2026, 12, 25),
        },
        "2026-07-22",
    )
    assert (code, barcode) == ("52170299003", "5011921219254")
    assert changed is None


def test_change_date_lands_on_the_supersedes_entry():
    obs, _ = _lineage([("mfr-gw-trade:99120202075", "99120202012", "5011921062164", "2026-03-30")])
    assert obs.hints["supersedes"] == [
        {"productCode": "99120202012", "ean": "5011921062164", "changedOn": "2026-03-30"}
    ]


def test_select_workbooks_excludes_legacy_xls():
    """openpyxl cannot read BIFF .xls; excluding it at selection makes that a deliberate choice
    rather than a parse failure counted against the run -- and the inventory still names it."""
    assets = {"https://x/a/Codes UK.xls": {"file_name": "Codes UK.xls"}}
    selected, inventory = _select_workbooks(assets, EXCLUDE)

    assert selected == []
    assert inventory["https://x/a/Codes UK.xls"]["status"] == "excluded"
    assert "xls" in inventory["https://x/a/Codes UK.xls"]["reason"]


# --- phase 6: the committed normalized extract -------------------------------------------------


def test_extract_keeps_only_consumed_columns_and_never_wholesale_pricing():
    """The snapshot is a NORMALIZED EXTRACT, not a copy of the workbook. GW's wholesale
    `Trade Price`/`Cost` columns sit next to the retail data we publish and must never reach git."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _extract

    row = {
        "Product Code": "99120204035", "Description": "SYLVANETH: DRYADS",
        "Barcode (Single)": "5011921179398", "UKR": 30.0, "Category (ENG)": "AOS - Sylvaneth",
        "Trade Price": 15.0, "Cost": 9.5, "Qty Per Case": 6, "": None, "Blank Column": "",
    }
    assert _extract(row) == {
        "Product Code": "99120204035",
        "Description": "SYLVANETH: DRYADS",
        "Barcode (Single)": "5011921179398",
        "UKR": 30.0,
        "Category (ENG)": "AOS - Sylvaneth",
    }


def test_extracted_dates_round_trip_through_the_same_date_reader():
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _as_date, _cell

    for value in (dt.datetime(2024, 6, 3, 9, 30), dt.date(2024, 6, 3)):
        assert _cell(value) == "2024-06-03"
        assert _as_date(_cell(value)) == dt.date(2024, 6, 3)


def _snapshot(tmp_path, rows):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _write_snapshot

    path = tmp_path / "mfr-gw-trade" / "sheets.jsonl"
    _write_snapshot(path, rows)
    return path


def test_snapshot_round_trip_preserves_row_order(tmp_path):
    """Order is load-bearing: `_merge` resolves a code seen in several workbooks by first-wins
    rules, so a replay that reorders rows would not reproduce the live result. The sheet KIND
    travels with each line, because the extract keeps too few columns to re-derive it."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _snapshot_rows

    rows = [
        ("InsertDelete.xlsx", "Deletions", "register-delete", {"Product Code": "1", "Description": "A"}),
        ("InsertDelete.xlsx", "Insertions", "register-insert", {"Product Code": "2", "Description": "B"}),
        ("China Order Form.xlsx", "20.07.2026", "china-order-form", {"Product Code": "3", "Description": "C"}),
    ]
    stats = collections.defaultdict(int)
    assert list(_snapshot_rows(_snapshot(tmp_path, rows), stats)) == rows
    assert stats["workbooks"] == 2


def test_a_snapshot_line_written_before_kinds_existed_takes_its_kind_from_the_title(tmp_path):
    """The committed extract predates the `kind` field. Its register lines must still replay as
    register rows -- the register sidecar is rebuilt from them -- and every other line still
    replays, with no kind, exactly as it always did."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _snapshot_rows

    path = tmp_path / "sheets.jsonl"
    path.write_text(
        '{"row":{"Product Code":"1"},"sheet":"Deletions","workbook":"InsertDelete18.05.2026.xlsx"}\n'
        '{"row":{"New Product Code":"2"},"sheet":"Code Changes","workbook":"InsertDelete18.05.2026.xlsx"}\n'
        '{"row":{"Unit Code":"3"},"sheet":"Paints","workbook":"Individual Barcodes April 2025__1.xlsx"}\n',
        encoding="utf-8",
    )
    kinds = [kind for _wb, _sheet, kind, _row in _snapshot_rows(path, collections.defaultdict(int))]
    assert kinds == ["register-delete", "code-changes", None]


def test_missing_snapshot_says_how_to_create_one(tmp_path):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _snapshot_rows

    with pytest.raises(FileNotFoundError, match="acquire --source mfr-gw-trade"):
        list(_snapshot_rows(tmp_path / "absent.jsonl", collections.defaultdict(int)))


def test_replay_from_snapshot_rebuilds_observations_and_lineage_with_no_network(tmp_path):
    """The whole point of phase 6: with the live source unreachable (no client at all), the
    committed extract still yields the same observations, barcodes and re-coding lineage."""
    from warhub_acquisition.acquire.runner import AcquireContext
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import gw_trade_sheets_strategy
    from warhub_acquisition.models.descriptor import SourceDescriptor
    from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

    snapshot = _snapshot(tmp_path, [
        ("InsertDelete.xlsx", "Code Changes", "code-changes", {
            "New Product Code": "99120204035", "Description": "SYLVANETH: DRYADS",
            "New Barcode": "5011921179398", "Old Product Code": "99120204012",
            "Old Barcode": "5011921062164", "Date": "2024-06-03", "UKR": 30.0,
        }),
        ("InsertDelete.xlsx", "Deletions", "register-delete", {
            "Product Code": "99120204012", "Description": "SYLVANETH DRYADS",
            "Barcode (Single)": "5011921062164",
        }),
    ])
    taxonomy = Taxonomy({"games-workshop": Manufacturer(
        slug="games-workshop", name="Games Workshop", codePattern=r"\d{11}")})
    descriptor = SourceDescriptor(
        id="mfr-gw-trade", kind="manufacturer", strategy="gw-trade-sheets",
        scope={"manufacturer": "Games Workshop", "excludeTitlePatterns": EXCLUDE},
    )
    context = AcquireContext(
        taxonomy=taxonomy, mappings={}, run_date="2026-07-30",
        snapshot_dir=snapshot.parent, from_snapshot=True,
    )

    result = gw_trade_sheets_strategy(descriptor, None, {}, context)

    by_key = {o.key: o for o in result.observations}
    assert set(by_key) == {"mfr-gw-trade:99120204035", "mfr-gw-trade:99120204012"}
    assert by_key["mfr-gw-trade:99120204035"].ean == "5011921179398"
    assert by_key["mfr-gw-trade:99120204035"].hints["supersedes"] == [
        {"productCode": "99120204012", "ean": "5011921062164", "changedOn": "2024-06-03"}
    ]
    # the retired code's own row still lands, still carrying its own barcode
    assert by_key["mfr-gw-trade:99120204012"].ean == "5011921062164"
    assert by_key["mfr-gw-trade:99120204012"].archived is True  # Deletions-only -> withdrawn
    assert result.stats["workbooks"] == 1
    # a replay must never rewrite the file it just read
    assert "snapshot_rows" not in result.stats
    # the register sidecar is rebuilt from the extract too (the Deletions row is undated, so only
    # the code change is an event); a replay reads no listing, so it writes no inventory
    assert set(result.sidecars) == {"register.jsonl"}
    assert [e["event"] for e in result.sidecars["register.jsonl"].rows] == ["recode"]
    assert result.stats["register_undated"] == 1


# --- Excel's dropped leading zero ---------------------------------------------------------------


@pytest.mark.parametrize(
    "raw,expected",
    [
        (1010299044, "01010299044"),   # EU-region code typed as a NUMBER: leading zero eaten
        ("1010299044", "01010299044"),
        (2120712002, "02120712002"),
        ("99120204035", "99120204035"),  # already 11 digits: untouched
        (" 99120204035 ", "99120204035"),
        ("101010004SP", "101010004SP"),  # non-numeric codes are never padded
    ],
)
def test_code_restores_a_leading_zero_excel_dropped(raw, expected):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _code

    assert _code(raw) == expected


def test_predecessor_code_is_zero_padded_too():
    """A retired code that lost its zero would mint an archival record for a product code that
    never existed -- and would not match the surviving catalog's 11-digit codes."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _predecessor

    code, _, _, _ = _predecessor({"Old Product Code": 2120712002, "New Product Code": "60010299044"})
    assert code == "02120712002"


def test_short_code_that_is_a_truncated_real_code_is_left_alone():
    """GW's own sheets carry typos. `6024999960` is `60249999604` with its LAST digit lost -- the
    real code is asserted elsewhere with the same barcode. Padding it invented `06024999960`, a
    code that has never existed, and moved a real product's barcode onto it."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _code

    known = frozenset({"60249999604"})
    assert _code("6024999960", known) == "6024999960"       # truncation: left to fail the pattern
    assert _code("3050208002", known) == "03050208002"      # lost leading zero: padded


# --- minting archival records for retired codes nothing observes --------------------------------


def _mint(observations):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _mint_lineage_records

    by_key = {o.key: o for o in observations}
    stats = collections.defaultdict(int)
    _mint_lineage_records(by_key, stats)
    return by_key, stats


def test_unobserved_retired_code_gets_its_own_archival_record():
    survivor = _obs(
        key="mfr-gw-trade:99120204035", sku="99120204035", ean="5011921179398", name="DRYADS",
        hints={"supersedes": [{"productCode": "99120204012", "ean": "5011921062164",
                               "changedOn": "2024-06-03"}]},
    )
    by_key, stats = _mint([survivor])

    minted = by_key["mfr-gw-trade:99120204012"]
    assert minted.sku == "99120204012"
    assert minted.ean == "5011921062164"      # the retired barcode becomes a real, scannable record
    assert minted.archived is True            # -> status: discontinued, from the existing rules
    assert minted.hints == {"lineageDerived": True, "retiredOn": "2024-06-03"}
    assert minted.name == "DRYADS"
    assert stats["lineage_records"] == 1
    assert stats["lineage_records_with_barcode"] == 1


def test_an_observed_retired_code_is_never_overwritten_by_a_minted_one():
    real = _obs(key="mfr-gw-trade:99120204012", sku="99120204012", ean="5011921062164",
                name="SYLVANETH DRYADS")
    survivor = _obs(key="mfr-gw-trade:99120204035", sku="99120204035", ean="5011921179398",
                    hints={"supersedes": [{"productCode": "99120204012"}]})
    by_key, stats = _mint([real, survivor])

    assert by_key["mfr-gw-trade:99120204012"] is real
    assert stats["lineage_records"] == 0


def test_a_retired_code_claimed_by_two_survivors_is_not_minted():
    # A fan-out is a regional split or a filler code -- neither is a 1:1 lineage fact, and minting
    # one record for it would pick a parent at random.
    a = _obs(key="mfr-gw-trade:52170206002", sku="52170206002", ean="5011921260195",
             hints={"supersedes": [{"productCode": "52170206001"}]})
    b = _obs(key="mfr-gw-trade:54170206002", sku="54170206002", ean="5011921260218",
             hints={"supersedes": [{"productCode": "52170206001"}]})
    by_key, stats = _mint([a, b])

    assert "mfr-gw-trade:52170206001" not in by_key
    assert stats["lineage_records_ambiguous"] == 1


def test_a_malformed_code_can_never_mint_a_product():
    survivor = _obs(key="mfr-gw-trade:99120204035", sku="99120204035",
                    hints={"supersedes": [{"productCode": "5011921062164"}]})  # a barcode, not a code
    by_key, stats = _mint([survivor])

    assert len(by_key) == 1
    assert stats["lineage_records_malformed"] == 1


def test_minted_record_without_a_barcode_still_preserves_the_code():
    survivor = _obs(key="mfr-gw-trade:99121499041", sku="99121499041",
                    hints={"supersedes": [{"productCode": "99061499084"}]})
    by_key, stats = _mint([survivor])

    minted = by_key["mfr-gw-trade:99061499084"]
    assert minted.ean is None
    assert minted.sku == "99061499084"
    assert stats["lineage_records"] == 1
    assert stats["lineage_records_with_barcode"] == 0


def test_slash_dates_in_the_register_are_read_day_first():
    """A text-typed date column arrives as `01/03/2021`, which `fromisoformat` rejects -- so the
    change date was silently dropped on 192 register rows. Day-first is unambiguous on this data:
    zero of those rows have both leading fields <= 12."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _as_date, _predecessor

    assert _as_date("01/03/2021") == dt.date(2021, 3, 1)   # day-first, not 2021-01-03
    assert _as_date("29/02/2024") == dt.date(2024, 2, 29)
    assert _as_date("2021-03-01") == dt.date(2021, 3, 1)   # ISO still wins
    assert _as_date("31/02/2021") is None                  # impossible date, not a silent shift
    assert _as_date("not a date") is None

    _, _, changed_on, _ = _predecessor(
        {"Old Product Code": "99120204012", "Date": "03/06/2024"}, run_date="2026-07-30"
    )
    assert changed_on == "2024-06-03"


def test_old_ssc_column_is_kept_in_the_extract_before_anything_reads_it():
    """GW's SS Code is the product's identity across a re-code, so `Old SSC Code` is what tells a
    real predecessor from a stale regional edition. A whitelist only keeps what it is told to, and
    a durable extract must not discard a column just because today's parser ignores it."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _extract

    row = {"Old Product Code": "99120204012", "Old SSC Code": "48-88", "New SS Code": "55-24",
           "Trade Price": 15.0}
    extracted = _extract(row)
    assert extracted["Old SSC Code"] == "48-88"
    assert extracted["New SS Code"] == "55-24"
    assert "Trade Price" not in extracted


# --- number cells that arrive as floats (the 25.09.2026 register) -------------------------------


def _xlsx(sheets, scientific=()):
    """A real .xlsx payload, written by openpyxl and read back through it.

    Integers listed in `scientific` are stored the way GW's 25.09.2026 register stores its number
    cells, `<v>5.011921270095E12</v>`. openpyxl reads that form back as a float, but never writes
    it (an integral float goes out as `<v>5011921270095</v>` and comes back an int), so the sheet
    XML is rewritten after the save.
    """
    import io
    import zipfile

    import openpyxl

    book = openpyxl.Workbook()
    book.remove(book.active)
    for title, rows in sheets.items():
        sheet = book.create_sheet(title)
        for row in rows:
            sheet.append(list(row))
    buffer = io.BytesIO()
    book.save(buffer)
    if not scientific:
        return buffer.getvalue()
    out = io.BytesIO()
    with zipfile.ZipFile(io.BytesIO(buffer.getvalue())) as src, zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as dst:
        for item in src.infolist():
            data = src.read(item.filename)
            if item.filename.startswith("xl/worksheets/"):
                text = data.decode("utf-8")
                for number in scientific:
                    digits = str(number)
                    mantissa = f"{digits[0]}.{digits[1:].rstrip('0') or '0'}"
                    text = text.replace(f"<v>{digits}</v>", f"<v>{mantissa}E{len(digits) - 1}</v>")
                data = text.encode("utf-8")
            dst.writestr(item, data)
    return out.getvalue()


def test_float_cells_read_as_the_integers_they_are():
    """`str(5011921270095.0)` is `5011921270095.0`: 14 digits, so the barcode was refused, and the
    code gained `.0`. Measured on the 25.09.2026 register (2026-12-20): 4,241 Insertions rows and
    525 Code Changes rows carried a usable barcode only as a float."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _cell_text, _code

    assert _clean_ean(5.011921270095e12) == "5011921270095"
    assert _code(99189960058.0) == "99189960058"
    assert _code(1010299044.0) == "01010299044"  # and Excel's dropped leading zero still comes back
    assert _cell_text(2.5) == "2.5"  # a real fraction is not an integer and is left alone


def test_a_scientific_notation_number_cell_comes_back_a_float_and_still_parses():
    import io

    import openpyxl

    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _code

    payload = _xlsx(
        {"Insertions": [("Product Code", "Description", "Barcode"),
                        (99120202075, "CITIES OF SIGMAR: MALLUS", 5011921252848)]},
        scientific={99120202075, 5011921252848},
    )
    book = openpyxl.load_workbook(io.BytesIO(payload), data_only=True, read_only=True)
    _header, rows = _read_sheet(book["Insertions"])

    assert isinstance(rows[0]["Barcode"], float)  # the fixture reproduces the hazard...
    assert _clean_ean(rows[0]["Barcode"]) == "5011921252848"  # ...and the reader survives it
    assert _code(rows[0]["Product Code"]) == "99120202075"


# --- sheet kinds: every header GW has used, verbatim --------------------------------------------

# (sheet title, header as `_read_sheet` returns it, kind). The register, Tone Pro and Chinese
# headers are copied from the workbooks themselves (probe 2026-12-20; 18.05's from its snapshot
# rows and `_predecessor`'s docstring); Trade Direct Range and the China Order Form, which the
# listing no longer serves or whose layout varies by week, from the column sets in
# docs/research/2026-07-22-gw-trade-barcode-retrieval.md.
_REAL_HEADERS = [
    ("Insertions", ["Product Code", "Description", "SS Code", "Barcode", "Module", "Date"], "register-insert"),
    ("Deletions", ["Product Code", "Description", "SS Code", "Barcode", "Module", "Date", "", ""], "register-delete"),
    ("Code Changes", ["New Product Code", "Old Product Code", "Description", "New SS Code", "Old SS Code",
                      "New Barcode", "Old Barcode", "Module", "Date"], "code-changes"),
    ("Insertions", ["Product Code", "Description", "SS Code", "Barcode", "Trade range", "Date"], "register-insert"),
    ("Deletions", ["Product Code", "Description", "SS Code", "Barcode", "Trade range", "Date"], "register-delete"),
    ("Code Changes", ["New Product Code", "Old Product Code", "Description", "New SS Code", "Old SSC Code",
                      "New Barcode", "Old Barcode", "Trade Range", "Date"], "code-changes"),
    ("Paints", ["Range", "PRODUCT NAME", "SIZE", "SSC", "Pack Code", "Barcode (6-Pack)", "Unit Code",
                "Barcode (Single)"], "unit-barcodes"),
    ("Paint", ["Original SKU", "Original Pack SKU", "New SKU", "New Pack SKU", "SSC", "Product Description",
               "New Individual barcode", "New pack barcode", "Type", "Range"], "rebrand-map"),
    ("Brushes", ["Original SKU", "Original Pack SKU", "New SKU", "New Pack SKU", "SSC", "Product Description",
                 "New Individual barcode", "New pack barcode", "Range", ""], "rebrand-map"),
    ("Hobby", ["Individual Code", "Pack Code", "SSC", "Product Name", "Barcode"], "rebrand-hobby"),
    ("Paint", ["SKU", "Pack SKU", "SSC", "Product Description", "Individual Barcode", "Pack Barcode"], "tone-pro"),
    ("Hobby", ["SKU", "Pack SKU", "SSC", "Product Description", "Individual Barcode", "Pack Barcode"], "tone-pro"),
    ("Sheet1", ["Product Code", "Description", "Barcode", "Release Date", "Weight", "UKR"], "trade-range"),
    ("20.07.2026", ["Release Date (China)", "Product Code", "Short Code", "Description (ENG)", "Category (ENG)",
                    "Barcode", "RRP", "Trade Price", "Qty in Pack", "Release Date (Global)"], "china-order-form"),
]


@pytest.mark.parametrize("title,header,kind", _REAL_HEADERS)
def test_every_real_header_has_exactly_one_kind(title, header, kind):
    """First match wins in `_SHEET_KINDS`, so an overlap would hide behind the order. Each real
    header must match ONE signature on its own."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _SHEET_KINDS, _sheet_kind

    matching = [
        name for name, signature, needs_title in _SHEET_KINDS
        if signature <= set(header) and (needs_title is None or title.strip().lower() == needs_title)
    ]
    assert matching == [kind]
    assert _sheet_kind(header, title) == kind


def test_a_register_header_under_any_other_title_is_unrecognized():
    """Insertions and Deletions share one header; reading a register-shaped sheet of unknown
    title as a current listing would revive every product it withdrew."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _sheet_kind

    assert _sheet_kind(["Product Code", "Description", "SS Code", "Barcode", "Module", "Date"], "Sheet1") is None


def test_a_header_with_a_known_token_but_no_known_signature_is_unrecognized():
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _sheet_kind

    assert _sheet_kind(["Product Code", "Description", "Qty"], "Stock") is None
    # The packaging workbook (2026-09) spells it `ProductCode`: no token at all, so no header.
    header, rows = _read_sheet(_FakeSheet("Sheet1", [("ProductCode", "Description"), ("99120202075", "MALLUS")]))
    assert (header, rows) == (None, [])
    assert _sheet_kind(header, "Sheet1") is None


# --- a live run end to end, against a fake trade site --------------------------------------------

_SITE = "https://trade.example"
_REGISTER_HEADER = ("Product Code", "Description", "SS Code", "Barcode", "Module", "Date")
_CODE_CHANGES_HEADER = ("New Product Code", "Old Product Code", "Description", "New SS Code", "Old SS Code",
                        "New Barcode", "Old Barcode", "Module", "Date")
_TONE_PRO_HEADER = ("SKU", "Pack SKU", "SSC", "Product Description", "Individual Barcode", "Pack Barcode")
_REBRAND_HEADER = ("Original SKU", "Original Pack SKU", "New SKU", "New Pack SKU", "SSC", "Product Description",
                   "New Individual barcode", "New pack barcode", "Type", "Range")


def _asset(path, title):
    return {"title": title, "file_name": path.rsplit("/", 1)[-1], "file_url": f"{_SITE}/assets/{path}",
            "date": f"{path[:4]}-{path[5:7]}-01 09:00:00"}


def _site():
    """`(listing, payload by url)`: real titles and real rows, a few of each kind."""
    register = _xlsx(
        {
            "Insertions": [
                _REGISTER_HEADER,
                (99120202075, "CITIES OF SIGMAR: MALLUS", "86-50", 5011921252848, "E:B200a", dt.datetime(2026, 9, 18)),
                (9918996022906, "C:BASILICANUM GREY 18ML ROW X6", "29-37", 99189960229066, "BS:A",
                 dt.datetime(2026, 9, 25)),
            ],
            "Deletions": [
                _REGISTER_HEADER,
                ("9918996005806", "C:BAAL RED 18ML ROW X6", "29-08", "99189960058062", "BS:A", dt.datetime(2026, 9, 4)),
            ],
            "Code Changes": [
                _CODE_CHANGES_HEADER,
                (9918995130106, "9918995120806", "L: TROLLSLAYER ORANGE 12ML ROW X6", "22-03", "22-03",
                 99189951301061, 99189951208063, "E:P210", dt.datetime(2026, 3, 9)),
                (99120204035, 99120204012, "SYLVANETH: DRYADS", "92-12", "92-12", 5011921179398, 5011921062164,
                 "E:B200b", dt.datetime(2024, 6, 3)),
                (9918995204006, 9918995204006, "DRY: ETHERIUM BLUE (12ML) (6-PACK)", "23-05", "23-05",
                 99189952040068, 99189952040068, "E:P360", dt.datetime(2026, 8, 14)),
            ],
        },
        scientific={99120202075, 5011921252848, 9918996022906, 99189960229066, 99189951301061, 5011921179398},
    )
    tone_pro = _xlsx({
        "Paint": [_TONE_PRO_HEADER, ("99189961266", "9918996126606", "20-121", "TN: BLACKSTONE VOID 1 12ML ROW",
                                     "501192127587-8", "9918996126606-0")],
        "Hobby": [_TONE_PRO_HEADER, ("99199999108", "9919999910803", "63-32",
                                     "WARHAMMER PRO: TONE DRYBRUSH (X-SMALL)", "501192125944-1", "9919999910803-4")],
    })
    rebrand = _xlsx({"Paint": [_REBRAND_HEADER, (99189951208, 9918995120806, 99189951301, 9918995130106, "22-03",
                                                 "L: TROLLSLAYER ORANGE 12ML ROW X6", "501192119710-1",
                                                 "9918995130106-1", "Layer", "E:P210")]})
    price_list = _xlsx({"Sheet1": [("Product Code", "Description", "Barcode", "Trade Price"),
                                   ("99189961266", "TN: BLACKSTONE VOID 1 12ML ROW", "5011921275878", 2.5)]})
    stock_report = _xlsx({"Sheet1": [("ProductCode", "Description", "Qty"), ("99120202075", "MALLUS", 3)]})

    files = {
        "2024/03/Range Update.xls": ("Range Update", b"\xd0\xcf\x11\xe0 not a zip"),
        "2026/05/WH Colour Codes and Barcodes__1.xlsx": (
            "Warhammer Colour Codes and Barcodes (pack and individual)", rebrand),
        "2026/06/战锤颜料货号及条码 （整盒及单瓶）.xlsx": ("战锤颜料货号及条码 （整盒及单瓶）", rebrand),
        "2026/07/Trade Terms.pdf": ("Trade Terms", b"%PDF-1.7"),
        "2026/08/中国价格调整 - 2026年9月__1.xlsx": ("中国价格调整 - 2026年9月", price_list),
        "2026/09/Product packaging 10_26__1.xlsx": ("Product packaging 10_26", price_list),
        "2026/09/T150 Planogram.xlsx": ("T150 Planogram", price_list),
        "2026/09/Warhammer Tone Pro Codes and Barcodes (individual, RoW).xlsx": (
            "Warhammer Tone Pro Codes and Barcodes (individual, RoW)", tone_pro),
        "2026/10/Insert_Delete_25.09.2026.xlsx": ("Insert_Delete_25.09.2026", register),
        "2026/10/WARHAMMER TONE PRO PRICES UK.xlsx": ("WARHAMMER TONE PRO PRICES UK", price_list),
        "2026/11/Stock Report.xlsx": ("Stock Report", stock_report),
        "2026/12/China Order Form - 21.12.2026.xlsx": ("China Order Form - 21.12.2026", None),  # will 404
    }
    listing = [_asset(path, title) for path, (title, _payload) in files.items()]
    payloads = {f"{_SITE}/assets/{path}": payload for path, (_t, payload) in files.items() if payload is not None}
    return listing, payloads


class _TradeSite:
    """The three calls a live run makes: the resources page, the media listing, the downloads."""

    def __init__(self, listing, payloads):
        self.listing = listing
        self.payloads = payloads
        self.downloads = []

    def get_text(self, url):
        return '<script>var gwAssetData = {"nonce":"abc123"};</script>'

    def get_json_response(self, url, params=None, headers=None):
        assert headers == {"X-WP-Nonce": "abc123"}
        page = params["page"]
        return {"page": page, "total_items": len(self.listing), "assets": self.listing if page == 1 else []}, {}

    def get_response(self, url, params=None, headers=None, allow_statuses=()):
        import types

        self.downloads.append(url)
        if url not in self.payloads:
            raise FetchError(url, 404)
        return types.SimpleNamespace(content=self.payloads[url])


def _gw_context(**kwargs):
    from warhub_acquisition.acquire.runner import AcquireContext
    from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

    taxonomy = Taxonomy({"games-workshop": Manufacturer(
        slug="games-workshop", name="Games Workshop", codePattern=r"\d{11}")})
    return AcquireContext(taxonomy=taxonomy, mappings={}, run_date="2026-12-20", **kwargs)


def _live_run(tmp_path, budget=None):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import gw_trade_sheets_strategy
    from warhub_acquisition.models.descriptor import SourceDescriptor

    site = _TradeSite(*_site())
    descriptor = SourceDescriptor(
        id="mfr-gw-trade", kind="manufacturer", strategy="gw-trade-sheets", baseUrl=_SITE,
        scope={"manufacturer": "Games Workshop", "countries": [220], "excludeTitlePatterns": EXCLUDE},
    )
    context = _gw_context(snapshot_dir=tmp_path / "snapshot", budget=budget)
    return gw_trade_sheets_strategy(descriptor, site, {}, context), site


def _inventory(result):
    return {e["fileName"]: e for e in result.sidecars["inventory.yaml"].rows}


def test_an_excluded_title_is_never_requested(tmp_path):
    """Exclusion is decided from the listing alone: the price lists, the planogram and the
    packaging workbook are not downloaded -- not downloaded and then dropped -- and neither is a
    format openpyxl cannot read, nor anything that is not a spreadsheet."""
    result, site = _live_run(tmp_path)

    assert [url.rsplit("/", 1)[-1] for url in site.downloads] == [
        "WH Colour Codes and Barcodes__1.xlsx",
        "战锤颜料货号及条码 （整盒及单瓶）.xlsx",
        "Warhammer Tone Pro Codes and Barcodes (individual, RoW).xlsx",
        "Insert_Delete_25.09.2026.xlsx",
        "Stock Report.xlsx",
        "China Order Form - 21.12.2026.xlsx",
    ]
    excluded = {name: e["reason"] for name, e in _inventory(result).items() if e["status"] == "excluded"}
    assert excluded == {
        "Range Update.xls": "xls is not a format openpyxl reads",
        "中国价格调整 - 2026年9月__1.xlsx": "title matches 价格",
        "Product packaging 10_26__1.xlsx": "title matches (?i)packaging",
        "T150 Planogram.xlsx": "title matches (?i)planogram",
        "WARHAMMER TONE PRO PRICES UK.xlsx": "title matches (?i)price",
    }
    assert not {e["fileUrl"] for e in _inventory(result).values() if e["status"] == "excluded"} & set(site.downloads)


def test_the_inventory_names_every_spreadsheet_and_what_became_of_it(tmp_path):
    result, _site_ = _live_run(tmp_path)
    inventory = _inventory(result)

    assert {name: e["status"] for name, e in inventory.items()} == {
        "Range Update.xls": "excluded",
        "WH Colour Codes and Barcodes__1.xlsx": "parsed",
        "战锤颜料货号及条码 （整盒及单瓶）.xlsx": "duplicate",
        "中国价格调整 - 2026年9月__1.xlsx": "excluded",
        "Product packaging 10_26__1.xlsx": "excluded",
        "T150 Planogram.xlsx": "excluded",
        "Warhammer Tone Pro Codes and Barcodes (individual, RoW).xlsx": "parsed",
        "Insert_Delete_25.09.2026.xlsx": "parsed",
        "WARHAMMER TONE PRO PRICES UK.xlsx": "excluded",
        "Stock Report.xlsx": "parsed",
        "China Order Form - 21.12.2026.xlsx": "error",
    }
    # a byte-identical re-upload is parsed once and named against the file it repeats
    assert inventory["战锤颜料货号及条码 （整盒及单瓶）.xlsx"]["reason"] == (
        "same bytes as WH Colour Codes and Barcodes__1.xlsx")
    assert inventory["Insert_Delete_25.09.2026.xlsx"]["sheets"] == {
        "Insertions": "register-insert", "Deletions": "register-delete", "Code Changes": "code-changes"}
    assert inventory["Warhammer Tone Pro Codes and Barcodes (individual, RoW).xlsx"]["sheets"] == {
        "Paint": "tone-pro", "Hobby": "tone-pro"}
    assert inventory["Stock Report.xlsx"]["sheets"] == {"Sheet1": "unrecognized"}
    assert inventory["China Order Form - 21.12.2026.xlsx"]["reason"].startswith("download failed: FetchError")
    assert inventory["WH Colour Codes and Barcodes__1.xlsx"]["title"] == (
        "Warhammer Colour Codes and Barcodes (pack and individual)")
    stats = result.stats
    assert (stats["spreadsheets_seen"], stats["spreadsheets_excluded"], stats["spreadsheets_duplicate"],
            stats["spreadsheets_unrecognized"], stats["sheets_unrecognized"], stats["parse_errors"],
            stats["workbooks"]) == (11, 5, 1, 1, 1, 1, 4)


def test_the_tripwire_refuses_an_error_and_a_parsed_file_nothing_reads(tmp_path):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import inventory_problems

    result, _site_ = _live_run(tmp_path)
    entries = result.sidecars["inventory.yaml"].rows
    problems = inventory_problems(entries)

    assert len(problems) == 2
    assert problems[0].startswith("Stock Report.xlsx: parsed, but no sheet has a known kind")
    assert problems[1].startswith("China Order Form - 21.12.2026.xlsx: error (download failed: FetchError")
    clean = [e for e in entries if e["fileName"] not in ("Stock Report.xlsx", "China Order Form - 21.12.2026.xlsx")]
    assert inventory_problems(clean) == []
    assert inventory_problems([{"fileName": "a.xlsx", "status": "skipped"}]) == [
        "a.xlsx: status 'skipped' is not one of parsed, excluded, duplicate, error"]


def test_tone_pro_rows_become_observations(tmp_path):
    """The Tone Pro workbook (uploaded 2026-09-18) holds none of the older header tokens, so the
    allow-list never read it: 152 Paint and 21 Hobby rows (probe 2026-12-20). Its Pack SKU / Pack
    Barcode columns are the six-pack, never read as a product code or a barcode."""
    result, _site_ = _live_run(tmp_path)
    by_key = {o.key: o for o in result.observations}

    paint = by_key["mfr-gw-trade:99189961266"]
    assert (paint.sku, paint.ean, paint.name) == ("99189961266", "5011921275878", "TN: BLACKSTONE VOID 1 12ML ROW")
    assert paint.hints == {"sscCode": "20-121", "sheets": ["Paint"], "volumeMl": 12}
    hobby = by_key["mfr-gw-trade:99199999108"]
    assert (hobby.ean, hobby.name) == ("5011921259441", "WARHAMMER PRO: TONE DRYBRUSH (X-SMALL)")
    assert hobby.hints == {"sscCode": "63-32", "sheets": ["Hobby"]}
    assert not any(o.sku in ("9918996126606", "9919999910803") for o in result.observations)


def test_float_register_rows_and_the_module_column_reach_the_observations(tmp_path):
    result, _site_ = _live_run(tmp_path)
    by_key = {o.key: o for o in result.observations}

    mallus = by_key["mfr-gw-trade:99120202075"]
    assert mallus.ean == "5011921252848"  # a float cell, refused before 2026-12
    assert mallus.hints == {"sscCode": "86-50", "tradeCategory": "E:B200a", "sheets": ["Insertions"]}
    dryads = by_key["mfr-gw-trade:99120204035"]
    assert dryads.ean == "5011921179398"
    assert dryads.hints["supersedes"] == [
        {"productCode": "99120204012", "ean": "5011921062164", "changedOn": "2024-06-03", "ssc": "92-12"}]
    # pack rows (13-digit code, 14-digit case GTIN) stay out of the observations, as before
    assert not any(o.ean and len(o.ean) != 13 for o in result.observations)
    assert not any(o.sku and len(o.sku) == 13 for o in result.observations)


def test_the_register_sidecar_holds_every_dated_register_row_pack_rows_included(tmp_path):
    result, _site_ = _live_run(tmp_path)
    sidecar = result.sidecars["register.jsonl"]

    assert (sidecar.mode, sidecar.key) == ("union-jsonl", ("event", "unitCode", "packSuffix", "date", "oldUnitCode"))
    assert [(e["event"], e["unitCode"], e["date"]) for e in sidecar.rows] == [
        ("insert", "99120202075", "2026-09-18"),
        ("recode", "99120204035", "2024-06-03"),
        ("recode", "99189951301", "2026-03-09"),
        ("delete", "99189960058", "2026-09-04"),
        ("insert", "99189960229", "2026-09-25"),
    ]  # the identity row (ETHERIUM BLUE, new code == old code) is no event
    by_unit = {e["unitCode"]: e for e in sidecar.rows}
    assert by_unit["99189960229"]["caseGtin"] == "99189960229066"  # read from a float cell
    assert by_unit["99120204035"]["oldEan"] == "5011921062164"
    assert all(e["workbooks"] == ["Insert_Delete_25.09.2026.xlsx"] for e in sidecar.rows)
    assert result.stats["register_identity_dropped"] == 1


def test_the_register_changes_no_observation(tmp_path, monkeypatch):
    """The sidecar is built last, from inputs the observations are finished with. Taking it away
    must leave every observation exactly as it was."""
    from warhub_acquisition.acquire.strategies import gw_trade_sheets

    with_register, _site_ = _live_run(tmp_path / "with")
    monkeypatch.setattr(gw_trade_sheets, "_register_events", lambda *_args: [])
    without_register, _site_ = _live_run(tmp_path / "without")

    def dump(result):
        return sorted((o.model_dump(mode="json") for o in result.observations), key=lambda o: o["key"])

    assert with_register.sidecars["register.jsonl"].rows
    assert not without_register.sidecars["register.jsonl"].rows
    assert dump(with_register) == dump(without_register)


def test_the_live_snapshot_carries_each_sheet_kind(tmp_path):
    import json

    _live_run(tmp_path)
    text = (tmp_path / "snapshot" / "sheets.jsonl").read_text(encoding="utf-8")
    lines = [json.loads(line) for line in text.splitlines()]

    assert {line["kind"] for line in lines} == {
        "rebrand-map", "tone-pro", "register-insert", "register-delete", "code-changes"}
    assert not any("Trade Price" in line["row"] for line in lines)


def test_a_budgeted_run_names_the_workbooks_it_did_not_reach(tmp_path):
    result, site = _live_run(tmp_path, budget=2)

    assert len(site.downloads) == 2
    reasons = {name: e.get("reason") for name, e in _inventory(result).items()}
    assert reasons["Warhammer Tone Pro Codes and Barcodes (individual, RoW).xlsx"] == "beyond --budget 2"
    assert reasons["Insert_Delete_25.09.2026.xlsx"] == "beyond --budget 2"


def test_file_patterns_are_retired_and_exclusions_are_required():
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import gw_trade_sheets_strategy
    from warhub_acquisition.models.descriptor import SourceDescriptor

    for scope, message in (
        ({"filePatterns": ["InsertDelete"], "excludeTitlePatterns": EXCLUDE}, "filePatterns is retired"),
        ({}, "excludeTitlePatterns is required"),
    ):
        descriptor = SourceDescriptor(id="mfr-gw-trade", kind="manufacturer", strategy="gw-trade-sheets",
                                      scope={"manufacturer": "Games Workshop", **scope})
        with pytest.raises(ValueError, match=message):
            gw_trade_sheets_strategy(descriptor, _TradeSite([], {}), {}, _gw_context())


# --- the register's events, row by row -----------------------------------------------------------

_REG = "Insert_Delete_25.09.2026.xlsx"


def _events(rows, run_date="2026-12-20", known=frozenset()):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _register_events

    stats = collections.defaultdict(int)
    return _register_events(rows, known, run_date, stats), stats


def test_insertions_and_deletions_become_events_for_unit_and_pack_rows_alike():
    events, stats = _events([
        (_REG, "Insertions", "register-insert", {
            "Product Code": 99120202075.0, "Description": "CITIES OF SIGMAR: MALLUS", "SS Code": "86-50",
            "Barcode": 5011921252848.0, "Module": "E:B200a", "Date": "2026-09-18"}),
        (_REG, "Deletions", "register-delete", {
            "Product Code": "9918996005806", "Description": "C:BAAL RED 18ML ROW X6", "SS Code": "29-08",
            "Barcode": 99189960058062.0, "Module": "BS:A", "Date": "2026-09-04"}),
    ])

    assert events == [
        {"event": "insert", "date": "2026-09-18", "workbooks": [_REG], "description": "CITIES OF SIGMAR: MALLUS",
         "module": "E:B200a", "unitCode": "99120202075", "ean": "5011921252848", "ssc": "86-50"},
        {"event": "delete", "date": "2026-09-04", "workbooks": [_REG], "description": "C:BAAL RED 18ML ROW X6",
         "module": "BS:A", "unitCode": "99189960058", "packCode": "9918996005806", "packSuffix": "06",
         "caseGtin": "99189960058062", "ssc": "29-08"},
    ]
    assert stats["register_rows"] == stats["register_events"] == 2


@pytest.mark.parametrize(
    "code,barcode,kept",
    [
        ("9918995301706", "99189953017069", True),   # SHADE: NULN OIL -- the pack code plus its check digit
        ("9918995301706", "99189953017068", False),  # the check digit does not hold
        ("9918995807106", "99189958149062", False),  # AIR: THE FANG (2022-04-25): a valid GTIN of ANOTHER pack
        ("99229999191", "99229999191061", False),    # WATER POT (2025-02-24): a case GTIN on a unit code
    ],
)
def test_a_case_gtin_is_kept_only_when_it_is_the_pack_code_plus_its_check_digit(code, barcode, kept):
    events, stats = _events([(_REG, "Insertions", "register-insert",
                              {"Product Code": code, "Barcode": barcode, "Date": "2022-06-13"})])

    assert len(events) == 1  # the event survives; only the refused barcode is left out
    assert events[0].get("caseGtin") == (barcode if kept else None)
    assert stats["register_case_gtin_rejected"] == (0 if kept else 1)


def test_a_code_change_carries_both_sides_of_the_renumbering():
    events, _stats = _events([(_REG, "Code Changes", "code-changes", {
        "New Product Code": 9918995130106, "Old Product Code": "9918995120806",
        "Description": "L: TROLLSLAYER ORANGE 12ML ROW X6", "New SS Code": "22-03", "Old SS Code": "22-03",
        "New Barcode": 99189951301061, "Old Barcode": 99189951208063, "Module": "E:P210", "Date": "2026-03-09"})])

    assert events == [{
        "event": "recode", "date": "2026-03-09", "workbooks": [_REG],
        "description": "L: TROLLSLAYER ORANGE 12ML ROW X6", "module": "E:P210",
        "unitCode": "99189951301", "packCode": "9918995130106", "packSuffix": "06", "caseGtin": "99189951301061",
        "oldUnitCode": "99189951208", "oldPackCode": "9918995120806", "oldCaseGtin": "99189951208063",
        "ssc": "22-03", "oldSsc": "22-03"}]


def test_half_rows_pair_on_their_date_and_ss_code():
    """GW split Fulgurite Copper 277 -> 370 (2026-07-03) across two lines of the 25.09.2026
    register: one with a blank old code, one with a blank new code. Each half carries its own
    side's SS Code, which is what pairs them."""
    events, stats = _events([
        (_REG, "Code Changes", "code-changes", {
            "New Product Code": 9918995137006, "Description": "L: FULGURITE COPPER 12ML ROW X6",
            "New SS Code": "22-74", "New Barcode": 99189951370067, "Module": "E:P210", "Date": "2026-07-03"}),
        (_REG, "Code Changes", "code-changes", {
            "Old Product Code": 9918995127706, "Description": "LAYER: FULGURITE COPPER (12ML) (6-PACK)",
            "Old SS Code": "22-74", "Old Barcode": 99189951277069, "Module": "E:P210", "Date": "2026-07-03"}),
    ])

    assert events == [{
        "event": "recode", "date": "2026-07-03", "workbooks": [_REG],
        "description": "L: FULGURITE COPPER 12ML ROW X6", "module": "E:P210",
        "unitCode": "99189951370", "packCode": "9918995137006", "packSuffix": "06", "caseGtin": "99189951370067",
        "ssc": "22-74", "oldUnitCode": "99189951277", "oldPackCode": "9918995127706",
        "oldCaseGtin": "99189951277069", "oldSsc": "22-74"}]
    assert stats["register_half_rows_paired"] == 2


def test_half_rows_that_do_not_pair_one_to_one_are_dropped_not_guessed():
    events, stats = _events([
        # two new halves and one old half under one (date, SS Code): which pair is real is a guess
        (_REG, "Code Changes", "code-changes", {
            "New Product Code": "60010199079", "New SS Code": "40-04", "Date": "2026-07-03",
            "Description": "WARHAMMER 40000: INTRODUCTORY SET (ENG)"}),
        (_REG, "Code Changes", "code-changes", {
            "New Product Code": "04010199079", "New SS Code": "40-04", "Date": "2026-07-03",
            "Description": "WARHAMMER 40000: EINSTEIGERSET (DEU)"}),
        (_REG, "Code Changes", "code-changes", {
            "Old Product Code": "60010199059", "Old SS Code": "40-04", "Date": "2026-07-03",
            "Description": "WARHAMMER 40000: INTRODUCTORY SET (ENG)"}),
        # a new half with no old half anywhere (B: WARPLOCK BRONZE, 2026-03-09)
        ("InsertDelete18.05.2026.xlsx", "Code Changes", "code-changes", {
            "New Product Code": "9918995029406", "New SS Code": "21-31", "Date": "2026-03-09",
            "Description": "B: WARPLOCK BRONZE 12ML ROW X6"}),
    ])

    assert events == []
    assert stats["register_half_rows_unpaired"] == 4


def test_an_identity_code_change_is_a_restatement_not_an_event():
    """73,788 of the 25.09.2026 register's Code Changes rows restate a code as itself, with the
    same SS Code and barcode on both sides (measured 2026-12-20). A text cell and a number cell
    holding the same code are the same code."""
    events, stats = _events([
        (_REG, "Code Changes", "code-changes", {
            "New Product Code": 9918995204006, "Old Product Code": 9918995204006, "New SS Code": "23-05",
            "Old SS Code": "23-05", "New Barcode": 99189952040068, "Old Barcode": 99189952040068,
            "Date": "2026-08-14"}),
        (_REG, "Code Changes", "code-changes", {
            "New Product Code": 99070103006.0, "Old Product Code": "99070103006", "Description": "ORKS: PAINBOSS",
            "Date": "2026-08-14"}),
    ])

    assert events == []
    assert stats["register_identity_dropped"] == 2


def test_register_rows_dated_after_the_run_or_undated_are_dropped():
    events, stats = _events([
        (_REG, "Insertions", "register-insert", {"Product Code": "99120202075", "Date": "2026-12-21"}),
        (_REG, "Insertions", "register-insert", {"Product Code": "99120202075"}),
        (_REG, "Insertions", "register-insert", {"Product Code": "99120202075", "Date": "2026-12-20"}),
    ], run_date="2026-12-20")

    assert [e["date"] for e in events] == ["2026-12-20"]
    assert (stats["register_future_dropped"], stats["register_undated"]) == (1, 1)


def test_one_fact_restated_by_every_register_generation_is_one_event_naming_them_all():
    """Each register restates the whole history. 18.05 calls the module column `Trade range` and
    writes dates as text; 25.09 calls it `Module` and writes numbers as floats. The first-captured
    (oldest upload) values win."""
    events, _stats = _events([
        ("InsertDelete18.05.2026.xlsx", "Deletions", "register-delete", {
            "Product Code": "9918995301706", "Description": "SHADE: NULN OIL (24ML) (6-PACK)", "SS Code": "24-14",
            "Barcode": "99189953017069", "Trade range": "BS:F", "Date": "13/06/2022"}),
        (_REG, "Deletions", "register-delete", {
            "Product Code": 9918995301706.0, "Description": "S: NULN OIL 24ML ROW X6", "SS Code": "24-14",
            "Barcode": 99189953017069.0, "Module": "BS:F", "Date": "2022-06-13"}),
    ])

    assert len(events) == 1
    assert events[0]["workbooks"] == ["InsertDelete18.05.2026.xlsx", _REG]
    assert (events[0]["description"], events[0]["module"], events[0]["date"]) == (
        "SHADE: NULN OIL (24ML) (6-PACK)", "BS:F", "2022-06-13")


def test_a_ten_digit_register_code_is_padded_exactly_as_an_observation_code_is():
    events, _stats = _events([
        (_REG, "Insertions", "register-insert", {
            "Product Code": 1249999662.0, "Date": "2025-12-15", "Description": "WHITE DWARF 520 (JAN-26) (FRANCAIS)"}),
        # GW's own typo for 60249999604, which the harvest asserts elsewhere: left alone, never padded
        (_REG, "Insertions", "register-insert", {
            "Product Code": "6024999960", "Date": "2021-03-08", "Description": "WHITE DWARF 462 (MAR-21) (ENGLISH)"}),
    ], known=frozenset({"60249999604"}))

    assert [e["unitCode"] for e in events] == ["01249999662", "6024999960"]


def test_the_register_extraction_changes_none_of_its_inputs():
    import copy

    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _register_events

    captured = [
        (_REG, "Code Changes", "code-changes", {"New Product Code": 9918995137006, "New SS Code": "22-74",
                                                 "Date": "2026-07-03"}),
        (_REG, "Insertions", "register-insert", {"Product Code": 99120202075.0, "Barcode": 5011921252848.0,
                                                 "Date": "2026-09-18"}),
        (_REG, "Paint", "rebrand-map", {"New SKU": 99189951301, "Original SKU": 99189951208}),
    ]
    before = copy.deepcopy(captured)
    _register_events(captured, frozenset({"99120202075"}), "2026-12-20", collections.defaultdict(int))

    assert captured == before
