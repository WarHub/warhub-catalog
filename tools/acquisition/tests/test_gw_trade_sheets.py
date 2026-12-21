"""gw-trade-sheets strategy: the parsing gates that keep bad barcodes out of the catalog.

The three hazards under test are the ones measured in
`docs/research/2026-07-22-gw-trade-barcode-retrieval.md` SS4.2 -- each would silently corrupt data
rather than fail loudly, which is why they get dedicated tests:

1. GW's 12-digit INTERNAL codes parse as valid UPC-A and would be stored as retail barcodes. (A
   12-digit value with GW's own GS1 prefix is a barcode whose check digit was dropped, and gets
   it back -- spec #252 addendum A.)
2. 14-digit `Barcode (6-Pack)` values are GTIN-14 case codes, not retail barcodes.
3. The media API degrades to an empty-assets HTTP 200 under load instead of returning 429, which
   makes a paginator silently under-report and still pass its contract.

Every price in these fixtures is fake: retail prices are repeated digits (4.44, 111.11) and the
dealer prices sitting beside them are 9xx.99, so a dealer price showing up anywhere is unmistakable.
"""
import collections
import datetime as dt
import json

import pytest

from warhub_acquisition.acquire.client import FetchError
from warhub_acquisition.acquire.strategies.gw_trade_sheets import (
    _clean_ean,
    _fetch_page,
    _merge,
    _read_sheet,
    _release_date_is_future,
    _select_workbooks,
    _volume_ml,
)
from warhub_acquisition.models.observation import Observation


def _check(body: str) -> str:
    """A GS1 check digit, computed here independently of the module under test."""
    total = sum(int(d) * (3 if i % 2 == 0 else 1) for i, d in enumerate(reversed(body)))
    return str((10 - total % 10) % 10)


def _ean(body12: str) -> str:
    return body12 + _check(body12)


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
    info as Confidential Information, so a not-yet-released row is not published until it ships."""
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


def test_every_listed_spreadsheet_is_selected_and_nothing_else():
    """No title or file name decides what is fetched: the price lists, the planograms and the
    packaging list are downloaded like every other spreadsheet, and judged by their sheets. The
    file-name allow-list this replaced missed `Insert_Delete_25.09.2026` (no longer
    `InsertDelete`), the Tone Pro workbook and every Chinese-titled re-upload, each without a
    sound. A legacy `.xls` is selected too (its bytes decide it is a format openpyxl does not
    read); a PDF is not a spreadsheet and is not listed."""
    assets = {
        "https://x/assets/2025/04/Individual Barcodes April 2025__1.xlsx": {
            "file_name": "Individual Barcodes April 2025__1.xlsx"
        },
        "https://x/assets/2026/05/InsertDelete18.05.2026.xlsx": {"file_name": "InsertDelete18.05.2026.xlsx"},
        "https://x/assets/2026/06/P20 Planogram.xlsx": {"file_name": "P20 Planogram.xlsx"},
        "https://x/assets/2026/06/Codes UK.xls": {"file_name": "Codes UK.xls"},
        "https://x/assets/2026/06/Trade Terms.pdf": {"file_name": "Trade Terms.pdf"},
        "https://x/assets/2026/06/独立条形码 2025年4月_1.xlsx": {"file_name": "独立条形码 2025年4月_1.xlsx"},
        "https://x/assets/2026/08/中国价格调整 - 2026年9月__1.xlsx": {"file_name": "中国价格调整 - 2026年9月__1.xlsx",
                                                                  "title": "中国价格调整 - 2026年9月"},
        "https://x/assets/2026/10/Insert_Delete_25.09.2026.xlsx": {"file_name": "Insert_Delete_25.09.2026.xlsx"},
        "https://x/assets/2026/10/WARHAMMER TONE PRO PRICES UK.xlsx": {"file_name": "WARHAMMER TONE PRO PRICES UK.xlsx"},
    }
    selected, inventory = _select_workbooks(assets)

    assert [a["file_name"] for _u, a in selected] == [
        "Individual Barcodes April 2025__1.xlsx",
        "InsertDelete18.05.2026.xlsx",
        "Codes UK.xls",
        "P20 Planogram.xlsx",
        "独立条形码 2025年4月_1.xlsx",
        "中国价格调整 - 2026年9月__1.xlsx",
        "Insert_Delete_25.09.2026.xlsx",
        "WARHAMMER TONE PRO PRICES UK.xlsx",
    ]  # file_url order: the upload month decides which workbook a first-wins merge keeps
    assert list(inventory) == [url for url, _a in selected]
    assert all("status" not in entry for entry in inventory.values())  # decided by the run, not the listing
    assert inventory["https://x/assets/2026/08/中国价格调整 - 2026年9月__1.xlsx"]["title"] == "中国价格调整 - 2026年9月"


# --- cross-workbook merge ----------------------------------------------------------------------


def test_merge_keeps_price_from_the_workbook_that_has_one():
    """Regression: the same code appears in InsertDelete (no price column) and Trade Direct Range
    (the RRP). Last-wins assignment blanked priceGbp for every product depending on filename sort
    order -- caught only by inspecting a real harvest, where every priceGbp came back null."""
    priced = _obs(priceGbp=25.0)
    unpriced = _obs(priceGbp=None)
    assert _merge(priced, unpriced).priceGbp == 25.0
    assert _merge(unpriced, priced).priceGbp == 25.0


# --- withdrawal: the register's dates decide `archived` -----------------------------------------


def _withdrawn(events, undated=()):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _withdrawals

    return _withdrawals(events, set(undated))


def test_a_code_is_withdrawn_when_its_latest_stop_is_later_than_its_latest_start():
    """1,683 codes (measured 2026-07-22) appear in BOTH Insertions and Deletions: added, later
    withdrawn, genuinely discontinued. An Insertions row says when a code entered the range, not
    that it is still sold, so only the dates decide: a deletion after the last insertion withdraws
    the code, an insertion after the last deletion brings it back."""
    events = [
        {"event": "insert", "unitCode": "A", "date": "2021-01-04"},
        {"event": "delete", "unitCode": "A", "date": "2023-05-01"},   # added, then withdrawn
        {"event": "delete", "unitCode": "B", "date": "2021-11-01"},
        {"event": "insert", "unitCode": "B", "date": "2021-11-08"},   # withdrawn, then re-inserted
        {"event": "insert", "unitCode": "C", "date": "2024-02-05"},
        {"event": "delete", "unitCode": "C", "date": "2024-02-05"},   # same day: not LATER than the start
        {"event": "delete", "unitCode": "D", "date": "2020-09-28"},   # deleted, never inserted in the register
    ]
    assert _withdrawn(events) == {"A": "2023-05-01", "D": "2020-09-28"}


def test_a_code_change_withdraws_its_old_side_and_starts_its_new_side():
    """A recode moves a product off one code and onto another. Before 2026-12-20 only a Deletions
    row withdrew anything, so 62 codes recoded away came out live (measured over the 41 listed
    spreadsheets). A half row on its own says the same for its one side."""
    events = [
        {"event": "insert", "unitCode": "OLD", "date": "2021-05-10"},
        {"event": "recode", "unitCode": "NEW", "oldUnitCode": "OLD", "date": "2026-05-22"},
        {"event": "insert", "unitCode": "GONE", "date": "2020-01-06"},
        {"event": "recode-from", "unitCode": "GONE", "date": "2026-03-09"},
        {"event": "delete", "unitCode": "BACK", "date": "2025-01-06"},
        {"event": "recode-to", "unitCode": "BACK", "date": "2026-03-09"},
    ]
    assert _withdrawn(events) == {"OLD": "2026-05-22", "GONE": "2026-03-09"}


def test_an_undated_deletion_withdraws_only_a_code_nothing_started():
    """Older extracts carry undated Deletions rows. Such a row is a stop before every dated start."""
    events = [{"event": "insert", "unitCode": "STARTED", "date": "2022-01-03"}]
    assert _withdrawn(events, undated={"STARTED", "NEVER"}) == {"NEVER": ""}


def test_pack_lines_count_for_their_unit_code():
    """Every paint row in every register is a pack line (`…06` + a case GTIN): it is what the
    register says about the unit code."""
    events = [
        {"event": "insert", "unitCode": "P", "packSuffix": "06", "date": "2019-06-03"},
        {"event": "delete", "unitCode": "P", "packSuffix": "06", "date": "2022-06-13"},
    ]
    assert _withdrawn(events) == {"P": "2022-06-13"}


@pytest.mark.parametrize(
    "workbook,sheet,expected",
    [
        ("China Order Form - 中国订单表格 - 03.08.2026.xlsx", "03.08.2026", "2026-08-03"),
        ("China Order Form - 中国订单表格 - 17.08.2026__1.xlsx", "", "2026-08-17"),
        # the sheet names the week; these uploads kept an older file name (2026-09-21, 2026-10-20)
        ("China Order Form - 中国订单表格 - 21.09.2026.xlsx", "28.09.2026", "2026-09-28"),
        ("China Order Form - 中国订单表格 - 20.10.2026 (1).xlsx", "19.10.2026", "2026-10-19"),
        ("2026_05_20 Trade Direct Range Sterlingv2__2.xlsx", "Sheet1", "2026-05-20"),
        ("2026_06 Trade Direct Range - Australia.xlsx", "Sheet1", "2026-06-01"),
        ("Trade Direct Range - Sterling.xlsx", "Sheet1", ""),
        ("WH Colour Codes and Barcodes__1.xlsx", "Paint", ""),
        ("Order Form 31.02.2026.xlsx", "", ""),  # not a date
    ],
)
def test_a_listing_is_dated_by_its_sheet_title_else_its_file_name(workbook, sheet, expected):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _listing_date

    assert _listing_date(workbook, sheet) == expected


def test_a_listing_keeps_a_withdrawn_code_current_only_when_dated_after_the_withdrawal():
    """A range listing says GW sells the code -- as of the listing's date. One dated after the
    withdrawal overrides it; one dated the same day or earlier was drawn up before it (an order
    form is uploaded days before the Monday it names); an undated one (the rebrand map) shows
    nothing about when it was made, so it overrides nothing. Until 2026-12-20 an undated listing
    counted as dated 9999-12-31 and kept 99189951336, recoded away on 2026-09-21, current."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _is_archived

    withdrawals = {"RELISTED": "2026-07-01", "STALE": "2026-08-14", "SAME-DAY": "2026-09-21",
                   "UNDATED": "2026-09-21", "UNLISTED": "2026-01-05", "UNDATED-STOP": ""}
    listed = {"RELISTED": "2026-08-03", "STALE": "2026-08-03", "SAME-DAY": "2026-09-21", "UNDATED": "",
              "CURRENT": "2026-08-03", "UNDATED-STOP": "2026-08-03"}
    assert {code: _is_archived(code, withdrawals, listed) for code in
            ("RELISTED", "STALE", "SAME-DAY", "UNDATED", "UNLISTED", "UNDATED-STOP", "CURRENT", "NEVER-SEEN")} == {
        "RELISTED": False, "STALE": True, "SAME-DAY": True, "UNDATED": True, "UNLISTED": True,
        "UNDATED-STOP": False, "CURRENT": False, "NEVER-SEEN": False}


def _replay(tmp_path, rows, run_date="2026-12-20"):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _write_snapshot, gw_trade_sheets_strategy
    from warhub_acquisition.models.descriptor import SourceDescriptor

    path = tmp_path / "snapshot" / "sheets.jsonl"
    _write_snapshot(path, rows)
    descriptor = SourceDescriptor(id="mfr-gw-trade", kind="manufacturer", strategy="gw-trade-sheets",
                                  scope={"manufacturer": "Games Workshop"})
    context = _gw_context(snapshot_dir=path.parent, from_snapshot=True, run_date=run_date)
    result = gw_trade_sheets_strategy(descriptor, None, {}, context)
    return {o.key: o for o in result.observations}, result


def test_a_unit_barcode_list_does_not_keep_a_code_the_register_recoded_away(tmp_path):
    """THE 2026-12-20 BLOCKER. `独立条形码 2025年4月_1` (the April 2025 unit-barcode list) has no
    register title, so the title rule called it a current listing and kept 203 withdrawn codes
    live -- among them the 12 synthetic brushes 99199999066-070 and 073-079, recoded in 2026. The
    list still gives the retired code its barcode, on an archived record."""
    brush_new = _ean("501192127999")
    by_key, _result = _replay(tmp_path, [
        ("独立条形码 2025年4月_1.xlsx", "Brushes", "unit-barcodes", {
            "Range": "Brushes", "PRODUCT NAME": "SYNTHETIC BASE BRUSH (SMALL)", "Unit Code": "99199999066",
            "Barcode (Single)": "5011921104680"}),
        ("Insert_Delete_25.09.2026.xlsx", "Insertions", "register-insert", {
            "Product Code": "99199999066", "Description": "SYNTHETIC BASE BRUSH (SMALL)", "SS Code": "63-04",
            "Barcode": "5011921104680", "Date": "2021-05-10"}),
        ("Insert_Delete_25.09.2026.xlsx", "Code Changes", "code-changes", {
            "New Product Code": "99199999166", "Old Product Code": "99199999066",
            "Description": "WARHAMMER PRO: BASE BRUSH (SMALL)", "New SS Code": "63-04", "Old SS Code": "63-04",
            "New Barcode": brush_new, "Old Barcode": "5011921104680", "Date": "2026-05-22"}),
    ])

    retired = by_key["mfr-gw-trade:99199999066"]
    assert (retired.archived, retired.ean) == (True, "5011921104680")
    assert by_key["mfr-gw-trade:99199999166"].archived is False


def test_an_order_form_listing_decides_against_the_register_by_date(tmp_path):
    form = "China Order Form - 中国订单表格 - 03.08.2026.xlsx"
    by_key, result = _replay(tmp_path, [
        (form, "03.08.2026", "china-order-form", {
            "Product Code": "99120202075", "Short Code": "86-50", "Description (ENG)": "CITIES OF SIGMAR: MALLUS",
            "Category (ENG)": "AOS - Order - Cities of Sigmar", "Barcode": "5011921252848"}),
        (form, "03.08.2026", "china-order-form", {
            "Product Code": "99120204035", "Short Code": "92-12", "Description (ENG)": "SYLVANETH: DRYADS",
            "Category (ENG)": "AOS - Order - Sylvaneth", "Barcode": "5011921179398"}),
        ("Insert_Delete_25.09.2026.xlsx", "Deletions", "register-delete", {
            "Product Code": "99120202075", "Description": "CITIES OF SIGMAR: MALLUS", "Barcode": "5011921252848",
            "Date": "2026-07-01"}),   # withdrawn before the form: listed again, so current
        ("Insert_Delete_25.09.2026.xlsx", "Deletions", "register-delete", {
            "Product Code": "99120204035", "Description": "SYLVANETH: DRYADS", "Barcode": "5011921179398",
            "Date": "2026-08-14"}),   # withdrawn after the form: the form is stale
    ])

    assert by_key["mfr-gw-trade:99120202075"].archived is False
    assert by_key["mfr-gw-trade:99120204035"].archived is True
    assert (result.stats["discontinued"], result.stats["withdrawn_relisted"]) == (1, 1)


