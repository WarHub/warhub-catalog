"""Generate data/paints/rosters/<brandSlug>.yaml: the GW paint roster, built from GW's own evidence,
with the barcodes shops state for GW's pots.

One file per GW paint brand: `citadel-colour` (the former brand, renamed on 2026-03-06) and
`warhammer-colour` (its successor, which holds the 2026 relabelled pots and Tone Pro). Each lists
every paint RELEASE GW's evidence attests, with its codes, barcodes, dates, status and lineage. The
paint tool's `--rosters` mode takes a roster brand's records from here instead of from the Arcturus
upstream (issue #252).

**A pure, deterministic function of committed evidence, and nothing else.** GW's own decides which
releases there are and everything about them:

- `data/evidence/products/mfr-gw-trade/observations.jsonl`: one row per GW product code, from GW's
  trade spreadsheets (registers, unit-barcode lists, the Warhammer Colour code map, the Tone Pro
  codes workbook, price lists);
- `data/evidence/products/mfr-gw-trade/register.jsonl`: every dated insert, delete and code change
  GW's InsertDelete registers state;
- `data/evidence/products/mfr-gw-webstore-paints/observations.jsonl`: the weekly warhammer.com
  paint roster.

GW's trade files begin in 2020. The pages of its former webstore, archived from 2014 to 2019
(`arc-gw-webstore`), give the codes and the pots there were before (**Archived pots** below).

GW publishes no barcode for many of the pots it no longer sells, nor for a pot's second print. The
shops that sold them do, so every other product ledger's GW rows with a barcode are read for that
barcode alone (**Shops' barcodes** below), less what `rejectEans` in data/catalog/matches.yaml
disbelieves.

It never reads data/paints/brands/** (data-ci.yml: no test may require the paint and product
pipelines to agree), the network or the clock, so two runs over the same evidence write the same
bytes. An absent input degrades rather than fails: with no storefront evidence every release that
is not withdrawn is `current` on trade evidence (status rule 5), and with no register there are no
dates and only the trade rows' `archived` flags withdraw anything.

Run by hand from the repo root, or after carry-over in catalog-acquire's integrate job:
`uv run --with pyyaml python tools/acquisition/scripts/gen_gw_paint_roster.py [--data DIR]`

## The rules (each is measured on the 2026-12-20 evidence; the numbers are in the commit message)

**SKU universe.** Every 11-digit unit code whose GW short code (SSC) has a paint prefix
(`PAINT_SSC_PREFIXES`) in a trade observation, a register event, a trade `supersedes` entry, or a
storefront row (whose SSC comes from the trade evidence of the same code). A suffixed SSC
(`62-25-99`) is its colour's (`62-25`): the code is a variant of that colour, not a lineage.

**Set.** Tone Pro when the SSC prefix says so, the code is a row of the Tone Pro codes workbook, the
trade description carries Tone Pro's `TN:` label, or the storefront files it under Tone Pro.
Otherwise the SKU's own range statements decide (`_set_statements`: the storefront's paint type,
the trade category `Paint - WH Colour - <Range>`, the description's range label), and only a SKU
that states none falls back to its SSC prefix. The SSC prefix alone cannot decide: Hexwraith Flame
and Nighthaunt Gloom kept their Technical SSCs (27-20, 27-19) when they moved to Contrast in 2022.

**Brand.** `warhammer-colour` when the code is a new SKU of the Warhammer Colour code map, a row of
the Tone Pro codes workbook (Tone Pro is a set of that brand), or a trade or register description
of it carries the 2026 label's region (`_LABEL_REGION_RE`); otherwise `citadel-colour`.

**Release.** `(brand, ssc, set, volumeMl)`; `releaseKey = gw:<ssc>/<slug(set)>/<volume>ml`, and
`lineage = gw:<ssc>`. A SKU with no attested volume joins the only release of its
`(brand, ssc, set)`; it is refused when that group has several. When no SKU of the group states a
volume, the group is one release whose key has no volume segment (`gw:<ssc>/<slug(set)>`).

**Region** (`_region`): the code prefix (`56` JUC, `80` ROE), GW's `Type` on a code-map row, or the
code's own descriptions (the 2026 label, a bracketed regional edition); never a code change's.

**Listed SKU** (`_listing`): a storefront row lists its pimKey, or the code pair its tile shows
when GW's evidence links that pair to the pimKey.

**Status** (first rule that applies; `_status`): listed on the latest storefront sweep -> current
(gw-storefront); every SKU withdrawn on the register, or a register that ends with a withdrawal and
no trade row left -> discontinued (superseded | gw-register); every SKU's trade row archived, or a
range that is on GW's order forms without the release (`_left_off_the_forms`) -> discontinued
(superseded | gw-trade); listed within the storefront grace period
(missStreak 1-2) -> current (gw-storefront); a code-map SKU that was never on sale -> upcoming
(gw-code-map); storefront evidence exists and the release is not listed -> suspected-discontinued
(absent-from-gw-storefront); otherwise current (gw-trade).

**Shops' barcodes** (`_shop_barcodes`): a shop that states a pot's hobby number (GW's SSC) beside its
barcode says which paint the barcode is. The product catalog's shops do, and so does the shelf of old
pots read into data/paints/stores/citadel-colour.yaml. The Citadel pot and the Warhammer Colour one share the
number, and GW's barcodes rise with time: up to the last one GW gives the Citadel pot it is that pot,
from the first one GW gives the other it is the other, and in between there is no telling.

**Archived pots** (`_archived_pots`): a page of the former webstore states a pot's code and name, and often
its range and size. The code goes to the one Citadel release they fit, and a pot that fits none is a
release of its own, discontinued (superseded | gw-trade: no trade file
lists it).

**Dates, codes, names, links**: `_dates`, `_codes_and_barcodes`, `_names` and `_supersession` say
how each is chosen, and what is reported instead of guessed.
"""
from __future__ import annotations

import argparse
import difflib
import json
import re
import sys
from collections.abc import Iterable
from dataclasses import dataclass, field
from pathlib import Path

REPO = Path(__file__).resolve().parents[3]
DEFAULT_DATA = REPO / "data"

# Pure pyyaml, like the other generators: warhub_acquisition/__init__.py holds only __version__
# yamlio imports only re/time/pathlib/yaml and ean nothing, so `uv run --with pyyaml` is enough.
sys.path.insert(0, str(REPO / "tools/acquisition/src"))
from warhub_acquisition.ean import canonical_ean  # noqa: E402
from warhub_acquisition.yamlio import dump_yaml, read_yaml  # noqa: E402

# The evidence this script reads, by source id. tests/test_repo_data.py counts a paint source
# listed here as consumed (it reaches data/paints/ through the roster, not through a harvest bridge).
EVIDENCE_SOURCES: tuple[str, ...] = ("mfr-gw-trade", "mfr-gw-webstore-paints")
TRADE_SOURCE, STOREFRONT_SOURCE = EVIDENCE_SOURCES
# GW's former webstore, off the Internet Archive. Its rows are products first; the pots among them are
# read here for their codes.
ARCHIVE_SOURCE = "arc-gw-webstore"

CITADEL = "citadel-colour"
WARHAMMER = "warhammer-colour"
BRANDS: dict[str, str] = {CITADEL: "Citadel Colour", WARHAMMER: "Warhammer Colour"}

ROSTERS_DIR = Path("paints") / "rosters"
MATCHES = Path("catalog") / "matches.yaml"
SHELF = Path("paints") / "stores" / "citadel-colour.yaml"
MANUFACTURER = "games-workshop"
HEADER = (
    "# Generated by tools/acquisition/scripts/gen_gw_paint_roster.py from GW evidence, and the barcodes\n"
    "# shops state for GW's pots (shopBarcodes). Do not edit:\n"
    "# correct the evidence or data/paints/overrides.yaml instead.\n"
)

TONE_PRO = "Tone Pro"
# GW short-code (SSC) prefix -> set. Measured 2026-12-20 over every trade and register row whose
# description names a paint, a spray or a medium: these nine prefixes, and nothing else (Glaze,
# Texture and Foundation left no SSC family in the 2020-2026 data; textures are Technical, 27-).
# 60 and 80 are paint SETS (product catalog), 63 brushes, 66 tools.
PAINT_SSC_PREFIXES: dict[str, str] = {
    "20": TONE_PRO,
    "21": "Base",
    "22": "Layer",
    "23": "Dry",
    "24": "Shade",
    "27": "Technical",
    "28": "Air",
    "29": "Contrast",
    "62": "Spray",
}
SETS: frozenset[str] = frozenset(PAINT_SSC_PREFIXES.values())

# A trade description's leading range label -> set, measured 2026-12-20 on every paint row: the
# pre-2026 `BASE:` / `LAYER:` / ... and the 2026 label's `B:` / `L:` / `S:` / `C:` / `TE:` / `A:` /
# `TN:`, plus one `T:` (Blood for the Blood God). Dry rows and every spray carry no label at all.
DESCRIPTION_RANGES: dict[str, str] = {
    "TN": TONE_PRO,
    "B": "Base",
    "BASE": "Base",
    "L": "Layer",
    "LAYER": "Layer",
    "S": "Shade",
    "SHADE": "Shade",
    "C": "Contrast",
    "CONTRAST": "Contrast",
    "T": "Technical",
    "TE": "Technical",
    "TECHNICAL": "Technical",
    "A": "Air",
    "AIR": "Air",
    "DRY": "Dry",
}
_DESCRIPTION_RANGE_RE = re.compile(r"^\s*([A-Za-z]+)\s*:")
# The range GW's April 2025 unit-barcode list gives a paint. It names the brand `WH Colour` a year
# before the rebrand, on Citadel codes too, so it states a range and never a brand.
_TRADE_CATEGORY_RE = re.compile(r"^\s*(?:Paint - WH Colour - (?P<range>[A-Za-z ]+?)|(?P<spray>Spray) - .*)\s*$", re.I)

