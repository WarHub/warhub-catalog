"""GW trade-site spreadsheet strategy: manufacturer-authoritative EANs from trade.games-workshop.com.

Registered as `STRATEGIES["gw-trade-sheets"]`. Enumerates the PUBLIC media library on Games
Workshop's retailer-network site, downloads every spreadsheet it lists, routes each sheet by its
header to a known kind, and emits one Observation per product row. See
`docs/research/2026-07-22-gw-trade-barcode-retrieval.md` for the live probe this is built from
(endpoint mechanics, full file inventory, measured yield, and the terms assessment).

**Why this source exists at all.** Every prior probe concluded GW publishes no EANs on its own web
properties (`docs/research/2026-07-12-source-probe-manufacturers.md`) and that its trade order
forms were auth-walled (`2026-07-16-trade-order-sheets.md`). Both are wrong: the trade site serves
spreadsheets carrying retail EAN-13s from `/assets/YYYY/MM/<name>`, listed by an unauthenticated
REST route. `robots.txt` is fully open (`User-agent: *` / empty `Disallow:`).

## Enumeration

`GET {baseUrl}/wp-json/gw/v2/media?fe=1&type=118&order=desc&per_page=100&page=N&lang=en&country=C`
with an `X-WP-Nonce` header. Three non-obvious mechanics, each of which independently makes the
endpoint look empty or gated if you get it wrong:

1. **`country` must be the NUMERIC id** (220 = United Kingdom). Passing the country *name* returns
   `total_items: 0` with HTTP 200 -- indistinguishable from "no such data" and the single reason
   the previous probe reported a login wall.
2. **The nonce is public**, printed into `/resources/` HTML as `var gwAssetData = {"nonce":"..."}`.
   It is NOT a credential (requests succeed with no cookie and no session) but it IS required, and
   it rotates -- hence `_scrape_nonce`, which re-reads it at the start of every run rather than
   pinning a value in the descriptor.
3. **`type=118`** ("Printable Materials") is the documents bucket: ~468 items per country versus
   5,270 unfiltered, and every barcode-bearing spreadsheet found carries it. Enumerating unfiltered
   costs 10x the requests for the same yield.

Asset visibility is country-scoped and the slices genuinely differ (totals range 5,109-5,927), so
`scope.countries` fans out. Several barcode files exist ONLY in non-UK slices.

## Rate limiting -- the failure mode that silently truncates

The host 429s under load, and (verified 2026-07-22) **the media API degrades to a HTTP 200 with an
empty `assets` array rather than returning 429**. A paginator that reads `len(assets)` therefore
concludes "end of results" and reports success having collected a fraction of the data. During the
investigation this was initially misdiagnosed as a hard 1,800-item pagination cap; it is not, and
pages 19-53 return data normally at >=8s spacing.

`_fetch_page` therefore treats "empty assets before `total_items` is satisfied" as a RETRYABLE
THROTTLE, not as end-of-results, and gives up loudly (FetchError) rather than quietly. This is the
single most important behaviour in this module -- without it the source under-reports and its
contract still passes.

## Selection: by sheet signature, never by file name

Workbooks used to be chosen by file-name patterns, and GW's names drift: the register became
`Insert_Delete_25.09.2026.xlsx`, the Tone Pro barcodes arrived under a title no pattern named, and
the China slice re-uploads English files under Chinese titles. Each was skipped without a sound,
because the contract counts observations and the older files kept the count above its floor.

So every spreadsheet in the listing is downloaded and judged by what is inside it: no list of
titles or file names decides what is fetched (`_select_workbooks`). Byte-identical payloads are
parsed once (sha256), and each sheet is routed by its header to a known kind (`_SHEET_KINDS`). A
sheet of no known kind yields nothing -- no observation, no snapshot row -- and the run's
`inventory.yaml` sidecar names it with its state and header, so a person can see what the file
holds and decide whether it deserves a parser. tests/test_repo_data.py fails only on what needs
that person (`inventory_problems`): an unread sheet with a barcode column, a workbook that could
not be parsed, or a malformed entry.

## What is published from GW's files

Everything the catalog can use is read; three things are not published. Wholesale (dealer)
prices are GW's commercial terms with its retailers, so no field takes a value from a trade or
dealer column (`Trade Price`, `Cost`, `CNB`, `…D(GST EXCLUSIVE)`, `… Wholesale …`, `Price Pack
Without Discount …`), and the snapshot extract keeps only the columns this module reads, so they
stay out of git too. Rows dated after the run describe products or prices GW has not released,
so they are dropped whole: a row whose release date is after the run (`_release_date_is_future`),
every row of a listing or price list dated after it (`_dated_after_run`), such as the China Order
Form of a week that has not begun, and a register row dated after it
(`_register_row_dated_after_run`). A price-change file read before the month its new prices apply
from keeps only its current prices, in evidence and in the snapshot. And an undated code no other
GW source attests is not published: T150 Planogram's hidden `Retail` sheet and `Product packaging` list
undated codes that no barcode, register row or storefront attests (probe 2026-12-20); those
sheets have no kind, so nothing from them is published until a dated GW row or the storefront
attests a code. The policy is the 2026-07-22 decision (docs/research/2026-07-22-gw-trade-barcode-
retrieval.md SS6, docs/OBJECTIVES.md SS6), and it governs what is published, not what is read.

## The register sidecar

Every dated row of every InsertDelete register -- insertions, deletions and code changes, for
every product, INCLUDING the pack-code / case-GTIN rows that `_clean_ean` keeps out of
observations -- is also folded into `register.jsonl`, an append-only union beside the evidence
(`_register_events`). It is the only place GW's lifecycle DATES survive, and the same events
decide which observations are withdrawn (`_withdrawals`), so the sidecar and `archived` never
disagree. Resolve never reads the sidecar itself.

## Rows -> Observations

`key = f"{descriptor.id}:{product_code}"`, `sku` = GW's 11-digit product code (the join key the
catalog already stores as `productCode`), `ean` = the row's barcode, `name` = the trade
description. `manufacturer` is PINNED to `scope.manufacturer` ("Games Workshop") -- trade sheets
carry no vendor column, same situation as `mfr-gw-algolia`/`arc-gw-webstore`, resolved through
`Taxonomy.manufacturer_for_vendor`.

**The register decides `archived`.** That is the existing, code-free lever for discontinued
products: `resolve/attributes.py` derives `status="discontinued"` for an entity with no
non-archived member. A code is withdrawn when its latest dated withdrawal in the register (a
Deletions row, or the old side of a code change) is later than its latest dated start (an
Insertions row, or the new side of a code change) -- the rule the paint roster applies too. Only a
sheet that lists what GW sells (`_LISTING_KINDS`: the Trade Direct Range, the China Order Form,
the rebrand map's new SKUs) keeps a withdrawn code current, and only when it is dated after the
withdrawal (`_is_archived`); the rebrand map names no date, so it keeps none. A unit-barcode
reference list, a price list and the register's own Insertions attest a code and its barcode,
never current sale.

Four data hazards, each measured and gated (research doc SS4.2; the fourth, probe 2026-12-20):

- **`_GS1_PREFIXES` allowlist is mandatory, not defensive.** ~85 rows carry 12-digit GW-INTERNAL
  codes (11-digit product code + check digit, e.g. `608899990183` for code `60889999018`).
  `ean.normalize_ean` zero-pads 12-digit input into EAN-13 as UPC-A, so these pass
  `canonical_ean` cleanly and would be stored as retail barcodes. Only `5011921` (GW's GS1 prefix)
  and `977`/`978`/`979` (Bookland, for Black Library ISBN-13s) are accepted.
- **14-digit `Barcode (6-Pack)` values are GTIN-14 case codes**, not retail barcodes: they never
  fill `ean` (`Barcode (Single)` is the unit EAN). A case GTIN that is its pack code plus a valid
  GS1 check digit is kept as the unit's `caseGtin` hint, beside the pack code (`_pack_hints`).
- **Future-dated rows are dropped** (`_release_date_is_future`). GW's Trade Terms define
  Confidential Information to expressly include "product release dates" and unreleased product
  info; a row dated after the run is not published, and the next run takes it once the product
  ships. A listing or price list dated after the run is dropped whole the same way
  (`_dated_after_run`): an order form uploaded ahead of its week is that week's offer, and the
  first run in its week takes it. So is a register row dated after the run
  (`_register_row_dated_after_run`), and a price-change file read before its month keeps only its
  current prices. This is a deliberate policy gate, not a data-quality one -- see the research doc SS6.
- **Number cells can arrive as floats.** The 25.09.2026 register stores most codes and barcodes
  in scientific notation (`5.011921270095E12`). openpyxl returns a float, `str()` of which is
  `5011921270095.0`: a barcode read as 14 digits and a code gained `.0`, so the rows were lost.
  `_cell_text` reads an integral float as the integer it is, and the snapshot extract stores
  identifier cells as digit strings.

## Prices

Retail prices only. Measured against 822 overlapping catalog products, the regional `UKR` column
has median(sheet/catalog priceGbp) = 1.000, i.e. it IS the retail price; `Trade Price`/`Cost` are
dealer prices, and no field takes a value from them. UK RRP fills `priceGbp`, EU RRP
`priceEur`, and AUD / NZD / CHF / CNY retail prices go to the `rrp` hint (`_row_prices`).

The price lists (`_PRICE_KINDS`, four layouts, measured 2026-12-20) rank below every other
workbook: their rows are applied last and only fill what is absent, so a price list never
replaces a name, barcode, SSC or date another workbook gives. A price-change file holds old and
new prices; the new ones apply from the month its file name names (`September 2026`,
`2026年9月`), and when no month can be read only the old ones are used. A price is a dated fact,
so prices are decided once every row is read (`_decide_prices`): per currency, the newest
workbook in force wins -- GW restates every yuan RRP on each weekly China Order Form -- a
workbook dated after the run gives none, and a price list fills only a currency no other
workbook prices. Among the price lists the newest in force wins as well, whatever order they are
read in: a list is dated by the month its new prices apply from, else by a date its sheet or file
name names, else by the day GW uploaded it (`_price_rank`), so a later price-change file or a
re-issued list replaces the one before it. A 13-digit pack code (`…06`, `…03`) on a price list or
a listing adds `packCode` / `caseGtin` / `packQuantity` hints to its unit's observation and mints
none (`_PACK_ROW_KINDS`). GW's ANZ export drops the EAN check digit (`501192125284` for
`5011921252848`): a 12-digit barcode with an accepted GS1 prefix gets its check digit back
(`_row_barcode`), and an observation whose barcode is a rebuilt one carries the hint
`eanCheckDigit: rebuilt`.

`full_sweep` is always False: this is a budgeted slice of workbooks, not a population census of
GW's range, and must never drive miss-streak/liveness decisions for products it does not list.
"""
from __future__ import annotations

import datetime as _dt
import hashlib
import io
import json
import re
import zipfile
from pathlib import Path
from typing import Iterator

from warhub_acquisition.acquire.client import FetchError, PoliteClient
from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, Sidecar, StrategyResult
from warhub_acquisition.ean import canonical_ean
from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

# GW's own GS1 company prefix, plus the Bookland prefixes that carry Black Library ISBN-13s.
# Anything else in a Barcode column is not a retail barcode -- see the module docstring.
_GS1_PREFIXES: tuple[str, ...] = ("5011921", "977", "978", "979")

# GW product codes are exactly this many digits; see _code for why the width is load-bearing.
_CODE_DIGITS = 11

_NONCE_RE = re.compile(r"gwAssetData\s*=\s*\{\s*\"nonce\"\s*:\s*\"([0-9a-f]+)\"")

# The media API's documents bucket ("Printable Materials").
_DOC_TYPE = 118

# What counts as a spreadsheet in the listing. A format check, not a choice of files: every one is
# downloaded, and what it holds is decided from its bytes (`_unreadable_format`, `_sheet_kind`).
_SPREADSHEET_SUFFIXES = (".xlsx", ".xlsm", ".xls", ".xlsb", ".ods", ".csv")

# What became of each listed spreadsheet (spec #252 section 1.2). `unrecognised`: no sheet has a
# known layout, including a format openpyxl cannot open; `deferred`: beyond `--budget` this run.
INVENTORY_STATUSES: tuple[str, ...] = ("parsed", "unrecognised", "duplicate", "deferred", "error")
SHEET_STATES: tuple[str, ...] = ("visible", "hidden", "veryHidden")
UNRECOGNISED = "unrecognised"

# An `error` reason starts with one of these. A failed download is retried by the next run and
# only reported; a workbook that downloaded but could not be parsed needs a person.
_DOWNLOAD_FAILED = "download failed"
_PARSE_FAILED = "unreadable workbook"

_INVENTORY_HEADER = (
    "Written by `warhub-data acquire` (gw_trade_sheets.py) on every live run: every spreadsheet in\n"
    "GW's trade media listing, what the run did with it, and each sheet's kind and state (an\n"
    "unrecognised sheet also lists its header). Generated, never hand-edited. tests/test_repo_data.py\n"
    "fails on an unrecognised sheet with a barcode column, a workbook that could not be parsed, a\n"
    "parsed workbook with no recognised sheet, and a malformed entry."
)


def _scrape_nonce(client: PoliteClient, base_url: str, resources_path: str) -> str:
    """Read the public REST nonce out of the /resources/ HTML.

    Not a credential: the endpoint serves the same data to an anonymous client with no cookie. It
    does rotate, so it is re-read every run rather than pinned in the descriptor.
    """
    html = client.get_text(f"{base_url.rstrip('/')}{resources_path}")
    match = _NONCE_RE.search(html)
    if match is None:
        raise FetchError(
            f"{base_url}{resources_path}: no gwAssetData nonce in page HTML -- the resources page "
            "changed shape, or the response was an edge block rather than the real page",
            status=None,
        )
    return match.group(1)