_FORM = "China Order Form - 中国订单表格 - {}.xlsx"


def _form_row(code, barcode, rrp, name="LAYER: BESTIGOR FLESH (12ML) (6-PACK)"):
    return {"Product Code": code, "Short Code": "22-38", "Description (ENG)": name, "Module": "E:P360",
            "Category (ENG)": "Paint - WH Colour - Layer", "Barcode": barcode, "RRP": rrp}


def test_the_newest_price_in_force_wins_whatever_order_the_workbooks_are_read_in(tmp_path):
    """GW restates every yuan RRP on each weekly China Order Form. A first-wins merge kept the
    first form read, 03.08.2026, and its pre-September prices: 1,741 of the 2,209 products the
    forms price have a newer RRP in force (2026-12-20). A form dated after the run (21.12.2026,
    uploaded 2026-12-18) prices nothing yet; the China price file fills only a product no form
    prices. The Trade Direct Range's UKR is dated by its file name the same way."""
    unit, unit_ean = "99120202075", "5011921252848"
    only_priced_by_the_file, its_ean = "99120204035", "5011921179398"
    forms = [
        (_FORM.format("03.08.2026"), "03.08.2026", "china-order-form", _form_row(unit, unit_ean, 111.11, "MALLUS")),
        (_FORM.format("07.09.2026"), "07.09.2026", "china-order-form", _form_row(unit, unit_ean, 122.22, "MALLUS")),
        (_FORM.format("21.12.2026"), "21.12.2026", "china-order-form", _form_row(unit, unit_ean, 133.33, "MALLUS")),
    ]
    price_file = [
        ("中国价格调整 - 2026年9月__1.xlsx", "Sheet1", "price-changes-china", {
            "SS Code": "86-50", "Product Code": unit, "Description": "MALLUS", "Barcode": unit_ean, "Qty": 1,
            "Current CNR": 144.44, "New CNR": 155.55}),
        ("中国价格调整 - 2026年9月__1.xlsx", "Sheet1", "price-changes-china", {
            "SS Code": "92-12", "Product Code": only_priced_by_the_file, "Description": "DRYADS",
            "Barcode": its_ean, "Qty": 1, "Current CNR": 144.44, "New CNR": 155.55}),
    ]
    ranges = [
        ("2026_06 Trade Direct Range - Sterling.xlsx", "Sheet1", "trade-range", {
            "Product Code": unit, "Description": "MALLUS", "Barcode": unit_ean, "Release Date": "2026-05-30",
            "UKR": 22.22}),
        ("2026_05_20 Trade Direct Range Sterlingv2__2.xlsx", "Sheet1", "trade-range", {
            "Product Code": unit, "Description": "MALLUS", "Barcode": unit_ean, "Release Date": "2026-05-30",
            "UKR": 11.11}),
    ]
    for rows in (forms + price_file + ranges, [*reversed(forms), *price_file, *reversed(ranges)]):
        by_key, _result = _replay(tmp_path, rows)
        priced = by_key[f"mfr-gw-trade:{unit}"]
        assert priced.hints["rrp"] == {"CNY": 122.22}
        assert priced.priceGbp == 22.22
        assert by_key[f"mfr-gw-trade:{only_priced_by_the_file}"].hints["rrp"] == {"CNY": 155.55}


def _anz_price_row(workbook, uploaded, old, new):
    """A row of an ANZ price-change file, as `(workbook, sheet, kind, row, upload time)`."""
    return (workbook, "Export", "price-changes-anz", {
        "Module": "E:B200a", "System": "Age Of Sigmar", "Race": "AOS - Order - Cities of Sigmar", "SS Code": "86-50",
        "Product Code": "99120202075", "Order": "CITIES OF SIGMAR: MALLUS", "Qty in Pack": 1, "Barcode": "501192125284",
        "OLD OZ MRP": old, "NEW OZ MRP": new, "OLD NZ MRP": old, "NEW NZ MRP": new}, uploaded)


@pytest.mark.parametrize(
    "run_date,price",
    [
        ("2027-04-01", 133.33),   # March 2027's new prices are in force
        ("2027-02-20", 125.55),   # before March: its old prices, stated on 2027-02-12, are the newest
        ("2026-12-20", 122.22),   # GW had not uploaded March 2027's file yet: September's new prices
    ],
)
def test_a_later_price_change_file_outranks_an_earlier_one_whatever_order_they_are_read_in(
    tmp_path, run_date, price
):
    """REGRESSION (review, 2026-12-20). Every price list ranked alike, so the first one read
    decided. A live run reads files in upload order and GW leaves old files listed, so once GW
    posts a second ANZ price-change file the OLDEST would have kept deciding rrp.AUD / rrp.NZD for
    every product both price. A price list is dated by the month its new prices apply from, else
    by the day GW uploaded it."""
    insert = ("Insert_Delete_25.09.2026.xlsx", "Insertions", "register-insert", {
        "Product Code": "99120202075", "Description": "MALLUS", "Barcode": "5011921252848", "Date": "2026-01-05"})
    september = _anz_price_row("ANZ Price Changes September 2026.xlsx", "2026-08-14 07:44:00", 111.11, 122.22)
    march = _anz_price_row("ANZ Price Changes March 2027.xlsx", "2027-02-12 07:44:00", 125.55, 133.33)

    for rows in ([insert, september, march], [insert, march, september]):
        by_key, _result = _replay(tmp_path, rows, run_date=run_date)
        assert by_key["mfr-gw-trade:99120202075"].hints["rrp"] == {"AUD": price, "NZD": price}


@pytest.mark.parametrize(
    "run_date,price",
    [
        ("2026-12-20", 122.22),   # September's new prices, in force from 2026-09-01, are the newer
        ("2026-08-25", 144.44),   # before September: the list GW uploaded on 2026-08-20 is the newer
    ],
)
def test_a_change_files_new_prices_date_from_its_month_not_its_upload(tmp_path, run_date, price):
    """September 2026's file was uploaded on 2026-08-14, before a list that names no month
    (2026-08-20, whose old prices are the ones in force). Once September begins, its new prices are
    the newest statement, though its file is the older upload."""
    september = _anz_price_row("ANZ Price Changes September 2026.xlsx", "2026-08-14 07:44:00", 111.11, 122.22)
    undated = _anz_price_row("ANZ Price List.xlsx", "2026-08-20 09:00:00", 144.44, 155.55)

    for rows in ([september, undated], [undated, september]):
        by_key, _result = _replay(tmp_path, rows, run_date=run_date)
        assert by_key["mfr-gw-trade:99120202075"].hints["rrp"] == {"AUD": price, "NZD": price}


def test_of_two_price_lists_in_force_from_one_date_the_later_upload_wins(tmp_path):
    """GW re-issues a file to correct it (`… 21.09.2026__1.xlsx`, `… 26.10.2026 (1).xlsx`). Two
    price-change files for one month are in force from the same day, so the later upload decides."""
    september = _anz_price_row("ANZ Price Changes September 2026.xlsx", "2026-08-14 07:44:00", 111.11, 122.22)
    corrected = _anz_price_row("ANZ Price Changes September 2026__1.xlsx", "2026-08-21 10:00:00", 111.11, 128.88)

    for rows in ([september, corrected], [corrected, september]):
        by_key, _result = _replay(tmp_path, rows)
        assert by_key["mfr-gw-trade:99120202075"].hints["rrp"] == {"AUD": 128.88, "NZD": 128.88}


def test_on_one_price_list_a_units_own_row_outranks_its_pack_row(tmp_path):
    """A unit row and its own pack row on one price list rank alike (`_price_rank`). The unit row's
    price stands, wherever the sheet puts it: a price list's unit rows are read before its pack rows."""
    unit, pack = "99199999097", "9919999909703"
    workbook, uploaded = "中国价格调整 - 2026年9月__1.xlsx", "2026-08-14 09:03:51"
    unit_row = (workbook, "Sheet1", "price-changes-china", {
        "SS Code": "63-15", "Product Code": unit, "Description": "SHADE BRUSH (MEDIUM)",
        "Barcode": _ean("501192199097"), "Qty": 1, "Current CNR": 20.20, "New CNR": 22.22}, uploaded)
    pack_row = (workbook, "Sheet1", "price-changes-china", {
        "SS Code": "63-15", "Product Code": pack, "Description": "SHADE BRUSH (MEDIUM) X3",
        "Barcode": pack + _check(pack), "Qty": 3, "Current CNR": 50.50, "New CNR": 55.55}, uploaded)

    for rows in ([unit_row, pack_row], [pack_row, unit_row]):
        by_key, _result = _replay(tmp_path, rows)
        brush = by_key[f"mfr-gw-trade:{unit}"]
        assert (brush.hints["rrp"], brush.hints["packCode"], brush.hints["packQuantity"]) == ({"CNY": 22.22}, pack, 3)


def _tone_pro_codes_row():
    return ("Warhammer Tone Pro Codes and Barcodes (individual, RoW).xlsx", "Paint", "tone-pro", {
        "SKU": "99189961266", "Pack SKU": "9918996126606", "SSC": "20-121",
        "Product Description": "TN: BLACKSTONE VOID 1 12ML ROW", "Individual Barcode": "501192127587-8",
        "Pack Barcode": "9918996126606-0"}, "2026-09-18 14:40:24")


def _tone_pro_uk_price_row(workbook, uploaded, price):
    return (workbook, "Sheet1", "price-list-tone-pro", {
        "Product Code": "9918996126606", "Description": "TN: BLACKSTONE VOID 1 12ML ROW X6", "Pots per Pack": 6,
        "Global Release Date": "2026-10-24", "SS Code": "20-121", "New UK RRP 1 Pot": price}, uploaded)


def test_a_re_issued_price_list_replaces_the_one_before_it_even_under_the_same_name(tmp_path):
    """A list whose name names no date (Tone Pro's) is dated by the day GW uploaded it. A re-issue
    can reuse the file name, so the extract keeps each price-list row's upload time and the
    published priceGbp is the re-issue's, whichever list is read first."""
    first = _tone_pro_uk_price_row("WARHAMMER TONE PRO PRICES UK.xlsx", "2026-10-02 10:50:45", 4.44)
    reissue = _tone_pro_uk_price_row("WARHAMMER TONE PRO PRICES UK.xlsx", "2026-12-07 09:00:00", 5.55)

    for rows in ([_tone_pro_codes_row(), first, reissue], [_tone_pro_codes_row(), reissue, first]):
        by_key, _result = _replay(tmp_path, rows)
        assert by_key["mfr-gw-trade:99189961266"].priceGbp == 5.55


def test_a_price_list_dated_after_the_run_prices_nothing_yet(tmp_path):
    """A price list whose name names a date after the run states prices GW has not brought in,
    which are not published, as an order form dated after the run states none (`_price_rank`)."""
    rows = [
        _tone_pro_codes_row(),
        _tone_pro_uk_price_row("WARHAMMER TONE PRO PRICES UK.xlsx", "2026-10-02 10:50:45", 4.44),
        _tone_pro_uk_price_row("WARHAMMER TONE PRO PRICES UK 01.03.2027.xlsx", "2027-02-12 09:00:00", 5.55),
    ]
    assert _replay(tmp_path, rows, run_date="2027-02-28")[0]["mfr-gw-trade:99189961266"].priceGbp == 4.44
    assert _replay(tmp_path, rows, run_date="2027-03-01")[0]["mfr-gw-trade:99189961266"].priceGbp == 5.55


def test_an_order_forms_pack_row_lists_and_prices_its_unit_and_mints_nothing(tmp_path):
    """The order forms list every paint as a six-pack (`9918995133606`, case GTIN `…063`) and price
    it per pot (36 yuan for a 12 ml pot GW prices at AUD 6.60). A pack row lists its unit as the
    register's pack rows withdraw it: a code withdrawn on 2026-09-21 that a form GW titled
    28.09.2026 lists (in a file still named 21.09.2026) stays current, and a form dated the day of
    the withdrawal does not override it. The rows are made up: GW recoded Bestigor Flesh off
    99189951336 on 2026-09-21, and no form dated between then and the run lists that code."""
    relisted, stale, orphan = "99189951336", "99189951243", "99189959999"
    stale_ean = _ean("501192118831")
    by_key, result = _replay(tmp_path, [
        ("独立条形码 2025年4月_1.xlsx", "Paints", "unit-barcodes", {
            "Range": "Paint - WH Colour - Layer", "PRODUCT NAME": "L: BESTIGOR FLESH", "Unit Code": relisted,
            "Barcode (Single)": "5011921197453"}),
        ("独立条形码 2025年4月_1.xlsx", "Paints", "unit-barcodes", {
            "Range": "Paint - WH Colour - Layer", "PRODUCT NAME": "L: NOT BESTIGOR", "Unit Code": stale,
            "Barcode (Single)": stale_ean}),
        ("Insert_Delete_25.09.2026.xlsx", "Deletions", "register-delete", {
            "Product Code": relisted + "06", "Description": "LAYER: BESTIGOR FLESH (12ML) (6-PACK)",
            "SS Code": "22-38", "Barcode": "99189951336063", "Date": "2026-09-21"}),
        ("Insert_Delete_25.09.2026.xlsx", "Deletions", "register-delete", {
            "Product Code": stale + "06", "Description": "LAYER: NOT BESTIGOR (12ML) (6-PACK)",
            "SS Code": "22-39", "Barcode": "99189951243064", "Date": "2026-09-21"}),
        (_FORM.format("21.09.2026"), "28.09.2026", "china-order-form",
         _form_row(relisted + "06", "99189951336063", 35.35)),
        (_FORM.format("21.09.2026"), "21.09.2026", "china-order-form",
         _form_row(stale + "06", "99189951243064", 35.35, "LAYER: NOT BESTIGOR (12ML) (6-PACK)")),
        (_FORM.format("21.09.2026"), "28.09.2026", "china-order-form",
         _form_row(orphan + "06", _ean("9918995999906"), 35.35, "LAYER: NOBODY (12ML) (6-PACK)")),
        (_FORM.format("21.09.2026"), "28.09.2026", "china-order-form",
         _form_row(relisted + "20", "99189951336209", 35.35)),   # not a pack of the unit
    ])

    paint = by_key[f"mfr-gw-trade:{relisted}"]
    assert (paint.archived, paint.ean, paint.name) == (False, "5011921197453", "L: BESTIGOR FLESH")
    assert (paint.hints["packCode"], paint.hints["caseGtin"]) == ("9918995133606", "99189951336063")
    assert paint.hints["rrp"] == {"CNY": 35.35}
    assert (paint.hints["tradeCategory"], paint.hints["tradeModule"]) == ("Paint - WH Colour - Layer", "E:P360")
    assert by_key[f"mfr-gw-trade:{stale}"].archived is True
    assert f"mfr-gw-trade:{orphan}" not in by_key
    assert not any(len(str(o.sku)) == 13 for o in by_key.values())
    assert (result.stats["pack_rows"], result.stats["pack_rows_without_unit"],
            result.stats["pack_rows_other_suffix"]) == (3, 1, 1)