# The 2026 Warhammer Colour label states its region right after the pot size: `L: TUSKGOR FUR 12ML
# ROW X6`, `B: Ratskin Flesh 12Ml Juc X6`, Tone Pro's `TN: GNARLWOOD 1 12ML ROW` (926 descriptions of
# 743 codes, 2026-12-20). The 2020-2022 regional sprays say it in brackets instead -- `CHAOS BLACK
# SPRAY PAINT (UK/ROW) (6-PK)`, White Scar's `(6-PACK) (ROW)` -- and those are Citadel pots: a bare
# ROW token would have filed their 27 codes (53 descriptions) under Warhammer Colour.
_LABEL_REGION_RE = re.compile(r"\d\s*ML\s+(ROW|JUC)\b", re.I)
_BRACKET_REGIONS: tuple[tuple[re.Pattern[str], str], ...] = (
    (re.compile(r"\(\s*(?:UK\s*/\s*ROW|ROW)\s*\)", re.I), "ROW"),
    (re.compile(r"\(\s*(?:R\s*/\s*O\s+EUROPE|N\s*/\s*EUROPE|ROE)\s*\)", re.I), "ROE"),
)
CODE_PREFIX_REGIONS: dict[str, str] = {"56": "JUC", "80": "ROE"}
# Warhammer Community announced Citadel Colour's rename on 2026-03-06; GW's first Warhammer Colour
# code change is dated 2026-03-09. Used only to check the brand rule (`_report_brand_rule`).
REBRAND_ANNOUNCED = "2026-03-06"
_TRADE_TYPE_REGIONS: frozenset[str] = frozenset({"ROW", "JUC"})

_VOLUME_RE = re.compile(r"(\d{1,4})\s*ML\b", re.I)
_CODE_RE = re.compile(r"^\d{11}$")
_SSC_SHAPE_RE = re.compile(r"^\d{2}-\d{2,3}$")
# A paint SSC with a numeric suffix names its colour's SSC: GW's register gives Retributor Armour
# spray's 6-pack 99209999044 (deleted 2020-11-30) the SSC `62-25-99`, while its sibling codes keep the
# colour's own (99209999045 Mephiston Red `62-15`). It is the only paint SSC of that shape in the
# 2020-2026 data; other product families carry such suffixes often (`01-01-60`, `102-10-60`).
_SSC_SUFFIXED_RE = re.compile(r"^(\d{2}-\d{2,3})-\d+$")

# Both GW code maps -- the Warhammer Colour code map (`New SKU | Original SKU | Type | SSC ...`) and
# the Tone Pro codes workbook (`SKU | SSC | Product Description ...`) -- name their paint sheet
# `Paint` (the unit-barcode list says `Paints`). A code-map row is a code GW ASSIGNED, which is not
# evidence that it was ever sold. The rebrand map's rows are told apart by what only they carry:
# GW's `Type` (tradeType ROW/JUC) and the `Original SKU` (supersedes); measured 2026-12-20, 592
# rebrand-map rows carry both and the 152 Tone Pro workbook rows neither (`Sku.rebrand_new`).
CODE_MAP_SHEET = "Paint"
# A trade list that says what GW SELLS: the weekly China Order Form, whose sheets are named by their
# date. Measured 2026-12-20 on the trade evidence read from all 41 listed files: 537 paint unit codes
# carry one, among them the ROW codes of four Warhammer Colour releases (Nighthaunt Gloom, Mordant
# Earth, Ironjawz Yellow, Imperial Fist) that no register start, price list or storefront row shows.
_CURRENT_LIST_SHEET_RE = re.compile(r"^\d{2}\.\d{2}\.\d{4}$")

# Storefront rows still listed this many sweeps after they were last seen keep a release current: a
# grace period, like the paint ledger's threshold of 3.
STOREFRONT_GRACE_SWEEPS = 2

# The storefront's range prefixes (measured 2026-12-19: Dry, Spray and `Air Caste Thinner` carry
# none). Longest first, so `Technical Crackle:` is not read as `Technical:`.
STOREFRONT_PREFIXES: tuple[str, ...] = (
    "Technical Crackle",
    "Technical Texture",
    "Technical",
    "Tone Pro",
    "Tech Pro",
    "Contrast",
    "Layer",
    "Shade",
    "Base",
    "Spray",
    "Air",
    "Dry",
)
_STOREFRONT_PREFIX_RE = re.compile(r"^(?:" + "|".join(re.escape(p) for p in STOREFRONT_PREFIXES) + r")\s*:\s*")

# What a trade description carries besides the paint's name.
_NAME_RANGE_RE = re.compile(r"^\s*(?:" + "|".join(sorted(DESCRIPTION_RANGES, key=len, reverse=True)) + r")\s*:\s*", re.I)
_NAME_NOISE_RES: tuple[re.Pattern[str], ...] = (
    re.compile(r"\(\s*\d+(?:\.\d+)?\s*ML\s*\)", re.I),  # (24ML)
    re.compile(r"\b\d+(?:\.\d+)?\s*ML\b", re.I),  # 18ML
    re.compile(r"\(\s*(?:UK\s*/\s*ROW|R\s*/\s*O\s+EUROPE|N\s*/\s*EUROPE|ROE|ROW|JUC|GLOBAL|GLO)\s*\)", re.I),
    re.compile(r"\(\s*\d*\s*-?\s*(?:PACK|PK|PCK|PKS)\s*\)", re.I),  # (6-PACK) (6 PCK) (6PK)
    re.compile(r"\b\d+\s*-?\s*(?:PACK|PK|PCK)\b", re.I),  # 6PK 6-PACK
    re.compile(r"\(\s*X\s*\d+\s*\)", re.I),  # (X6)
    re.compile(r"\bX\s*\d+\b", re.I),  # X6
    re.compile(r"(?<![\w/])(?:ROW|JUC)(?![\w/])", re.I),  # the 2026 label's region, once the size is gone
)
_SPRAY_SUFFIX_RE = re.compile(r"\s+SPRAY(?:\s+PAINT)?\s*$", re.I)
_BRAND_WORD_RE = re.compile(r"^\s*CITADEL\s+", re.I)
_MINOR_WORDS = frozenset({"of", "the", "for", "and"})

# The codes GW gives pots and sprays, how its former webstore names the shelf of a range, and the size in
# a page's address (`Texture-Agrellan-Earth-24ML`).
_ARCHIVED_POT_RE = re.compile(r"^(?:991899|992099)\d{5}$")
_SPRAY_CODES = "992099"
_ARCHIVED_SHELF_RE = re.compile(r"(?:Paint by Type - |^)(" + "|".join(sorted(set(DESCRIPTION_RANGES.values()))) + r")\b")
_ARCHIVED_SIZE_RE = re.compile(r"-(\d{2,3})ML\b", re.I)

# GW's block in the EAN number space: every barcode GW prints on a pot starts with it.
GW_BARCODE_PREFIX = "5011921"
# How a shop writes a pot's hobby number: as its article number, with or without a prefix of its own
# and the size or another number of its own (`21-25`, `GWS21-25`, `GWS24-14-24ML`, `GW-62-02-80`), or
# within the title (`Air: Ironbreaker - 28-47`).
_SHOP_SKU_SSC_RE = re.compile(r"^(?:GWS|GW-)?(\d{2}-\d{2,3})(?:-\d+(?:ML)?)?$", re.I)
_SHOP_TITLE_SSC_RE = re.compile(r"(?<![\d-])(\d{2}-\d{2,3})(?![\d-])")
# GW's own code, bare or with the two digits of the pack it came in (`9918995809306`).
_SHOP_SKU_CODE_RE = re.compile(r"^(\d{11})(?:\d{2})?$")
_SHOP_SPELLINGS = {"gray": "grey", "armor": "armour"}
# What a shop's title says besides the paint's name.
_SHOP_LABEL_WORDS = frozenset(
    "citadel games workshop warhammer colour color paint paints pot spray primer von the new pro tone tech "
    "air base layer dry shade contrast technical".split()
)
# Two spellings of one name (`Hiertek Circle` and `Hierotek Circle`) read as one from here up. It only
# has to catch a wrong hobby number, and the names of two paints are nowhere near it.
_SHOP_NAME_LIKENESS = 0.8


# --- evidence ------------------------------------------------------------------------------------


def _read_jsonl(path: Path) -> list[dict]:
    if not path.exists():
        return []
    return [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines() if line.strip()]


@dataclass(frozen=True)
class Evidence:
    trade: list[dict]
    register: list[dict]
    storefront: list[dict]
    shops: list[dict] = field(default_factory=list)  # GW rows with a barcode, of any other source
    archive: list[dict] = field(default_factory=list)


def _read_shops(data: Path) -> list[dict]:
    """The GW rows with a barcode in every ledger but GW's paint ones, without the barcodes
    `rejectEans` in matches.yaml takes from a row, and the rows of the shelf of old pots, of which some
    state two or three."""
    matches = data / MATCHES
    rejected = (read_yaml(matches) or {}).get("rejectEans") or {} if matches.exists() else {}
    rows = []
    for path in sorted((data / "evidence" / "products").glob("*/observations.jsonl")):
        if path.parent.name in EVIDENCE_SOURCES:
            continue
        for line in path.read_text(encoding="utf-8").splitlines():
            if f'"{MANUFACTURER}"' not in line:  # nine in ten rows are another maker's
                continue
            row = json.loads(line)
            if row.get("manufacturer") == MANUFACTURER and row.get("ean"):
                if canonical_ean(row["ean"]) not in map(canonical_ean, rejected.get(row["key"]) or ()):
                    rows.append(row)
    shelf = (read_yaml(data / SHELF) or {}) if (data / SHELF).exists() else {}
    for brand in shelf.values():
        for item in brand["items"]:
            key = f"{item['store']}:{item['url'].rstrip('/').rpartition('/')[2]}"
            rows += ({"key": key, "sku": item["sku"], "ean": ean, "name": item["name"]} for ean in str(item["ean"]).split(";"))
    return rows


def load_evidence(data: Path) -> Evidence:
    """The committed inputs under `data` (a missing file reads as no rows)."""
    products = data / "evidence" / "products"
    return Evidence(
        trade=_read_jsonl(products / TRADE_SOURCE / "observations.jsonl"),
        register=_read_jsonl(products / TRADE_SOURCE / "register.jsonl"),
        storefront=_read_jsonl(products / STOREFRONT_SOURCE / "observations.jsonl"),
        shops=_read_shops(data),
        archive=_read_jsonl(products / ARCHIVE_SOURCE / "observations.jsonl"),
    )