def _fetch_page(
    client: PoliteClient,
    base_url: str,
    nonce: str,
    country: int,
    page: int,
    *,
    expect_more: bool,
) -> dict:
    """One media-API page, distinguishing a real empty page from a silent throttle.

    `expect_more` is True while the caller still has items outstanding per `total_items`. In that
    state an empty `assets` array CANNOT be end-of-results, so it is treated as a throttle and
    raised as a rate-limited FetchError (the runner's degraded-run path) rather than being accepted
    as "no more data". See the module docstring -- this is the difference between a short run that
    reports failure and a short run that reports success.
    """
    payload, _headers = client.get_json_response(
        f"{base_url.rstrip('/')}/wp-json/gw/v2/media",
        params={
            "fe": 1,
            "type": _DOC_TYPE,
            "order": "desc",
            "per_page": 100,
            "page": page,
            "lang": "en",
            "country": country,
        },
        headers={"X-WP-Nonce": nonce},
    )
    if not isinstance(payload, dict):
        raise FetchError(f"media page {page} (country {country}): non-object payload", status=None)
    assets = payload.get("assets")
    if not isinstance(assets, list):
        raise FetchError(f"media page {page} (country {country}): no assets array", status=None)
    if not assets and expect_more:
        raise FetchError(
            f"media page {page} (country {country}): empty assets array while items remain "
            "outstanding -- GW's edge degrades to an empty 200 under load instead of 429; "
            "treating as a throttle rather than end-of-results",
            status=200,
            rate_limited=True,
        )
    return payload


def _enumerate_assets(
    client: PoliteClient, base_url: str, nonce: str, countries: list[int]
) -> dict[str, dict]:
    """Union of type-118 documents across every configured country slice, keyed by file_url."""
    found: dict[str, dict] = {}
    for country in countries:
        page = 1
        seen = 0
        total: int | None = None
        while True:
            payload = _fetch_page(
                client,
                base_url,
                nonce,
                country,
                page,
                expect_more=total is not None and seen < total,
            )
            if total is None:
                raw_total = payload.get("total_items")
                total = int(raw_total) if isinstance(raw_total, int) else 0
            assets = payload.get("assets") or []
            if not assets:
                break
            for asset in assets:
                url = asset.get("file_url")
                if isinstance(url, str) and url:
                    found.setdefault(url, asset)
            seen += len(assets)
            if seen >= total:
                break
            page += 1
    return found


def _asset_name(url: str, asset: dict) -> str:
    return str(asset.get("file_name") or url.rsplit("/", 1)[-1])


def _inventory_entry(url: str, asset: dict) -> dict:
    """The listing's facts about one spreadsheet; the run adds `status` (+ `reason`, `sheets`)."""
    name = _asset_name(url, asset)
    entry: dict[str, object] = {"fileName": name}
    title = str(asset.get("title") or "").strip()
    if title and title != name.rsplit(".", 1)[0]:
        entry["title"] = title
    entry["fileUrl"] = url
    uploaded = str(asset.get("date") or "")[:10]
    if uploaded:
        entry["date"] = uploaded
    return entry


def _select_workbooks(assets: dict[str, dict]) -> tuple[list[tuple[str, dict]], dict[str, dict]]:
    """`(spreadsheets to download, inventory entry per spreadsheet)`, both in `file_url` order.

    Every spreadsheet in the listing is selected: no title or file name decides what is fetched.
    What a workbook holds -- a register, a barcode list, a price list, a planogram -- is decided by
    its sheet headers after download (`_sheet_kind`), and what is published from it by the policy
    in the module docstring. Anything that is not a spreadsheet (PDFs, images, ZIPs of artwork) is
    not listed.

    URL order is load-bearing: it is `/assets/YYYY/MM/` upload order, and `_merge` is first-wins,
    so it fixes which workbook's scalars a product keeps.
    """
    selected: list[tuple[str, dict]] = []
    inventory: dict[str, dict] = {}
    for url, asset in sorted(assets.items()):
        if not _asset_name(url, asset).lower().endswith(_SPREADSHEET_SUFFIXES):
            continue
        inventory[url] = _inventory_entry(url, asset)
        selected.append((url, asset))
    return selected, inventory


# A row is the header iff it contains one of these cell values (read through `_canonical_column`).
# Detecting the header by a known token rather than "first non-trivial row" is what lets the same
# parser handle the different banner layouts on the site: the ANZ price lists bury the header under
# a paragraph of RRP small print, and the China Order Form buries it under two rows of "Releases
# For Next Week" / order-total labels that would themselves pass a naive >=3-non-empty-cells test.
_HEADER_TOKENS: frozenset[str] = frozenset(
    {
        "Product Code",
        "New Product Code",
        "Barcode",
        "Barcode (Single)",
        "New Individual barcode",
        "New Barcode",
        "PRODUCT NAME",
        "Unit Code",
        "Individual Code",
        # The Tone Pro workbook (2026-09): `SKU | Pack SKU | SSC | Product Description |
        # Individual Barcode | Pack Barcode`, which holds none of the tokens above.
        "SKU",
        "Individual Barcode",
        # The Tone Pro ANZ price list (2026-10), whose first column GW spells `Prodduct Code(single)`.
        "Product Code (single)",
    }
)


# What each sheet IS, decided by its header -- the set of column names it must contain -- and,
# for the register, by its title too: Insertions and Deletions share one header (checked on every
# generation from 30.03 to 25.09.2026), so only the title tells an entry from a withdrawal. The
# first matching kind wins; no real header matches two (tests/test_gw_trade_sheets.py pins each
# one). A sheet matching none yields no rows -- no observation, no snapshot row -- and the inventory
# names it with its header, so a new shape is seen, not guessed at. A register-shaped sheet under
# any other title is deliberately unrecognised: reading it as a listing would revive every product
# it withdrew.
#
# Sheets that have no kind on purpose, measured 2026-12-20: the P20, Hobby Supplies and T150
# planograms (shelf grids of colour names) and `Product packaging 10_26` (packaging weights). T150's
# hidden `Retail` sheet and the packaging list carry undated codes that no other GW source attests
# yet. A parser for them would publish such a code only once a dated GW row or the storefront
# attests it -- that is the publication policy, not a reason to leave the files unread, and the
# inventory lists every one of their sheets.
_SHEET_KINDS: tuple[tuple[str, frozenset[str], str | None], ...] = (
    ("register-insert", frozenset({"Product Code", "SS Code", "Barcode", "Date"}), "insertions"),
    ("register-delete", frozenset({"Product Code", "SS Code", "Barcode", "Date"}), "deletions"),
    ("code-changes", frozenset({"New Product Code", "Old Product Code", "New Barcode", "Date"}), None),
    ("unit-barcodes", frozenset({"Unit Code", "Barcode (Single)"}), None),
    ("rebrand-map", frozenset({"New SKU", "Original SKU", "New Individual barcode"}), None),
    ("rebrand-hobby", frozenset({"Individual Code", "Barcode"}), None),
    ("trade-range", frozenset({"Product Code", "Barcode", "Release Date"}), None),
    ("china-order-form", frozenset({"Product Code", "Short Code", "Category (ENG)", "Barcode"}), None),
    ("tone-pro", frozenset({"SKU", "Individual Barcode", "Product Description", "SSC"}), None),
    # The price-list family (spec #252 addendum A), measured 2026-12-20:
    # `ANZ Price Changes September 2026` (sheet `Export`, 1,800 rows under three note rows);
    # `中国价格调整 - 2026年9月` (1,428 unit rows with an EAN-13 and 337 pack rows with a GTIN-14);
    # `WARHAMMER TONE PRO PRICES UK / CH / EU` (152 rows each, keyed by the 13-digit pack SKU);
    # `WARHAMMER TONE PRO PRICES ANZ` (152 unit rows with their barcodes).
    ("price-changes-anz", frozenset({"Product Code", "Order", "Barcode", "Race"}), None),
    ("price-changes-china", frozenset({"Product Code", "Barcode", "Current CNR", "New CNR"}), None),
    ("price-list-tone-pro", frozenset({"Product Code", "Description", "Pots per Pack", "Global Release Date"}), None),
    ("price-list-tone-pro-anz", frozenset({"Product Code (single)", "Barcode (Single)", "Pots per Pack",
                                           "Global Release Date"}), None),
)
KNOWN_KINDS: frozenset[str] = frozenset(kind for kind, _signature, _title in _SHEET_KINDS)

# The kinds that list what GW sells: the Trade Direct Range, the weekly China Order Form and the
# Warhammer Colour rebrand map's new SKUs. A code one of them lists stays current over a register
# withdrawal dated BEFORE the listing (`_listing_date`, `_is_archived`); the rebrand map names no
# date, so it keeps no withdrawn code current. A listing's pack row lists its unit, as a register
# pack row withdraws it: the order forms list paints only as six-packs. Everything else -- the
# register itself, a unit-barcode reference list (Individual Barcodes April 2025, re-uploaded on
# 2026-06-10 as 独立条形码 2025年4月_1), a price list, the rebrand file's Hobby tab, the Tone Pro
# codes -- attests a code and its barcode, not that GW still sells it.
_LISTING_KINDS: frozenset[str] = frozenset({"trade-range", "china-order-form", "rebrand-map"})

# The price lists. Their rows are applied after every other workbook's and only fill what is
# absent (`_merge` is first-wins), so a price list never replaces a name, barcode, SSC or date;
# their prices rank below every other workbook's too, and among themselves by the date each is in
# force from (`_price_rank`).
_PRICE_KINDS: frozenset[str] = frozenset(
    {"price-changes-anz", "price-changes-china", "price-list-tone-pro", "price-list-tone-pro-anz"}
)

# The kinds whose 13-digit codes are pack rows of a unit (`_PACK_ROW_SUFFIXES`): the price lists,
# and the listings -- the China Order Forms list every paint as a six-pack (`9918995133606`, case
# GTIN `99189951336063`), 9,487 pack rows over 23 forms for 602 units (2026-12-20). A pack row adds
# `packCode` / `caseGtin` to its unit's observation, lists its unit if its kind lists, and mints
# nothing.
_PACK_ROW_KINDS: frozenset[str] = _PRICE_KINDS | _LISTING_KINDS

# Kinds whose `Range` column holds shelf-fixture codes (BS:A, E:P210: 604 of 604 rows of the
# Warhammer Colour rebrand file, 2026-12-20) rather than a range: read as `tradeModule`. On the
# unit-barcode list `Range` IS the range (`Paint - WH Colour - Layer`), read as `tradeCategory`.
_MODULE_RANGE_KINDS: frozenset[str] = frozenset({"rebrand-map", "rebrand-hobby"})

# A snapshot line written before 2026-12 carries no kind. The register's comes from its title; any
# other sheet's from the union of its rows' columns (`_snapshot_rows`), since the extract keeps
# only non-empty consumed columns and no single row is sure to show the whole signature.
_LEGACY_TITLE_KINDS: dict[str, str] = {
    "insertions": "register-insert",
    "deletions": "register-delete",
    "code changes": "code-changes",
}


def _sheet_kind(header: list[str] | None, title: str) -> str | None:
    """The known kind of a sheet with this header and title, or None (see `_SHEET_KINDS`)."""
    if header is None:
        return None
    columns = set(header)
    lowered = title.strip().lower()
    for kind, signature, required_title in _SHEET_KINDS:
        if signature <= columns and (required_title is None or lowered == required_title):
            return kind
    return None


# Every column this module reads, and the ONLY columns the committed snapshot may carry. The
# snapshot is a NORMALIZED EXTRACT, never the raw workbook: a raw copy would drag GW's wholesale
# `Trade Price`/`Cost`/`CNB`/`…D(GST EXCLUSIVE)` columns into git beside the retail data we
# publish. Keeping the whitelist next to the readers means a new `_first(row, ...)` spelling that is
# not listed here fails visibly on a snapshot re-parse rather than silently reading None.
_CONSUMED_COLUMNS: frozenset[str] = frozenset(
    {
        # identity
        "Product Code", "New Product Code", "Unit Code", "Individual Code", "New SKU", "SKU",
        "Product Code (single)",
        # `PRODUCT NAME` is also the Warhammer Colour Hobby tab's `Product Name` (`_canonical_column`)
        "Description", "Description (ENG)", "PRODUCT NAME", "Product Description", "Order",
        "Barcode (Single)", "New Individual barcode", "Barcode", "New Barcode", "Individual Barcode",
        # the pack level: a 13-digit pack code (the unit code + `06` or `03`) and its 14-digit case
        # GTIN. Never a product code or a retail barcode: read as the unit's `packCode` /
        # `caseGtin` hints (`_pack_hints`), the same anatomy the register uses.
        "Pack SKU", "Pack Barcode", "Pack Code", "Barcode (6-Pack)", "New Pack SKU", "New pack barcode",
        # attributes / classification
        "SS Code", "SSC", "New SS Code", "Short Code",
        "Category (ENG)", "Race", "System", "Range", "Type",
        # `Module` is the 25.09.2026 register's name for the column 18.05 called `Trade range`, and
        # 18.05's Code Changes sheet spells it `Trade Range` (`_canonical_column` reads the two as
        # one): shelf-fixture codes (BS:A, E:P210), read as `tradeModule`, never as a category.
        "Trade range", "Module",
        "SIZE", "Qty in Pack", "Qty", "Pots per Pack",
        # retail prices, and only retail prices (`_row_prices`)
        "UKR", "RRP", "OLD OZ MRP", "NEW OZ MRP", "OLD NZ MRP", "NEW NZ MRP", "Current CNR", "New CNR",
        "New UK RRP 1 Pot", "New EU RRP 1 Pot", "New CHR RRP 1 Pot", "MRP AUD (single pot)",
        "NZD MRP (single pot)",
        # release dates: the policy gate, and the `releaseDate` hint
        "Release Date (Global)", "Release Date", "Release Date (China)", "Global Release Date",
        "Release Date (Last 4 Weeks)",
        # re-coding lineage
        "Old Product Code", "Old Code", "Previous Product Code", "Old SKU", "Original SKU",
        "Old Barcode", "Old Individual barcode", "Previous Barcode",
        "Date", "Change Date", "Effective Date",
        # GW's SS Code is the product's identity ACROSS a re-code -- the register keeps it on almost
        # every pair -- so `Old SSC Code` beside `New SS Code` is what distinguishes a real
        # predecessor from a stale regional edition left in the Old columns. A column the parser
        # does not read yet is exactly the kind a durable extract must not throw away.
        "Old SSC Code", "Old SS Code", "Old SSC",
    }
)

# Identifier cells: stored in the snapshot as digit strings, never as numbers. GW's 25.09.2026
# register writes them in scientific notation, and a float in the extract would read back as
# `5011921270095.0` to anything that is not this module.
_IDENTIFIER_COLUMNS: frozenset[str] = frozenset(
    {
        "Product Code", "New Product Code", "Unit Code", "Individual Code", "New SKU", "SKU",
        "Product Code (single)", "Barcode (Single)", "New Individual barcode", "Barcode", "New Barcode",
        "Individual Barcode", "Pack SKU", "Pack Barcode", "Pack Code", "Barcode (6-Pack)", "New Pack SKU",
        "New pack barcode", "Old Product Code", "Old Code", "Previous Product Code", "Old SKU",
        "Original SKU", "Old Barcode", "Old Individual barcode", "Previous Barcode",
    }
)