def test_nothing_from_a_form_dated_after_the_run_is_published_before_its_week(tmp_path):
    """The China Order Form of 21.12.2026 was uploaded on 2026-12-18 for the week that starts on
    the 21st. On a 2026-12-20 run the pre-pass captures none of its rows (`_dated_after_run`): it
    keeps no withdrawn code current, prices nothing, and adds nothing else -- not its sheet to
    `sheets`, not a category no other workbook gives. On the 21st it is in force."""
    unit, unit_ean = "99120202075", "5011921252848"
    other, other_ean = "99120204035", "5011921179398"
    rows = [
        ("Insert_Delete_25.09.2026.xlsx", "Insertions", "register-insert", {
            "Product Code": unit, "Description": "MALLUS", "Barcode": unit_ean, "Date": "2026-01-05"}),
        ("Insert_Delete_25.09.2026.xlsx", "Insertions", "register-insert", {
            "Product Code": other, "Description": "DRYADS", "Barcode": other_ean, "Date": "2026-01-05"}),
        ("Insert_Delete_25.09.2026.xlsx", "Deletions", "register-delete", {
            "Product Code": unit, "Description": "MALLUS", "Barcode": unit_ean, "Date": "2026-12-01"}),
        (_FORM.format("30.11.2026"), "30.11.2026", "china-order-form", _form_row(unit, unit_ean, 122.22, "MALLUS")),
        (_FORM.format("21.12.2026"), "21.12.2026", "china-order-form", _form_row(unit, unit_ean, 133.33, "MALLUS")),
        (_FORM.format("21.12.2026"), "21.12.2026", "china-order-form", _form_row(other, other_ean, 144.44, "DRYADS")),
    ]
    on_the_20th, result = _replay(tmp_path, rows)
    mallus, dryads = on_the_20th[f"mfr-gw-trade:{unit}"], on_the_20th[f"mfr-gw-trade:{other}"]
    assert (mallus.archived, mallus.hints["rrp"]) == (True, {"CNY": 122.22})
    assert "21.12.2026" not in mallus.hints["sheets"] + dryads.hints["sheets"]
    assert ("rrp" in dryads.hints, "tradeCategory" in dryads.hints) == (False, False)
    assert result.stats["skipped_dated_after_run"] == 2
    on_the_21st, result = _replay(tmp_path, rows, run_date="2026-12-21")
    mallus, dryads = on_the_21st[f"mfr-gw-trade:{unit}"], on_the_21st[f"mfr-gw-trade:{other}"]
    assert (mallus.archived, mallus.hints["rrp"]) == (False, {"CNY": 133.33})
    assert (dryads.hints["rrp"], dryads.hints["tradeCategory"]) == ({"CNY": 144.44}, "Paint - WH Colour - Layer")
    assert result.stats["skipped_dated_after_run"] == 0


@pytest.mark.parametrize(
    "code,barcode,pack",
    [
        ("99189951336", "99189951336063", "9918995133606"),   # clipped: the case GTIN restores it
        ("99189951336", "99189951243064", None),              # another unit's case GTIN
        ("99189951336", "99189951336064", None),              # a bad check digit
        ("99120202075", "5011921252848", None),               # a unit row with its own barcode
        ("9918995133606", "99189951336063", None),            # not clipped: read as it stands
    ],
)
def test_a_pack_code_clipped_to_its_unit_is_read_back_from_its_case_gtin(code, barcode, pack):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _clipped_pack

    assert _clipped_pack(code, {"Product Code": code, "Barcode": barcode}) == pack


def test_the_clipped_order_forms_pack_rows_list_and_price_their_unit(tmp_path):
    """The two forms headed `Product Cod` write each pack code as its unit code beside its case GTIN
    (`99189958131` beside `99189958131067` on both). A made-up row in that layout, Bestigor Flesh's
    six-pack on the form GW titled 21.09.2026, is that pack row, and lists its unit on the 21st."""
    unit = "99189951336"
    by_key, result = _replay(tmp_path, [
        ("独立条形码 2025年4月_1.xlsx", "Paints", "unit-barcodes", {
            "Range": "Paint - WH Colour - Layer", "PRODUCT NAME": "L: BESTIGOR FLESH", "Unit Code": unit,
            "Barcode (Single)": "5011921197453"}),
        ("Insert_Delete_25.09.2026.xlsx", "Deletions", "register-delete", {
            "Product Code": unit + "06", "Description": "LAYER: BESTIGOR FLESH (12ML) (6-PACK)",
            "SS Code": "22-38", "Barcode": "99189951336063", "Date": "2026-09-18"}),
        (_FORM.format("21.09.2026"), "21.09.2026", "china-order-form", _form_row(unit, "99189951336063", 35.35)),
    ])

    paint = by_key[f"mfr-gw-trade:{unit}"]
    assert (paint.archived, paint.ean, paint.hints["packCode"], paint.hints["caseGtin"]) == (
        False, "5011921197453", "9918995133606", "99189951336063")
    assert paint.hints["rrp"] == {"CNY": 35.35}
    assert result.stats["pack_rows"] == 1


def test_a_three_pack_row_folds_onto_its_unit_lists_and_prices_it_as_a_six_pack_row_does(tmp_path):
    """REVIEW (2026-12-20): only six-packs were under test. GW sells brushes and the tape measure
    in threes (`…03`): with `03` dropped, 16 observations lost their yuan RRP and 5 their whole
    `rrp` hint over the 41 listed spreadsheets, among them the Tone drybrushes and the tape
    measure, priced by nothing else. A three-pack row on an order form lists and prices its unit;
    one on the China price file prices a unit no form prices, and states the pack's quantity."""
    brush, brush_ean, brush_pack = "99199999097", _ean("501192199097"), "9919999909703"
    tape, tape_pack = "99239999035", "9923999903503"
    by_key, result = _replay(tmp_path, [
        ("独立条形码 2025年4月_1.xlsx", "Brushes", "unit-barcodes", {
            "Range": "Brushes", "PRODUCT NAME": "WARHAMMER COLOUR: SHADE BRUSH (MEDIUM)", "Unit Code": brush,
            "Barcode (Single)": brush_ean}),
        ("Insert_Delete_25.09.2026.xlsx", "Deletions", "register-delete", {
            "Product Code": brush_pack, "Description": "SHADE BRUSH (MEDIUM) (3-PACK)", "SS Code": "63-15",
            "Barcode": brush_pack + _check(brush_pack), "Date": "2026-08-01"}),
        ("Insert_Delete_25.09.2026.xlsx", "Insertions", "register-insert", {
            "Product Code": tape, "Description": "CITADEL TAPE MEASURE", "SS Code": "66-28",
            "Barcode": _ean("501192199035"), "Date": "2025-01-06"}),
        (_FORM.format("07.09.2026"), "07.09.2026", "china-order-form", {
            "Product Code": brush_pack, "Short Code": "63-15", "Description (ENG)": "SHADE BRUSH (MEDIUM) X3",
            "Module": "E:H", "Category (ENG)": "Hobby - Brushes", "Barcode": brush_pack + _check(brush_pack),
            "RRP": 62.62}),
        ("中国价格调整 - 2026年9月__1.xlsx", "Sheet1", "price-changes-china", {
            "SS Code": "63-15", "Product Code": brush_pack, "Description": "SHADE BRUSH (MEDIUM) X3",
            "Barcode": brush_pack + _check(brush_pack), "Qty": 3, "Current CNR": 50.50, "New CNR": 55.55}),
        ("中国价格调整 - 2026年9月__1.xlsx", "Sheet1", "price-changes-china", {
            "SS Code": "66-28", "Product Code": tape_pack, "Description": "CITADEL TAPE MEASURE X3",
            "Barcode": tape_pack + _check(tape_pack), "Qty": 3, "Current CNR": 70.70, "New CNR": 78.78}),
    ])

    listed = by_key[f"mfr-gw-trade:{brush}"]
    assert (listed.archived, listed.ean) == (False, brush_ean)   # the form lists it after the withdrawal
    assert (listed.hints["packCode"], listed.hints["caseGtin"]) == (brush_pack, brush_pack + _check(brush_pack))
    assert (listed.hints["rrp"], listed.hints["packQuantity"]) == ({"CNY": 62.62}, 3)   # the form outranks the file
    tape_measure = by_key[f"mfr-gw-trade:{tape}"]
    assert (tape_measure.hints["packCode"], tape_measure.hints["caseGtin"]) == (
        tape_pack, tape_pack + _check(tape_pack))
    assert (tape_measure.hints["rrp"], tape_measure.hints["packQuantity"]) == ({"CNY": 78.78}, 3)
    assert not any(len(str(o.sku)) == 13 for o in by_key.values())
    assert (result.stats["pack_rows"], result.stats["pack_rows_other_suffix"]) == (3, 0)


def test_a_pack_row_prices_its_unit_only_where_gw_prices_one_pot_on_it(tmp_path):
    """`_UNIT_PRICED_PACK_KINDS`: Tone Pro's lists (`… RRP 1 Pot`) and GW's China files price a pack
    row per pot. Nothing shows that another kind's pack row does, so it folds its pack anatomy onto
    the unit -- and a listing's lists it -- but prices nothing: here a made-up Trade Direct Range
    six-pack row's `UKR` and ANZ six-pack row's AUD / NZD (no file held either on 2026-12-20)."""
    unit, pack = "99120202075", "9912020207506"
    by_key, result = _replay(tmp_path, [
        ("Insert_Delete_25.09.2026.xlsx", "Insertions", "register-insert", {
            "Product Code": unit, "Description": "CITIES OF SIGMAR: MALLUS", "SS Code": "86-50",
            "Barcode": "5011921252848", "Date": "2026-01-05"}),
        ("Insert_Delete_25.09.2026.xlsx", "Deletions", "register-delete", {
            "Product Code": unit, "Description": "CITIES OF SIGMAR: MALLUS", "SS Code": "86-50",
            "Barcode": "5011921252848", "Date": "2026-04-01"}),
        ("2026_06 Trade Direct Range - Sterling.xlsx", "Sheet1", "trade-range", {
            "Product Code": pack, "Description": "CITIES OF SIGMAR: MALLUS (6-PACK)", "Barcode": pack + _check(pack),
            "Release Date": "2026-01-05", "UKR": 666.66}),
        ("ANZ Price Changes September 2026.xlsx", "Export", "price-changes-anz", {
            "Module": "E:B200a", "System": "Age Of Sigmar", "Race": "AOS - Order - Cities of Sigmar",
            "SS Code": "86-50", "Product Code": pack, "Order": "CITIES OF SIGMAR: MALLUS X6", "Qty in Pack": 6,
            "Barcode": pack + _check(pack), "OLD OZ MRP": 711.11, "NEW OZ MRP": 722.22, "OLD NZ MRP": 733.33,
            "NEW NZ MRP": 744.44}, "2026-08-14 07:44:00"),
    ])

    mallus = by_key[f"mfr-gw-trade:{unit}"]
    assert (mallus.hints["packCode"], mallus.hints["caseGtin"], mallus.hints["packQuantity"]) == (
        pack, pack + _check(pack), 6)
    assert mallus.archived is False   # the range lists its six-pack after the withdrawal
    assert (mallus.priceGbp, mallus.hints.get("rrp")) == (None, None)
    assert result.stats["pack_rows"] == 2


def test_an_undated_listing_keeps_no_withdrawn_code_current(tmp_path):
    """The Warhammer Colour rebrand map names no date. Read as dated 9999-12-31 it kept
    99189951336 current although the register recoded Bestigor Flesh back off it on 2026-09-21
    (the 25.09.2026 register, 2026-12-20)."""
    def recode(new, old, date):
        return ("Insert_Delete_25.09.2026.xlsx", "Code Changes", "code-changes", {
            "New Product Code": new + "06", "Old Product Code": old + "06",
            "Description": "LAYER: BESTIGOR FLESH (12ML) (6-PACK)", "New SS Code": "22-38", "Old SS Code": "22-38",
            "New Barcode": new + "06" + _check(new + "06"), "Old Barcode": old + "06" + _check(old + "06"),
            "Date": date})

    by_key, _result = _replay(tmp_path, [
        ("WH Colour Codes and Barcodes__1.xlsx", "Paint", "rebrand-map", {
            "Original SKU": "99189951243", "New SKU": "99189951336", "SSC": "22-38",
            "Product Description": "L: Bestigor Flesh 12Ml Row X6", "New Individual barcode": "501192119745-3",
            "Range": "E:P360", "Type": "ROW"}),
        recode("99189951336", "99189951243", "2026-09-04"),
        recode("99189951243", "99189951336", "2026-09-21"),
    ])

    assert by_key["mfr-gw-trade:99189951336"].archived is True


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
        scope={"manufacturer": "Not A Real Vendor"},
    )
    context = AcquireContext(taxonomy=Taxonomy(manufacturers={}), mappings={}, run_date="2026-07-22")
    with pytest.raises(ValueError, match="not a known vendor name"):
        gw_trade_sheets_strategy(descriptor, _FakeClient({}), {}, context)


def test_merge_unions_hints():
    merged = _merge(_obs(hints={"sscCode": "70-863"}), _obs(hints={"tradeModule": "BS:A"}))
    assert merged.hints == {"sscCode": "70-863", "tradeModule": "BS:A"}