# --- the report ----------------------------------------------------------------------------------


@dataclass
class Report:
    """What the run refused, could not reconcile, or decided in a way worth reading."""

    counts: dict[str, int] = field(default_factory=dict)
    lines: dict[str, list[str]] = field(default_factory=dict)

    def count(self, key: str, n: int = 1) -> None:
        self.counts[key] = self.counts.get(key, 0) + n

    def note(self, key: str, line: str) -> None:
        self.lines.setdefault(key, []).append(line)
        self.count(key)

    def as_dict(self) -> dict:
        return {
            "counts": dict(sorted(self.counts.items())),
            "lines": {k: sorted(set(v)) for k, v in sorted(self.lines.items())},
        }


# --- per-code facts ------------------------------------------------------------------------------


@dataclass
class Listing:
    """One storefront row, and the SKUs it lists (`_listing`)."""

    pim: str
    codes: tuple[str, ...]
    tile_codes: tuple[str, str]  # imageCodes (row, juc), "" where absent
    miss: int
    name: str
    lines: tuple[str, ...]
    colour_family: str | None
    tone_group: str | None
    tone: int | None
    volume: int | None  # None when the row's own statements disagree (`volumeClaims`)
    image_url: str | None
    first_seen: str
    last_seen: str
    launch_date: str | None

    @property
    def order(self) -> tuple:
        """Most authoritative first: the latest sighting of the most recent sweep."""
        return (self.miss, _neg_date(self.last_seen), self.pim)


@dataclass
class Sku:
    code: str
    sscs: set[str] = field(default_factory=set)
    trade: dict | None = None
    # (date or "", text): the code's own rows -- its trade observation and its one-sided register rows.
    texts: list[tuple[str, str]] = field(default_factory=list)
    # (date, text) of code changes ONTO this code. GW's Code Changes sheet has one Description for
    # both sides, and which side it describes varies: these help state the code's range, size, label
    # and name (after its own rows, `_trade_texts`), and never its region (`_region`).
    recode_texts: list[tuple[str, str]] = field(default_factory=list)
    starts: list[str] = field(default_factory=list)
    stops: list[str] = field(default_factory=list)
    eans: set[str] = field(default_factory=set)
    predecessors: set[str] = field(default_factory=set)  # trade `supersedes` productCodes
    listings: list[Listing] = field(default_factory=list)  # storefront rows that list this code
    pim_listings: list[Listing] = field(default_factory=list)  # storefront rows keyed by this code
    # derived
    ssc: str | None = None
    set: str | None = None
    brand: str | None = None
    volume: int | None = None
    region: str | None = None
    ean: str | None = None

    @property
    def hints(self) -> dict:
        return (self.trade or {}).get("hints") or {}

    @property
    def sheets(self) -> list[str]:
        return [str(s) for s in self.hints.get("sheets") or []]

    @property
    def code_map(self) -> bool:
        return CODE_MAP_SHEET in self.sheets

    @property
    def rebrand_new(self) -> bool:
        """A new SKU of the Warhammer Colour code map: a `Paint`-sheet row with either column only
        that map has, GW's `Type` or the `Original SKU`. Either is enough: the 2026-12-17 evidence
        carried no `Type`, and Kroak Green's ROW code (`Shade: Kroak Green (18Ml) (6 Pack)`) has no
        label region either."""
        return self.code_map and (
            str(self.hints.get("tradeType") or "").upper() in _TRADE_TYPE_REGIONS or bool(self.hints.get("supersedes"))
        )

    @property
    def tone_pro_workbook(self) -> bool:
        return self.code_map and not self.rebrand_new

    @property
    def release_date(self) -> str | None:
        value = self.hints.get("releaseDate")
        return str(value) if value else None

    @property
    def first_start(self) -> str | None:
        """The code's earliest recorded start: a register start, else a GW price list's release date."""
        if self.starts:
            return min(self.starts)
        return self.release_date

    @property
    def introduced(self) -> str | None:
        """The code's first start, unless GW withdrew the code no later than that (`pre_register`):
        then the code was live before it, and when it began is unknown. GW withdrew ten R/O Europe
        spray codes in 2021-2022 and inserted them again on 2026-09-04 (80209999077: deleted
        2021-12-13, re-coded away 2022-04-04, inserted 2026-09-04); that is not when they began."""
        return None if self.pre_register else self.first_start

    @property
    def latest_start(self) -> str:
        if self.starts:
            return max(self.starts)
        return self.release_date or ""

    @property
    def withdrawn(self) -> str | None:
        """The latest withdrawal, when it is later than the latest start."""
        if self.stops and max(self.stops) > self.latest_start:
            return max(self.stops)
        return None

    @property
    def archived(self) -> bool:
        return bool((self.trade or {}).get("archived"))

    @property
    def pre_register(self) -> bool:
        """Withdrawn no later than its first recorded start (or with no start at all): the code was
        live before the evidence says it began, so neither its own first start nor any start date
        of its release is an introduction."""
        return bool(self.stops) and min(self.stops) <= (self.first_start or "9999-12-31")

    @property
    def on_sale(self) -> bool:
        """GW evidence that the code was ever sold: a register start, a release date on a GW price
        list, a storefront row, or a current-role trade list."""
        return bool(
            self.starts
            or self.release_date
            or self.listings
            or self.pim_listings
            or any(_CURRENT_LIST_SHEET_RE.match(s) for s in self.sheets)
        )

    @property
    def evidence_dates(self) -> list[str]:
        return sorted({*self.starts, *self.stops, *([self.release_date] if self.release_date else [])})

    def all_texts(self) -> list[str]:
        return [t for _d, t in self.texts] + [t for _d, t in self.recode_texts]


def _neg_date(date: str | None) -> str:
    """A sort key that orders ISO dates newest first."""
    return "".join(chr(0x10FFFF - ord(c)) for c in (date or ""))


class _Links:
    """Union-find over codes: two codes are linked when GW evidence chains them (a register code
    change, a trade `supersedes` entry)."""

    def __init__(self) -> None:
        self.parent: dict[str, str] = {}

    def find(self, code: str) -> str:
        self.parent.setdefault(code, code)
        root = code
        while self.parent[root] != root:
            root = self.parent[root]
        while self.parent[code] != root:
            self.parent[code], code = root, self.parent[code]
        return root

    def union(self, a: str, b: str) -> None:
        ra, rb = self.find(a), self.find(b)
        if ra != rb:
            self.parent[max(ra, rb)] = min(ra, rb)

    def linked(self, a: str, b: str) -> bool:
        return a in self.parent and b in self.parent and self.find(a) == self.find(b)


# --- releases ------------------------------------------------------------------------------------


@dataclass
class Release:
    brand: str
    ssc: str
    set: str
    volume: int | None
    skus: list[Sku]
    introduced: str | None = None
    discontinued_by: str | None = None  # gw-register | gw-trade, when status rule 2 holds
    withdrawal: str | None = None  # the latest SKU withdrawal, when every SKU is withdrawn
    status: str = "current"
    status_basis: str = "gw-trade"
    status_date: str | None = None
    name: str | None = None
    name_source: str | None = None
    former_names: list[str] = field(default_factory=list)
    product_code: str | None = None
    ean: str | None = None
    additional_eans: list[str] = field(default_factory=list)
    shop_barcodes: dict[str, set[str]] = field(default_factory=dict)  # barcode -> the sources that state it
    colour_family: str | None = None
    colourless: bool = False
    colour_group: str | None = None
    tone: int | None = None
    image_url: str | None = None
    supersedes: list[tuple["Release", str]] = field(default_factory=list)
    superseded_by: tuple["Release", str] | None = None

    @property
    def key(self) -> str:
        base = f"gw:{self.ssc}/{_slug(self.set)}"
        return base if self.volume is None else f"{base}/{self.volume}ml"

    @property
    def lineage(self) -> str:
        return f"gw:{self.ssc}"

    @property
    def listings(self) -> list[Listing]:
        seen: dict[int, Listing] = {}
        for sku in self.skus:
            for listing in sku.listings:
                seen.setdefault(id(listing), listing)
        return sorted(seen.values(), key=lambda listing: listing.order)

    @property
    def evidence_dates(self) -> list[str]:
        return sorted({d for sku in self.skus for d in sku.evidence_dates})

    @property
    def start_key(self) -> str | None:
        """When the release began, as far as the evidence shows: its introduction, else its first
        dated event."""
        if self.introduced:
            return self.introduced
        dates = self.evidence_dates
        return dates[0] if dates else None


def _slug(text: str) -> str:
    return re.sub(r"[^a-z0-9]+", "-", text.lower()).strip("-")


# --- building ------------------------------------------------------------------------------------


@dataclass
class Build:
    releases: list[Release]
    report: Report