def _column_key(text: str) -> str:
    """What identifies a column: case, spacing, a missing space before `(`, GW's doubled letter in
    `Prodduct` (the Tone Pro ANZ price list, 2026-10) and its clipped `Product Cod` (two of the
    three China Order Forms named 21.09.2026, 1,851 rows each) do not."""
    key = " ".join(text.split()).lower()
    key = re.sub(r"\s*\(\s*", " (", key)
    key = re.sub(r"\s*\)", ")", key)
    key = re.sub(r"\bprod+uct\b", "product", key)
    key = re.sub(r"\bproduct cod\b", "product code", key)
    return key.strip()


def _build_canonical_columns() -> dict[str, str]:
    known = set(_CONSUMED_COLUMNS) | set(_HEADER_TOKENS)
    for _kind, signature, _title in _SHEET_KINDS:
        known |= signature
    by_key: dict[str, str] = {}
    for column in sorted(known):
        key = _column_key(column)
        if key in by_key:
            raise ValueError(f"columns {by_key[key]!r} and {column!r} read as one; keep one spelling")
        by_key[key] = column
    return by_key


_CANONICAL_COLUMNS: dict[str, str] = _build_canonical_columns()


def _canonical_column(cell: object) -> str:
    """A header cell as the column name this module reads it by (`Barcode(single)` is `Barcode
    (Single)`, `Trade Range` is `Trade range`); a column it does not read keeps its own text, with
    its whitespace collapsed."""
    text = " ".join(str(cell).split())
    return _CANONICAL_COLUMNS.get(_column_key(text), text)


def _cell(value: object) -> object:
    """A cell value as JSON. Dates become ISO strings, which `_as_date` already accepts, so a
    snapshot round-trip parses identically to the live workbook it came from."""
    if isinstance(value, _dt.datetime):
        return value.date().isoformat()
    if isinstance(value, _dt.date):
        return value.isoformat()
    if isinstance(value, (str, int, float, bool)) or value is None:
        return value
    return str(value)


# Columns read on some kinds only (`_row_name`, `_QUANTITY_COLUMNS`). On any other sheet they are
# not consumed -- an order form's `Order` or `Qty` may be an order quantity -- so they stay out of
# that sheet's extract.
_KIND_ONLY_COLUMNS: dict[str, frozenset[str]] = {
    "Order": frozenset({"price-changes-anz"}),
    "Qty in Pack": _PRICE_KINDS,
    "Qty": _PRICE_KINDS,
    "Pots per Pack": _PRICE_KINDS,
}

# The pack suffixes a 13-digit code may carry to stand for its unit (spec #252 addendum A): 9,477
# of the order forms' 9,487 pack rows and all 337 of the China price file's (2026-12-20). The
# other ten, a tote bag's 20-pack (`…20`), fall outside these two suffixes and add nothing.
_PACK_ROW_SUFFIXES: tuple[str, ...] = ("03", "06")


# Excel's error values, which openpyxl hands back as the text of the cached result: a lookup
# formula that found nothing. 13 rows of the China Order Form of 03.08.2026 hold `#N/A` in
# `Category (ENG)` (2026-12-20); seven observations took it as their `tradeCategory`. An error
# says nothing about the row.
_EXCEL_ERRORS: frozenset[str] = frozenset({"#N/A", "#REF!", "#VALUE!", "#DIV/0!", "#NAME?", "#NULL!", "#NUM!"})


def _extract(row: dict, kind: str | None = None) -> dict:
    """The consumed, non-empty cells of a row; identifier cells as digit strings. An Excel error
    value is an empty cell."""
    extracted: dict[str, object] = {}
    for name, value in row.items():
        if name not in _CONSUMED_COLUMNS or value in (None, ""):
            continue
        if isinstance(value, str) and value.strip() in _EXCEL_ERRORS:
            continue
        if name in _KIND_ONLY_COLUMNS and kind not in _KIND_ONLY_COLUMNS[name]:
            continue
        if name in _IDENTIFIER_COLUMNS and isinstance(value, (int, float)) and not isinstance(value, bool):
            extracted[name] = _cell_text(value)
        else:
            extracted[name] = _cell(value)
    return extracted


def _error_reason(what: str, exc: Exception) -> str:
    detail = " ".join(str(exc).split())
    return f"{what}: {type(exc).__name__}" + (f": {detail[:200]}" if detail else "")


_OLE2_MAGIC = b"\xd0\xcf\x11\xe0"
_ZIP_MAGIC = b"PK\x03\x04"


def _unreadable_format(payload: bytes) -> str | None:
    """Why openpyxl cannot open these bytes at all, or None when it should.

    Judged from the bytes, never the file name: a legacy `.xls` (OLE2), anything that is not a ZIP,
    and a ZIP with no `xl/workbook.xml` (`.ods`, `.xlsb`) are formats this module does not read --
    `unrecognised`, reported, not a failure. A damaged ZIP returns None: openpyxl then fails on it,
    which is a parse failure (`error`) a person should look at.
    """
    if payload.startswith(_OLE2_MAGIC):
        return "a legacy binary (OLE2) workbook, a format openpyxl does not read"
    if not payload.startswith(_ZIP_MAGIC):
        return "not an Office Open XML workbook (no ZIP container)"
    try:
        with zipfile.ZipFile(io.BytesIO(payload)) as archive:
            names = set(archive.namelist())
    except zipfile.BadZipFile:
        return None
    if "xl/workbook.xml" not in names:
        return "a ZIP container with no xl/workbook.xml, so not a workbook openpyxl reads"
    return None


class _Sheet:
    """One worksheet as read: its title, state, detected header, display header and rows."""

    __slots__ = ("title", "state", "header", "display", "rows")

    def __init__(self, title: str, state: str, header: list[str] | None, display: list[str], rows: list[dict]):
        self.title = title
        self.state = state
        self.header = header
        self.display = display
        self.rows = rows


def _read_workbook(load_workbook, payload: bytes) -> list[_Sheet]:
    """Every worksheet, read in full before anything is yielded, so a workbook that fails halfway
    contributes nothing rather than half its rows."""
    book = load_workbook(io.BytesIO(payload), data_only=True, read_only=True)
    try:
        sheets = []
        for sheet in book.worksheets:
            header, display, rows = _scan_sheet(sheet)
            state = str(getattr(sheet, "sheet_state", None) or "visible")
            sheets.append(_Sheet(sheet.title, state, header, display, rows))
        return sheets
    finally:
        book.close()


def _describe_sheet(sheet: _Sheet, kind: str | None) -> dict[str, object]:
    """A sheet's inventory line: its kind and state, and for an unrecognised sheet its header."""
    described: dict[str, object] = {"kind": kind or UNRECOGNISED, "state": sheet.state}
    if kind is None and sheet.display:
        described["header"] = sheet.display
    return described


def _uploaded(asset: dict) -> str:
    """When GW uploaded a listed file, as its media listing states it (`2026-10-02 10:50:45`), or
    "" when the listing gives no time."""
    return " ".join(str(asset.get("date") or "").split())


def _live_rows(
    client, workbooks, stats: dict[str, int], load_workbook, inventory: dict[str, dict]
) -> Iterator[tuple[str, str, str, dict, str]]:
    """`(workbook name, sheet title, sheet kind, row, upload time)` from the network, one workbook
    at a time. The upload time ranks a price list's prices (`_price_rank`).

    Records each workbook's fate on its `inventory` entry: `parsed` (some sheet has a known
    kind), `unrecognised` (none has, or the bytes are a format openpyxl does not read),
    `duplicate` (byte-identical to one already read: the China slice's Chinese-titled copies of
    English files), or `error` (a failed download, retried by the next run, or a workbook that
    could not be parsed). One bad workbook must not cost the rest, so an error never stops the run.
    Every sheet is listed with its kind and state; only sheets of a known kind yield rows.
    """
    first_by_digest: dict[str, str] = {}
    for url, asset in workbooks:
        name = _asset_name(url, asset)
        uploaded = _uploaded(asset)
        entry = inventory.setdefault(url, _inventory_entry(url, asset))
        try:
            payload = client.get_response(url).content
        except Exception as exc:  # noqa: BLE001 - a bad download must not fail the run
            stats["parse_errors"] += 1
            entry.update(status="error", reason=_error_reason(_DOWNLOAD_FAILED, exc))
            continue
        digest = hashlib.sha256(payload).hexdigest()
        if digest in first_by_digest:
            entry.update(status="duplicate", reason=f"same bytes as {first_by_digest[digest]}")
            continue
        first_by_digest[digest] = name
        unreadable = _unreadable_format(payload)
        if unreadable is not None:
            entry.update(status=UNRECOGNISED, reason=unreadable)
            continue
        try:
            sheets = _read_workbook(load_workbook, payload)
        except Exception as exc:  # noqa: BLE001 - a bad workbook must not fail the run
            stats["parse_errors"] += 1
            entry.update(status="error", reason=_error_reason(_PARSE_FAILED, exc))
            continue
        stats["workbooks"] += 1
        described: dict[str, dict] = {}
        rows: list[tuple[str, str, str, dict, str]] = []
        for sheet in sheets:
            kind = _sheet_kind(sheet.header, sheet.title)
            described[sheet.title] = _describe_sheet(sheet, kind)
            if kind is None:
                stats["sheets_unrecognised"] += 1
                continue
            rows.extend((name, sheet.title, kind, row, uploaded) for row in sheet.rows)
        if any(line["kind"] != UNRECOGNISED for line in described.values()):
            entry["status"] = "parsed"
        else:
            entry.update(status=UNRECOGNISED, reason="no sheet has a known layout")
        if described:
            entry["sheets"] = described
        yield from rows


def _snapshot_rows(path: Path, stats: dict[str, int]) -> Iterator[tuple[str, str, str | None, dict, str]]:
    """The same 5-tuples, replayed from the committed extract in their original order.

    Order matters: `_merge` resolves a product code seen in several workbooks by first-wins rules,
    so replaying out of order would not reproduce the live result. A line written before the
    extract carried a `kind` gets the register's kind from its sheet title, or any other kind from
    the union of its sheet's columns (`_LEGACY_TITLE_KINDS`). Column names are read through
    `_canonical_column`, as a live header is. A line with no `uploaded` (any line not of a price
    list, and every line written before 2026-12-20) replays with an upload time of "".
    """
    if not path.exists():
        raise FileNotFoundError(
            f"no committed snapshot at {path}; run `warhub-data acquire --source mfr-gw-trade` "
            "once (with network) to write one"
        )
    columns: dict[tuple[str, str], set[str]] = {}
    with path.open(encoding="utf-8") as handle:
        for line in handle:
            if line.strip():
                payload = json.loads(line)
                if not payload.get("kind"):
                    columns.setdefault((payload["workbook"], payload["sheet"]), set()).update(
                        _canonical_column(name) for name in payload["row"]
                    )
    legacy = {
        key: _LEGACY_TITLE_KINDS.get(key[1].strip().lower()) or _sheet_kind(sorted(names), key[1])
        for key, names in columns.items()
    }
    books: set[str] = set()
    with path.open(encoding="utf-8") as handle:
        for line in handle:
            if not line.strip():
                continue
            payload = json.loads(line)
            books.add(payload["workbook"])
            kind = payload.get("kind") or legacy.get((payload["workbook"], payload["sheet"]))
            row = {_canonical_column(name): value for name, value in payload["row"].items()}
            yield payload["workbook"], payload["sheet"], kind, row, str(payload.get("uploaded") or "")
    stats["workbooks"] = len(books)


def _write_snapshot(path: Path, rows: list[tuple]) -> None:
    """Write `(workbook, sheet, kind, row[, upload time])` rows as the extract, one JSON line each.

    A price list's line keeps its workbook's upload time (`uploaded`), which ranks its prices
    (`_price_rank`): a replay must rank them as the live run did, and a re-issued list can reuse
    its file name, so the name alone cannot. No other kind's rank reads it, so no other line
    carries it.
    """
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="\n") as handle:
        for workbook, sheet, kind, row, *upload in rows:
            line = {"workbook": workbook, "sheet": sheet, "row": row}
            if kind is not None:
                line["kind"] = kind
            if kind in _PRICE_KINDS and upload and upload[0]:
                line["uploaded"] = upload[0]
            handle.write(json.dumps(line, sort_keys=True, separators=(",", ":"), ensure_ascii=False) + "\n")


# How far down a sheet with no header token to look for the row that shows what it holds, and how
# much of that row the inventory keeps.
_DISPLAY_SCAN_ROWS = 20
_DISPLAY_MAX_CELLS = 40
_DISPLAY_MAX_CHARS = 80


def _text_cells(raw: tuple) -> list[str]:
    """The string cells of a row, whitespace collapsed (numbers and dates are data, not names)."""
    cells = []
    for value in raw:
        if isinstance(value, str):
            text = " ".join(value.split())
            if text:
                cells.append(text[:_DISPLAY_MAX_CHARS])
    return cells[:_DISPLAY_MAX_CELLS]


def _scan_sheet(sheet) -> tuple[list[str] | None, list[str], list[dict]]:
    """`(header, display header, header-keyed rows)`, reading the sheet once.

    The header is the first row containing a token (`_HEADER_TOKENS`), with its cells read
    through `_canonical_column`; banner/label rows above it are skipped however many cells they
    fill. With no token anywhere the sheet has no header and no rows, and the display header --
    what the inventory shows a person -- is the first of the first `_DISPLAY_SCAN_ROWS` rows with
    at least two text cells (else the fullest of them): a planogram's colour names, a packaging
    list's column titles.
    """
    header: list[str] | None = None
    display: list[str] = []
    head: list[list[str]] = []
    rows: list[dict] = []
    for raw in sheet.iter_rows(values_only=True):
        if header is None:
            canonical = ["" if c is None else _canonical_column(c) for c in raw]
            if any(c in _HEADER_TOKENS for c in canonical):
                header = canonical
                display = _text_cells(raw)
            elif len(head) < _DISPLAY_SCAN_ROWS:
                head.append(_text_cells(raw))
            continue
        if not any(c is not None and str(c).strip() for c in raw):
            continue
        rows.append(dict(zip(header, raw)))
    if header is None and head:
        # max() keeps the earliest of equally full rows
        display = next((cells for cells in head if len(cells) >= 2), None) or max(head, key=len)
    return header, display, rows


def _read_sheet(sheet) -> tuple[list[str] | None, list[dict]]:
    """`(header, header-keyed rows)`; see `_scan_sheet`. A sheet with no token returns `(None, [])`."""
    header, _display, rows = _scan_sheet(sheet)
    return header, rows