def test_merge_folds_a_dict_hint_key_by_key_and_the_earlier_value_wins():
    """`rrp` collects one retail price per currency from several price lists; a later list fills
    a currency the earlier ones lacked and never replaces one they gave."""
    merged = _merge(_obs(hints={"rrp": {"CNY": 155.55, "AUD": 7.77}}), _obs(hints={"rrp": {"AUD": 9.99, "NZD": 8.88}}))
    assert merged.hints == {"rrp": {"AUD": 7.77, "CNY": 155.55, "NZD": 8.88}}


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
        {"SSC": "27-19", "Range": "BS:A", "SIZE": "18ml", "Type": "ROW"}, "Paint", "C:NIGHTHAUNT GLOOM 18ML ROW X6",
        "rebrand-map",
    )
    assert hints == {"sscCode": "27-19", "tradeModule": "BS:A", "tradeType": "ROW", "sheets": ["Paint"],
                     "volumeMl": 18}
    assert "category" not in _row_hints({"Category (ENG)": "Paint - WH Colour - Base"}, "Sheet1", "X", "trade-range")
    assert "sheets" not in _row_hints({"Category (ENG)": "Spray - Colour"}, "  ", "X", "trade-range")


@pytest.mark.parametrize("column", ["Module", "Trade range"])
def test_a_shelf_module_column_is_a_module_never_a_category(column):
    """`Module` (25.09.2026) and `Trade range` (earlier registers; 18.05's Code Changes spells it
    `Trade Range`) hold shelf-fixture codes: 2,063 of the 2,114 Deletions rows' and all 1,546
    Insertions rows' values in the committed extract were BS:A / E:P210-style codes (2026-12-20)."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _row_hints

    hints = _row_hints({column: "E:P210"}, "Insertions", "L: TROLLSLAYER ORANGE 12ML ROW X6", "register-insert")
    assert hints["tradeModule"] == "E:P210"
    assert "tradeCategory" not in hints


def test_a_unit_barcode_lists_range_is_its_category():
    """On the unit-barcode list `Range` IS a range (`Paint - WH Colour - Layer`); on the rebrand
    map it is a fixture code. The sheet's kind decides which."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _row_hints

    assert _row_hints({"Range": "Paints"}, "Paints", "X", "unit-barcodes")["tradeCategory"] == "Paints"
    assert "tradeCategory" not in _row_hints({"Range": "E:P360"}, "Paint", "X", "rebrand-map")


@pytest.mark.parametrize(
    "race,category",
    [
        ("AOS - Destruction - Ogor Mawtribes", "AOS - Destruction - Ogor Mawtribes"),
        ("Necromunda - Goliath", "Necromunda - Goliath"),  # the China Order Form has 98 two-part values
        ("  40K -  Generic ", "40K - Generic"),
        ("Hobby", None),
        ("AOS - ", None),
        ("", None),
    ],
)
def test_race_is_a_category_when_it_has_the_china_order_forms_shape(race, category):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _row_hints

    hints = _row_hints({"Race": race, "System": "Age Of Sigmar"}, "Export", "X", "price-changes-anz")
    assert hints.get("tradeCategory") == category
    assert hints["tradeSystem"] == "Age Of Sigmar"


def test_a_category_column_outranks_race():
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _row_hints

    hints = _row_hints({"Category (ENG)": "AOS - Order - Sylvaneth", "Race": "AOS - Order - Stormcast"}, "S", "X",
                       "price-changes-anz")
    assert hints["tradeCategory"] == "AOS - Order - Sylvaneth"


@pytest.mark.parametrize(
    "unit,pack,gtin,expected",
    [
        ("99189961266", "9918996126606", "99189961266060", {"packCode": "9918996126606", "caseGtin": "99189961266060"}),
        ("99189961266", 9918996126606.0, None, {"packCode": "9918996126606"}),  # a float cell
        ("99189961266", "9918996126606", "99189961266061", {"packCode": "9918996126606"}),  # check digit fails
        # GW's paint workbooks hyphenate a barcode before its check digit, as on their unit barcodes
        ("99189961266", "9918996126606", "9918996126606-0", {"packCode": "9918996126606", "caseGtin": "99189961266060"}),
        ("99189961266", None, "99189961266060", {"packCode": "9918996126606", "caseGtin": "99189961266060"}),
        ("99189961266", "9918995130106", "99189951301061", {}),  # another unit's pack
        ("99189961266", "99189961266", None, {}),  # not a pack code
    ],
)
def test_a_pack_column_becomes_pack_hints_on_its_unit_only(unit, pack, gtin, expected):
    """`caseGtin` only when it is the pack code plus a valid GS1 check digit (spec #252 section
    1.4) -- the anatomy of 337 of 337 pack rows in GW's China price file."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _pack_hints

    assert _pack_hints(unit, pack, gtin) == expected


def test_merge_unions_list_hints():
    """A product seen on the rebrand workbook's `Paint` tab and on the Trade Direct `Sheet1` keeps
    both tabs; scalar hints keep the first value as before."""
    merged = _merge(
        _obs(hints={"sheets": ["Sheet1"], "tradeCategory": "Paint - WH Colour - Base"}),
        _obs(hints={"sheets": ["Paint", "Sheet1"], "tradeCategory": "Paints"}),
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
    """Dates are ingestable EXCEPT forward-looking ones -- the same policy gate that holds back
    unreleased products. On its own `_predecessor` keeps the pair and drops a future date; a run
    captures no register row dated after it in the first place
    (test_a_register_row_dated_after_the_run_is_not_captured_before_its_day)."""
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


# --- phase 6: the committed normalized extract -------------------------------------------------


def test_extract_keeps_only_consumed_columns_and_never_a_dealer_price():
    """The snapshot is a NORMALIZED EXTRACT, not a copy of the workbook. GW's wholesale `Trade
    Price` / `Cost` and the price lists' dealer columns sit next to the retail data we publish and
    are not published, in evidence or in git."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _extract

    row = {
        "Product Code": "99120204035", "Description": "SYLVANETH: DRYADS",
        "Barcode (Single)": "5011921179398", "UKR": 30.0, "Category (ENG)": "AOS - Sylvaneth",
        "Trade Price": 15.0, "Cost": 9.5, "Qty Per Case": 6, "": None, "Blank Column": "",
        "OZD(GST EXCLUSIVE)": 911.99, "NEW OZD(GST EXCLUSIVE)": 922.99, "Current CNB": 955.99, "New CNB": 966.99,
        "Price Pack Without Discount GBD": 988.99, "AU Wholesale GST EXCLUSIVE (pack price)": 922.99,
    }
    assert _extract(row) == {
        "Product Code": "99120204035",
        "Description": "SYLVANETH: DRYADS",
        "Barcode (Single)": "5011921179398",
        "UKR": 30.0,
        "Category (ENG)": "AOS - Sylvaneth",
    }


def test_an_excel_error_value_is_an_empty_cell():
    """13 rows of the China Order Form of 03.08.2026 hold `#N/A` in `Category (ENG)`, a lookup
    formula's cached error (2026-12-20); seven observations took it as their `tradeCategory`."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _extract, _row_hints

    row = {"Product Code": "99120204035", "Category (ENG)": "#N/A", "Short Code": " #REF! ", "Module": "E:B200a"}
    assert _extract(row, "china-order-form") == {"Product Code": "99120204035", "Module": "E:B200a"}
    assert _row_hints(_extract(row, "china-order-form"), "07.12.2026", "DRYADS", "china-order-form") == {
        "tradeModule": "E:B200a", "sheets": ["07.12.2026"]}


def test_extract_stores_identifier_cells_as_digit_strings():
    """GW's 25.09.2026 register writes codes and barcodes as floats; the extract must not."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _extract

    row = {"Product Code": 99120202075.0, "Barcode": 5011921252848.0, "Pack SKU": 9918996126606,
           "SS Code": "86-50", "Qty in Pack": 6}
    assert _extract(row, "register-insert") == {"Product Code": "99120202075", "Barcode": "5011921252848",
                                                "Pack SKU": "9918996126606", "SS Code": "86-50"}
    # a pack quantity is read on the price lists only; elsewhere `Qty` may be an order quantity
    assert _extract(row, "price-changes-anz")["Qty in Pack"] == 6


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
    travels with each line, because the extract keeps too few columns to re-derive it, and so does
    a price list's upload time, which ranks its prices (`_price_rank`); no other line keeps one."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _snapshot_rows

    rows = [
        ("InsertDelete.xlsx", "Deletions", "register-delete", {"Product Code": "1", "Description": "A"},
         "2026-05-15 07:56:23"),
        ("InsertDelete.xlsx", "Insertions", "register-insert", {"Product Code": "2", "Description": "B"},
         "2026-05-15 07:56:23"),
        ("China Order Form.xlsx", "20.07.2026", "china-order-form", {"Product Code": "3", "Description": "C"},
         "2026-07-17 06:33:43"),
        ("WARHAMMER TONE PRO PRICES UK.xlsx", "Sheet1", "price-list-tone-pro", {"Product Code": "4"},
         "2026-10-02 10:50:45"),
    ]
    stats = collections.defaultdict(int)
    path = _snapshot(tmp_path, rows)
    assert list(_snapshot_rows(path, stats)) == [(*row[:4], row[4] if row[2] == "price-list-tone-pro" else "")
                                                 for row in rows]
    assert stats["workbooks"] == 3
    assert [json.loads(line).get("uploaded") for line in path.read_text(encoding="utf-8").splitlines()] == [
        None, None, None, "2026-10-02 10:50:45"]


def test_a_snapshot_line_written_before_kinds_existed_takes_its_kind_from_its_sheet(tmp_path):
    """The committed extract predates the `kind` field. A register line takes its kind from its
    title; any other line from the columns its sheet's rows hold together, exactly as a live
    header would decide it. A sheet that matches no kind today replays as no kind, and the run
    skips it -- a live run would not read it either."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _snapshot_rows

    path = tmp_path / "sheets.jsonl"
    path.write_text(
        '{"row":{"Product Code":"1"},"sheet":"Deletions","workbook":"InsertDelete18.05.2026.xlsx"}\n'
        '{"row":{"New Product Code":"2"},"sheet":"Code Changes","workbook":"InsertDelete18.05.2026.xlsx"}\n'
        '{"row":{"Unit Code":"3"},"sheet":"Paints","workbook":"Individual Barcodes April 2025__1.xlsx"}\n'
        '{"row":{"Barcode (Single)":"5011921252848","Unit Code":"4"},"sheet":"Paints",'
        '"workbook":"Individual Barcodes April 2025__1.xlsx"}\n'
        '{"row":{"Product Name":"X","Individual Code":"5","Barcode":"5011921252848"},"sheet":"Hobby",'
        '"workbook":"WH Colour Codes and Barcodes__1.xlsx"}\n'
        '{"row":{"Unit Code":"6"},"sheet":"Stock","workbook":"Stock.xlsx"}\n',
        encoding="utf-8",
    )
    replayed = list(_snapshot_rows(path, collections.defaultdict(int)))
    assert [kind for _wb, _sheet, kind, _row, _uploaded in replayed] == [
        "register-delete", "code-changes", "unit-barcodes", "unit-barcodes", "rebrand-hobby", None]
    # column names are read as a live header's are: the Hobby tab's `Product Name` is `PRODUCT NAME`
    assert replayed[4][3] == {"PRODUCT NAME": "X", "Individual Code": "5", "Barcode": "5011921252848"}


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
        scope={"manufacturer": "Games Workshop"},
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
    assert by_key["mfr-gw-trade:99120204012"].archived is True  # recoded away on 2024-06-03
    assert by_key["mfr-gw-trade:99120204035"].archived is False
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


def _xlsx(sheets, scientific=(), hidden=()):
    """A real .xlsx payload, written by openpyxl and read back through it.

    Integers listed in `scientific` are stored the way GW's 25.09.2026 register stores its number
    cells, `<v>5.011921270095E12</v>`. openpyxl reads that form back as a float, but never writes
    it (an integral float goes out as `<v>5011921270095</v>` and comes back an int), so the sheet
    XML is rewritten after the save. Sheets named in `hidden` are saved hidden, as T150's are.
    """
    import io
    import zipfile

    import openpyxl

    book = openpyxl.Workbook()
    book.remove(book.active)
    for title, rows in sheets.items():
        sheet = book.create_sheet(title)
        if title in hidden:
            sheet.sheet_state = "hidden"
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

# (sheet title, header as GW writes it, kind). The register, Tone Pro, Chinese and price-list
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
    # the order forms of 2026-08 to 2026-12 as GW wrote them; two of the three uploads named
    # 21.09.2026 clip `Product Code` to `Product Cod`
    ("28.09.2026", ["Release Date (China)", "Product Code", "Module", "Order", "Trade Price", "Short Code",
                    "Description (CHN)", "RRP", "TOTAL", "Description (ENG)", "Category (ENG)", "Category (CHN)",
                    "RSL", "Qty in Pack", "Barcode", "Commodity Code", "Release Date (Global)", ""], "china-order-form"),
    ("21.09.2026", ["Release Date (China)", "Product Cod", "Module", "Order", "Trade Price", "Short Code",
                    "Description (CHN)", "RRP", "TOTAL", "Description (ENG)", "Category (ENG)", "Category (CHN)",
                    "RSL", "Qty in Pack", "Barcode", "Commodity Code", "Release Date (Global)", ""], "china-order-form"),
    ("Export", ["Release Date (Last 4 Weeks)", "Module", "System", "Race", "SS Code", "Product Code", "Order",
                "Qty in Pack", "Barcode", "OZD(GST EXCLUSIVE)", "OLD OZ MRP", "NEW OZD(GST EXCLUSIVE)", "NEW OZ MRP",
                "OLD NZD(GST EXCLUSIVE)", "OLD NZ MRP", "NEW NZD(GST EXCLUSIVE)", "NEW NZ MRP"], "price-changes-anz"),
    ("Sheet1", ["SS Code", "Product Code", "Description", "Barcode", "Qty", "Current CNR", "Current CNB", "New CNR",
                "New CNB"], "price-changes-china"),
    ("Sheet1", ["Product Code", "Description", "Pots per Pack", "Global Release Date", "SS Code",
                "Price Pack Without Discount GBD", "New UK RRP 1 Pot"], "price-list-tone-pro"),
    ("Sheet1", ["Product Code", "Description", "Pots per Pack", "Global Release Date", "SS Code",
                "Price Pack Without Discount CHD", "New CHR RRP 1 Pot"], "price-list-tone-pro"),
    ("Sheet1", ["Prodduct Code(single)", "Barcode(single)", "Description", "Pots per Pack", "Global Release Date",
                "SS Code", "MRP AUD (single pot)", "AU Wholesale GST EXCLUSIVE (pack price)", "NZD MRP (single pot)",
                "NZ Wholesale GST EXCLUSIVE (pack price)"], "price-list-tone-pro-anz"),
]