def build(evidence: Evidence) -> Build:
    """Every GW paint release the evidence attests, with its status, names and links."""
    report = Report()
    skus: dict[str, Sku] = {}
    links = _Links()
    recodes: list[tuple[str, str]] = []  # (old code, new code) from register code changes

    def sku(code: str) -> Sku:
        if code not in skus:
            skus[code] = Sku(code)
        return skus[code]

    for obs in sorted(evidence.trade, key=lambda o: str(o.get("key") or "")):
        code = str(obs.get("sku") or "")
        if not _CODE_RE.match(code):
            continue
        entry = sku(code)
        entry.trade = obs
        hints = obs.get("hints") or {}
        if hints.get("sscCode"):
            entry.sscs.add(str(hints["sscCode"]).strip())
        if obs.get("name"):
            entry.texts.append(("", " ".join(str(obs["name"]).split())))
        if obs.get("ean"):
            entry.eans.add(str(obs["ean"]))
        for old in hints.get("supersedes") or []:
            old_code = str((old or {}).get("productCode") or "")
            if not _CODE_RE.match(old_code) or old_code == code:
                continue
            predecessor = sku(old_code)
            if old.get("ssc"):
                predecessor.sscs.add(str(old["ssc"]).strip())
            if old.get("ean"):
                predecessor.eans.add(str(old["ean"]))
            entry.predecessors.add(old_code)
            links.union(old_code, code)

    for event in evidence.register:
        kind = str(event.get("event") or "")
        date = str(event.get("date") or "")
        code = str(event.get("unitCode") or "")
        if not _CODE_RE.match(code) or not date:
            continue
        entry = sku(code)
        if event.get("ssc"):
            entry.sscs.add(str(event["ssc"]).strip())
        if event.get("ean"):
            entry.eans.add(str(event["ean"]))
        text = " ".join(str(event.get("description") or "").split())
        if kind in ("insert", "recode-to"):
            entry.starts.append(date)
            entry.texts.append((date, text))
        elif kind in ("delete", "recode-from"):
            entry.stops.append(date)
            entry.texts.append((date, text))
        elif kind == "recode":
            entry.starts.append(date)
            entry.recode_texts.append((date, text))
            old_code = str(event.get("oldUnitCode") or "")
            if _CODE_RE.match(old_code) and old_code != code:
                old = sku(old_code)
                old.stops.append(date)
                if event.get("oldSsc"):
                    old.sscs.add(str(event["oldSsc"]).strip())
                if event.get("oldEan"):
                    old.eans.add(str(event["oldEan"]))
                links.union(old_code, code)
                recodes.append((old_code, code))

    listings = [_listing(obs, links, report) for obs in sorted(evidence.storefront, key=lambda o: str(o.get("key") or ""))]
    listings = [listing for listing in listings if listing is not None]
    for listing in listings:
        for code in listing.codes:
            sku(code).listings.append(listing)
        sku(listing.pim).pim_listings.append(listing)

    universe = _paint_universe(skus, report)
    for entry in universe:
        _derive(entry, report)
    releases = _group(universe, report)
    _refuse_shared_barcodes(releases, report)
    rel_of = {entry.code: release for release in releases for entry in release.skus}
    for release in releases:
        _dates(release, report)
    _supersession(releases, rel_of, recodes, report)
    _launch_dates(releases, report)
    _left_off_the_forms(releases, report)
    storefront_present = bool(listings)
    first_seen = min((listing.first_seen for listing in listings if listing.first_seen), default=None)
    for release in releases:
        _status(release, storefront_present, first_seen)
        _codes_and_barcodes(release)
    _names(releases, report)
    _archived_pots(releases, evidence.archive, report)
    _shop_barcodes(releases, skus, evidence.shops, report)
    _colours(releases, report)
    _report_brand_rule(skus, listings, report)
    for release in releases:
        report.count(f"releases.{release.brand}")
        report.count(f"status.{release.brand}.{release.set}.{release.status}")
        report.count(f"name_source.{release.name_source}")
    return Build(releases=sorted(releases, key=lambda r: (r.brand, r.key)), report=report)


def _listing(obs: dict, links: _Links, report: Report) -> Listing | None:
    """A storefront row as a Listing, and which SKUs it lists.

    A row lists its pimKey, EXCEPT when its tile's code pair (`imageCodes`) names another ROW code
    that GW's evidence links to the pimKey (a chain of register code changes and code-map rows):
    then it lists the tile's pair, because the tile shows the pot GW now sells under a listing it
    never re-keyed. A tile code GW's evidence does not link is reported, and the pimKey stands.
    """
    pim = str(obs.get("sku") or "")
    if not _CODE_RE.match(pim):
        report.note("storefront_rows_without_a_code", str(obs.get("key")))
        return None
    hints = obs.get("hints") or {}
    codes: tuple[str, ...] = (pim,)
    image_codes = hints.get("imageCodes") or {}
    row = str(image_codes.get("row") or "")
    if row and row != pim:
        if links.linked(pim, row):
            juc = str(image_codes.get("juc") or "")
            codes = tuple(sorted({row, *([juc] if juc else [])}))
            report.count(f"listed_sku_switches.{hints.get('line') or '?'}")
        else:
            report.note("listed_sku_tile_unlinked", f"{pim} {obs.get('name')}: tile {row} has no GW link")
    volume = hints.get("volumeMl")
    claims = bool(hints.get("volumeClaims"))
    if claims:
        report.note("storefront_volume_claims_refused", f"{pim} {obs.get('name')}: {hints.get('volumeClaims')}")
    tone = hints.get("tone")
    return Listing(
        pim=pim,
        codes=codes,
        tile_codes=(row, str(image_codes.get("juc") or "")),
        miss=int(obs.get("missStreak") or 0),
        name=" ".join(str(obs.get("name") or "").split()),
        lines=tuple(str(line) for line in hints.get("lines") or ([hints["line"]] if hints.get("line") else [])),
        colour_family=str(hints["colourFamily"]) if hints.get("colourFamily") else None,
        tone_group=str(hints["toneGroup"]) if hints.get("toneGroup") else None,
        tone=int(tone) if isinstance(tone, int) and not isinstance(tone, bool) else None,
        volume=None if claims or not isinstance(volume, int) else volume,
        image_url=str(obs["imageUrl"]) if obs.get("imageUrl") else None,
        first_seen=str(obs.get("firstSeen") or ""),
        last_seen=str(obs.get("lastSeen") or ""),
        launch_date=str(hints["launchDate"]) if hints.get("launchDate") else None,
    )


def _lineage_ssc(ssc: str) -> str:
    """The SSC a paint's lineage takes: a suffixed SSC (`62-25-99`) is its colour's (`62-25`), so a
    code-only variant stays on its colour's release (spec #252 decision 0.3) instead of starting a
    lineage."""
    suffixed = _SSC_SUFFIXED_RE.match(ssc)
    return suffixed.group(1) if suffixed else ssc


def _paint_universe(skus: dict[str, Sku], report: Report) -> list[Sku]:
    """The SKUs with exactly one paint SSC, read as `_lineage_ssc` does. A storefront code with
    none is reported: the roster cannot place a paint it has no GW short code for."""
    universe = []
    for code in sorted(skus):
        entry = skus[code]
        stated = sorted(s for s in entry.sscs if s.split("-")[0] in PAINT_SSC_PREFIXES)
        if not stated:
            if entry.listings:
                report.note("storefront_codes_without_a_paint_ssc", f"{code} {entry.listings[0].name}")
            continue
        paint = sorted({_lineage_ssc(s) for s in stated})
        if len(paint) > 1:
            report.note("ssc_conflicts", f"{code}: {', '.join(paint)}")
            continue
        for ssc in stated:
            if ssc != paint[0]:
                report.note("ssc_suffix_dropped", f"{code}: {ssc} -> {paint[0]}")
        if len(stated) != len(entry.sscs):
            report.count("codes_with_a_non_paint_ssc_too")
        if not _SSC_SHAPE_RE.match(paint[0]):
            # Kept as GW wrote it (the lineage is the SSC); reported so a person can judge it.
            report.note("ssc_unusual_shape", f"{code}: {paint[0]}")
        entry.ssc = paint[0]
        universe.append(entry)
    return universe


def _set_statements(entry: Sku) -> list[tuple[str, str]]:
    """(source, set) for each range a GW source states for this code."""
    statements: list[tuple[str, str]] = []
    for listing in entry.listings:
        if TONE_PRO in listing.lines:
            statements.append(("storefront", TONE_PRO))
        elif len(listing.lines) == 1 and listing.lines[0] in SETS:
            statements.append(("storefront", listing.lines[0]))
    category = str(entry.hints.get("tradeCategory") or "")
    match = _TRADE_CATEGORY_RE.match(category)
    if match:
        stated = "Spray" if match.group("spray") else match.group("range").strip().title()
        if stated in SETS:
            statements.append(("trade-category", stated))
    for text in entry.all_texts():
        label = _DESCRIPTION_RANGE_RE.match(text)
        if label and label.group(1).upper() in DESCRIPTION_RANGES:
            statements.append(("description", DESCRIPTION_RANGES[label.group(1).upper()]))
    return statements


def _derive(entry: Sku, report: Report) -> None:
    """Set, brand, volume, region and barcode of one SKU."""
    statements = _set_statements(entry)
    stated = {s for _source, s in statements}
    if (
        PAINT_SSC_PREFIXES.get(str(entry.ssc).split("-")[0]) == TONE_PRO
        or entry.tone_pro_workbook
        or TONE_PRO in stated
    ):
        entry.set = TONE_PRO
    elif stated:
        if len(stated) > 1:
            # The storefront is GW's current word, the trade category its list's; a description's
            # label is the oldest statement. Reported, so a person can see which one lost.
            report.note("set_statement_conflicts", f"{entry.code} {entry.ssc}: {sorted(set(statements))}")
            for source in ("storefront", "trade-category", "description"):
                chosen = sorted({s for src, s in statements if src == source})
                if chosen:
                    entry.set = chosen[0]
                    break
        else:
            entry.set = next(iter(stated))
    else:
        entry.set = PAINT_SSC_PREFIXES[str(entry.ssc).split("-")[0]]
    if entry.set != PAINT_SSC_PREFIXES[str(entry.ssc).split("-")[0]]:
        report.note("set_differs_from_ssc_prefix", f"{entry.code} {entry.ssc}: {entry.set}")

    entry.brand = (
        WARHAMMER
        if entry.set == TONE_PRO
        or entry.rebrand_new
        or entry.tone_pro_workbook
        or any(_LABEL_REGION_RE.search(text) for text in entry.all_texts())
        else CITADEL
    )

    volumes: set[int] = set()
    trade_volume = entry.hints.get("volumeMl")
    if isinstance(trade_volume, int) and not isinstance(trade_volume, bool):
        volumes.add(trade_volume)
    for text in entry.all_texts():
        volumes.update(int(m) for m in _VOLUME_RE.findall(text))
    for listing in entry.listings:
        if listing.volume is not None:
            volumes.add(listing.volume)
    if len(volumes) > 1:
        report.note("volume_conflicts", f"{entry.code} {entry.ssc}: {sorted(volumes)} ml")
        entry.volume = None
    else:
        entry.volume = next(iter(volumes), None)

    entry.region = _region(entry, report)

    if len(entry.eans) > 1:
        report.note("sku_barcode_conflicts", f"{entry.code}: {sorted(entry.eans)}")
    trade_ean = str((entry.trade or {}).get("ean") or "")
    entry.ean = trade_ean or (min(entry.eans) if entry.eans else None)