def _volume_ml(size: object, name: str) -> int | None:
    """Unit volume in millilitres, from the SIZE column (`12ml`, `400ml`) or the product name
    (`... (12ML) ...`, `MEPHISTON RED 12ML ...`). None when there is no ml figure (most products,
    and brushes/tools/books which have no volume)."""
    for text in (str(size or ""), name or ""):
        m = re.search(r"(\d{1,4})\s*ml\b", text, re.IGNORECASE)
        if m:
            return int(m.group(1))
    return None


def _gs1_check_digit(body: str) -> str:
    """The GS1 mod-10 check digit for `body`: weights 3,1,3,... from the right."""
    total = sum(int(d) * (3 if i % 2 == 0 else 1) for i, d in enumerate(reversed(body)))
    return str((10 - total % 10) % 10)


def _gtin_check_ok(digits: str) -> bool:
    """GS1 mod-10: the last digit checks the rest."""
    return digits.isdigit() and len(digits) > 1 and _gs1_check_digit(digits[:-1]) == digits[-1]


def _digits(value: object, *, hyphens: bool = False) -> str | None:
    """A cell's digits when it holds nothing else but spacing (a float read as its integer) -- and,
    with `hyphens`, the hyphen GW's paint workbooks put before a barcode's check digit
    (`9918996126606-0`: every `Pack Barcode` of the Tone Pro codes workbook and every `New pack
    barcode` of the rebrand map, 2026-12-20)."""
    if value is None:
        return None
    text = re.sub(r"[\s-]+" if hyphens else r"\s+", "", _cell_text(value))
    return text if text.isdigit() else None


def _race_category(value: object) -> str | None:
    """`Race` as a trade category, when it has the China Order Form's shape.

    GW's `Race` column (the ANZ price-change file) holds the same values as the China Order
    Form's `Category (ENG)` -- `AOS - Destruction - Ogor Mawtribes`, `Necromunda - Goliath`:
    190 of its 193 distinct values are committed China categories verbatim (2026-12-20), and the
    China form itself has 103 three-part and 98 two-part values. So the shape is two or more
    non-empty parts joined by ` - `; anything else is not read as a category.
    """
    text = " ".join(str(value).split())
    parts = text.split(" - ")
    if len(parts) >= 2 and all(part.strip() for part in parts):
        return text
    return None


def _quantity(value: object) -> int | None:
    """A pack-quantity cell as a whole number of units, or None."""
    digits = _digits(value)
    return int(digits) if digits is not None and int(digits) > 0 else None


def _row_hints(row: dict, sheet_title: str, name: str, kind: str | None = None) -> dict[str, object]:
    """The taxonomy a trade row carries, VERBATIM: its short code, its trade range, the sheet it
    lives on, its unit volume -- and the facts beside them: the shelf module, the game system,
    the pack quantity and the release date.

    NO CATEGORY IS STAMPED HERE, since 2026-09-02. Until then this function's predecessors wrote
    `category: paint` for a `Paint -`/`Spray` range or a `Paint` sheet, which was a rule table
    hidden inside a harvester: a source's own claim outranks every table downstream
    (resolve/attributes.py), so the judgement could never be measured, argued with or corrected
    where the other sources' judgements live. It now lives in
    data/catalog/taxonomy/category-rules/mfr-gw-trade.yaml, keyed on `tradeCategory` and `sheets`.

    `tradeCategory` comes only from a column that holds categories: the China Order Form's
    `Category (ENG)`, the unit-barcode list's `Range` (`Paint - WH Colour - Layer`), and a
    price list's `Race` (`_race_category`). `Module` / `Trade range` and the Warhammer Colour
    rebrand file's `Range` hold shelf-fixture codes (BS:A, E:P210; `_MODULE_RANGE_KINDS`) and go
    to `tradeModule`: read as categories they were 2,063 of the 2,114 Deletions rows' and all
    1,546 Insertions rows' `tradeCategory` in the committed extract (2026-12-20), and no rule in
    the mappings, the category rules or categorize/ is keyed on one.

    `sheets` IS A LIST because a product appears in several workbooks (the InsertDelete register,
    the Trade Direct Range, the WH Colour rebrand file) and `_merge` unions list hints across them
    -- the rebrand workbook's tabs, `Paint` / `Brushes` / `Hobby`, are the only taxonomy it has, so
    that tab must survive a merge with a row from a workbook whose sheet is called `Sheet1`.
    """
    hints: dict[str, object] = {}
    ssc = _first(row, "SS Code", "SSC", "New SS Code", "Short Code")
    if ssc is not None:
        hints["sscCode"] = str(ssc).strip()
    module_range = kind in _MODULE_RANGE_KINDS
    category = _first(row, "Category (ENG)", *(() if module_range else ("Range",)))
    if category is not None:
        hints["tradeCategory"] = " ".join(str(category).split())
    else:
        race = _first(row, "Race")
        if race is not None and _race_category(race) is not None:
            hints["tradeCategory"] = _race_category(race)
    module = _first(row, "Module", "Trade range", *(("Range",) if module_range else ()))
    if module is not None:
        hints["tradeModule"] = " ".join(str(module).split())
    system = _first(row, "System")
    if system is not None:
        hints["tradeSystem"] = " ".join(str(system).split())
    product_type = _first(row, "Type")
    if product_type is not None:
        hints["tradeType"] = " ".join(str(product_type).split())
    if sheet_title and sheet_title.strip():
        hints["sheets"] = [sheet_title.strip()]
    volume = _volume_ml(_first(row, "SIZE"), name)
    if volume is not None:
        hints["volumeMl"] = volume
    quantity = _quantity(_first(row, *_QUANTITY_COLUMNS)) if kind in _PRICE_KINDS else None
    if quantity is not None and quantity > 1:
        # A quantity of 1 is the unit itself (1,448 of the ANZ file's 1,800 rows, every China unit
        # row), not a pack.
        hints["packQuantity"] = quantity
    released = _as_date(_first(row, *_RELEASE_HINT_COLUMNS))
    if released is not None:
        hints["releaseDate"] = released.isoformat()
    return hints


# The pack level beside a unit row: a 13-digit pack code is the 11-digit unit code plus a 2-digit
# suffix (`06` for a six-pack, `03`, `10`), and its case GTIN-14 is the pack code plus a GS1 check
# digit -- 337 of 337 pack rows in GW's China price file (2026-12-20), and the anatomy the register
# keeps (`_register_side`).
_PACK_CODE_COLUMNS = ("Pack SKU", "Pack Code", "New Pack SKU")
# How many units a price list's pack holds. Read on the price lists only, where spec #252's
# addendum A measured them; elsewhere a `Qty` column may be an order quantity.
_QUANTITY_COLUMNS = ("Qty in Pack", "Qty", "Pots per Pack")
_CASE_GTIN_COLUMNS = ("Pack Barcode", "Barcode (6-Pack)", "New pack barcode")


def _pack_hints(unit_code: str, pack_code: object, case_gtin: object) -> dict[str, str]:
    """`{packCode?, caseGtin?}` for the unit `unit_code`.

    The pack code must be 13 digits starting with the unit code; the case GTIN is kept only when it
    is that pack code plus a valid GS1 check digit (with no pack code given, the GTIN's own first 13
    digits are the pack code when they start with the unit code). Anything else says nothing about
    this unit and is dropped.
    """
    hints: dict[str, str] = {}
    pack = _digits(pack_code, hyphens=True)
    if pack is not None and len(pack) == 13 and pack[:_CODE_DIGITS] == unit_code:
        hints["packCode"] = pack
    gtin = _digits(case_gtin, hyphens=True)
    if gtin is not None and len(gtin) == 14 and _gtin_check_ok(gtin):
        if gtin[:13] == hints.get("packCode") or ("packCode" not in hints and gtin[:_CODE_DIGITS] == unit_code):
            hints["packCode"] = gtin[:13]
            hints["caseGtin"] = gtin
    return hints


def _clipped_pack(code: str | None, row: dict) -> str | None:
    """The pack code of a pack row whose code GW clipped to its 11-digit unit code, read from the
    row's case GTIN -- which must be that unit's pack code plus a valid GS1 check digit -- or None.

    Two of the three China Order Forms named 21.09.2026, the two headed `Product Cod`, write each
    pack code as its unit code (`99189958131` for the six-pack `9918995813106`) beside its case
    GTIN (`99189958131067`): 353 rows each, 336 six-packs and 17 three-packs. The third,
    `… - 21.09.2026__1.xlsx`, writes the codes in full (2026-12-20).
    """
    if code is None or len(code) != _CODE_DIGITS:
        return None
    gtin = _digits(_first(row, "Barcode"), hyphens=True)
    if gtin is not None and len(gtin) == 14 and gtin.startswith(code) and _gtin_check_ok(gtin):
        return gtin[:13]
    return None


def _cell_text(value: object) -> str:
    """A cell as text, reading an integral float as the integer it is.

    GW's 25.09.2026 register writes its number cells in scientific notation
    (`<v>5.011921270095E12</v>`), which openpyxl hands back as a float, and `str()` of a float
    appends `.0`. Every reader that turns a code or barcode cell into text goes through here.
    """
    if isinstance(value, float) and value.is_integer():
        return str(int(value))
    return str(value)


def _code(value: object, known: frozenset[str] = frozenset()) -> str:
    """A GW product code as text, restoring a leading zero Excel dropped.

    GW product codes are exactly 11 digits and several families start with one (`01…`–`04…` are
    EU-region codes, e.g. `01010299044`). A code column typed as NUMBER loses that zero on the way
    through the workbook, so the sheet hands us `1010299044`. That 10-digit string fails the
    taxonomy's `\\d{11}` pattern, which means the product resolves to a NAME-SLUG entity id and
    publishes with no `productCode` at all -- measured 2026-07-30: 60 of 7,531 trade observations,
    plus 2 retired codes in the re-coding register, where the same loss would fabricate a product
    code that never existed.

    `known` is every full-width code in the same harvest, and it is what keeps this from inventing
    codes. A short code is only a lost leading zero if it is not ALSO explainable as a full code
    that lost its LAST digit: GW's own sheets contain such typos (measured: `6024999960` on 3 rows
    of 2 workbooks, where the real code `60249999604` is asserted elsewhere with the same barcode).
    Padding that one produced `06024999960` -- a code that has never existed -- and moved a real
    product's barcode onto it, which is exactly what `report --ean-guard` flagged. When a short code
    looks truncated it is left alone, failing the taxonomy pattern as it always did.

    A float cell is read through `_cell_text`: `99189960058.0` is code `99189960058`, not a
    malformed one (probe 2026-12-20: 306 such codes in the 25.09.2026 register).
    """
    text = re.sub(r"\s+", "", _cell_text(value))
    if not text.isdigit() or len(text) >= _CODE_DIGITS:
        return text
    if any(f"{text}{digit}" in known for digit in "0123456789"):
        return text  # a full code that lost its last digit, not one that lost a leading zero
    return text.zfill(_CODE_DIGITS)


def _first(row: dict, *names: str):
    for name in names:
        if name in row and row[name] not in (None, ""):
            return row[name]
    return None


# Where a row's own product code and unit barcode live, most specific spelling first. The Tone Pro
# spellings come LAST, so a sheet carrying an older spelling beside them reads exactly as before.
_CODE_COLUMNS = ("Product Code", "New Product Code", "Unit Code", "Individual Code", "New SKU", "SKU",
                 "Product Code (single)")
_BARCODE_COLUMNS = ("Barcode (Single)", "New Individual barcode", "Barcode", "New Barcode", "Individual Barcode")
_NAME_COLUMNS = ("Description", "Description (ENG)", "PRODUCT NAME", "Product Description")
# Release dates, most specific first. The policy gate (`_release_date_is_future`) reads all of
# them; the `releaseDate` hint only the global ones (a China-only date can trail the launch).
_RELEASE_DATE_COLUMNS = ("Release Date (Global)", "Global Release Date", "Release Date", "Release Date (China)",
                         "Release Date (Last 4 Weeks)")
_RELEASE_HINT_COLUMNS = ("Release Date (Global)", "Global Release Date", "Release Date", "Release Date (Last 4 Weeks)")


def _row_name(row: dict, kind: str | None):
    """The row's product name. The ANZ price-change file names a product in its `Order` column,
    which no other kind's `Order` is read as."""
    names = _NAME_COLUMNS + (("Order",) if kind == "price-changes-anz" else ())
    return _first(row, *names)


def _row_code(row: dict) -> str | None:
    """The row's own product code as raw text, for the pre-pass that builds `known` (see _code)."""
    value = _first(row, *_CODE_COLUMNS)
    return None if value is None else re.sub(r"\s+", "", _cell_text(value))


def _predecessor(
    row: dict, run_date: str | None = None, known: frozenset[str] = frozenset()
) -> tuple[str | None, object, str | None, str | None]:
    """The (old product code, raw old barcode, change date, old SS Code) a `Code Changes` row
    renumbers FROM.

    Verified against the live register (InsertDelete18.05.2026.xlsx, sheet `Code Changes`), whose
    header is: New Product Code | Old Product Code | Description | New SS Code | Old SSC Code |
    New Barcode | Old Barcode | Trade Range | Date. Only that sheet family carries `Old …` columns,
    so a row without them yields (None, None, None) and every other sheet is untouched. Extra
    spellings are accepted for the same reason `_first` is used throughout this module: GW's column
    headings drift between workbook generations.

    `Date` is the day the renumbering took effect -- a genuine archival fact, and the only date in
    this data that is not a forward-looking release date. A future-dated one is not published, on
    the same policy gate as an unreleased product: a run's pre-pass captures no register row dated
    after the run (`_register_row_dated_after_run`), and this drops such a date as well.
    """
    old_code = _first(row, "Old Product Code", "Old Code", "Previous Product Code", "Old SKU",
                      "Original SKU")
    old_barcode = _first(row, "Old Barcode", "Old Individual barcode", "Previous Barcode")
    code = _code(old_code, known) if old_code is not None else None

    changed_on = None
    changed = _as_date(_first(row, "Date", "Change Date", "Effective Date"))
    if changed is not None:
        today = None
        if run_date is not None:
            try:
                today = _dt.date.fromisoformat(run_date)
            except ValueError:
                today = None
        if today is None or changed <= today:
            changed_on = changed.isoformat()

    # GW's SS Code is the product's IDENTITY across a re-code -- the register keeps it on the
    # overwhelming majority of pairs. That makes `Old SSC Code` the discriminator between a real
    # predecessor and a stale regional edition parked in the Old columns. It is only sound BETWEEN
    # competing claimants, never as a veto on a lone edge: a real minority of already-declared
    # pairs legitimately renumber their SSC (Kor'sarro Khan 48-88 -> 55-24). See
    # classify/supersessions.py for how to re-derive that minority; the count once quoted here and
    # there was wrong from the start.
    old_ssc = _first(row, "Old SSC Code", "Old SS Code", "Old SSC")
    return (code or None), old_barcode, changed_on, (str(old_ssc).strip() if old_ssc else None)