@pytest.mark.parametrize("title,header,kind", _REAL_HEADERS)
def test_every_real_header_has_exactly_one_kind(title, header, kind):
    """First match wins in `_SHEET_KINDS`, so an overlap would hide behind the order. Each real
    header must match ONE signature on its own, read as `_read_sheet` reads it."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _SHEET_KINDS, _sheet_kind

    header, _rows = _read_sheet(_FakeSheet(title, [tuple(header)]))
    matching = [
        name for name, signature, needs_title in _SHEET_KINDS
        if signature <= set(header) and (needs_title is None or title.strip().lower() == needs_title)
    ]
    assert matching == [kind]
    assert _sheet_kind(header, title) == kind


def test_a_header_is_read_whatever_its_spacing_case_and_gws_spelling():
    """`Prodduct Code(single)` is GW's own spelling in the Tone Pro ANZ price list, and `Product Cod`
    its clipped one in two of the three China Order Forms named 21.09.2026 (1,851 rows each, unread
    before 2026-12-20); 18.05's Code Changes sheet writes `Trade Range` where the rest write
    `Trade range`."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _canonical_column

    assert _canonical_column("Prodduct Code(single)") == "Product Code (single)"
    assert _canonical_column("Product Cod") == "Product Code"
    assert _canonical_column("Product Codes") == "Product Codes"  # not a column this module reads
    assert _canonical_column("Barcode(single)") == "Barcode (Single)"
    assert _canonical_column("Trade Range") == "Trade range"
    assert _canonical_column(" product   code ") == "Product Code"
    assert _canonical_column("Metal\n(kg)") == "Metal (kg)"  # not a column this module reads: kept as written


def test_a_register_header_under_any_other_title_is_unrecognised():
    """Insertions and Deletions share one header; reading a register-shaped sheet of unknown
    title as a current listing would revive every product it withdrew."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _sheet_kind

    assert _sheet_kind(["Product Code", "Description", "SS Code", "Barcode", "Module", "Date"], "Sheet1") is None


def test_a_header_with_a_known_token_but_no_known_signature_is_unrecognised():
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _sheet_kind

    assert _sheet_kind(["Product Code", "Description", "Qty"], "Stock") is None
    # The packaging workbook (2026-09) spells it `ProductCode`: no token at all, so no header.
    header, rows = _read_sheet(_FakeSheet("Sheet1", [("ProductCode", "Description"), ("99120202075", "MALLUS")]))
    assert (header, rows) == (None, [])
    assert _sheet_kind(header, "Sheet1") is None


# --- 12-digit barcodes, retail prices and the effective month -------------------------------------


@pytest.mark.parametrize(
    "raw,expected",
    [
        ("501192125284", ("5011921252848", True)),    # GW's ANZ export drops the check digit
        (501192125284, ("5011921252848", True)),
        ("978183609294", ("9781836092940", True)),    # a Black Library ISBN-13 without its check digit
        ("608899990183", (None, False)),               # GW's internal code + check digit: still refused
        ("400638133393", (None, False)),               # another company's prefix: not GW's to rebuild
        ("5011921252848", ("5011921252848", False)),
        ("99189953017069", (None, False)),             # a case GTIN is not a retail barcode
    ],
)
def test_a_twelve_digit_barcode_with_gws_prefix_gets_its_check_digit_back(raw, expected):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _row_barcode

    assert _row_barcode(raw) == expected


@pytest.mark.parametrize(
    "workbook,month",
    [
        ("ANZ Price Changes September 2026.xlsx", dt.date(2026, 9, 1)),
        ("anz price changes september 2026.xlsx", dt.date(2026, 9, 1)),
        ("ANZ Price Changes September 2026__1.xlsx", dt.date(2026, 9, 1)),   # GW's re-upload suffix
        ("ANZ_Price_Changes_September_2026.xlsx", dt.date(2026, 9, 1)),
        ("ANZ Price Changes September 20261.xlsx", None),
        ("ANZ Price Changes Septembers 2026.xlsx", None),
        ("中国价格调整 - 2026年9月__1.xlsx", dt.date(2026, 9, 1)),
        ("WARHAMMER TONE PRO PRICES UK.xlsx", None),
        ("中国价格调整 - 2026年13月.xlsx", None),
    ],
)
def test_a_price_change_files_month_is_read_from_its_name(workbook, month):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _effective_month

    assert _effective_month(workbook) == month


_ANZ_ROW = {"OZD(GST EXCLUSIVE)": 911.99, "OLD OZ MRP": 111.11, "NEW OZD(GST EXCLUSIVE)": 922.99, "NEW OZ MRP": 122.22,
            "OLD NZD(GST EXCLUSIVE)": 933.99, "OLD NZ MRP": 133.33, "NEW NZD(GST EXCLUSIVE)": 944.99, "NEW NZ MRP": 144.44}


@pytest.mark.parametrize(
    "workbook,run_date,rrp",
    [
        ("ANZ Price Changes September 2026.xlsx", "2026-08-31", {"AUD": 111.11, "NZD": 133.33}),  # before the month
        ("ANZ Price Changes September 2026.xlsx", "2026-09-01", {"AUD": 122.22, "NZD": 144.44}),  # from its first day
        ("ANZ Price Changes.xlsx", "2027-01-01", {"AUD": 111.11, "NZD": 133.33}),  # no month: old prices only
    ],
)
def test_new_prices_apply_from_the_month_the_file_names(workbook, run_date, rrp):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _row_prices

    assert _row_prices(_ANZ_ROW, "price-changes-anz", workbook, run_date) == (None, None, rrp)


def test_only_retail_columns_fill_a_price():
    """UK RRP fills priceGbp, EU RRP priceEur, any other currency's retail price the `rrp` hint;
    the China Order Form's `RRP` is yuan. No dealer column fills anything."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _row_prices

    assert _row_prices({"New UK RRP 1 Pot": 4.44, "Price Pack Without Discount GBD": 988.99}, "price-list-tone-pro",
                       "WARHAMMER TONE PRO PRICES UK.xlsx", "2026-12-20") == (4.44, None, {})
    assert _row_prices({"New EU RRP 1 Pot": 5.55, "Price Pack Without Discount EUD": 999.99}, "price-list-tone-pro",
                       "WARHAMMER TONE PRO PRICES EU.xlsx", "2026-12-20") == (None, 5.55, {})
    assert _row_prices({"RRP": 166.0, "Trade Price": 977.99}, "china-order-form", "China Order Form.xlsx",
                       "2026-12-20") == (None, None, {"CNY": 166.0})
    assert _row_prices({"UKR": 30.0, "Trade Price": 977.99}, "trade-range", "Trade Direct Range.xlsx",
                       "2026-12-20") == (30.0, None, {})
    assert _row_prices({"Current CNR": 155.55, "Current CNB": 955.99, "New CNR": 166.66, "New CNB": 966.99},
                       "price-changes-china", "中国价格调整 - 2026年9月__1.xlsx", "2026-12-20") == (None, None, {"CNY": 166.66})
    # `UKR` is the Trade Direct Range's; a price list never takes a price from a column it does not name
    assert _row_prices({"UKR": 30.0}, "price-changes-anz", "ANZ Price Changes September 2026.xlsx",
                       "2026-12-20") == (None, None, {})


# --- a live run end to end, against a fake trade site --------------------------------------------

_SITE = "https://trade.example"
_REGISTER_HEADER = ("Product Code", "Description", "SS Code", "Barcode", "Module", "Date")
_CODE_CHANGES_HEADER = ("New Product Code", "Old Product Code", "Description", "New SS Code", "Old SS Code",
                        "New Barcode", "Old Barcode", "Module", "Date")
_TONE_PRO_HEADER = ("SKU", "Pack SKU", "SSC", "Product Description", "Individual Barcode", "Pack Barcode")
_REBRAND_HEADER = ("Original SKU", "Original Pack SKU", "New SKU", "New Pack SKU", "SSC", "Product Description",
                   "New Individual barcode", "New pack barcode", "Type", "Range")
_TRADE_RANGE_HEADER = ("Product Code", "Description", "Barcode", "Release Date", "UKR", "Trade Price")
# The price lists' layouts (spec #252 addendum A, measured 2026-12-20), with fake prices.
_ANZ_HEADER = ("Release Date (Last 4 Weeks)", "Module", "System", "Race", "SS Code", "Product Code", "Order",
               "Qty in Pack", "Barcode", "OZD(GST EXCLUSIVE)", "OLD OZ MRP", "NEW OZD(GST EXCLUSIVE)", "NEW OZ MRP",
               "OLD NZD(GST EXCLUSIVE)", "OLD NZ MRP", "NEW NZD(GST EXCLUSIVE)", "NEW NZ MRP")
_CHINA_PRICE_HEADER = ("SS Code", "Product Code", "Description", "Barcode", "Qty", "Current CNR", "Current CNB",
                       "New CNR", "New CNB")
_TONE_PRO_ANZ_HEADER = ("Prodduct Code(single)", "Barcode(single)", "Description", "Pots per Pack",
                        "Global Release Date", "SS Code", "MRP AUD (single pot)", "AU Wholesale GST EXCLUSIVE (pack price)",
                        "NZD MRP (single pot)", "NZ Wholesale GST EXCLUSIVE (pack price)")
_DEALER_PRICES = {911.99, 922.99, 933.99, 944.99, 955.99, 966.99, 977.99, 988.99, 999.99}
_DEALER_COLUMNS = ("OZD(GST EXCLUSIVE)", "NEW OZD(GST EXCLUSIVE)", "OLD NZD(GST EXCLUSIVE)", "NEW NZD(GST EXCLUSIVE)",
                   "Current CNB", "New CNB", "Price Pack Without Discount", "Wholesale", "Trade Price")
# A Black Library book only the ANZ price list names, with its ISBN missing the check digit.
_BOOK_CODE, _BOOK_ISBN12 = "60100181001", "978183609294"
_BAAL_RED_EAN = _ean("501192129902")


def _tone_pro_prices(region, dealer, price):
    return _xlsx({"Sheet1": [
        ("Product Code", "Description", "Pots per Pack", "Global Release Date", "SS Code",
         f"Price Pack Without Discount {dealer}", f"New {region} RRP 1 Pot"),
        ("9918996126606", "TN: BLACKSTONE VOID 1 12ML ROW X6", 6, dt.datetime(2026, 10, 24), "20-121", 988.99, price),
    ]})


def _planogram_workbooks():
    """The three planograms and the packaging list. T150's and the packaging list's header strings
    are copied from the probe cache (278815.json, 279807.json; no data values). The probe did not
    fetch the P20 and Hobby Supplies planograms, so their fixtures are shaped like T150's."""
    t150 = _xlsx({
        "Tone 150 Paints": [(), ("", "Carmine Blades 1", "Carmine Blades 2", "Carmine Blades 3", "Carmine Blades 4",
                                 "Carmine Blades 5", "Bloodtoof Red 1", "Bloodtoof Red 2", "Bloodtoof Red 3",
                                 "Bloodtoof Red 4", "Bloodtoof Red 5")],
        "Retail": [("CURRENT PRODUCT CODE", "NEW ROW PRODUCT CODE", "NEW J/U/C PRODUCT CODE", "PRODUCT NAME",
                    "Paint Type"), ("99189950208", "99189960000", "99189960001", "BASE: FAKE RED", "Base")],
        "Changes to Current Trade P210": [("Trade P210", "", "", "", "", "", "", "NEW KEY ORDER:", "CONTRAST", "BASE",
                                           "SHADE", "LAYER", "DRY", "TECHNICAL", "AIR")],
        "Current Trade P360": [("Trade P360", "", "", "", "", "", "", "NEW KEY ORDER:", "CONTRAST", "BASE", "SHADE",
                                "LAYER", "DRY", "TECHNICAL", "AIR")],
    }, hidden={"Retail", "Changes to Current Trade P210", "Current Trade P360"})
    packaging = _xlsx({"Sheet1": [
        ("ProductCode", "Description", "Paper, paperboard, and cardboard (kg)", "Plastic (kg)", "Metal\n(kg)", None,
         "Link to Product Safety Certification"),
        ("99120202075", "CITIES OF SIGMAR: MALLUS", 0.111, 0.0, 0.0, None, "https://example.invalid/certificate"),
    ]})
    p20 = _xlsx({"P20": [("Bay 1", "Bay 2", "Bay 3"), ("Abaddon Black", "Mephiston Red", "Retributor Armour")]})
    hobby = _xlsx({"Racks": [("Rack A", "Rack B"), ("Citadel Brushes", "Citadel Tools")]})
    return {
        "2026/06/Hobby Supplies Planogram - all Racks.xlsx": ("Hobby Supplies Planogram - all Ranges", hobby),
        "2026/06/P20 Planogram.xlsx": ("P20 Planogram", p20),
        "2026/09/Product packaging 10_26__1.xlsx": ("Product packaging 10_26", packaging),
        "2026/09/T150 Planogram.xlsx": ("T150 Planogram", t150),
    }