def _region(entry: Sku, report: Report) -> str | None:
    """ROW / JUC / ROE from the code's prefix, GW's `Type`, or the code's OWN descriptions; None for
    a single-region (pre-2026, unsplit) code, and for a code nothing of its own places.

    A code change's description never places the new code: a region is exactly what the two sides
    of a regional code change differ in, and GW describes either side. All 19 code changes of a
    European `80...` spray onto a `99...` code (2020-12-28 to 2022-10-17) describe the `80...` side
    (`(ROE)`, `(R/O EUROPE)`, `(N/EUROPE)`, `(N/EUROP)`), and each of the 18 of those `99...` codes
    with a row of its own says `(UK/ROW)`, `(ROW)` or `(GLOBAL)` there."""
    by_prefix = CODE_PREFIX_REGIONS.get(entry.code[:2])
    if by_prefix:
        return by_prefix
    trade_type = str(entry.hints.get("tradeType") or "").upper()
    if entry.rebrand_new and trade_type in _TRADE_TYPE_REGIONS:
        return trade_type
    stated = set()
    for _date, text in entry.texts:
        label = _LABEL_REGION_RE.search(text)
        if label:
            stated.add(label.group(1).upper())
        for pattern, region in _BRACKET_REGIONS:
            if pattern.search(text):
                stated.add(region)
    if len(stated) > 1:
        report.note("region_conflicts", f"{entry.code}: {sorted(stated)}")
        return None
    return next(iter(stated), None)


def _group(universe: list[Sku], report: Report) -> list[Release]:
    """SKUs -> releases by (brand, ssc, set, volume); see the module docstring for unattested volumes."""
    groups: dict[tuple[str, str, str], list[Sku]] = {}
    for entry in universe:
        groups.setdefault((str(entry.brand), str(entry.ssc), str(entry.set)), []).append(entry)
    releases: list[Release] = []
    for (brand, ssc, set_name), members in sorted(groups.items()):
        volumes = sorted({m.volume for m in members if m.volume is not None})
        if not volumes:
            releases.append(Release(brand, ssc, set_name, None, sorted(members, key=lambda m: m.code)))
            report.count("releases_without_a_volume")
            continue
        by_volume: dict[int, list[Sku]] = {v: [] for v in volumes}
        for member in members:
            if member.volume is not None:
                by_volume[member.volume].append(member)
            elif len(volumes) == 1:
                by_volume[volumes[0]].append(member)
            else:
                report.note(
                    "volume_refusals",
                    f"{member.code} ({brand} {ssc} {set_name}): no attested volume, and the group has "
                    f"{', '.join(f'{v} ml' for v in volumes)}",
                )
        for volume in volumes:
            releases.append(Release(brand, ssc, set_name, volume, sorted(by_volume[volume], key=lambda m: m.code)))
    return releases


def _refuse_shared_barcodes(releases: list[Release], report: Report) -> None:
    """A barcode belongs to exactly one release: one claimed by two is taken from both and reported."""
    claims: dict[str, set[str]] = {}
    for release in releases:
        for entry in release.skus:
            if entry.ean:
                claims.setdefault(entry.ean, set()).add(release.key + "@" + release.brand)
    shared = {ean for ean, keys in claims.items() if len(keys) > 1}
    for ean in sorted(shared):
        report.note("barcode_conflicts", f"{ean}: {', '.join(sorted(claims[ean]))}")
    for release in releases:
        for entry in release.skus:
            if entry.ean in shared:
                entry.ean = None


def _dates(release: Release, report: Report) -> None:
    """Release `introduced`, and whether GW's evidence has withdrawn every SKU (status rule 2).

    `introduced` is the earliest SKU start, EXCEPT when a SKU of the release was live before the
    register says anything about it (`Sku.pre_register`): then the earliest recorded start is a
    code change -- GW re-coded nearly every paint from 2022-04-04 to 2022-06-20 (Lupercal Green
    99189950127 -> 99189950250 on 2022-04-04) -- and not the release's introduction, which stays
    unknown rather than wrong. The same SKU's own `introduced` is withheld when it has a first start
    to withhold (`Sku.introduced`); both are reported.

    Withdrawn means either every SKU withdrawn on the register, or every SKU's trade observation
    `archived`: the two are read separately, as status rule 2 states them. The register misses some
    code changes, so it is also enough that its last word on the release is a withdrawal and GW's
    trade sheets hold none of its codes: Corax White spray, 99209999089 deleted on 2022-06-20, its
    earlier codes 99209999064 and 80209999064 never.
    """
    starts = [entry.first_start for entry in release.skus if entry.first_start]
    for entry in release.skus:
        if entry.pre_register and entry.first_start:
            report.note(
                "sku_introduced_withheld_pre_register",
                f"{release.brand} {release.key} {entry.code}: starts {entry.first_start}, withdrawn {min(entry.stops)}",
            )
    if any(entry.pre_register for entry in release.skus):
        if starts:
            report.note("introduced_withheld_pre_register", f"{release.brand} {release.key}: {min(starts)}")
    else:
        release.introduced = min(starts) if starts else None
    if release.skus and all(entry.withdrawn for entry in release.skus):
        release.discontinued_by = "gw-register"
        release.withdrawal = max(str(entry.withdrawn) for entry in release.skus)
    elif release.skus and all(entry.trade is not None and entry.archived for entry in release.skus):
        release.discontinued_by = "gw-trade"
    elif release.skus and all(entry.trade is None for entry in release.skus):
        last = max(release.skus, key=lambda entry: (entry.evidence_dates or [""])[-1])
        if last.withdrawn and all(entry.withdrawn or entry.latest_start < last.withdrawn for entry in release.skus):
            release.discontinued_by = "gw-register"
            release.withdrawal = last.withdrawn


def _left_off_the_forms(releases: list[Release], report: Report) -> None:
    """The releases GW stopped offering without saying so, read off its weekly order forms.

    A form lists what GW sells, a range at a time. When every release of a range that GW's
    storefront lists or that has a successor is on the forms, a release of the range that is on none,
    is not listed and has no successor is one GW no longer sells. Measured 2026-12-23: 45 of
    Citadel's 47 Air paints were on the forms and all 45 were relabelled; Tallarn Sand and Valdor
    Gold were neither. 23 of its 24 Dry paints were on the forms and listed; Sigmarite was neither.
    A range that is not on the forms whole (sprays never are) says nothing about its releases."""
    ranges: dict[tuple[str, str], list[Release]] = {}
    for release in releases:
        if release.discontinued_by is None:
            ranges.setdefault((release.brand, release.set), []).append(release)
    for members in ranges.values():
        offered = {id(r) for r in members if any(_CURRENT_LIST_SHEET_RE.match(s) for e in r.skus for s in e.sheets)}
        sold = [r for r in members if r.listings or r.superseded_by is not None]
        if not sold or any(id(r) not in offered for r in sold):
            continue
        for release in members:
            if id(release) not in offered and not any(e.rebrand_new or e.tone_pro_workbook for e in release.skus):
                release.discontinued_by = "gw-trade"
                report.note("left_off_the_order_forms", f"{release.brand} {release.key}")


def _launch_dates(releases: list[Release], report: Report) -> None:
    """The storefront's `launchDate` (the earliest of the lineage's rows) as the `introduced` of the
    lineage's first release, when that release has none of its own and the date is no later than
    its first dated event. The first release is the lineage's one release that supersedes nothing,
    or of several such, the one whose evidence starts strictly first."""
    by_lineage: dict[str, list[Release]] = {}
    for release in releases:
        by_lineage.setdefault(release.lineage, []).append(release)
    for _lineage, members in sorted(by_lineage.items()):
        launches = sorted(
            {listing.launch_date for r in members for listing in r.listings if listing.launch_date}
            | {listing.launch_date for r in members for e in r.skus for listing in e.pim_listings if listing.launch_date}
        )
        if not launches:
            continue
        roots = [r for r in members if not r.supersedes]
        if len(roots) > 1:
            dated = sorted((r.evidence_dates[0], r.brand, r.key) for r in roots if r.evidence_dates)
            if len(dated) != len(roots) or dated[0][0] == dated[1][0]:
                continue
            roots = [r for r in roots if (r.brand, r.key) == dated[0][1:]]
        if len(roots) != 1:
            continue
        first = roots[0]
        if first.introduced is None and (not first.evidence_dates or launches[0] <= first.evidence_dates[0]):
            first.introduced = launches[0]
            report.note("introduced_from_launch_date", f"{first.brand} {first.key}: {launches[0]}")


def _reason(old: Release, new: Release) -> str:
    if old.brand != new.brand:
        return "relabel"
    if old.set != new.set:
        return "range"
    return "resize"