def _clean_ean(raw) -> str | None:
    """Canonical EAN-13, gated on GW's GS1 prefixes.

    The prefix gate is what stops GW's 12-digit internal codes -- which `canonical_ean` happily
    zero-pads into a valid-looking EAN-13 -- from being stored as retail barcodes. A float cell is
    read through `_cell_text`, or `5011921270095.0` would count 14 digits and be refused.
    """
    if raw is None:
        return None
    text = _cell_text(raw).strip()
    if not text:
        return None
    digits = re.sub(r"[^0-9]", "", text)
    if len(digits) != 13:
        # 14-digit GTIN-14 case codes and 11/12-digit internal codes are not retail barcodes.
        return None
    ean = canonical_ean(digits)
    if ean is None or not ean.startswith(_GS1_PREFIXES):
        return None
    return ean


# A 12-digit barcode with one of these prefixes is an EAN-13 whose check digit was dropped (GW's
# ANZ export, measured 2026-12-20: all 1,800 rebuilt values are barcodes data/catalog/products
# already publishes, and all 1,782 whose product code has a barcode in the committed evidence equal
# it). GW's internal 12-digit codes (the product code plus a check digit, `608899990183`) start with
# none of them and stay refused.
_REBUILD_PREFIXES: tuple[str, ...] = ("5011921", "978", "979")


def _row_barcode(raw) -> tuple[str | None, bool]:
    """`(EAN-13, rebuilt)` for a row's barcode cell: `_clean_ean`, after giving a 12-digit value
    with an accepted GS1 prefix its check digit back (`rebuilt` True)."""
    if raw is None:
        return None, False
    digits = re.sub(r"[^0-9]", "", _cell_text(raw))
    if len(digits) == 12 and digits.startswith(_REBUILD_PREFIXES):
        return _clean_ean(digits + _gs1_check_digit(digits)), True
    return _clean_ean(raw), False


def _as_date(value) -> _dt.date | None:
    """A cell as a date. Accepts real date/datetime cells, ISO text, and GW's `DD/MM/YYYY`.

    The slash form is not cosmetic: a text-typed date column comes through as `01/03/2021`, which
    `fromisoformat` rejects, so the date was silently dropped. Measured 2026-07-30 over the
    committed register extract: 192 rows, losing the change date on every lineage pair they carry.
    Read as DAY-first (GW is a UK company and its ISO rows agree) -- and unambiguously so here:
    ZERO of those 192 rows have both leading fields <= 12, so none of them could be read as
    month-first even in principle. Release-date columns are unaffected: all 6,277 are ISO, so the
    release-date gate never depended on this.
    """
    if isinstance(value, _dt.datetime):
        return value.date()
    if isinstance(value, _dt.date):
        return value
    if isinstance(value, str):
        text = value.strip()
        try:
            return _dt.date.fromisoformat(text[:10])
        except ValueError:
            pass
        match = re.fullmatch(r"(\d{1,2})/(\d{1,2})/(\d{4})", text)
        if match:
            day, month, year = (int(part) for part in match.groups())
            try:
                return _dt.date(year, month, day)
            except ValueError:
                return None
    return None


def _release_date_is_future(row: dict, run_date: str) -> bool:
    """True when the row describes a product not yet released as of the run date.

    Policy gate, not a data-quality one: GW's Trade Terms name "product release dates" and
    unreleased product information as Confidential Information, so an unreleased row is not
    published -- not as an observation, not in the snapshot -- until a run after its release date.
    Rows with no release-date column are never held back by this.
    """
    released = _as_date(_first(row, *_RELEASE_DATE_COLUMNS))
    if released is None:
        return False
    try:
        today = _dt.date.fromisoformat(run_date)
    except ValueError:
        return False
    return released > today


def _price(row: dict, *names: str) -> float | None:
    """A retail price cell as a positive number, or None. Called only with the retail columns
    `_RETAIL_PRICES` names, never with a trade or dealer column."""
    value = _first(row, *names)
    if value is None:
        return None
    try:
        price = float(str(value).replace(",", "").strip())
    except ValueError:
        return None
    return price if price > 0 else None


# The date of a sheet whose title and file name name none (the rebrand map). It sorts before every
# date: such a listing keeps no withdrawn code current, and such a price ranks below every dated one.
_UNDATED = ""
# `China Order Form - … - 03.08.2026.xlsx` (day first, like every GW date), and the Trade Direct
# Range's `2026_05_20 Trade Direct Range Sterlingv2__2.xlsx` / `2026_06 Trade Direct Range -
# Australia.xlsx` (a month alone is its first day).
_DMY_DATE_RE = re.compile(r"(?<!\d)(\d{2})\.(\d{2})\.(\d{4})(?!\d)")
_YMD_DATE_RE = re.compile(r"(?<!\d)(\d{4})_(\d{2})(?:_(\d{2}))?(?![\d_])")


def _date_named_by(text: str) -> str:
    """The ISO date a file or sheet name names, or `_UNDATED`."""
    match = _DMY_DATE_RE.search(text)
    parts = (match.group(3), match.group(2), match.group(1)) if match else None
    if parts is None:
        match = _YMD_DATE_RE.search(text)
        parts = (match.group(1), match.group(2), match.group(3) or "01") if match else None
    if parts is not None:
        try:
            return _dt.date(*(int(part) for part in parts)).isoformat()
        except ValueError:
            pass
    return _UNDATED


def _listing_date(workbook: str, sheet: str = "") -> str:
    """The date a sheet lists what GW sells and prices it from: the date its title names, else the
    date its file name names, else `_UNDATED`.

    The sheet comes first because the weekly China Order Form titles its one sheet with the Monday
    of the week it is for, and its file name can lag: an upload named `… - 21.09.2026.xlsx` and one
    named `… - 21.09.2026__1.xlsx` hold the sheet `28.09.2026`, and `… - 20.10.2026 (1).xlsx` holds
    `19.10.2026` (the 41 listed spreadsheets, 2026-12-20).
    """
    dated = _date_named_by(sheet)
    return dated if dated != _UNDATED else _date_named_by(workbook)


# Which retail column fills which field, per sheet kind, as (target, current column, new column).
# A target `rrp.<CUR>` is a key of the `rrp` hint; `priceGbp` / `priceEur` are Observation fields.
# A price-change file's new column applies from the month its file name names (`_effective_month`).
# No entry names a trade or dealer column: `Trade Price`, `Cost`, `Current CNB` / `New CNB`,
# `…D(GST EXCLUSIVE)`, `… Wholesale …` and `Price Pack Without Discount …` are not published.
_RETAIL_PRICES: dict[str, tuple[tuple[str, str, str | None], ...]] = {
    "china-order-form": (("rrp.CNY", "RRP", None),),
    "price-changes-anz": (("rrp.AUD", "OLD OZ MRP", "NEW OZ MRP"), ("rrp.NZD", "OLD NZ MRP", "NEW NZ MRP")),
    "price-changes-china": (("rrp.CNY", "Current CNR", "New CNR"),),
    "price-list-tone-pro": (("priceGbp", "New UK RRP 1 Pot", None), ("priceEur", "New EU RRP 1 Pot", None),
                            ("rrp.CHF", "New CHR RRP 1 Pot", None)),
    "price-list-tone-pro-anz": (("rrp.AUD", "MRP AUD (single pot)", None), ("rrp.NZD", "NZD MRP (single pot)", None)),
}
# The regional Trade Direct Range's `UKR`: median(sheet / catalog priceGbp) = 1.000 over 822
# products, i.e. the UK retail price.
_UK_RETAIL = ("priceGbp", "UKR", None)
# The kinds whose pack rows state ONE pot's retail price, so a pack row's price is its unit's.
# Tone Pro's lists say so (`… RRP 1 Pot`). GW's China files say it by their numbers (measured
# 2026-12-20): on 336 of the price file's 337 pack rows, `New CNR` equals the `RRP` of the newest
# order form in force that lists the same pack (the other equals its `Current CNR`), and a 12 ml
# Base six-pack row reads 36 yuan where the ANZ file prices the same paints at AUD 6.60 a pot
# (`Qty in Pack` 6) -- a six-pack would be six times that.
_UNIT_PRICED_PACK_KINDS: frozenset[str] = frozenset({"price-list-tone-pro", "price-changes-china", "china-order-form"})

_MONTHS: dict[str, int] = {
    name: number
    for number, name in enumerate(
        ("january", "february", "march", "april", "may", "june", "july", "august", "september",
         "october", "november", "december"),
        start=1,
    )
}
# Bounded by "no letter before, no digit after" rather than `\b`: GW suffixes a re-upload `__1`
# (`中国价格调整 - 2026年9月__1`, `WH Colour Codes and Barcodes__1`), and `_` is a word character,
# so `\b` read no month in `ANZ Price Changes September 2026__1`.
_ENGLISH_MONTH_RE = re.compile(r"(?<![a-z])(" + "|".join(_MONTHS) + r")[\s_-]+(\d{4})(?!\d)", re.IGNORECASE)
_CHINESE_MONTH_RE = re.compile(r"(\d{4})\s*年\s*(\d{1,2})\s*月")


def _effective_month(workbook: str) -> _dt.date | None:
    """The first day of the month a price-change file's name names (`ANZ Price Changes September
    2026`, `中国价格调整 - 2026年9月`), or None. Read from the file name, which the snapshot keeps,
    so a replay decides exactly as the live run did."""
    match = _ENGLISH_MONTH_RE.search(workbook)
    if match:
        return _dt.date(int(match.group(2)), _MONTHS[match.group(1).lower()], 1)
    match = _CHINESE_MONTH_RE.search(workbook)
    if match and 1 <= int(match.group(2)) <= 12:
        return _dt.date(int(match.group(1)), int(match.group(2)), 1)
    return None


def _new_prices_month(workbook: str, run_date: str) -> str | None:
    """The month a price-change file's NEW prices apply from (its first day, ISO), when that month
    has begun by the run date; else None, and the file's old / current prices are in force."""
    effective = _effective_month(workbook)
    try:
        today = _dt.date.fromisoformat(run_date)
    except (TypeError, ValueError):
        return None
    return effective.isoformat() if effective is not None and today >= effective else None


def _row_prices(
    row: dict, kind: str | None, workbook: str, run_date: str
) -> tuple[float | None, float | None, dict[str, float]]:
    """`(priceGbp, priceEur, rrp)` from a row's retail columns (`_RETAIL_PRICES`).

    A price-change file's NEW prices apply from the month its name names; before that month, or
    when no month can be read, its old / current prices are the ones in force.
    """
    columns = _RETAIL_PRICES.get(kind or "", ())
    if kind not in _PRICE_KINDS:
        columns = (_UK_RETAIL, *columns)
    use_new = _new_prices_month(workbook, run_date) is not None
    fields: dict[str, float] = {}
    rrp: dict[str, float] = {}
    for target, current, new in columns:
        price = _price(row, new) if (new is not None and use_new) else _price(row, current)
        if price is None:
            continue
        if target.startswith("rrp."):
            rrp.setdefault(target[4:], price)
        else:
            fields.setdefault(target, price)
    return fields.get("priceGbp"), fields.get("priceEur"), rrp


# A price's rank: (tier, the date it is in force from, upload time); the highest rank wins.
#
# Tier 1 is every workbook that is not a price list -- the order forms' yuan `RRP`, the Trade
# Direct Range's `UKR` -- in force from the date its sheet or file name names (`_listing_date`;
# undated sorts first). Tier 0 is the price lists, below every tier-1 workbook: a price list only
# fills a price no other workbook gives. Among the price lists, as among the order forms, the
# newest in force wins: a price-change file's new prices are in force from the month it names;
# any other list's prices -- a change file's old ones before its month -- from the date its sheet
# or file name names, else from the day GW uploaded it, its statement of the prices in force that
# day. Equal dates go to the later upload.
#
# The upload time is the media listing's, not the file's place in `file_url` order: GW's URLs sort
# by month and then by name, so a re-upload made in the same month sorts BEFORE its original when
# it is named `… (1).xlsx` (the China Order Form `26.10.2026 (1)`, uploaded 2026-10-26, three days
# after `26.10.2026`). The extract keeps it beside each price-list row (`_write_snapshot`), since a
# re-issued list can reuse its file name. Tier 1 never reads it: equal tier-1 ranks keep the
# first-read price, in `file_url` order, and no two order forms of one date price a product
# differently (0 over the 23 forms, 2026-12-20).
_PriceRank = tuple[int, str, str]


def _upload_day(uploaded: str) -> str:
    """The ISO day of a listing's upload time, or `_UNDATED`."""
    try:
        return _dt.date.fromisoformat(uploaded[:10]).isoformat()
    except ValueError:
        return _UNDATED


def _price_rank(kind: str | None, workbook: str, sheet: str, uploaded: str, run_date: str) -> _PriceRank | None:
    """The rank of a row's prices (`_decide_prices`), or None when they are not in force yet: a
    workbook dated after the run states prices GW has not brought in, which are not published --
    the China Order Form of 21.12.2026, uploaded on 2026-12-18, prices the week that starts on the
    21st."""
    if kind in _PRICE_KINDS:
        in_force = _new_prices_month(workbook, run_date) or _listing_date(workbook, sheet) or _upload_day(uploaded)
        if in_force > run_date:
            return None
        return (0, in_force, uploaded)
    dated = _listing_date(workbook, sheet)
    if dated != _UNDATED and dated > run_date:
        return None
    return (1, dated, "")


def _dated_after_run(kind: str | None, workbook: str, sheet: str, uploaded: str, run_date: str) -> bool:
    """A listing or price list not in force on the run date, as `_price_rank` dates it: the China
    Order Form of a week that has not begun, or a price list dated after the run. Its rows are GW's
    offer for a date still to come, so the pre-pass captures none of them (module docstring, "What
    is published from GW's files").

    A price-change file read before the month it names is in force from its upload for its old
    prices, so it is not one of these; the pre-pass keeps only its new prices out until that month
    (`_new_prices_month`)."""
    if kind not in _LISTING_KINDS and kind not in _PRICE_KINDS:
        return False
    return _price_rank(kind, workbook, sheet, uploaded, run_date) is None