def _site():
    """`(listing, payload by url)`: real titles and real layouts, a few rows of each kind."""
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
    anz = _xlsx({"Export": [
        ("Note: Recommended Retail prices (RRPs) are not binding.",), (), ("Prices in AUD and NZD.",),
        _ANZ_HEADER,
        (None, "E:B200a", "Age Of Sigmar", "AOS - Order - Cities of Sigmar", "86-50", "99120202075",
         "CITIES OF SIGMAR: MALLUS", 1, "501192125284", 911.99, 111.11, 922.99, 122.22, 933.99, 133.33, 944.99, 144.44),
        (dt.datetime(2026, 8, 1), None, "Black Library", "Black Library - Novels", "BL-01", _BOOK_CODE,
         "WARHAMMER: A FAKE NOVEL (HB)", 1, _BOOK_ISBN12, 911.99, 111.11, 922.99, 122.22, 933.99, 133.33, 944.99,
         144.44),
        # dated after the run: not published, in evidence or in the snapshot
        (dt.datetime(2027, 1, 15), None, "Black Library", "Black Library - Novels", "BL-02", "60100181002",
         "WARHAMMER: AN UNRELEASED NOVEL (HB)", 1, "978183609295", 911.99, 111.11, 922.99, 122.22, 933.99, 133.33,
         944.99, 144.44),
    ]})
    china_prices = _xlsx({"Sheet1": [
        ("RRP 仅供参考 / RRPs are not binding",),
        _CHINA_PRICE_HEADER,
        ("20-121", "99189961266", "TN: BLACKSTONE VOID 1 12ML ROW", "5011921275878", 1, 155.55, 955.99, 166.66, 966.99),
        ("20-121", "9918996126606", "TN: BLACKSTONE VOID 1 12ML ROW X6", "99189961266060", 6, 177.77, 977.99, 188.88,
         988.99),
        # a pack whose unit no row observes: it mints nothing
        ("20-999", "9918996999906", "TN: FAKE PACK 12ML ROW X6", "9918996999906" + _check("9918996999906"), 6, 177.77,
         977.99, 188.88, 988.99),
    ]})
    tone_pro_anz = _xlsx({"Sheet1": [
        _TONE_PRO_ANZ_HEADER,
        ("99189961266", "5011921275878", "TONE PRO BLACKSTONE VOID 1", 6, dt.datetime(2026, 10, 24), "20-121", 7.77,
         922.99, 8.88, 933.99),
    ]})
    trade_range = _xlsx({
        "Sheet1": [_TRADE_RANGE_HEADER, ("99100099001", "TEST: TRADE RANGE ITEM", _ean("501192129900"),
                                         dt.datetime(2026, 5, 1), 30.0, 977.99)],
        # a sheet holding a header token and a barcode column, of no known kind
        "Extra": [("PRODUCT NAME", "Barcode"), ("TEST: UNREAD ITEM", _ean("501192129901"))],
    })
    stock_report = _xlsx({"Sheet1": [("ProductCode", "Description", "Qty"), ("99120202075", "MALLUS", 3)]})
    broken = _zip({"[Content_Types].xml": b"<Types/>", "xl/workbook.xml": b"this is not a workbook"})
    # a unit-barcode reference list naming BAAL RED, whose six-pack the register deletes on 2026-09-04
    unit_barcodes = _xlsx({"Paints": [
        ("Range", "PRODUCT NAME", "SIZE", "SSC", "Pack Code", "Barcode (6-Pack)", "Unit Code", "Barcode (Single)"),
        ("Paint - WH Colour - Base", "C:BAAL RED 18ML", "18ml", "29-08", "9918996005806", "99189960058062",
         "99189960058", _BAAL_RED_EAN),
    ]})

    files = {
        "2024/03/Range Update.xls": ("Range Update", b"\xd0\xcf\x11\xe0 not a zip"),
        "2025/04/Individual Barcodes April 2025__1.xlsx": ("Individual Barcodes April 2025", unit_barcodes),
        "2026/05/WH Colour Codes and Barcodes__1.xlsx": (
            "Warhammer Colour Codes and Barcodes (pack and individual)", rebrand),
        "2026/06/战锤颜料货号及条码 （整盒及单瓶）.xlsx": ("战锤颜料货号及条码 （整盒及单瓶）", rebrand),
        "2026/07/Trade Terms.pdf": ("Trade Terms", b"%PDF-1.7"),
        "2026/07/Trade Direct Range.xlsx": ("Trade Direct Range", trade_range),
        "2026/08/ANZ Price Changes September 2026.xlsx": ("ANZ Price Changes September 2026", anz),
        "2026/08/中国价格调整 - 2026年9月__1.xlsx": ("中国价格调整 - 2026年9月", china_prices),
        "2026/09/Warhammer Tone Pro Codes and Barcodes (individual, RoW).xlsx": (
            "Warhammer Tone Pro Codes and Barcodes (individual, RoW)", tone_pro),
        "2026/10/Insert_Delete_25.09.2026.xlsx": ("Insert_Delete_25.09.2026", register),
        "2026/10/WARHAMMER TONE PRO PRICES ANZ.xlsx": ("WARHAMMER TONE PRO PRICES ANZ", tone_pro_anz),
        "2026/10/WARHAMMER TONE PRO PRICES CH.xlsx": ("WARHAMMER TONE PRO PRICES CH", _tone_pro_prices("CHR", "CHD", 6.66)),
        "2026/10/WARHAMMER TONE PRO PRICES EU.xlsx": ("WARHAMMER TONE PRO PRICES EU", _tone_pro_prices("EU", "EUD", 5.55)),
        "2026/10/WARHAMMER TONE PRO PRICES UK.xlsx": ("WARHAMMER TONE PRO PRICES UK", _tone_pro_prices("UK", "GBD", 4.44)),
        "2026/11/Broken.xlsx": ("Broken", broken),
        "2026/11/Stock Report.xlsx": ("Stock Report", stock_report),
        "2026/12/China Order Form - 21.12.2026.xlsx": ("China Order Form - 21.12.2026", None),  # will 404
        **_planogram_workbooks(),
    }
    listing = [_asset(path, title) for path, (title, _payload) in files.items()]
    payloads = {f"{_SITE}/assets/{path}": payload for path, (_t, payload) in files.items() if payload is not None}
    return listing, payloads


def _zip(members):
    import io
    import zipfile

    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w") as archive:
        for name, data in members.items():
            archive.writestr(name, data)
    return buffer.getvalue()


def _asset(path, title):
    return {"title": title, "file_name": path.rsplit("/", 1)[-1], "file_url": f"{_SITE}/assets/{path}",
            "date": f"{path[:4]}-{path[5:7]}-01 09:00:00"}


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


def _gw_context(run_date="2026-12-20", **kwargs):
    from warhub_acquisition.acquire.runner import AcquireContext
    from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

    taxonomy = Taxonomy({"games-workshop": Manufacturer(
        slug="games-workshop", name="Games Workshop", codePattern=r"\d{11}")})
    return AcquireContext(taxonomy=taxonomy, mappings={}, run_date=run_date, **kwargs)


def _live_run(tmp_path, budget=None, site=None, run_date="2026-12-20"):
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import gw_trade_sheets_strategy
    from warhub_acquisition.models.descriptor import SourceDescriptor

    site = site or _TradeSite(*_site())
    descriptor = SourceDescriptor(
        id="mfr-gw-trade", kind="manufacturer", strategy="gw-trade-sheets", baseUrl=_SITE,
        scope={"manufacturer": "Games Workshop", "countries": [220]},
    )
    context = _gw_context(snapshot_dir=tmp_path / "snapshot", budget=budget, run_date=run_date)
    return gw_trade_sheets_strategy(descriptor, site, {}, context), site


def _inventory(result):
    return {e["fileName"]: e for e in result.sidecars["inventory.yaml"].rows}


def _snapshot_lines(tmp_path):
    text = (tmp_path / "snapshot" / "sheets.jsonl").read_text(encoding="utf-8")
    return [json.loads(line) for line in text.splitlines()]



def test_a_register_row_dated_after_the_run_is_not_captured_before_its_day(tmp_path):
    """GW has uploaded registers on the Friday before the Monday they are named for. A run in
    between captures no row dated after it: an insertion mints no observation, a deletion withdraws
    nothing, a code change adds neither its new code nor a supersession, and none of them reaches
    the snapshot, whose replay gives the run's own observations. The first run on or after a row's
    day takes it. The rows are made up: MALLUS's code and barcode are released ones, of two different
    products, and the other two codes and their barcodes are in no GW file."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import gw_trade_sheets_strategy
    from warhub_acquisition.models.descriptor import SourceDescriptor

    hero, hero_ean = "99100099002", _ean("501192129903")
    recoded, recoded_ean = "99100099003", _ean("501192129904")
    register = _xlsx({
        "Insertions": [
            _REGISTER_HEADER,
            (99120202075, "CITIES OF SIGMAR: MALLUS", "86-50", 5011921252848, "E:B200a", dt.datetime(2026, 9, 18)),
            (hero, "CITIES OF SIGMAR: A MADE-UP HERO", "86-51", hero_ean, "E:B200a", dt.datetime(2026, 12, 21)),
        ],
        # dated as GW's day-first text, which most register rows are
        "Deletions": [_REGISTER_HEADER, ("99120202075", "CITIES OF SIGMAR: MALLUS", "86-50", "5011921252848",
                                         "E:B200a", "22/12/2026")],
        "Code Changes": [
            _CODE_CHANGES_HEADER,
            (recoded, "99120202075", "CITIES OF SIGMAR: MALLUS", "86-50", "86-50", recoded_ean, "5011921252848",
             "E:B200a", dt.datetime(2026, 12, 21)),
        ],
    })
    path = "2026/12/InsertDelete21.12.2026.xlsx"
    site = _TradeSite([_asset(path, "Insert Delete 21.12.2026")], {f"{_SITE}/assets/{path}": register})

    result, _site_ = _live_run(tmp_path, site=site)
    observed = {o.key: o for o in result.observations}
    assert set(observed) == {"mfr-gw-trade:99120202075"}
    assert observed["mfr-gw-trade:99120202075"].archived is False
    assert (result.stats["register_future_dropped"], result.stats["lineage_links"]) == (3, 0)
    assert not [line for line in _snapshot_lines(tmp_path)
                if "2026-12-21" in json.dumps(line) or "22/12/2026" in json.dumps(line)]
    assert [line["sheet"] for line in _snapshot_lines(tmp_path)] == ["Insertions"]  # MALLUS's row alone
    descriptor = SourceDescriptor(id="mfr-gw-trade", kind="manufacturer", strategy="gw-trade-sheets",
                                  scope={"manufacturer": "Games Workshop"})
    replay = gw_trade_sheets_strategy(descriptor, None, {}, _gw_context(
        run_date="2026-12-20", snapshot_dir=tmp_path / "snapshot", from_snapshot=True))
    assert ({o.key: o.model_dump() for o in replay.observations}
            == {o.key: o.model_dump() for o in result.observations})
    assert replay.sidecars["register.jsonl"].rows == result.sidecars["register.jsonl"].rows

    result, _site_ = _live_run(tmp_path, site=site, run_date="2026-12-21")
    observed = {o.key: o for o in result.observations}
    assert {f"mfr-gw-trade:{hero}", f"mfr-gw-trade:{recoded}"} <= set(observed)
    assert [(s["productCode"], s["changedOn"]) for s in observed[f"mfr-gw-trade:{recoded}"].hints["supersedes"]] == [
        ("99120202075", "2026-12-21")]
    assert result.stats["register_future_dropped"] == 1  # the deletion, dated the 22nd

    result, _site_ = _live_run(tmp_path, site=site, run_date="2026-12-22")
    assert ("delete", "99120202075", "2026-12-22") in [
        (e["event"], e["unitCode"], e["date"]) for e in result.sidecars["register.jsonl"].rows]
    assert result.stats["register_future_dropped"] == 0


@pytest.mark.parametrize("kind", ["register-insert", "register-delete", "code-changes"])
@pytest.mark.parametrize("date", [dt.datetime(2026, 12, 21), dt.date(2026, 12, 21), "2026-12-21", "21/12/2026"])
def test_every_register_kind_and_date_form_is_held_back_until_its_day(kind, date):
    """GW writes a register date as a date cell or as text, ISO or day-first, and a replayed
    snapshot holds every date as text: the gate reads each form, on all three register kinds, and
    no other kind."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import _register_row_dated_after_run

    assert _register_row_dated_after_run(kind, {"Date": date}, "2026-12-20") is True
    assert _register_row_dated_after_run(kind, {"Date": date}, "2026-12-21") is False
    assert _register_row_dated_after_run("china-order-form", {"Date": date}, "2026-12-20") is False


def test_a_price_change_files_new_prices_are_not_captured_before_their_month(tmp_path):
    """A price-change file GW lists before the month its name names: its current prices are in
    force, and its new ones are dated after the run, so the snapshot keeps none of them. In that
    month the same file's new prices are in force. Fake prices."""
    name = "中国价格调整 - 2027年1月.xlsx"
    china = _xlsx({"Sheet1": [
        ("RRP 仅供参考 / RRPs are not binding",),
        _CHINA_PRICE_HEADER,
        ("20-121", "99189961266", "TN: BLACKSTONE VOID 1 12ML ROW", "5011921275878", 1, 155.55, 955.99, 166.66, 966.99),
    ]})
    path = f"2026/12/{name}"
    site = _TradeSite([_asset(path, name.removesuffix(".xlsx"))], {f"{_SITE}/assets/{path}": china})

    result, _site_ = _live_run(tmp_path, site=site)
    unit = {o.key: o for o in result.observations}["mfr-gw-trade:99189961266"]
    assert unit.hints["rrp"] == {"CNY": 155.55}
    lines = [line for line in _snapshot_lines(tmp_path) if line["kind"] == "price-changes-china"]
    assert [(line["row"].get("Current CNR"), "New CNR" in line["row"]) for line in lines] == [(155.55, False)]

    result, _site_ = _live_run(tmp_path, site=site, run_date="2027-01-04")
    unit = {o.key: o for o in result.observations}["mfr-gw-trade:99189961266"]
    assert unit.hints["rrp"] == {"CNY": 166.66}
    lines = [line for line in _snapshot_lines(tmp_path) if line["kind"] == "price-changes-china"]
    assert [line["row"].get("New CNR") for line in lines] == [166.66]

def test_every_listed_spreadsheet_is_fetched_and_judged_by_its_sheets(tmp_path):
    """Every spreadsheet the listing names is downloaded, in file_url order -- the price lists,
    planograms and packaging list included -- and nothing that is not a spreadsheet is."""
    result, site = _live_run(tmp_path)
    listing, _payloads = _site()

    assert site.downloads == sorted(a["file_url"] for a in listing if not a["file_url"].endswith(".pdf"))
    assert [e["fileUrl"] for e in result.sidecars["inventory.yaml"].rows] == site.downloads