def _supersession(releases: list[Release], rel_of: dict[str, Release], recodes: list[tuple[str, str]], report: Report) -> None:
    """Link releases older -> newer: (a) where GW re-coded a SKU of one onto a SKU of another (a
    register code change, a trade `supersedes` entry); (b) within one (brand, lineage, set), between
    releases of different volume whose dates order them unambiguously, and then across the ranges
    of one (brand, lineage) when the register shows one range ending before the next began
    (`_link_ranges`). A release has at most one `supersededBy`: (a) wins over (b), two (a)
    successors are a conflict (reported, neither kept), and a cycle is dropped."""
    pairs = set(recodes)
    for release in releases:
        for entry in release.skus:
            pairs.update((old, entry.code) for old in entry.predecessors)
    # A relabel runs one way. GW gave Bestigor Flesh its Warhammer Colour code on 2026-09-04 and went
    # back to selling the Citadel one on 2026-09-18; the Citadel label did not come after the new one.
    for old_code, new_code in sorted(pairs):
        old, new = rel_of.get(old_code), rel_of.get(new_code)
        if old is not None and new is not None and (old.brand, new.brand) == (WARHAMMER, CITADEL):
            pairs.discard((old_code, new_code))
            report.note("recode_back_to_the_old_label", f"{old.key}: {old_code}->{new_code}")
    code_level: dict[int, dict[tuple[str, str], Release]] = {}
    evidence: dict[tuple[int, int], list[str]] = {}  # (old release, new release) -> the code pairs
    for old_code, new_code in sorted(pairs):
        old, new = rel_of.get(old_code), rel_of.get(new_code)
        if old is None or new is None or old is new:
            continue
        code_level.setdefault(id(old), {})[(new.brand, new.key)] = new
        evidence.setdefault((id(old), id(new)), []).append(f"{old_code}->{new_code}")

    lineage_level: dict[int, Release] = {}
    groups: dict[tuple[str, str, str], list[Release]] = {}
    for release in releases:
        groups.setdefault((release.brand, release.lineage, release.set), []).append(release)
    for (brand, lineage, set_name), members in sorted(groups.items()):
        if len(members) < 2:
            continue
        ordered = sorted(members, key=lambda r: (r.start_key or "", r.key))
        starts = [r.start_key for r in ordered]
        ambiguous = any(s is None for s in starts[1:]) or len(set(starts)) != len(starts)
        if ambiguous or any(r.discontinued_by is None for r in ordered[:-1]):
            report.note(
                "resize_order_ambiguous",
                f"{brand} {lineage} {set_name}: {', '.join(f'{r.key} ({r.start_key})' for r in ordered)}",
            )
            continue
        for older, newer in zip(ordered, ordered[1:]):
            lineage_level[id(older)] = newer
    _link_ranges(groups, lineage_level, report)

    by_id = {id(r): r for r in releases}
    for rid, release in sorted(by_id.items(), key=lambda kv: (kv[1].brand, kv[1].key)):
        targets = code_level.get(rid, {})
        if len(targets) > 1:
            report.note(
                "supersession_conflicts",
                f"{release.brand} {release.key} -> {', '.join(sorted(t.brand + ' ' + t.key for t in targets.values()))}",
            )
            continue
        if targets:
            target = next(iter(targets.values()))
            inferred = lineage_level.get(rid)
            if inferred is not None and inferred is not target:
                report.note(
                    "supersession_conflicts",
                    f"{release.brand} {release.key}: GW re-codes it to {target.brand} {target.key}, its dates "
                    f"order it before {inferred.brand} {inferred.key}; the re-code is kept",
                )
            release.superseded_by = (target, _reason(release, target))
        elif rid in lineage_level:
            target = lineage_level[rid]
            release.superseded_by = (target, _reason(release, target))

    for release in sorted(releases, key=lambda r: (r.brand, r.key)):
        seen: list[Release] = []
        cursor: Release | None = release
        while cursor is not None and cursor.superseded_by is not None and cursor not in seen:
            seen.append(cursor)
            cursor = cursor.superseded_by[0]
        if cursor is not None and cursor in seen:
            cycle = seen[seen.index(cursor):]
            links = []
            for member in cycle:
                target = member.superseded_by[0]
                pairs_text = ", ".join(evidence.get((id(member), id(target)), [])) or "dates"
                links.append(f"{member.brand} {member.key} -> {target.brand} {target.key} ({pairs_text})")
            report.note("supersession_cycles", "; ".join(links) + ": neither link kept")
            for member in cycle:
                member.superseded_by = None
    for release in releases:
        if release.superseded_by is not None:
            target, reason = release.superseded_by
            target.supersedes.append((release, reason))
            report.count(f"supersession.{reason}")
    for release in releases:
        release.supersedes.sort(key=lambda pair: (pair[0].brand, pair[0].key))


def _link_ranges(groups: dict[tuple[str, str, str], list[Release]], lineage_level: dict[int, Release], report: Report) -> None:
    """Rule (b) across ranges: within one (brand, lineage), the releases of one range (one release,
    or a chain rule (b) linked) follow those of another when the older range's last release was
    withdrawn on the register no later than the newer range's first was introduced. Each range's
    last release is then linked to the next range's first (`range`). Anything else -- an unchained
    range, an unknown date, an overlap -- links nothing and is reported.

    GW moved Hexwraith Flame and Nighthaunt Gloom from Technical (24 ml) to Contrast (18 ml) with a
    deletion on 2022-06-13 and an insertion on 2022-07-04, not a code change (the range change of
    spec #252 decision 0.3). The older range needs no introduction of its own (those two have none:
    their codes predate the register); ranges are ordered by when the evidence first shows them."""
    by_lineage: dict[tuple[str, str], list[list[Release]]] = {}
    members_of: dict[tuple[str, str], list[Release]] = {}
    for (brand, lineage, _set_name), members in sorted(groups.items()):
        ordered = sorted(members, key=lambda r: (r.start_key or "", r.key))
        chained = all(id(r) in lineage_level for r in ordered[:-1])
        by_lineage.setdefault((brand, lineage), []).append(ordered if chained else [])
        members_of.setdefault((brand, lineage), []).extend(members)
    for (brand, lineage), ranges in sorted(by_lineage.items()):
        if len(ranges) < 2:
            continue
        known = all(chain and chain[0].start_key for chain in ranges)
        if known:
            ranges.sort(key=lambda chain: (str(chain[0].start_key), chain[0].key))
        if known and all(
            older[-1].discontinued_by == "gw-register"
            and older[-1].withdrawal is not None
            and newer[0].introduced is not None
            and older[-1].withdrawal <= newer[0].introduced
            for older, newer in zip(ranges, ranges[1:])
        ):
            for older, newer in zip(ranges, ranges[1:]):
                lineage_level[id(older[-1])] = newer[0]
            continue
        report.note(
            "range_order_ambiguous",
            f"{brand} {lineage}: "
            + ", ".join(
                f"{r.key} ({r.introduced or '?'} to {r.withdrawal or 'not withdrawn'})"
                for r in sorted(members_of[(brand, lineage)], key=lambda r: r.key)
            ),
        )


def _status(release: Release, storefront_present: bool, first_seen: str | None) -> None:
    """Spec #252 section 1.6's status rules, first that applies (module docstring)."""
    listings = release.listings
    if any(listing.miss == 0 for listing in listings):
        release.status, release.status_basis = "current", "gw-storefront"
        return
    if release.discontinued_by is not None:
        release.status = "discontinued"
        release.status_basis = "superseded" if release.superseded_by is not None else release.discontinued_by
        release.status_date = release.withdrawal
        return
    if any(listing.miss <= STOREFRONT_GRACE_SWEEPS for listing in listings):
        release.status, release.status_basis = "current", "gw-storefront"
        return
    if not any(entry.on_sale for entry in release.skus) and any(
        entry.rebrand_new or entry.tone_pro_workbook for entry in release.skus
    ):
        release.status, release.status_basis = "upcoming", "gw-code-map"
        return
    if storefront_present:
        release.status, release.status_basis = "suspected-discontinued", "absent-from-gw-storefront"
        sightings = [listing.last_seen for listing in listings if listing.last_seen]
        release.status_date = max(sightings) if sightings else first_seen
        return
    release.status, release.status_basis = "current", "gw-trade"


def _codes_and_barcodes(release: Release) -> None:
    """productCode = the listed ROW SKU, else the newest ROW/unsplit SKU, else the lowest code; ean =
    its barcode; additionalEans = the other SKUs' barcodes.

    Newest = the latest dated GW event (a start or a withdrawal), then the higher code. Not the
    latest start alone: the register misses some starts (Corax White's last code, 99209999089, has a
    deletion on 2022-06-20 and no insertion), and GW allocates unit codes in sequence.
    """
    listed = sorted(
        ((listing.order, entry) for listing in release.listings for entry in release.skus if entry.code in listing.codes),
        key=lambda pair: (pair[0], pair[1].code),
    )
    chosen: Sku | None = next((entry for _order, entry in listed if entry.region == "ROW"), None)
    if chosen is None:
        main = [entry for entry in release.skus if entry.region in ("ROW", None)]
        if main:
            chosen = max(main, key=lambda e: ((e.evidence_dates or [""])[-1], e.code))
    if chosen is None:
        chosen = min(release.skus, key=lambda e: e.code)
    release.product_code = chosen.code
    release.ean = chosen.ean
    release.additional_eans = sorted({e.ean for e in release.skus if e.ean and e.ean != chosen.ean})