def _register_row_dated_after_run(kind: str | None, row: dict, run_date: str) -> bool:
    """A register row -- an insertion, a deletion or a code change -- dated after the run.

    Each row carries the day it takes effect, and GW has uploaded registers before the Monday they
    are named for: three of the four listed on 2026-12-20 went up the Friday before, holding 39, 10
    and 9 rows dated that Monday. `_register_events` leaves such a row out of the sidecar; the
    pre-pass keeps it out of the observations and the snapshot too."""
    if kind not in _REGISTER_EVENT_OF_KIND:
        return False
    changed = _as_date(_first(row, "Date", "Change Date", "Effective Date"))
    try:
        today = _dt.date.fromisoformat(run_date)
    except (TypeError, ValueError):
        return False
    return changed is not None and changed > today


def _claim_prices(
    claims: dict[str, dict[str, tuple[_PriceRank, float]]],
    key: str,
    rank: _PriceRank,
    prices: tuple[float | None, float | None, dict[str, float]],
) -> None:
    """Note a row's retail prices against its observation's key, keeping per target the best-ranked;
    of two equal ranks, the first read."""
    price_gbp, price_eur, rrp = prices
    held = claims.setdefault(key, {})
    targets = {"priceGbp": price_gbp, "priceEur": price_eur, **{f"rrp.{cur}": value for cur, value in rrp.items()}}
    for target, value in targets.items():
        if value is not None and (target not in held or rank > held[target][0]):
            held[target] = (rank, value)


def _decide_prices(
    observations: dict[str, Observation], claims: dict[str, dict[str, tuple[_PriceRank, float]]]
) -> None:
    """Set each observation's `priceGbp` / `priceEur` and `rrp` hint from its best-ranked claims.

    Decided once every row is read, like `archived`, because a price is a dated fact and a
    first-wins merge kept the OLDEST: GW's weekly China Order Forms restate every yuan RRP, and the
    first one read (03.08.2026) predates the September 2026 price change. Of the 2,209 products the
    forms price, 1,741 have a newest RRP in force other than that first form's (measured over the
    41 listed spreadsheets, 2026-12-20).
    """
    for key, held in claims.items():
        observation = observations.get(key)
        if observation is None:
            continue
        rrp = {target[4:]: value for target, (_rank, value) in held.items() if target.startswith("rrp.")}
        for field in ("priceGbp", "priceEur"):
            if field in held:
                setattr(observation, field, held[field][1])
        if rrp:
            observation.hints["rrp"] = dict(sorted(rrp.items()))


def _merge(existing: Observation, fresh: Observation) -> Observation:
    """Fold a second row for the same product code into the observation already built for it.

    The same code legitimately appears in several workbooks -- the InsertDelete register lists it,
    and the current Trade Direct Range prices it -- and the naive last-wins dict assignment threw
    data away in both directions: `priceGbp` only exists on the Trade Direct Range rows, so
    whichever workbook happened to sort last (InsertDelete, having no price column) blanked it.

    Rules:
    - **Scalars: first non-null wins.** A later row must never overwrite a populated field with
      `None`. Where both are populated the earlier value is kept, so behaviour does not depend on
      filename sort order -- and the price lists, applied after every other workbook, only fill.
    - **`hints` merge**, so an SSC code from one sheet and a trade category from another both
      survive -- a LIST hint (`sheets`) is unioned, so every tab a product was seen on is kept,
      and a DICT hint (`rrp`) is merged key by key, the earlier value winning.

    `archived` is deliberately NOT decided here -- see `_withdrawals`. It cannot be a pairwise
    fold: it depends on the register's dates and on which kinds of sheet list the code.
    """
    merged = existing.model_copy(deep=True)
    for field in ("name", "sku", "ean", "priceGbp", "priceUsd", "priceEur", "url", "imageUrl"):
        if getattr(merged, field, None) is None:
            setattr(merged, field, getattr(fresh, field, None))
    for key, value in fresh.hints.items():
        current = merged.hints.get(key)
        if isinstance(value, list) and isinstance(current, list):
            merged.hints[key] = [*current, *(v for v in value if v not in current)]
        elif isinstance(value, dict) and isinstance(current, dict):
            merged.hints[key] = dict(sorted({**value, **current}.items()))
        else:
            merged.hints.setdefault(key, value)
    return merged


# Register events that START a code (it entered the range, or a code change moved a product onto
# it) and that STOP one (it left the range, or a code change moved the product off it).
_START_EVENTS = ("insert", "recode-to")
_STOP_EVENTS = ("delete", "recode-from")


def _withdrawals(events: list[dict], undated_deletions: set[str]) -> dict[str, str]:
    """Unit codes the register withdrew, each with the date of its latest withdrawal.

    Withdrawn means the latest stop is later than the latest start. Starts are `insert`, the new
    side of a `recode` and `recode-to`; stops are `delete`, the old side of a `recode` (only when
    the two codes differ, which `_register_events` guarantees) and `recode-from`. Pack lines count
    for their unit code. The events are the ones the sidecar holds, already dated no later than the
    run. A Deletions row with no date (older extracts only) is a stop before every dated start
    (date ""), so it withdraws only a code that nothing ever started.

    This is the rule the paint roster applies (spec #252 section 1.6). Until 2026-12-20 the
    decision was made per sheet title, and every sheet but Insertions, Deletions and Code Changes
    counted as a current listing -- including the April 2025 unit-barcode list, so 203 codes the
    register had withdrawn came out live; and a code change's old side withdrew nothing, so 62
    more did (measured over the 41 listed spreadsheets).
    """
    starts: dict[str, str] = {}
    stops: dict[str, str] = {}

    def note(table: dict[str, str], code: object, date: str) -> None:
        if isinstance(code, str) and code and date > table.get(code, ""):
            table[code] = date

    for event in events:
        kind, date = event.get("event"), str(event.get("date") or "")
        if kind in _START_EVENTS:
            note(starts, event.get("unitCode"), date)
        elif kind in _STOP_EVENTS:
            note(stops, event.get("unitCode"), date)
        elif kind == "recode":
            note(starts, event.get("unitCode"), date)
            note(stops, event.get("oldUnitCode"), date)
    withdrawn = {code: stopped for code, stopped in stops.items() if stopped > starts.get(code, "")}
    for code in undated_deletions:
        if code not in starts and code not in withdrawn:
            withdrawn[code] = ""
    return withdrawn


def _is_archived(code: str, withdrawals: dict[str, str], listed: dict[str, str]) -> bool:
    """Withdrawn by the register, and not listed again by a listing dated AFTER the withdrawal.

    A listing dated the day of the withdrawal does not override it: GW uploads each weekly China
    Order Form days before the Monday it is dated (03.08.2026 on 2026-07-31, 21.12.2026 on
    2026-12-18), so a form dated that day was drawn up before the withdrawal. An undated listing
    overrides nothing, since nothing shows it was made after the withdrawal.
    """
    if code not in withdrawals:
        return False
    return listed.get(code, _UNDATED) <= withdrawals[code]


def _mint_lineage_records(observations: dict[str, Observation], stats: dict[str, int]) -> None:
    """Give a RETIRED product code its own record when nothing else in the harvest observes it.

    GW's register asserts that a code existed and (usually) what its barcode was, but the trade
    sheets only LIST current codes -- so most retired codes have no row of their own and therefore
    no entity, no record, and no way for a scan of that old box to resolve. Measured 2026-07-30: 86
    such codes, 85 of them carrying a real barcode. Without this they are asserted and then lost,
    which is the exact failure the whole archival direction exists to stop.

    This is the first evidence in the pipeline DERIVED rather than observed, so it is deliberately
    narrow:

      * only when the code is claimed by exactly ONE surviving code -- a fan-out is either a
        regional split or a filler code, and neither is a 1:1 lineage fact;
      * only for a well-formed product code, so a stray barcode in a code column cannot mint a
        product;
      * never when the code is already observed -- a real row always wins, and because the key is
        the same, a later harvest that starts listing the code simply overwrites this record;
      * `archived=True`, so the existing lifecycle rule resolves it to `status: discontinued`
        rather than inventing a liveness claim.

    The name is the register row's own description, which describes the product as its SUCCESSOR is
    listed -- the two are the same product by the register's own assertion, but the record is marked
    `lineageDerived` so a consumer can tell a re-listed name from an observed one.
    """
    survivors: dict[str, set[str]] = {}
    seed: dict[str, tuple[Observation, dict]] = {}
    for observation in list(observations.values()):
        for entry in observation.hints.get("supersedes") or []:
            code = str(entry.get("productCode") or "")
            if not code:
                continue
            survivors.setdefault(code, set()).add(observation.key)
            seed.setdefault(code, (observation, entry))

    for code, (survivor, entry) in sorted(seed.items()):
        source_id = survivor.key.split(":", 1)[0]
        key = f"{source_id}:{code}"
        if key in observations:
            continue  # observed in its own right; the real row is the better record
        if len(survivors[code]) != 1:
            stats["lineage_records_ambiguous"] += 1
            continue
        if not (code.isdigit() and len(code) == _CODE_DIGITS):
            stats["lineage_records_malformed"] += 1
            continue
        hints: dict[str, object] = {"lineageDerived": True}
        if entry.get("changedOn"):
            hints["retiredOn"] = entry["changedOn"]
        observations[key] = Observation(
            key=key,
            manufacturer=survivor.manufacturer,
            name=survivor.name,
            sku=code,
            ean=entry.get("ean"),
            hints=hints,
            firstSeen=survivor.firstSeen,
            lastSeen=survivor.lastSeen,
            archived=True,
            extractor="gw-trade-sheets-lineage",
        )
        stats["lineage_records"] += 1
        if entry.get("ean"):
            stats["lineage_records_with_barcode"] += 1


def _attach_lineage(
    lineage: list[tuple[str, str, object, str | None, str | None]],
    observations: dict[str, Observation],
    stats: dict[str, int],
) -> None:
    """Fold collected `Code Changes` rows into `hints["supersedes"]` on the surviving observation.

    Two filters, both load-bearing:

    1. **Placeholder old-barcodes.** GW reuses a handful of filler values in the `Old Barcode`
       column across entirely unrelated products -- measured 2026-07-22: 14 such values, one of
       them (`5011921182312`) on 29 different rows. Asserting those would fabricate barcode links
       between unrelated products and trip the resolver's shared-EAN detection.

       The test is whether one old barcode is claimed by MORE THAN ONE distinct old product code
       -- NOT whether it occurs more than once. The InsertDelete register is cumulative, so every
       genuine pairing is restated in each generation of the workbook (measured live: 2,729 rows
       carrying a predecessor across 3 workbooks for 919 real edges). Counting raw occurrences
       therefore rejects EVERY barcode, which is exactly what happened before this was measured.
    2. **GS1 prefix gate** (`_clean_ean`), identical to the primary barcode column -- GW's 12-digit
       internal codes parse as valid UPC-A and must never be stored as barcodes.

    The hint is a LIST: a product re-coded more than once accumulates several predecessors, and a
    single-element list keeps that case from needing a shape change later. Sorted for determinism.
    """
    codes_per_barcode: dict[str, set[str]] = {}
    cleaned: list[tuple[str, str, str | None, str | None, str | None]] = []
    for key, old_code, raw_barcode, changed_on, _old_ssc in lineage:
        old_ean = _clean_ean(raw_barcode)
        cleaned.append((key, old_code, old_ean, changed_on, _old_ssc))
        if old_ean is not None:
            codes_per_barcode.setdefault(old_ean, set()).add(old_code)

    by_key: dict[str, dict[str, dict[str, str]]] = {}
    for key, old_code, old_ean, changed_on, old_ssc in cleaned:
        if old_ean is not None and len(codes_per_barcode[old_ean]) > 1:
            stats["lineage_placeholder_barcodes"] += 1
            old_ean = None
        entry: dict[str, str] = {"productCode": old_code}
        if old_ean is not None:
            entry["ean"] = old_ean
        if changed_on is not None:
            entry["changedOn"] = changed_on
        if old_ssc:
            entry["ssc"] = old_ssc
        # Dedup on the old code: the same renumbering is restated across workbook generations.
        # A later row carrying a usable barcode upgrades an earlier bare entry.
        existing = by_key.setdefault(key, {}).get(old_code)
        if existing is None or ("ean" not in existing and "ean" in entry):
            by_key[key][old_code] = entry

    for key, entries in by_key.items():
        observation = observations.get(key)
        if observation is None:
            # The surviving code produced no observation (no valid barcode of its own, or it was
            # dropped as unreleased). Nothing to hang the lineage on -- counted, not invented.
            stats["lineage_unmatched"] += len(entries)
            continue
        observation.hints["supersedes"] = [entries[code] for code in sorted(entries)]
        stats["lineage_links"] += len(entries)
        stats["lineage_with_barcode"] += sum(1 for e in entries.values() if "ean" in e)


# --- the register sidecar ----------------------------------------------------------------------

_REGISTER_EVENT_OF_KIND: dict[str, str] = {
    "register-insert": "insert",
    "register-delete": "delete",
    "code-changes": "recode",
}
REGISTER_EVENTS: tuple[str, ...] = ("insert", "delete", "recode", "recode-from", "recode-to")

# One register.jsonl row per (event, unit code, pack size, date, predecessor): each register
# generation restates the whole history, so this is what folds the restatements into one fact.
REGISTER_KEY: tuple[str, ...] = ("event", "unitCode", "packSuffix", "date", "oldUnitCode")
REGISTER_SORT: tuple[str, ...] = ("unitCode", "date", "event", "oldUnitCode", "packSuffix")

# The old side of a code change, renamed; `packSuffix` is the new side's alone (the dedupe key).
_OLD_SIDE_FIELDS: dict[str, str] = {
    "unitCode": "oldUnitCode",
    "packCode": "oldPackCode",
    "caseGtin": "oldCaseGtin",
    "ean": "oldEan",
    "ssc": "oldSsc",
}


def _blank(value: object) -> bool:
    return value is None or not _cell_text(value).strip()


def _cell_str(value: object) -> str | None:
    text = None if value is None else _cell_text(value).strip()
    return text or None