def test_the_inventory_names_every_spreadsheet_its_sheets_and_what_became_of_it(tmp_path):
    result, _site_ = _live_run(tmp_path)
    inventory = _inventory(result)

    assert {name: e["status"] for name, e in inventory.items()} == {
        "Range Update.xls": "unrecognised",
        "Individual Barcodes April 2025__1.xlsx": "parsed",
        "WH Colour Codes and Barcodes__1.xlsx": "parsed",
        "Hobby Supplies Planogram - all Racks.xlsx": "unrecognised",
        "P20 Planogram.xlsx": "unrecognised",
        "战锤颜料货号及条码 （整盒及单瓶）.xlsx": "duplicate",
        "Trade Direct Range.xlsx": "parsed",
        "ANZ Price Changes September 2026.xlsx": "parsed",
        "中国价格调整 - 2026年9月__1.xlsx": "parsed",
        "Product packaging 10_26__1.xlsx": "unrecognised",
        "T150 Planogram.xlsx": "unrecognised",
        "Warhammer Tone Pro Codes and Barcodes (individual, RoW).xlsx": "parsed",
        "Insert_Delete_25.09.2026.xlsx": "parsed",
        "WARHAMMER TONE PRO PRICES ANZ.xlsx": "parsed",
        "WARHAMMER TONE PRO PRICES CH.xlsx": "parsed",
        "WARHAMMER TONE PRO PRICES EU.xlsx": "parsed",
        "WARHAMMER TONE PRO PRICES UK.xlsx": "parsed",
        "Broken.xlsx": "error",
        "Stock Report.xlsx": "unrecognised",
        "China Order Form - 21.12.2026.xlsx": "error",
    }
    # a byte-identical re-upload is parsed once and named against the file it repeats
    assert inventory["战锤颜料货号及条码 （整盒及单瓶）.xlsx"]["reason"] == (
        "same bytes as WH Colour Codes and Barcodes__1.xlsx")
    assert inventory["Insert_Delete_25.09.2026.xlsx"]["sheets"] == {
        "Insertions": {"kind": "register-insert", "state": "visible"},
        "Deletions": {"kind": "register-delete", "state": "visible"},
        "Code Changes": {"kind": "code-changes", "state": "visible"}}
    assert inventory["ANZ Price Changes September 2026.xlsx"]["sheets"] == {
        "Export": {"kind": "price-changes-anz", "state": "visible"}}
    # an unrecognised sheet lists its header, strings only, so a person can see what it holds
    assert inventory["Trade Direct Range.xlsx"]["sheets"]["Extra"] == {
        "kind": "unrecognised", "state": "visible", "header": ["PRODUCT NAME", "Barcode"]}
    assert inventory["Stock Report.xlsx"]["sheets"] == {
        "Sheet1": {"kind": "unrecognised", "state": "visible", "header": ["ProductCode", "Description", "Qty"]}}
    assert inventory["Stock Report.xlsx"]["reason"] == "no sheet has a known layout"
    assert inventory["Range Update.xls"]["reason"].startswith("a legacy binary (OLE2) workbook")
    assert "sheets" not in inventory["Range Update.xls"]
    assert inventory["Broken.xlsx"]["reason"].startswith("unreadable workbook: ")
    assert inventory["China Order Form - 21.12.2026.xlsx"]["reason"].startswith("download failed: FetchError")
    assert inventory["WH Colour Codes and Barcodes__1.xlsx"]["title"] == (
        "Warhammer Colour Codes and Barcodes (pack and individual)")
    # a pack row whose unit nothing observes is a count in the notes, never a code
    assert inventory["中国价格调整 - 2026年9月__1.xlsx"]["notes"] == [
        "1 pack rows name a unit code no other row observes; a pack row alone mints no observation"]
    stats = result.stats
    assert (stats["spreadsheets_seen"], stats["spreadsheets_duplicate"], stats["spreadsheets_unrecognised"],
            stats["spreadsheets_deferred"], stats["spreadsheets_error"], stats["sheets_unrecognised"],
            stats["parse_errors"], stats["workbooks"]) == (20, 1, 6, 0, 2, 9, 2, 16)


def test_the_planograms_and_the_packaging_list_are_unrecognised_and_pass_the_tripwire(tmp_path):
    """Spec #252 addendum A: every listed spreadsheet is read and judged by its sheets. The
    planograms and the packaging list hold no layout this module reads -- shelf grids, packaging
    weights, and T150's hidden `Retail` sheet of undated codes -- so each is listed, sheet by sheet
    with its state and header, and none holds back the run."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import inventory_problems

    listing = [_asset(path, title) for path, (title, _payload) in _planogram_workbooks().items()]
    payloads = {f"{_SITE}/assets/{path}": payload for path, (_t, payload) in _planogram_workbooks().items()}
    result, _site_ = _live_run(tmp_path, site=_TradeSite(listing, payloads))
    entries = result.sidecars["inventory.yaml"].rows

    assert [(e["fileName"], e["status"]) for e in entries] == [
        ("Hobby Supplies Planogram - all Racks.xlsx", "unrecognised"),
        ("P20 Planogram.xlsx", "unrecognised"),
        ("Product packaging 10_26__1.xlsx", "unrecognised"),
        ("T150 Planogram.xlsx", "unrecognised"),
    ]
    t150 = next(e for e in entries if e["fileName"] == "T150 Planogram.xlsx")["sheets"]
    assert {title: (sheet["kind"], sheet["state"]) for title, sheet in t150.items()} == {
        "Tone 150 Paints": ("unrecognised", "visible"),
        "Retail": ("unrecognised", "hidden"),
        "Changes to Current Trade P210": ("unrecognised", "hidden"),
        "Current Trade P360": ("unrecognised", "hidden"),
    }
    assert t150["Retail"]["header"] == [
        "CURRENT PRODUCT CODE", "NEW ROW PRODUCT CODE", "NEW J/U/C PRODUCT CODE", "PRODUCT NAME", "Paint Type"]
    assert t150["Tone 150 Paints"]["header"][:2] == ["Carmine Blades 1", "Carmine Blades 2"]
    packaging = next(e for e in entries if e["fileName"] == "Product packaging 10_26__1.xlsx")["sheets"]["Sheet1"]
    assert packaging["header"] == ["ProductCode", "Description", "Paper, paperboard, and cardboard (kg)",
                                   "Plastic (kg)", "Metal (kg)", "Link to Product Safety Certification"]
    assert inventory_problems(entries) == []
    assert result.observations == []
    assert not (tmp_path / "snapshot" / "sheets.jsonl").read_text(encoding="utf-8")


def test_the_tripwire_refuses_unread_barcodes_and_an_unreadable_workbook_only(tmp_path):
    """Narrow on purpose (spec #252 section 1.2): an unrecognised sheet whose header names a
    barcode column, a workbook that downloaded but could not be parsed, a parsed file with no
    recognised sheet, and a malformed entry. A failed download is reported and retried by the next
    run; a planogram, a packaging list or a stock report is listed and passes."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import inventory_problems

    result, _site_ = _live_run(tmp_path)
    entries = result.sidecars["inventory.yaml"].rows
    problems = inventory_problems(entries)

    assert len(problems) == 2
    assert problems[0] == "Trade Direct Range.xlsx: sheet 'Extra' has barcode columns nothing reads (Barcode)"
    assert problems[1].startswith("Broken.xlsx: unreadable workbook: ")
    clean = [e for e in entries if e["fileName"] not in ("Trade Direct Range.xlsx", "Broken.xlsx")]
    assert inventory_problems(clean) == []

    sheet = {"kind": "unrecognised", "state": "visible"}
    for header in (["条形码"], ["Unit EAN"], ["GTIN-14"], ["Barcodes"], ["产品条码"]):
        assert inventory_problems([{"fileName": "a.xlsx", "fileUrl": "u", "date": "d", "status": "parsed",
                                    "sheets": {"S": {**sheet, "header": header}, "R": {"kind": "trade-range",
                                                                                       "state": "visible"}}}])
    assert inventory_problems([{"fileName": "a.xlsx", "fileUrl": "u", "date": "d", "status": "skipped"}]) == [
        "a.xlsx: status 'skipped' is not one of parsed, unrecognised, duplicate, deferred, error"]
    assert inventory_problems([{"fileName": "a.xlsx", "status": "parsed"}]) == [
        "a.xlsx: malformed entry, missing fileUrl, date", "a.xlsx: parsed, but no sheet has a known kind"]
    assert inventory_problems([{"fileName": "a.xlsx", "fileUrl": "u", "date": "d", "status": "parsed",
                                "sheets": {"S": {"kind": "trade-range", "state": "shown"}}}]) == [
        "a.xlsx: malformed sheet 'S': {'kind': 'trade-range', 'state': 'shown'}",
        "a.xlsx: parsed, but no sheet has a known kind"]


def test_an_unknown_sheet_beside_a_known_one_adds_nothing_but_its_inventory_line(tmp_path):
    """The Trade Direct Range fixture carries a second sheet with a header token (`PRODUCT NAME`)
    and a barcode column but no known layout: its row reaches no observation and no snapshot line."""
    result, _site_ = _live_run(tmp_path)

    assert not any(o.name == "TEST: UNREAD ITEM" for o in result.observations)
    assert not any(line["sheet"] == "Extra" for line in _snapshot_lines(tmp_path))
    assert any(o.name == "TEST: TRADE RANGE ITEM" for o in result.observations)
    assert _inventory(result)["Trade Direct Range.xlsx"]["sheets"]["Extra"]["kind"] == "unrecognised"


def test_the_price_lists_parse(tmp_path):
    """The four layouts of spec #252 addendum A: the ANZ and China price-change files, Tone Pro's
    UK/CH/EU lists keyed by the pack SKU, and Tone Pro's ANZ list with its
    `Prodduct Code(single)`."""
    result, _site_ = _live_run(tmp_path)
    by_key = {o.key: o for o in result.observations}

    # ANZ: retail AUD/NZD from the NEW columns (September 2026 has begun), the category from Race,
    # the barcode's dropped check digit rebuilt -- and agreeing with the register's own barcode
    mallus = by_key["mfr-gw-trade:99120202075"]
    assert mallus.ean == "5011921252848"
    assert mallus.hints["rrp"] == {"AUD": 122.22, "NZD": 144.44}
    assert (mallus.hints["tradeCategory"], mallus.hints["tradeSystem"], mallus.hints["tradeModule"]) == (
        "AOS - Order - Cities of Sigmar", "Age Of Sigmar", "E:B200a")
    assert "eanCheckDigit" not in mallus.hints  # its barcode is the register's
    assert (result.stats["ean_check_digit_rebuilt"], result.stats["ean_rebuilt_agrees"],
            result.stats["ean_rebuilt_differs"]) == (2, 1, 0)
    # a product only the price list names is observed, with its ISBN rebuilt and marked
    book = by_key[f"mfr-gw-trade:{_BOOK_CODE}"]
    assert (book.ean, book.name, book.archived) == ("9781836092940", "WARHAMMER: A FAKE NOVEL (HB)", False)
    assert book.hints["eanCheckDigit"] == "rebuilt"
    assert book.hints["releaseDate"] == "2026-08-01"
    assert book.hints["tradeCategory"] == "Black Library - Novels"
    assert "mfr-gw-trade:60100181002" not in by_key  # dated 2027-01-15: not yet published
    # Tone Pro: CNY from the China file, AUD/NZD from its ANZ list, CHF from its CH list, GBP and EUR
    # fields from the UK and EU lists; the pack rows add the pack anatomy and the release date
    paint = by_key["mfr-gw-trade:99189961266"]
    assert (paint.priceGbp, paint.priceEur) == (4.44, 5.55)
    assert paint.hints["rrp"] == {"AUD": 7.77, "CHF": 6.66, "CNY": 166.66, "NZD": 8.88}
    assert (paint.hints["packCode"], paint.hints["caseGtin"], paint.hints["packQuantity"]) == (
        "9918996126606", "99189961266060", 6)
    assert paint.hints["releaseDate"] == "2026-10-24"
    assert (result.stats["price_unit_rows"], result.stats["pack_rows"],
            result.stats["pack_rows_without_unit"]) == (4, 5, 1)
    # a pack row mints no observation of its own, and neither does an orphan pack
    assert not any(o.sku and len(o.sku) == 13 for o in result.observations)
    assert "mfr-gw-trade:99189969999" not in by_key


def test_a_price_list_only_fills_what_other_workbooks_left_empty(tmp_path):
    """Precedence: the Tone Pro codes workbook names the paint `TN: BLACKSTONE VOID 1 12ML ROW`;
    the ANZ list's `TONE PRO BLACKSTONE VOID 1` never replaces it, nor any barcode, SSC or date."""
    result, _site_ = _live_run(tmp_path)
    paint = {o.key: o for o in result.observations}["mfr-gw-trade:99189961266"]

    assert (paint.name, paint.ean, paint.hints["sscCode"]) == (
        "TN: BLACKSTONE VOID 1 12ML ROW", "5011921275878", "20-121")
    assert paint.hints["sheets"][0] == "Paint"


@pytest.mark.parametrize(
    "original_uploaded,reupload_uploaded,price",
    [
        ("2026-12-01 09:00:00", "2026-12-03 15:00:00", 5.55),   # the re-upload is the later list
        ("2026-12-03 15:00:00", "2026-12-01 09:00:00", 4.44),
    ],
)
def test_a_price_lists_upload_time_comes_from_the_listing_not_its_place_in_url_order(
    tmp_path, original_uploaded, reupload_uploaded, price
):
    """GW's URLs sort by month and then by name, so a re-upload named `… (1).xlsx` is read BEFORE
    the file it replaces (the China Order Form `26.10.2026 (1)`, uploaded three days after
    `26.10.2026`). The listing's upload time ranks the two lists, on the live run and on a replay
    of the snapshot that run wrote."""
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import gw_trade_sheets_strategy
    from warhub_acquisition.models.descriptor import SourceDescriptor

    codes = _xlsx({"Paint": [_TONE_PRO_HEADER, ("99189961266", "9918996126606", "20-121",
                                                "TN: BLACKSTONE VOID 1 12ML ROW", "501192127587-8",
                                                "9918996126606-0")]})
    files = [
        ("2026/09/Warhammer Tone Pro Codes and Barcodes (individual, RoW).xlsx", "2026-09-18 14:40:24", codes),
        ("2026/12/WARHAMMER TONE PRO PRICES UK.xlsx", original_uploaded, _tone_pro_prices("UK", "GBD", 4.44)),
        ("2026/12/WARHAMMER TONE PRO PRICES UK (1).xlsx", reupload_uploaded, _tone_pro_prices("UK", "GBD", 5.55)),
    ]
    listing = [{**_asset(path, path.rsplit("/", 1)[-1][: -len(".xlsx")]), "date": uploaded}
               for path, uploaded, _payload in files]
    site = _TradeSite(listing, {f"{_SITE}/assets/{path}": payload for path, _uploaded, payload in files})

    live, _site_ = _live_run(tmp_path, site=site)
    descriptor = SourceDescriptor(id="mfr-gw-trade", kind="manufacturer", strategy="gw-trade-sheets",
                                  scope={"manufacturer": "Games Workshop"})
    replay = gw_trade_sheets_strategy(
        descriptor, None, {}, _gw_context(snapshot_dir=tmp_path / "snapshot", from_snapshot=True))

    assert [url.rsplit("/", 1)[-1] for url in site.downloads][1:] == [
        "WARHAMMER TONE PRO PRICES UK (1).xlsx", "WARHAMMER TONE PRO PRICES UK.xlsx"]
    for result in (live, replay):
        assert {o.key: o for o in result.observations}["mfr-gw-trade:99189961266"].priceGbp == price


def test_no_dealer_price_is_published(tmp_path):
    """The catalog publishes retail prices only: no observation field, no hint and no snapshot
    column carries a value from a dealer or trade column, and no such column reaches the snapshot."""
    result, _site_ = _live_run(tmp_path)

    def numbers(value):
        if isinstance(value, dict):
            for item in value.values():
                yield from numbers(item)
        elif isinstance(value, list):
            for item in value:
                yield from numbers(item)
        elif isinstance(value, (int, float)) and not isinstance(value, bool):
            yield float(value)

    published = [n for o in result.observations for n in numbers(o.model_dump(mode="json"))]
    assert published and not set(published) & _DEALER_PRICES
    lines = _snapshot_lines(tmp_path)
    assert not {n for line in lines for n in numbers(line["row"])} & _DEALER_PRICES
    assert not [column for line in lines for column in line["row"] if any(d in column for d in _DEALER_COLUMNS)]
    assert {line["kind"] for line in lines} >= {
        "price-changes-anz", "price-changes-china", "price-list-tone-pro", "price-list-tone-pro-anz"}


def test_tone_pro_rows_become_observations(tmp_path):
    """The Tone Pro workbook (uploaded 2026-09-18) holds none of the older header tokens, so the
    old file-name allow-list did not select it: 152 Paint and 21 Hobby rows (probe 2026-12-20). Its
    Pack SKU / Pack Barcode columns are the six-pack: never a product code or a retail barcode, kept
    as the unit's `packCode` / `caseGtin` (the barcode hyphenated before its check digit, as GW
    writes it)."""
    result, _site_ = _live_run(tmp_path)
    by_key = {o.key: o for o in result.observations}

    paint = by_key["mfr-gw-trade:99189961266"]
    assert (paint.sku, paint.ean, paint.name) == ("99189961266", "5011921275878", "TN: BLACKSTONE VOID 1 12ML ROW")
    assert {k: paint.hints[k] for k in ("sscCode", "volumeMl", "packCode", "caseGtin")} == {
        "sscCode": "20-121", "volumeMl": 12, "packCode": "9918996126606", "caseGtin": "99189961266060"}
    hobby = by_key["mfr-gw-trade:99199999108"]
    assert (hobby.ean, hobby.name) == ("5011921259441", "WARHAMMER PRO: TONE DRYBRUSH (X-SMALL)")
    assert hobby.hints == {"sscCode": "63-32", "sheets": ["Hobby"], "packCode": "9919999910803",
                           "caseGtin": "99199999108034"}
    assert not any(o.sku in ("9918996126606", "9919999910803") for o in result.observations)


def test_float_register_rows_and_the_module_column_reach_the_observations(tmp_path):
    result, _site_ = _live_run(tmp_path)
    by_key = {o.key: o for o in result.observations}

    mallus = by_key["mfr-gw-trade:99120202075"]
    assert mallus.ean == "5011921252848"  # a float cell, refused before 2026-12
    assert {k: mallus.hints[k] for k in ("sscCode", "tradeModule")} == {"sscCode": "86-50", "tradeModule": "E:B200a"}
    assert mallus.hints["sheets"] == ["Insertions", "Export"]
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
    assert all(e["workbook"] == "Insert_Delete_25.09.2026.xlsx" for e in sidecar.rows)
    assert result.stats["register_identity_dropped"] == 1
    assert (result.stats["register_events_insert"], result.stats["register_events_delete"],
            result.stats["register_events_recode"]) == (2, 1, 2)


def test_archived_follows_the_register_and_the_listings(tmp_path):
    """The register's events decide `archived` as well as filling the sidecar. The register
    deletes BAAL RED's six-pack, so the unit the April 2025 list names is withdrawn -- a pack line
    counts for its unit, and a unit-barcode list is no listing -- and keeps the list's barcode.
    The retired codes behind DRYADS and TROLLSLAYER ORANGE are minted archived, as ever; every
    other code stays current."""
    result, _site_ = _live_run(tmp_path)
    archived = {o.sku: o for o in result.observations if o.archived}

    assert set(archived) == {"99189960058", "99120204012", "99189951208"}
    baal = archived["99189960058"]
    assert (baal.ean, baal.hints["packCode"], baal.hints["caseGtin"]) == (
        _BAAL_RED_EAN, "9918996005806", "99189960058062")
    assert baal.hints["tradeCategory"] == "Paint - WH Colour - Base"
    assert archived["99120204012"].hints["lineageDerived"] and archived["99189951208"].hints["lineageDerived"]
    assert result.stats["discontinued"] == 1  # decided before the retired codes are minted
    assert result.stats["withdrawn_relisted"] == 0


def test_the_live_snapshot_carries_each_sheet_kind(tmp_path):
    _live_run(tmp_path)
    lines = _snapshot_lines(tmp_path)

    assert {line["kind"] for line in lines} == {
        "unit-barcodes", "rebrand-map", "tone-pro", "register-insert", "register-delete", "code-changes",
        "trade-range", "price-changes-anz", "price-changes-china", "price-list-tone-pro", "price-list-tone-pro-anz"}
    assert not any("Trade Price" in line["row"] for line in lines)
    # identifier cells are digit strings, never floats (the register writes them in scientific notation)
    register = [line["row"] for line in lines if line["kind"] == "register-insert"]
    assert register[0]["Product Code"] == "99120202075" and register[0]["Barcode"] == "5011921252848"


def test_a_budgeted_run_defers_the_spreadsheets_it_did_not_reach(tmp_path):
    result, site = _live_run(tmp_path, budget=2)

    assert len(site.downloads) == 2
    inventory = _inventory(result)
    deferred = {name for name, e in inventory.items() if e["status"] == "deferred"}
    assert len(deferred) == len(inventory) - 2
    assert {e["reason"] for name, e in inventory.items() if name in deferred} == {"beyond --budget 2"}
    assert result.stats["spreadsheets_deferred"] == len(deferred)


def test_title_and_file_patterns_are_retired():
    from warhub_acquisition.acquire.strategies.gw_trade_sheets import gw_trade_sheets_strategy
    from warhub_acquisition.models.descriptor import SourceDescriptor

    for scope, message in (
        ({"filePatterns": ["InsertDelete"]}, "filePatterns is retired"),
        ({"excludeTitlePatterns": ["(?i)price"]}, "excludeTitlePatterns is retired"),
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
        {"event": "insert", "date": "2026-09-18", "workbook": _REG, "description": "CITIES OF SIGMAR: MALLUS",
         "module": "E:B200a", "unitCode": "99120202075", "ean": "5011921252848", "ssc": "86-50"},
        {"event": "delete", "date": "2026-09-04", "workbook": _REG, "description": "C:BAAL RED 18ML ROW X6",
         "module": "BS:A", "unitCode": "99189960058", "packCode": "9918996005806", "packSuffix": "06",
         "caseGtin": "99189960058062", "ssc": "29-08"},
    ]
    assert stats["register_rows"] == stats["register_events"] == 2
    assert (stats["register_events_insert"], stats["register_events_delete"]) == (1, 1)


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
        "event": "recode", "date": "2026-03-09", "workbook": _REG,
        "description": "L: TROLLSLAYER ORANGE 12ML ROW X6", "module": "E:P210",
        "unitCode": "99189951301", "packCode": "9918995130106", "packSuffix": "06", "caseGtin": "99189951301061",
        "oldUnitCode": "99189951208", "oldPackCode": "9918995120806", "oldCaseGtin": "99189951208063",
        "ssc": "22-03", "oldSsc": "22-03"}]