def _archived_pots(releases: list[Release], archive: list[dict], report: Report) -> None:
    """The pots GW's former webstore sold, for what GW's trade files are too young to have.

    A page names the pot, and states its range (in its title or by the shelf it was on) and its size
    (in its text, its title or its address) or leaves either out. Its code goes to the one Citadel release
    that fits. Where the range is known and no release fits, the pot is a release of its own: an earlier
    size of a paint, which the later one replaced, or a paint GW had stopped making before 2020. Such a
    pot has no hobby number, so its lineage is its code.

    A page's launch date is when the page went up, not the pot, so it dates nothing. A pot that several
    releases fit is reported, and so is a code the trade files give a paint of another name."""
    held = {entry.code: release for release in releases for entry in release.skus}
    citadel = [release for release in releases if release.brand == CITADEL]
    named: dict[str, list[Release]] = {}
    for release in citadel:
        for name in {_archived_key(n) for n in (release.name or "", *release.former_names)}:
            named.setdefault(name, []).append(release)
    pages: dict[str, list[dict]] = {}
    for row in sorted(archive, key=lambda r: str(r.get("key"))):
        if _ARCHIVED_POT_RE.match(str(row.get("sku") or "")):
            pages.setdefault(row["sku"], []).append(row)
    for code, rows in sorted(pages.items()):
        titles = [str(row.get("name") or "") for row in rows]
        name = _archived_name(titles[0])
        if code in held:
            known = {_archived_key(n) for n in (held[code].name or "", *held[code].former_names)}
            if not known & {_archived_key(title) for title in titles}:
                report.note("archived_names_that_differ", f"{code} {titles[0]}: {held[code].name}")
            continue
        ranges = {"Spray"} if code.startswith(_SPRAY_CODES) else {found for row in rows for found in _archived_ranges(row)}
        sizes = {size for row in rows for size in _archived_sizes(row)}
        if len(ranges) > 1 or len(sizes) > 1:
            report.note("archived_pots_unplaced", f"{code} {name}: {sorted(ranges)}, {sorted(sizes)} ml")
            continue
        range_, size = next(iter(ranges), None), next(iter(sizes), None)
        alike = [r for r in named.get(_archived_key(name), []) if range_ in (None, r.set)]
        if range_ is None and len({r.set for r in alike}) == 1:
            range_ = alike[0].set
        fits = [r for r in alike if size is None or r.volume in (None, size)]
        if not alike:  # `Stormshield` is `Stormshield Satin Varnish` today
            longer = {id(r): r for key, found in named.items() if key.startswith(_archived_key(name)) for r in found}
            fits = [r for r in longer.values() if r.set == range_ and r.volume == size]
        if len(fits) > 1 or not (fits or range_):
            report.note("archived_pots_unplaced", f"{code} {name}: fits {', '.join(sorted(r.key for r in fits)) or 'no release'}")
            continue
        entry = Sku(code, set=range_, brand=CITADEL, volume=size)
        if fits:
            release = fits[0]
            report.count("archived_codes")
        else:
            release = Release(CITADEL, alike[0].ssc if alike else code, str(range_), size, [], name=name, name_source="archive",
                              status="discontinued", status_basis="gw-trade", product_code=code)
            later = [r for r in alike if not r.supersedes]
            if len(later) == 1:
                release.superseded_by = (later[0], _reason(release, later[0]))
                release.status_basis = "superseded"
                later[0].supersedes.append((release, _reason(release, later[0])))
            releases.append(release)
            named.setdefault(_archived_key(name), []).append(release)
            report.note("archived_releases", f"{release.key} {name}")
        entry.ssc = release.ssc
        release.skus.append(entry)
        if release.name_source == "archive":
            release.product_code = max(e.code for e in release.skus)
        held[code] = release


def _archived_ranges(row: dict) -> set[str]:
    label = _DESCRIPTION_RANGE_RE.match(str(row.get("name") or ""))
    if label and label[1].upper() in DESCRIPTION_RANGES:
        return {DESCRIPTION_RANGES[label[1].upper()]}
    shelves = (row.get("hints") or {}).get("shelves") or []
    return {found[1] for shelf in shelves if (found := _ARCHIVED_SHELF_RE.search(str(shelf)))}


def _archived_sizes(row: dict) -> set[int]:
    if stated := (row.get("hints") or {}).get("volumeMl"):
        return {int(stated)}
    title, address = str(row.get("name") or ""), str(row.get("url") or "")
    return {int(size) for size in _VOLUME_RE.findall(title) or _ARCHIVED_SIZE_RE.findall(address)}


def _archived_name(title: str) -> str:
    """A pot's name as its page has it, without its range, its size, a warehouse's name in brackets, and
    GW's `Citadel` and `Spray`."""
    name = _NAME_RANGE_RE.sub("", re.sub(r"^Spray:\s*", "", title))
    name = re.sub(r"\bspray\b|\bcitadel\b|\([^)]*\)|: Global$", " ", _VOLUME_RE.sub(" ", name), flags=re.I)
    return " ".join(name.split())


def _archived_key(name: str) -> str:
    return re.sub(r"[^a-z0-9]", "", _archived_name(name).lower())


def _shop_ssc(row: dict, skus: dict[str, Sku]) -> str | None:
    """The hobby number a shop's row states, by itself or through GW's code."""
    sku, title = str(row.get("sku") or "").strip(), str(row.get("name") or "")
    if found := _SHOP_SKU_SSC_RE.match(sku):
        return found[1]
    if (found := _SHOP_SKU_CODE_RE.match(sku)) and (entry := skus.get(found[1])) is not None and entry.ssc:
        return entry.ssc
    stated = set(_SHOP_TITLE_SSC_RE.findall(title))
    return stated.pop() if len(stated) == 1 else None


def _shop_words(text: str) -> tuple[list[str], set[str]]:
    """A title's words that can be the paint's name, and its numbers: `Blackstone Void 1` and
    `Blackstone Void 2` are two paints."""
    for pattern in (_VOLUME_RE, _SHOP_TITLE_SSC_RE):
        text = pattern.sub(" ", text)
    words = re.findall(r"[a-z0-9]+", re.sub(r"['\u2019]", "", text.lower()))
    names = [_SHOP_SPELLINGS.get(w, w) for w in words if not w.isdigit()]
    return [w for w in names if w not in _SHOP_LABEL_WORDS], {w for w in words if w.isdigit() and len(w) < 3}


def _names_the_paint(title: str, release: Release) -> bool:
    said, said_numbers = _shop_words(title)
    for name in (release.name or "", *release.former_names):
        words, numbers = _shop_words(name)
        if not said or not words or numbers != said_numbers:
            continue
        if set(words) <= set(said) or set(said) <= set(words):
            return True
        if difflib.SequenceMatcher(None, " ".join(words), " ".join(said)).ratio() >= _SHOP_NAME_LIKENESS:
            return True
    return False


def _barcodes(releases: Iterable[Release]) -> set[str]:
    return {ean for release in releases for ean in (release.ean, *release.additional_eans) if ean}


def _shop_pot(title: str, ean: str, lineage: list[Release]) -> Release | str:
    """The release of `lineage` the pot with this barcode is, or why there is no telling."""
    named = [release for release in lineage if _names_the_paint(title, release)]
    if not named:
        return f"named {' / '.join(sorted({str(release.name) for release in lineage}))}"
    older, newer = ([release for release in lineage if release.brand == brand] for brand in (CITADEL, WARHAMMER))
    if older and newer:
        last_old, first_new = max(_barcodes(older), default=""), min(_barcodes(newer), default="~")
        if last_old >= first_new or last_old < ean < first_new:
            return "GW's barcodes do not tell whether it is the Citadel pot or the Warhammer Colour one"
        named = [release for release in named if release.brand == (CITADEL if ean < last_old else WARHAMMER)]
    sizes = {int(size) for size in _VOLUME_RE.findall(title)}
    if sizes:
        named = [release for release in named if release.volume in sizes]
    label = _DESCRIPTION_RANGE_RE.match(title)
    if len(named) > 1 and label and label[1].upper() in DESCRIPTION_RANGES:
        named = [release for release in named if release.set == DESCRIPTION_RANGES[label[1].upper()]]
    if len(named) != 1:
        return f"{len(named)} releases of that name, range, size and age"
    return named[0]


def _shop_barcodes(releases: list[Release], skus: dict[str, Sku], shops: list[dict], report: Report) -> None:
    """Give each release the barcodes shops state for it, beside GW's own (module docstring).

    Which of the release's codes such a barcode belongs to, nobody says, so it goes to the release and
    to no SKU. It is the release's `ean` only where GW states none; of several the highest, which is
    the newest pot's. Reported and left out: a value that is no barcode of GW's, one GW gives another
    product, one whose title names another paint than the hobby number does, and one that shops place
    on different releases."""
    by_ssc: dict[str, list[Release]] = {}
    for release in releases:
        by_ssc.setdefault(release.ssc, []).append(release)
    owner = {ean: release for release in releases for ean in _barcodes([release])}
    assigned = {ean: entry.get("name") for entry in (s.trade for s in skus.values()) if entry and (ean := canonical_ean(entry.get("ean")))}
    placed: dict[str, dict[int, tuple[Release, set[str]]]] = {}
    for row in sorted(shops, key=lambda r: str(r.get("key"))):
        ssc = _shop_ssc(row, skus)
        lineage = by_ssc.get(ssc or "")
        if not lineage:
            continue
        title, ean = str(row.get("name") or ""), canonical_ean(str(row.get("ean") or ""))
        if ean in owner and owner[ean].ssc == ssc:
            continue  # GW says so too
        if ean is None or not ean.startswith(GW_BARCODE_PREFIX):
            pot: Release | str = "no barcode of GW's"
        elif ean in owner:
            pot = f"GW gives it to {owner[ean].name} ({owner[ean].ssc})"
        elif ean in assigned:
            pot = f"GW gives it to {assigned[ean]}"
        else:
            pot = _shop_pot(title, ean, lineage)
        if isinstance(pot, str):
            report.note("shop_barcodes_refused", f"{row.get('key')} {title} ({ssc}), {row.get('ean')}: {pot}")
            continue
        placed.setdefault(ean, {}).setdefault(id(pot), (pot, set()))[1].add(str(row["key"]).partition(":")[0])
    for ean, pots in sorted(placed.items()):
        if len(pots) > 1:
            keys = sorted(release.key for release, _sources in pots.values())
            report.note("shop_barcodes_refused", f"{ean}: shops give it to {' and '.join(keys)}")
            continue
        (release, sources), = pots.values()
        release.shop_barcodes[ean] = sources
        report.count(f"shop_barcodes.{release.brand}")
    for release in releases:
        if not release.shop_barcodes:
            continue
        if release.ean is None:
            release.ean = max(release.shop_barcodes)
        release.additional_eans = sorted({*release.additional_eans, *release.shop_barcodes} - {release.ean})


def _storefront_name(listing: Listing) -> str:
    return _STOREFRONT_PREFIX_RE.sub("", listing.name).strip()


def _trade_name(text: str, set_name: str) -> str:
    """A trade or register description as a paint name: range label, size, pack and region tokens
    removed, title-cased without breaking apostrophes (`GARAGHAK'S SEWER` -> `Garaghak's Sewer`)."""
    name = _NAME_RANGE_RE.sub("", text)
    name = _BRAND_WORD_RE.sub("", name)
    for pattern in _NAME_NOISE_RES:
        name = pattern.sub(" ", name)
    name = " ".join(name.replace("()", " ").split()).strip(" -,")
    if set_name == "Spray":
        name = _SPRAY_SUFFIX_RE.sub("", name).strip()
    return _title(name)