def _register_side(
    code: object, barcode: object, known: frozenset[str], stats: dict[str, int]
) -> dict[str, str] | None:
    """One side of a register row as `{unitCode, packCode?, packSuffix?, caseGtin? | ean?}`.

    A 13-digit code is a PACK code: the 11-digit unit code plus a 2-digit pack suffix (`06` for a
    six-pack; `03`, `10` and others for brushes and glue). Every paint row in every register is one,
    with a 14-digit case GTIN for a barcode -- which is why `_clean_ean` keeps them out of
    observations, and why they are kept here, where the unit code is what they are about. A 10- or
    11-digit code is a unit code, padded exactly as `_code` pads an observation's. Anything else is
    not a code (None). A case GTIN is kept only when its check digit holds AND it is the pack code
    plus that digit; a 13-digit barcode only through `_clean_ean`'s prefix gate.
    """
    text = re.sub(r"\s+", "", _cell_text(code))
    if not text.isdigit():
        return None
    if len(text) == 13:
        side = {"unitCode": text[:11], "packCode": text, "packSuffix": text[11:]}
    elif len(text) in (10, _CODE_DIGITS):
        side = {"unitCode": _code(text, known)}
    else:
        return None
    if not _blank(barcode):
        digits = re.sub(r"[^0-9]", "", _cell_text(barcode))
        if len(digits) == 14:
            if digits[:13] == side.get("packCode") and _gtin_check_ok(digits):
                side["caseGtin"] = digits
            else:
                stats["register_case_gtin_rejected"] += 1
        else:
            ean = _clean_ean(barcode)
            if ean is None:
                stats["register_barcode_rejected"] += 1
            else:
                side["ean"] = ean
    return side


def _fold_event(existing: dict, fresh: dict) -> dict:
    """Two rows for one register fact: the first-captured values win, `workbook` included -- the
    first register (in upload order) that stated the fact, exactly as the union sidecar keeps an
    existing line's values."""
    return {**fresh, **existing}


def _event_key(event: dict) -> tuple:
    return tuple(event.get(field) for field in REGISTER_KEY)


def _register_events(
    captured: list[tuple],
    known: frozenset[str],
    run_date: str,
    stats: dict[str, int],
) -> list[dict]:
    """Every dated register row as a lifecycle event, for the `register.jsonl` sidecar.

    PURE: it reads `captured` -- `(workbook, sheet, kind, row[, upload time])` rows -- and `known`
    and touches nothing else. Rows come from the three register kinds -- `insert` and `delete`
    from Insertions/Deletions, `recode` from Code Changes -- for EVERY product, the pack-code /
    case-GTIN rows included (see `_register_side`). The same events decide which observations are
    withdrawn (`_withdrawals`).

    - Dates are read day-first by `_as_date`; a row with no date, or a date after the run date
      (the same policy gate as an unreleased product), is dropped and counted. A run's pre-pass
      has already left out a row dated after the run (`_register_row_dated_after_run`).
    - A code change whose old and new codes are the same code is a restatement, not an event.
      The 25.09.2026 register holds 73,788 of them, not one with a different SS Code or barcode
      on its two sides (measured 2026-12-20).
    - A HALF-ROW -- old code blank, or new code blank -- is GW splitting one re-code across two
      lines (Fulgurite Copper 277 -> 370 on 2026-07-03). A new half and an old half pair into one
      `recode` when their `(date, SS Code)` holds exactly one of each. Any other half is kept as
      what it says on its own, never guessed into a pair: a new half is a `recode-to` (`unitCode`
      is the code that starts), an old half a `recode-from` (`unitCode` is the code that stops),
      each with its own side's barcode and SS Code. Measured 2026-12-20 over the four registers: 2
      pairs, and 83 distinct halves kept on their own (2 of them paint, both new-only).
    - Rows for one `REGISTER_KEY` fold into one event: first-captured values win (captured order is
      upload order, oldest first), so `workbook` names the first register that stated the fact.
    """
    try:
        today: _dt.date | None = _dt.date.fromisoformat(run_date)
    except (TypeError, ValueError):
        today = None
    events: dict[tuple, dict] = {}
    halves: dict[tuple, dict] = {}
    upload_rank: dict[str, int] = {}

    def add(store: dict[tuple, dict], key: tuple, event: dict) -> None:
        store[key] = _fold_event(store[key], event) if key in store else event

    for workbook, _sheet, kind, row, *_upload in captured:
        upload_rank.setdefault(workbook, len(upload_rank))
        event_type = _REGISTER_EVENT_OF_KIND.get(kind or "")
        if event_type is None:
            continue
        stats["register_rows"] += 1
        changed = _as_date(_first(row, "Date", "Change Date", "Effective Date"))
        if changed is None:
            stats["register_undated"] += 1
            continue
        if today is not None and changed > today:
            stats["register_future_dropped"] += 1
            continue
        base: dict[str, object] = {"event": event_type, "date": changed.isoformat(), "workbook": workbook}
        description = _cell_str(_first(row, "Description"))
        if description:
            base["description"] = description
        module = _cell_str(_first(row, "Module", "Trade range"))
        if module:
            base["module"] = module

        if event_type != "recode":
            if _blank(_first(row, "Product Code")):
                stats["register_no_code"] += 1
                continue
            side = _register_side(_first(row, "Product Code"), _first(row, "Barcode"), known, stats)
            if side is None:
                stats["register_bad_code"] += 1
                continue
            event = {**base, **side}
            ssc = _cell_str(_first(row, "SS Code"))
            if ssc:
                event["ssc"] = ssc
            add(events, _event_key(event), event)
            continue

        new_code = _first(row, "New Product Code")
        old_code = _first(row, "Old Product Code", "Old Code", "Previous Product Code")
        new_ssc = _cell_str(_first(row, "New SS Code"))
        old_ssc = _cell_str(_first(row, "Old SS Code", "Old SSC Code", "Old SSC"))
        if _blank(new_code) and _blank(old_code):
            stats["register_no_code"] += 1
            continue
        if _blank(new_code) or _blank(old_code):
            is_new = not _blank(new_code)
            side = (
                _register_side(new_code, _first(row, "New Barcode"), known, stats)
                if is_new
                else _register_side(old_code, _first(row, "Old Barcode"), known, stats)
            )
            if side is None:
                stats["register_bad_code"] += 1
                continue
            # A half carries its OWN side's SS Code; GW leaves the other side's column filled on
            # some halves, which is what pairing falls back on.
            own_ssc = new_ssc if is_new else old_ssc
            pair_ssc = own_ssc or (old_ssc if is_new else new_ssc)
            half = {**base, "event": "recode-to" if is_new else "recode-from", **side}
            if own_ssc:
                half["ssc"] = own_ssc
            add(halves, (*_event_key(half), pair_ssc), {**half, "pairSsc": pair_ssc})
            continue
        new_side = _register_side(new_code, _first(row, "New Barcode"), known, stats)
        old_side = _register_side(old_code, _first(row, "Old Barcode"), known, stats)
        if new_side is None or old_side is None:
            stats["register_bad_code"] += 1
            continue
        if (new_side["unitCode"], new_side.get("packCode")) == (old_side["unitCode"], old_side.get("packCode")):
            stats["register_identity_dropped"] += 1
            continue
        event = {**base, **new_side, **{_OLD_SIDE_FIELDS[k]: v for k, v in old_side.items() if k in _OLD_SIDE_FIELDS}}
        if new_ssc:
            event["ssc"] = new_ssc
        if old_ssc:
            event["oldSsc"] = old_ssc
        add(events, _event_key(event), event)

    groups: dict[tuple, list[dict]] = {}
    for half in halves.values():
        groups.setdefault((half["date"], half["pairSsc"]), []).append(half)
    for (_date, ssc), group in sorted(groups.items(), key=lambda item: (item[0][0], item[0][1] or "")):
        news = [h for h in group if h["event"] == "recode-to"]
        olds = [h for h in group if h["event"] == "recode-from"]
        if ssc is None or len(news) != 1 or len(olds) != 1:
            for half in group:
                stats["register_half_rows_unpaired"] += 1
                single = {k: v for k, v in half.items() if k != "pairSsc"}
                add(events, _event_key(single), single)
            continue
        new_half, old_half = news[0], olds[0]
        if (new_half["unitCode"], new_half.get("packCode")) == (old_half["unitCode"], old_half.get("packCode")):
            stats["register_identity_dropped"] += 1
            continue
        event = {k: v for k, v in new_half.items() if k != "pairSsc"}
        event["event"] = "recode"
        for key, renamed in _OLD_SIDE_FIELDS.items():
            if key in old_half:
                event[renamed] = old_half[key]
        for key in ("description", "module"):
            if key not in event and key in old_half:
                event[key] = old_half[key]
        # Both halves stated it; the earlier upload is the first register that did.
        event["workbook"] = min((new_half["workbook"], old_half["workbook"]), key=upload_rank.__getitem__)
        stats["register_half_rows_paired"] += 2
        add(events, _event_key(event), event)

    stats["register_events"] = len(events)
    for event in events.values():
        stats[_event_stat(event["event"])] += 1

    def order(event: dict) -> tuple:
        return tuple("" if event.get(f) is None else str(event[f]) for f in REGISTER_SORT)

    return sorted(events.values(), key=order)


def _event_stat(event: str) -> str:
    """The stats key counting one event type (`register_events_recode_from`)."""
    return "register_events_" + event.replace("-", "_")


# --- the inventory sidecar ---------------------------------------------------------------------

# A header cell naming a barcode column. An unrecognised sheet with one holds barcodes nothing
# reads, which is the only unread sheet a person must look at.
_BARCODE_HEADER_RE = re.compile(r"(?i)\b(barcode|ean|gtin)s?\b|条码|条形码")
_INVENTORY_KEYS = ("fileName", "fileUrl", "date", "status")


def inventory_problems(entries: list[dict] | None) -> list[str]:
    """What the repo-data tripwire refuses in a committed `inventory.yaml`, one line per problem.

    - an unrecognised sheet whose header names a barcode column (Barcode / EAN / GTIN / 条码 /
      条形码): barcodes nothing reads;
    - an `error` whose reason is a parse failure: a workbook that downloaded but could not be read.
      A failed download is only reported -- the next run retries it;
    - a `parsed` spreadsheet with no recognised sheet;
    - a malformed entry: a missing key, a status outside `INVENTORY_STATUSES`, a sheet without a
      kind or with a state outside `SHEET_STATES`.

    A planogram, a packaging list or any other unrecognised sheet without a barcode column is
    listed and passes: each is something to look at, not a reason to hold the data back.
    """
    problems: list[str] = []
    for entry in entries or []:
        if not isinstance(entry, dict):
            problems.append(f"malformed entry {entry!r}")
            continue
        name = entry.get("fileName") or entry.get("fileUrl") or "?"
        missing = [key for key in _INVENTORY_KEYS if not entry.get(key)]
        if missing:
            problems.append(f"{name}: malformed entry, missing {', '.join(missing)}")
        status = entry.get("status")
        if status not in INVENTORY_STATUSES:
            problems.append(f"{name}: status {status!r} is not one of {', '.join(INVENTORY_STATUSES)}")
            continue
        sheets = entry.get("sheets") or {}
        if not isinstance(sheets, dict):
            problems.append(f"{name}: malformed entry, sheets is not a map")
            continue
        recognised = False
        for title, sheet in sheets.items():
            if not isinstance(sheet, dict) or not sheet.get("kind") or sheet.get("state") not in SHEET_STATES:
                problems.append(f"{name}: malformed sheet {title!r}: {sheet!r}")
                continue
            if sheet["kind"] != UNRECOGNISED:
                recognised = True
                continue
            barcode_columns = [cell for cell in sheet.get("header") or [] if _BARCODE_HEADER_RE.search(str(cell))]
            if barcode_columns:
                problems.append(
                    f"{name}: sheet {title!r} has barcode columns nothing reads ({', '.join(barcode_columns)})"
                )
        if status == "error" and str(entry.get("reason") or "").startswith(_PARSE_FAILED):
            problems.append(f"{name}: {entry['reason']}")
        elif status == "parsed" and not recognised:
            problems.append(f"{name}: parsed, but no sheet has a known kind")
    return problems