def _fulgurite_halves(new_workbook=_REG, old_workbook=_REG):
    return [
        (new_workbook, "Code Changes", "code-changes", {
            "New Product Code": 9918995137006, "Description": "L: FULGURITE COPPER 12ML ROW X6",
            "New SS Code": "22-74", "New Barcode": 99189951370067, "Module": "E:P210", "Date": "2026-07-03"}),
        (old_workbook, "Code Changes", "code-changes", {
            "Old Product Code": 9918995127706, "Description": "LAYER: FULGURITE COPPER (12ML) (6-PACK)",
            "Old SS Code": "22-74", "Old Barcode": 99189951277069, "Module": "E:P210", "Date": "2026-07-03"}),
    ]


def test_half_rows_pair_on_their_date_and_ss_code():
    """GW split Fulgurite Copper 277 -> 370 (2026-07-03) across two lines of the 25.09.2026
    register: one with a blank old code, one with a blank new code. Each half carries its own
    side's SS Code, which is what pairs them."""
    events, stats = _events(_fulgurite_halves())

    assert events == [{
        "event": "recode", "date": "2026-07-03", "workbook": _REG,
        "description": "L: FULGURITE COPPER 12ML ROW X6", "module": "E:P210",
        "unitCode": "99189951370", "packCode": "9918995137006", "packSuffix": "06", "caseGtin": "99189951370067",
        "ssc": "22-74", "oldUnitCode": "99189951277", "oldPackCode": "9918995127706",
        "oldCaseGtin": "99189951277069", "oldSsc": "22-74"}]
    assert stats["register_half_rows_paired"] == 2


def test_a_pair_split_across_two_registers_names_the_earlier_upload():
    """The 18.05 register carries only the new half; 25.09 carries the old half. The pair is
    one fact, first stated by the earlier upload."""
    rows = _fulgurite_halves(new_workbook=_REG, old_workbook="InsertDelete18.05.2026.xlsx")
    events, _stats = _events([rows[1], rows[0]])  # captured in upload order: 18.05 first

    assert [(e["event"], e["workbook"]) for e in events] == [("recode", "InsertDelete18.05.2026.xlsx")]


def test_two_pairs_on_one_date_pair_by_their_ss_codes_and_a_stray_half_stays_alone():
    """Pairing is per `(date, SS Code)`: two re-codes split on the same day pair by their SS
    Codes, and a half whose SS Code no other half shares is kept as what it says."""
    events, stats = _events([
        *_fulgurite_halves(),
        (_REG, "Code Changes", "code-changes", {
            "New Product Code": "9918995137106", "New SS Code": "22-75", "Date": "2026-07-03",
            "Description": "L: FAKE BRONZE 12ML ROW X6"}),
        (_REG, "Code Changes", "code-changes", {
            "Old Product Code": "9918995127806", "Old SS Code": "22-75", "Date": "2026-07-03",
            "Description": "LAYER: FAKE BRONZE (12ML) (6-PACK)"}),
        (_REG, "Code Changes", "code-changes", {
            "Old Product Code": "9918995127906", "Old SS Code": "22-76", "Date": "2026-07-03",
            "Description": "LAYER: FAKE SILVER (12ML) (6-PACK)"}),
    ])

    assert [(e["event"], e["unitCode"], e.get("oldUnitCode"), e["ssc"]) for e in events] == [
        ("recode-from", "99189951279", None, "22-76"),
        ("recode", "99189951370", "99189951277", "22-74"),
        ("recode", "99189951371", "99189951278", "22-75"),
    ]
    assert (stats["register_half_rows_paired"], stats["register_half_rows_unpaired"]) == (4, 1)
    assert (stats["register_events_recode"], stats["register_events_recode_from"]) == (2, 1)


def test_half_rows_that_do_not_pair_one_to_one_are_kept_as_what_they_say_not_guessed():
    """A half that cannot be paired one to one is still a fact about its own side: a new half is a
    `recode-to` (that code starts), an old half a `recode-from` (that code stops). Which of two
    candidates was the real partner is never guessed."""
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

    assert events == [
        {"event": "recode-to", "date": "2026-07-03", "workbook": _REG,
         "description": "WARHAMMER 40000: EINSTEIGERSET (DEU)", "unitCode": "04010199079", "ssc": "40-04"},
        {"event": "recode-from", "date": "2026-07-03", "workbook": _REG,
         "description": "WARHAMMER 40000: INTRODUCTORY SET (ENG)", "unitCode": "60010199059", "ssc": "40-04"},
        {"event": "recode-to", "date": "2026-07-03", "workbook": _REG,
         "description": "WARHAMMER 40000: INTRODUCTORY SET (ENG)", "unitCode": "60010199079", "ssc": "40-04"},
        {"event": "recode-to", "date": "2026-03-09", "workbook": "InsertDelete18.05.2026.xlsx",
         "description": "B: WARPLOCK BRONZE 12ML ROW X6", "unitCode": "99189950294", "packCode": "9918995029406",
         "packSuffix": "06", "ssc": "21-31"},
    ]
    assert stats["register_half_rows_unpaired"] == 4
    assert (stats["register_events_recode_to"], stats["register_events_recode_from"]) == (3, 1)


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
        # the same restatement split into two halves is no event either
        (_REG, "Code Changes", "code-changes", {"New Product Code": "99070103007", "New SS Code": "50-50",
                                                 "Date": "2026-08-14"}),
        (_REG, "Code Changes", "code-changes", {"Old Product Code": "99070103007", "Old SS Code": "50-50",
                                                 "Date": "2026-08-14"}),
    ])

    assert events == []
    assert stats["register_identity_dropped"] == 3


def test_register_rows_dated_after_the_run_or_undated_are_dropped():
    events, stats = _events([
        (_REG, "Insertions", "register-insert", {"Product Code": "99120202075", "Date": "2026-12-21"}),
        (_REG, "Insertions", "register-insert", {"Product Code": "99120202075"}),
        (_REG, "Insertions", "register-insert", {"Product Code": "99120202075", "Date": "2026-12-20"}),
    ], run_date="2026-12-20")

    assert [e["date"] for e in events] == ["2026-12-20"]
    assert (stats["register_future_dropped"], stats["register_undated"]) == (1, 1)


def test_one_fact_restated_by_every_register_generation_is_one_event_naming_the_first_register():
    """Each register restates the whole history. 18.05 calls the module column `Trade range` and
    writes dates as text; 25.09 calls it `Module` and writes numbers as floats. The first-captured
    (oldest upload) values win, `workbook` included: it names the first register that stated the
    fact (spec #252 section 1.1)."""
    events, _stats = _events([
        ("InsertDelete18.05.2026.xlsx", "Deletions", "register-delete", {
            "Product Code": "9918995301706", "Description": "SHADE: NULN OIL (24ML) (6-PACK)", "SS Code": "24-14",
            "Barcode": "99189953017069", "Trade range": "BS:F", "Date": "13/06/2022"}),
        (_REG, "Deletions", "register-delete", {
            "Product Code": 9918995301706.0, "Description": "S: NULN OIL 24ML ROW X6", "SS Code": "24-14",
            "Barcode": 99189953017069.0, "Module": "BS:F", "Date": "2022-06-13"}),
    ])

    assert len(events) == 1
    assert events[0]["workbook"] == "InsertDelete18.05.2026.xlsx"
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