def _title(text: str) -> str:
    """GW's capitalisation: each word's first letter, and a letter after a full stop
    (`MECH.STANDARD` -> `Mech.Standard`), but never after an apostrophe or a hyphen (`Garaghak's`,
    `Gore-grunta`); `of`, `the`, `for` and `and` stay lower inside a name (`Blood for the Blood God`),
    and a word with a digit keeps GW's capitals (`XV-88`)."""
    words = []
    for index, word in enumerate(text.split(" ")):
        if any(ch.isdigit() for ch in word):
            words.append(word.upper())
            continue
        lowered = word.lower()
        if index and lowered in _MINOR_WORDS:
            words.append(lowered)
            continue
        letters = list(lowered)
        capitalise = True
        for i, ch in enumerate(letters):
            if capitalise and ch.isalpha():
                letters[i] = ch.upper()
                capitalise = False
            elif ch == ".":
                capitalise = True
        words.append("".join(letters))
    return " ".join(words)


def _names(releases: list[Release], report: Report) -> None:
    """(1) the storefront name of a SKU the release lists; (2) else the storefront name of the
    newest listed release of the same lineage; (3) else the trade description. Every other
    storefront name seen for the release is a former name."""
    for release in releases:
        names = [_storefront_name(listing) for listing in release.listings]
        names = [n for n in names if n]
        if names:
            release.name, release.name_source = names[0], "storefront"
            release.former_names = sorted(set(names) - {names[0]})
    by_lineage: dict[str, list[Release]] = {}
    for release in releases:
        by_lineage.setdefault(release.lineage, []).append(release)
    for release in releases:
        if release.name:
            continue
        named = [r for r in by_lineage[release.lineage] if r.name_source == "storefront" and r.listings]
        if named:
            best = min(named, key=lambda r: (r.listings[0].miss, r.start_key is None, _neg_date(r.start_key), r.brand, r.key))
            release.name, release.name_source = best.name, "storefront"
            continue
        for text in _trade_texts(release):
            name = _trade_name(text, release.set)
            if name:
                release.name, release.name_source = name, "trade"
                break
        if not release.name:
            release.name, release.name_source = release.key, "trade"
            report.note("releases_without_a_name", f"{release.brand} {release.key}")


def _trade_texts(release: Release) -> list[str]:
    """Descriptions to name a release by: its product code's first, then the other SKUs' newest
    first; on each SKU its trade row, then its register rows newest first."""
    ordered = sorted(release.skus, key=lambda e: (e.code != release.product_code, _neg_date(e.latest_start), e.code))
    texts: list[str] = []
    for entry in ordered:
        own = sorted(entry.texts, key=lambda pair: (pair[0] != "", _neg_date(pair[0]), pair[1]))
        texts.extend(t for _d, t in own if t)
        texts.extend(t for _d, t in sorted(entry.recode_texts, key=lambda p: (_neg_date(p[0]), p[1])) if t)
    return texts


def _colours(releases: list[Release], report: Report) -> None:
    """colourFamily per release from its storefront rows, else lineage-wide; `colourless` when the
    lineage has storefront rows and none carries a family; colourGroup/tone likewise; imageUrl from
    the release's own storefront row."""
    by_lineage: dict[str, list[Release]] = {}
    for release in releases:
        by_lineage.setdefault(release.lineage, []).append(release)
    for lineage, members in sorted(by_lineage.items()):
        rows = [listing for r in members for listing in r.listings]
        families = sorted({listing.colour_family for listing in rows if listing.colour_family})
        groups = sorted({(listing.tone_group, listing.tone) for listing in rows if listing.tone_group and listing.tone})
        if len(families) > 1:
            report.note("colour_family_conflicts", f"{lineage}: {families}")
        if len(groups) > 1:
            report.note("tone_conflicts", f"{lineage}: {groups}")
        for release in members:
            own = release.listings
            own_family = next((listing.colour_family for listing in own if listing.colour_family), None)
            release.colour_family = own_family or (families[0] if len(families) == 1 else None)
            own_group = next(((listing.tone_group, listing.tone) for listing in own if listing.tone_group and listing.tone), None)
            group = own_group or (groups[0] if len(groups) == 1 else None)
            if group:
                release.colour_group, release.tone = group
            release.colourless = bool(rows) and not families
            release.image_url = next((listing.image_url for listing in own if listing.image_url), None)


def _report_brand_rule(skus: dict[str, Sku], listings: list[Listing], report: Report) -> None:
    """Measure the brand rule against evidence it does not read, and list every code it files
    otherwise (the rule, not a code list, is what gets fixed):

    - a storefront tile showing a ROW/JUC code pair (`imageCodes`) shows a Warhammer Colour pot, so
      both codes are Warhammer Colour; so is every code a Tone Pro row lists;
    - a code GW started before the rebrand was announced (`REBRAND_ANNOUNCED`) is not a Warhammer
      Colour pot.

    It also lists the Citadel codes whose descriptions carry ROW or JUC as a bare word -- the 2020-2022
    regional sprays (`(UK/ROW)`, `(ROW)`) -- which a rule reading any such token would have misfiled.
    """
    checked: set[str] = set()
    for listing in listings:
        image_codes = [c for c in listing.tile_codes if c]
        tile_says_wh = image_codes if len(image_codes) == 2 else []
        if TONE_PRO in listing.lines:
            tile_says_wh = sorted({*tile_says_wh, *listing.codes})
        for code in tile_says_wh:
            entry = skus.get(code)
            if entry is None or entry.brand is None:
                continue
            checked.add(code)
            if entry.brand != WARHAMMER:
                report.note("brand_rule_exceptions", f"{code} {listing.name}: rule says {entry.brand}, the storefront tile shows {WARHAMMER}")
    for code, entry in sorted(skus.items()):
        if entry.brand is None or not entry.starts:
            continue
        checked.add(code)
        if entry.brand == WARHAMMER and min(entry.starts) < REBRAND_ANNOUNCED:
            report.note("brand_rule_exceptions", f"{code}: rule says {WARHAMMER}, GW started it on {min(entry.starts)}")
    report.count("brand_rule_codes_checked", len(checked))
    bare = re.compile(r"(?<!\w)(ROW|JUC)(?!\w)", re.I)
    for code, entry in sorted(skus.items()):
        if entry.brand == CITADEL:
            hits = sorted({text for text in entry.all_texts() if bare.search(text)})
            if hits:
                report.note("brand_rule_bare_token_would_misfile", f"{code} {entry.ssc}: {hits[0]}")


# --- rendering -----------------------------------------------------------------------------------


def _sku_yaml(entry: Sku, release: Release) -> dict:
    listed_now = any(listing.miss == 0 and entry.code in listing.codes for listing in release.listings)
    row: dict[str, object] = {"code": entry.code}
    if entry.ean:
        row["ean"] = entry.ean
    if entry.region:
        row["region"] = entry.region
    if entry.introduced:
        row["introduced"] = entry.introduced
    if entry.withdrawn:
        row["withdrawn"] = entry.withdrawn
    if listed_now:
        row["listed"] = True
    return row


def _link(release: Release, reason: str) -> dict:
    return {"brandSlug": release.brand, "releaseKey": release.key, "reason": reason}


def release_yaml(release: Release) -> dict:
    """One release as the roster writes it: null and empty keys omitted, lists never empty."""
    row: dict[str, object] = {
        "releaseKey": release.key,
        "lineage": release.lineage,
        "name": release.name,
        "nameSource": release.name_source,
        "formerNames": release.former_names,
        "set": release.set,
        "volumeMl": release.volume,
        "status": release.status,
        "statusBasis": release.status_basis,
        "statusDate": release.status_date,
        "introduced": release.introduced,
        "productCode": release.product_code,
        "ean": release.ean,
        "additionalEans": release.additional_eans,
        "shopBarcodes": [
            {"ean": ean, "statedBy": sorted(sources)} for ean, sources in sorted(release.shop_barcodes.items())
        ],
        "skus": [_sku_yaml(entry, release) for entry in sorted(release.skus, key=lambda e: e.code)],
        "colourFamily": release.colour_family,
        "colourless": True if release.colourless else None,
        "colourGroup": release.colour_group,
        "tone": release.tone,
        "imageUrl": release.image_url,
        "supersedes": [_link(old, reason) for old, reason in release.supersedes],
        "supersededBy": _link(*release.superseded_by) if release.superseded_by else None,
    }
    return {key: value for key, value in row.items() if value is not None and value != [] and value != {}}


def render(result: Build) -> dict[str, str]:
    """brandSlug -> the roster file's text. A brand with no release gets no file."""
    out: dict[str, str] = {}
    for slug, display in BRANDS.items():
        releases = sorted((r for r in result.releases if r.brand == slug), key=lambda r: r.key)
        if not releases:
            continue
        document = {"brand": display, "brandSlug": slug, "releases": [release_yaml(r) for r in releases]}
        out[slug] = HEADER + dump_yaml(document)
    return out


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--data", type=Path, default=DEFAULT_DATA, help="data root (default: the repo's data/)")
    parser.add_argument("--report", type=Path, help="also write the run's report as JSON here")
    args = parser.parse_args(argv)

    evidence = load_evidence(args.data)
    if not evidence.trade and not evidence.register:
        print(f"no {TRADE_SOURCE} evidence under {args.data}: nothing written", file=sys.stderr)
        return 1
    result = build(evidence)
    outputs = render(result)
    out_dir = args.data / ROSTERS_DIR
    out_dir.mkdir(parents=True, exist_ok=True)
    for slug, text in outputs.items():
        (out_dir / f"{slug}.yaml").write_text(text, encoding="utf-8", newline="\n")
    for slug in BRANDS:
        if slug not in outputs:
            print(f"{slug}: no release in the evidence; no file written")
    report = result.report.as_dict()
    for slug in outputs:
        print(f"{slug}: {report['counts'].get(f'releases.{slug}', 0)} releases")
    for key, lines in report["lines"].items():
        print(f"{key}: {len(lines)}")
    if args.report:
        args.report.parent.mkdir(parents=True, exist_ok=True)
        args.report.write_text(json.dumps(report, indent=1, sort_keys=True, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    return 0


if __name__ == "__main__":
    sys.exit(main())