def gw_trade_sheets_strategy(
    descriptor: SourceDescriptor,
    client: PoliteClient,
    cursor: dict,
    context: AcquireContext,
) -> StrategyResult:
    try:
        import openpyxl
    except ImportError as exc:  # pragma: no cover - dependency is declared in pyproject
        raise RuntimeError(
            f"{descriptor.id}: openpyxl is required to parse GW trade workbooks "
            "(`uv sync` in tools/acquisition)"
        ) from exc

    stats = {
        "workbooks": 0,
        "rows": 0,
        "emitted": 0,
        "skipped_no_ean": 0,
        "skipped_bad_prefix": 0,
        "skipped_unreleased": 0,
        # Rows of a listing or price list dated after the run (`_dated_after_run`).
        "skipped_dated_after_run": 0,
        # Snapshot lines whose sheet has no kind today: a live run would not read that sheet.
        "skipped_no_kind": 0,
        "parse_errors": 0,
        # 12-digit barcodes given their EAN check digit back (see _row_barcode), and how they
        # compare with the barcode another workbook already gave the same code.
        "ean_check_digit_rebuilt": 0,
        "ean_rebuilt_agrees": 0,
        "ean_rebuilt_differs": 0,
        # The price lists' unit rows (see _PRICE_KINDS); pack rows of the price lists and order
        # forms folded onto their unit (see _PACK_ROW_KINDS), pack rows whose unit no row observes
        # (listed as a count in the inventory's notes) and pack rows with another suffix.
        "price_unit_rows": 0,
        "pack_rows": 0,
        "pack_rows_without_unit": 0,
        "pack_rows_other_suffix": 0,
        # Re-coding lineage captured from `Code Changes` rows (see _attach_lineage).
        "lineage_links": 0,
        "lineage_with_barcode": 0,
        "lineage_placeholder_barcodes": 0,
        "lineage_unmatched": 0,
        # Archival records minted for retired codes nothing observes (see _mint_lineage_records).
        "lineage_records": 0,
        "lineage_records_with_barcode": 0,
        "lineage_records_ambiguous": 0,
        "lineage_records_malformed": 0,
        # What the listing held and what became of it (see _select_workbooks / _live_rows). All
        # zero on a replay, which reads no listing.
        "spreadsheets_seen": 0,
        "spreadsheets_duplicate": 0,
        "spreadsheets_unrecognised": 0,
        "spreadsheets_deferred": 0,
        "spreadsheets_error": 0,
        "sheets_unrecognised": 0,
        # The register sidecar (see _register_events).
        "register_rows": 0,
        "register_events": 0,
        **{_event_stat(event): 0 for event in REGISTER_EVENTS},
        "register_undated": 0,
        # Register rows dated after the run: the pre-pass captures none of them.
        "register_future_dropped": 0,
        "register_no_code": 0,
        "register_bad_code": 0,
        "register_identity_dropped": 0,
        "register_half_rows_paired": 0,
        "register_half_rows_unpaired": 0,
        "register_case_gtin_rejected": 0,
        "register_barcode_rejected": 0,
    }

    base_url = descriptor.baseUrl or "https://trade.games-workshop.com"
    scope = descriptor.scope
    # scope.manufacturer is the vendor NAME ("Games Workshop"); observations must carry the
    # taxonomy SLUG ("games-workshop"). Resolving through manufacturer_for_vendor is what makes
    # these rows join the existing GW entities -- emitting the raw name instead silently mints a
    # parallel 10th manufacturer and duplicates the whole GW catalog (measured: +7,999 products
    # and +7,157 conflicts on a resolve). Same mechanism as algolia.py/woo.py's pinned sources.
    manufacturer_name = str(scope.get("manufacturer") or "Games Workshop")
    manufacturer = context.taxonomy.manufacturer_for_vendor(manufacturer_name)
    if manufacturer is None:
        raise ValueError(
            f"{descriptor.id}: scope.manufacturer {manufacturer_name!r} is not a known vendor name "
            "in data/catalog/taxonomy/manufacturers.yaml (it must be a name/vendorName, not a slug)"
        )
    resources_path = str(scope.get("resourcesPath") or "/resources/")
    countries = [int(c) for c in (scope.get("countries") or [220])]  # type: ignore[union-attr]
    for retired in ("filePatterns", "excludeTitlePatterns"):
        if scope.get(retired) is not None:
            raise ValueError(
                f"{descriptor.id}: scope.{retired} is retired -- every spreadsheet in the listing is "
                "downloaded and judged by its sheets; what is published from them is decided in "
                "gw_trade_sheets.py"
            )

    # Durability (phase 6): the workbooks are a LIVE third-party surface -- they rotate, get
    # re-uploaded under new names, and the `Code Changes` register is cumulative only for as long
    # as GW chooses to keep restating old rows. Every live run therefore writes a normalized
    # extract of exactly the columns this module reads, and `--from-snapshot` re-parses that
    # extract with no network at all. Re-deriving lineage must not depend on a 35-minute scrape of
    # someone else's site staying available.
    snapshot_path = (context.snapshot_dir / "sheets.jsonl") if context.snapshot_dir else None
    inventory: dict[str, dict] = {}
    if context.from_snapshot:
        if snapshot_path is None:
            raise ValueError(f"{descriptor.id}: --from-snapshot needs a data root to read from")
        source_rows = _snapshot_rows(snapshot_path, stats)
    else:
        nonce = _scrape_nonce(client, base_url, resources_path)
        assets = _enumerate_assets(client, base_url, nonce, countries)
        workbooks, inventory = _select_workbooks(assets)
        if context.budget is not None:
            for url, _asset in workbooks[context.budget:]:
                inventory[url].update(status="deferred", reason=f"beyond --budget {context.budget}")
            workbooks = workbooks[: context.budget]
        source_rows = _live_rows(client, workbooks, stats, openpyxl.load_workbook, inventory)
    # PRE-PASS. The after-run policy gates run here rather than in the main loop so the snapshot
    # and the `known` code set are built from exactly the same rows on a live run and on a replay
    # -- otherwise a row dated after the run would contribute a code live but not offline, and the
    # two would stop agreeing. `known` is what stops _code inventing a product code (see its
    # docstring).
    run_date = context.run_date
    captured: list[tuple[str, str, str | None, dict, str]] = []
    known_codes: set[str] = set()
    for workbook_name, sheet_title, kind, row, uploaded in source_rows:
        stats["rows"] += 1
        if _release_date_is_future(row, run_date):
            # Not captured: a row dated after the run is not published, in evidence or in the
            # snapshot. The next live run picks the product up once it ships.
            stats["skipped_unreleased"] += 1
            continue
        if _dated_after_run(kind, workbook_name, sheet_title, uploaded, run_date):
            # Not captured either, whatever the row says: nothing from a workbook dated after the
            # run is published, in evidence or in the snapshot, before its date. The first run on
            # or after that date takes it.
            stats["skipped_dated_after_run"] += 1
            continue
        if _register_row_dated_after_run(kind, row, run_date):
            # Not captured: a register row dated after the run says what changes on a day that has
            # not come. The first run on or after that day takes it.
            stats["register_future_dropped"] += 1
            continue
        extracted = _extract(row, kind)
        if kind in _PRICE_KINDS and _new_prices_month(workbook_name, run_date) is None:
            # A price-change file read before the month its new prices apply from: its current
            # prices are in force, and its new ones are dated after the run, so neither the
            # observations nor the snapshot take them. The first run in that month reads them.
            for _target, _current, new in _RETAIL_PRICES.get(kind, ()):
                if new is not None:
                    extracted.pop(new, None)
        captured.append((workbook_name, sheet_title, kind, extracted, uploaded))
        raw_code = _row_code(row)
        if raw_code is not None and raw_code.isdigit() and len(raw_code) == _CODE_DIGITS:
            known_codes.add(raw_code)
    known = frozenset(known_codes)

    # The register's events come first: they decide `archived` (_withdrawals) as well as filling
    # the sidecar, so the two never disagree.
    register_events = _register_events(captured, known, run_date, stats)
    undated_deletions: set[str] = set()

    observations: dict[str, Observation] = {}
    # The newest date each code was listed on (`_LISTING_KINDS`, `_listing_date`).
    listed: dict[str, str] = {}
    # (surviving observation key, old product code, raw old barcode) from `Code Changes` rows.
    # Collected here and resolved AFTER every workbook is parsed, because the placeholder filter
    # below can only be applied once all occurrences of an old barcode have been counted.
    lineage: list[tuple[str, str, object, str | None, str | None]] = []
    # Pack rows whose unit no row observes, per workbook (the inventory's notes).
    orphan_packs: dict[str, int] = {}
    # Every retail price a row states, by observation key and target (`_decide_prices`).
    price_claims: dict[str, dict[str, tuple[_PriceRank, float]]] = {}

    def note_listing(kind: str, workbook_name: str, sheet_title: str, code: str) -> None:
        # No listing dated after the run gets here: the pre-pass captures none of its rows
        # (`_dated_after_run`), so it keeps nothing current until its week begins.
        if kind in _LISTING_KINDS:
            listed[code] = max(listed.get(code, _UNDATED), _listing_date(workbook_name, sheet_title))

    def claim_prices(kind: str, workbook_name: str, sheet_title: str, row: dict, key: str, uploaded: str) -> None:
        rank = _price_rank(kind, workbook_name, sheet_title, uploaded, run_date)
        if rank is not None:
            _claim_prices(price_claims, key, rank, _row_prices(row, kind, workbook_name, run_date))

    def add_unit(
        workbook_name: str, sheet_title: str, kind: str, row: dict, code: object, name: object, uploaded: str
    ) -> None:
        if kind in _PRICE_KINDS:
            stats["price_unit_rows"] += 1
        raw_barcode = _first(row, *_BARCODE_COLUMNS)
        ean, rebuilt = _row_barcode(raw_barcode)
        if ean is None:
            if raw_barcode is None:
                stats["skipped_no_ean"] += 1
            else:
                stats["skipped_bad_prefix"] += 1
            return

        sku = _code(code, known)
        key = f"{descriptor.id}:{sku}"
        existing = observations.get(key)
        hints = _row_hints(row, sheet_title, str(name), kind)
        hints.update(_pack_hints(sku, _first(row, *_PACK_CODE_COLUMNS), _first(row, *_CASE_GTIN_COLUMNS)))
        if rebuilt:
            stats["ean_check_digit_rebuilt"] += 1
            if existing is None or existing.ean is None:
                # the observation's barcode IS the rebuilt one; otherwise another workbook's stands
                hints["eanCheckDigit"] = "rebuilt"
            elif existing.ean == ean:
                stats["ean_rebuilt_agrees"] += 1
            else:
                stats["ean_rebuilt_differs"] += 1

        # Re-coding lineage: this row says "old code -> this code". Recorded against
        # the SURVIVING key and resolved after the whole harvest (see below). A row
        # whose old code equals its new code is a no-op, not a supersession.
        old_code, old_barcode, changed_on, old_ssc = _predecessor(row, run_date, known)
        if old_code is not None and old_code != sku:
            lineage.append((key, old_code, old_barcode, changed_on, old_ssc))

        fresh = Observation(
            key=key,
            manufacturer=manufacturer,
            name=str(name).strip(),
            sku=sku,
            ean=ean,
            hints=hints,
            firstSeen=run_date,
            lastSeen=run_date,
            # Provisional; decided from the register once every workbook is parsed.
            archived=False,
            extractor="gw-trade-sheets",
        )
        observations[key] = fresh if existing is None else _merge(existing, fresh)
        claim_prices(kind, workbook_name, sheet_title, row, key, uploaded)
        note_listing(kind, workbook_name, sheet_title, sku)
        if kind == "register-delete" and _as_date(_first(row, "Date", "Change Date", "Effective Date")) is None:
            undated_deletions.add(sku)
        stats["emitted"] += 1

    def add_pack(
        workbook_name: str, sheet_title: str, kind: str, row: dict, pack: str, name: object, uploaded: str
    ) -> bool:
        """Fold a pack row onto its unit's observation; False when no row observes the unit."""
        unit = pack[:_CODE_DIGITS]
        key = f"{descriptor.id}:{unit}"
        existing = observations.get(key)
        if existing is None:
            return False
        hints = _row_hints(row, sheet_title, str(name), kind)
        hints.update(_pack_hints(unit, pack, _first(row, "Barcode", *_CASE_GTIN_COLUMNS)))
        observations[key] = _merge(existing, existing.model_copy(update={"hints": hints}))
        if kind in _UNIT_PRICED_PACK_KINDS:
            claim_prices(kind, workbook_name, sheet_title, row, key, uploaded)
        note_listing(kind, workbook_name, sheet_title, unit)
        return True

    unit_rows: list[tuple[str, str, str, dict, object, object, str]] = []
    pack_rows: list[tuple[str, str, str, dict, str, object, str]] = []
    for workbook_name, sheet_title, kind, row, uploaded in captured:
        if kind is None:
            stats["skipped_no_kind"] += 1
            continue
        code = _first(row, *_CODE_COLUMNS)
        name = _row_name(row, kind)
        if code is None or name is None:
            continue
        digits = _digits(code) if kind in _PACK_ROW_KINDS else None
        pack = digits if digits is not None and len(digits) == 13 else _clipped_pack(digits, row)
        if pack is not None:
            if pack[_CODE_DIGITS:] not in _PACK_ROW_SUFFIXES:
                stats["pack_rows_other_suffix"] += 1
                continue
            stats["pack_rows"] += 1
            pack_rows.append((workbook_name, sheet_title, kind, row, pack, name, uploaded))
        else:
            unit_rows.append((workbook_name, sheet_title, kind, row, code, name, uploaded))

    # The price lists rank below every other workbook, so their rows come last and only fill:
    # `_merge` is first-wins, so within a tier the workbook first in `file_url` order keeps a
    # product's name and other scalars. A pack row mints nothing, so it folds once its unit is
    # observed: an order form's pack row right after the unit rows of every other workbook, or,
    # when only a price list observes its unit, after the price lists' unit rows. Prices and
    # `archived` do not follow this order: both are decided from dates once every row is read
    # (`_decide_prices`, `_is_archived`). The order breaks only a tie of equal price ranks, such as a
    # unit row and its own pack row on one price list, where the unit row's price stands.
    def by_tier(rows: list, price_lists: bool) -> list:
        return [item for item in rows if (item[2] in _PRICE_KINDS) is price_lists]

    for item in by_tier(unit_rows, False):
        add_unit(*item)
    waiting = [item for item in by_tier(pack_rows, False) if not add_pack(*item)]
    for item in by_tier(unit_rows, True):
        add_unit(*item)
    for item in waiting + by_tier(pack_rows, True):
        if not add_pack(*item):
            # A pack row alone mints no unit: its unit code is attested by nothing else here.
            stats["pack_rows_without_unit"] += 1
            orphan_packs[item[0]] = orphan_packs.get(item[0], 0) + 1
    _decide_prices(observations, price_claims)

    # Refresh the committed extract only on a live run -- a `--from-snapshot` parse must never
    # rewrite the file it just read (a budgeted or partly-failed replay would truncate it).
    if snapshot_path is not None and not context.from_snapshot:
        _write_snapshot(snapshot_path, captured)
        stats["snapshot_rows"] = len(captured)

    withdrawals = _withdrawals(register_events, undated_deletions)
    for observation in observations.values():
        observation.archived = _is_archived(str(observation.sku), withdrawals, listed)
    stats["discontinued"] = sum(1 for o in observations.values() if o.archived)
    # Withdrawn by the register but listed again after the withdrawal: kept current.
    stats["withdrawn_relisted"] = sum(1 for o in observations.values() if o.sku in withdrawals and not o.archived)

    _attach_lineage(lineage, observations, stats)
    # After the lineage hints exist, and after `archived` has been decided -- a minted record sets
    # its own `archived=True` and must not be overwritten by that pass.
    _mint_lineage_records(observations, stats)

    # The runner writes the sidecars only once the contract has passed.
    sidecars = {
        "register.jsonl": Sidecar(rows=register_events, mode="union-jsonl", key=REGISTER_KEY, sort=REGISTER_SORT)
    }
    if not context.from_snapshot:
        for url, entry in inventory.items():
            orphans = orphan_packs.get(entry["fileName"])
            if orphans:
                entry["notes"] = [
                    f"{orphans} pack rows name a unit code no other row observes; a pack row alone "
                    "mints no observation"
                ]
        entries = list(inventory.values())  # file_url order, as _select_workbooks built it
        stats["spreadsheets_seen"] = len(entries)
        for status in ("duplicate", "unrecognised", "deferred", "error"):
            stats[f"spreadsheets_{status}"] = sum(1 for e in entries if e.get("status") == status)
        sidecars["inventory.yaml"] = Sidecar(rows=entries, mode="replace-yaml", header=_INVENTORY_HEADER)

    return StrategyResult(
        observations=list(observations.values()),
        # Never a population census: a budgeted slice of workbooks must not drive liveness.
        full_sweep=False,
        stats=stats,
        cursor=cursor,
        sidecars=sidecars,
    )


STRATEGIES["gw-trade-sheets"] = gw_trade_sheets_strategy
