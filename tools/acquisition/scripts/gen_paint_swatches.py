"""Generate data/paints/swatches/<brand>.yaml — colours extracted from manufacturer charts.

Reads data/paints/swatch-sources.yaml (per-brand chart configs), downloads each chart
(PoliteClient: pacing, browser-UA profile where the WAF demands it, WARHUB_HTTP_CACHE_DIR
cache), samples swatch colours — anchored to the vector code labels for PDFs (see
swatch/pdf_chart.py), to the chips themselves for PDFs drawn as a table of cells (`type: pdf-cells`,
see swatch/pdf_cells.py) or to configured grid geometry for raster chart images (`type:
grid-image`, see swatch/grid_image.py) — and projects them onto the paint catalog's
identities — code-matched, once, here, so the C# SwatchApplier only ever does exact
"{Name}|{Set}" lookups (same architecture as the harvest bridge).

`type: gw-tiles` is the Games Workshop variant (issue #252). Its identities come from the brand's
ROSTER (data/paints/rosters/<slug>.yaml, generated from GW evidence) rather than from product
codes, its images are GW's storefront tiles (swatch/gw_tile.py for the raster renders,
swatch/svg_fill.py for the Dry/Spray SVGs), and it fills a hex only where a per-set CALIBRATION
against the archive hexes passes -- see `_run_gw_tiles`.

Outputs, all committed / reviewable:
- data/paints/swatches/<brand>.yaml — entries ONLY for catalog paints whose hex is empty
  (the fill set), with full provenance (chart id+url+sha256, page, code, confidence). GW roster
  brands key theirs `release:<releaseKey>` and also carry every tile's raw measurement (`sample`,
  and `gradient` for Contrast/Shade), with `hex` only where the fill is allowed.
- data/review/swatches/<brand>-<chart>.jpg — contact sheet per chart: sampled crop next to
  the extracted colour for every code, the calibration/audit artifact. gw-tiles writes one sheet
  per set (`<brand>-<chart>-<set>.jpg`, worst calibration rows first) plus
  `<brand>-<chart>-calibration.yaml`, the machine-readable calibration.
- stdout: cross-check summary (chart colour vs existing catalog hex — REPORTED, never
  applied) and unmatched chart codes.

Run it by hand for a chart source: after adding or refreshing a chart config, review the contact
sheets and commit. The GW tiles are also refreshed every week by paint-catalog-update.yml's
"Refresh GW tile swatches" step, which fetches only a tile not yet measured at its current image
URL and layout, and its PR carries the result. Requires the `swatch` extra; from
tools/acquisition:
`uv run --extra swatch python scripts/gen_paint_swatches.py [brand ...] [--config PATH]
[--refetch] [--offline]`
- `--refetch` re-downloads GW tiles whose committed entry already records the same imageUrl
  (normally skipped);
- `--offline` fetches nothing: gw-tiles re-projects the committed measurements against the current
  rosters and archives (calibration, hex decisions), and every other chart kind is skipped.
"""
from __future__ import annotations

import argparse
import hashlib
import io
import json
import re
import sys
import warnings
from dataclasses import dataclass
from pathlib import Path
from typing import Callable

import yaml

REPO = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(REPO / "tools/acquisition/src"))

from warhub_acquisition.acquire.client import BROWSER_UA, UA, FetchError, PoliteClient  # noqa: E402
from warhub_acquisition.swatch.colour import delta_e_rgb, hex_to_rgb, rgb_to_hex  # noqa: E402
from warhub_acquisition.swatch.grid_image import CellSample, GridSpec, extract_grid  # noqa: E402
from warhub_acquisition.swatch.gw_tile import (  # noqa: E402
    FLAT_MAX_SPREAD,
    GRADIENT_LAYOUTS,
    MAX_TILE_PIXELS,
    CalibrationGate,
    GradientStop,
    GwTilesSpec,
    PositionFit,
    Stats,
    calibrate_flat,
    calibrate_position,
    calibration_kind,
    gradient_dict,
    interpolate,
    judge,
    measure_tile,
    stops_from_dict,
    summarize,
)
from warhub_acquisition.swatch.item_image import ItemImageSpec, sample_item, template_url  # noqa: E402
from warhub_acquisition.swatch.pdf_cells import CellChartSpec, canonical_code, extract_cells  # noqa: E402
from warhub_acquisition.swatch.pdf_chart import (  # noqa: E402
    RENDER_DPI,
    ChartSpec,
    SampleSpec,
    extract_chart,
    normalize_label,
)
from warhub_acquisition.swatch.svg_fill import sniff, svg_fill  # noqa: E402
from warhub_acquisition.yamlio import dump_yaml, read_yaml  # noqa: E402

# `--config <path>` lets calibration runs (parallel agents, throwaway experiments) use their own
# spec file without racing edits on the committed one; positional args stay brand filters.
CONFIG = REPO / "data/paints/swatch-sources.yaml"
BRANDS_DIR = REPO / "data/paints/brands"
EVIDENCE_DIR = REPO / "data/evidence/products"
OUT_DIR = REPO / "data/paints/swatches"
REVIEW_DIR = REPO / "data/review/swatches"
RELEASE_PREFIX = "release:"
# The paint archive's `details.hexBasis` (issue #252): where a record's hex came from, when the
# paint tool knows. Its SwatchApplier records the swatch entry's `method` on every hex it fills --
# this generator's own `gw-tile` / `svg-fill`, or `chart` for every other chart kind -- and an
# override that sets a hex records `override`. Any other hex has no basis (unknown, never guessed).
OWN_FILL_BASES = frozenset({"gw-tile", "svg-fill"})
REFERENCE_BASES = frozenset({"chart", "override"})


def load_specs(path: Path | None = None) -> dict[str, tuple[dict, list]]:
    """brand slug -> (brand config, chart specs). A spec is a ChartSpec (pdf), CellChartSpec,
    GridSpec, ItemImageSpec or GwTilesSpec."""
    config = yaml.safe_load((path or CONFIG).read_text(encoding="utf-8")) or {}
    result: dict[str, tuple[dict, list]] = {}
    for slug, brand_cfg in config.items():
        charts: list = []
        for chart in brand_cfg.get("charts") or []:
            if chart.get("type") == "item-image":
                raw_regions = chart.get("regions") or [chart.get("region") or {}]
                charts.append(
                    ItemImageSpec(
                        chart_id=chart["id"],
                        url_template=chart.get("urlTemplate"),
                        code_pad=int(chart.get("codePad", 0)),
                        spellings=dict(chart.get("spellings") or {}),
                        use_catalog_images=bool(chart.get("useCatalogImages", False)),
                        regions=tuple(
                            CellSample(
                                x0=float(r.get("x0", 0.1)),
                                y0=float(r.get("y0", 0.1)),
                                x1=float(r.get("x1", 0.9)),
                                y1=float(r.get("y1", 0.9)),
                            )
                            for r in raw_regions
                        ),
                        set_name=chart.get("set"),
                        set_prefix=chart.get("setPrefix"),
                        skip_codes=frozenset(str(c) for c in chart.get("skipCodes") or ()),
                        reject_backdrop=bool(chart.get("rejectBackdrop", True)),
                        max_spread=float(chart.get("maxSpread", 60.0)),
                    )
                )
                continue
            if chart.get("type") == "stated":
                charts.append(StatedSpec(chart["id"], chart["source"]))
                continue
            # gw-tiles has no `sample` block either, so it has to branch before the generic read
            # below -- `chart["sample"]` would KeyError on it.
            if chart.get("type") == "gw-tiles":
                charts.append(_gw_tiles_spec(slug, chart))
                continue
            if chart.get("type") == "pdf-cells":
                chip = chart["chip"]
                charts.append(
                    CellChartSpec(
                        chart_id=chart["id"],
                        url=chart["url"],
                        pages=tuple(int(n) for n in chart["pages"]),
                        chip_width=(float(chip["minWidth"]), float(chip["maxWidth"])),
                        chip_height=(float(chip["minHeight"]), float(chip["maxHeight"])),
                        bare_prefix={int(n): str(v) for n, v in (chart.get("barePrefix") or {}).items()},
                        badge=hex_to_rgb(chart["badge"]) if chart.get("badge") else None,
                        inset=float(chip.get("inset", 0.2)),
                    )
                )
                continue
            sample = chart["sample"]
            if chart.get("type") == "grid-image":
                grid = chart["grid"]
                names = tuple(str(n) for n in chart.get("names") or ())
                codes = chart["codes"] if not names else {"prefix": "", "start": 0}
                if names and not chart.get("set"):
                    raise SystemExit(f"{slug}/{chart['id']}: names needs `set`, since two ranges can share a name")
                charts.append(
                    GridSpec(
                        chart_id=chart["id"],
                        url=chart["url"],
                        origin_x=float(grid.get("originX", 0)),
                        origin_y=float(grid.get("originY", 0)),
                        cell_w=float(grid["cellWidth"]),
                        cell_h=float(grid["cellHeight"]),
                        cols=int(grid["cols"]),
                        rows=int(grid["rows"]),
                        code_prefix=str(codes["prefix"]),
                        codes=tuple(f"{codes['prefix']}{c}" for c in codes.get("list") or ()),
                        code_start=int(codes.get("start", 0)),
                        code_pad=int(codes.get("pad", 0)),
                        max_count=None if codes.get("maxCount") is None else int(codes["maxCount"]),
                        skip_cells=frozenset(int(i) for i in (chart if names else codes).get("skipCells") or ()),
                        names=names,
                        sample=CellSample(
                            x0=float(sample["x0"]),
                            y0=float(sample["y0"]),
                            x1=float(sample["x1"]),
                            y1=float(sample["y1"]),
                        ),
                        set_name=chart.get("set"),
                        gradient_stops=int(chart.get("gradientStops", 0)),
                        page=None if chart.get("page") is None else int(chart["page"]),
                    )
                )
                continue
            charts.append(
                ChartSpec(
                    chart_id=chart["id"],
                    url=chart["url"],
                    # `codePattern` is optional ONLY for a name-anchored chart, and the empty
                    # default is never used as a regex there -- `sample_page` branches before
                    # reading it. Left required otherwise so a typo'd key still fails loudly.
                    code_pattern=chart.get("codePattern", ""),
                    anchor_names=bool(chart.get("anchorNames", False)),
                    cell_gap=float(chart.get("cellGap", 12.0)),
                    pages=tuple(chart.get("pages") or (0,)),
                    sample=SampleSpec(
                        dx=float(sample["dx"]),
                        dy=float(sample["dy"]),
                        width=float(sample["width"]),
                        height=float(sample["height"]),
                        inset=float(sample.get("inset", 0.2)),
                    ),
                    set_name=chart.get("set"),
                )
            )
        result[slug] = (brand_cfg, charts)
    return result


def _gw_tiles_spec(slug: str, chart: dict) -> GwTilesSpec:
    gate = chart.get("gate") or {}
    groups: dict[str, tuple[str, ...]] = {}
    for set_name, group in (chart.get("calibrateWith") or {}).items():
        if isinstance(group, str):
            group = [group]
        groups[str(set_name)] = tuple(str(s) for s in group or ())
    try:
        return GwTilesSpec(
            chart_id=chart["id"],
            roster=str(chart["roster"]),
            layouts={str(k): str(v) for k, v in (chart.get("layouts") or {}).items()},
            calibrate_with=groups,
            gate=CalibrationGate(
                median=float(gate.get("median", 2.5)),
                p90=float(gate.get("p90", 5.0)),
                min_n=int(gate.get("minN", 10)),
            ),
            max_spread=float(chart.get("maxSpread", FLAT_MAX_SPREAD)),
        )
    except (KeyError, ValueError) as exc:
        raise SystemExit(f"{slug}/{chart.get('id')}: invalid gw-tiles chart -- {exc}") from exc


def load_catalog(slug: str, set_name: str | None = None, set_prefix: str | None = None) -> dict[str, dict]:
    """productCode -> {key, hex} for the brand's committed catalog, or for one of its sets, or for the
    sets whose names begin with `set_prefix`.

    A code can name a paint in several sets (Tamiya's XF-1 is a jar of 23 ml, one of 10 ml and an
    enamel), so a chart of one set reads that set."""
    path = BRANDS_DIR / f"{slug}.yaml"
    if not path.exists():
        return {}
    paints = yaml.safe_load(path.read_text(encoding="utf-8")).get("paints") or []
    by_code: dict[str, dict] = {}
    for p in paints:
        code = str(p.get("productCode") or "")
        if not code:
            continue
        details = p.get("details") or {}
        if set_name is not None and (details.get("set") or "") != set_name:
            continue
        if set_prefix is not None and not (details.get("set") or "").startswith(set_prefix):
            continue
        by_code.setdefault(
            code,
            {"key": f"{p['name']}|{details.get('set') or ''}", "hex": details.get("hex") or "",
             "set": details.get("set") or "", "imageUrl": p.get("imageUrl") or "",
             "colourless": p.get("colourless") is True},
        )
    return by_code


def load_uncoded(slug: str) -> set[str]:
    """The `{Name}|{Set}|` keys of the paints in the brand's committed catalog that have no code."""
    path = BRANDS_DIR / f"{slug}.yaml"
    paints = (yaml.safe_load(path.read_text(encoding="utf-8")).get("paints") or []) if path.exists() else []
    return {f"{p['name']}|{(p.get('details') or {}).get('set') or ''}|" for p in paints if not p.get("productCode")}


def load_named(slug: str, set_name: str) -> dict[str, dict]:
    """name -> {key, hex, code} for one set of the brand's committed catalog, for a chart that prints
    names only. A name two paints of the set share is left out: it says which of them for neither."""
    path = BRANDS_DIR / f"{slug}.yaml"
    paints = (yaml.safe_load(path.read_text(encoding="utf-8")).get("paints") or []) if path.exists() else []
    by_name: dict[str, list[dict]] = {}
    for p in paints:
        details = p.get("details") or {}
        if details.get("set") == set_name:
            by_name.setdefault(p["name"], []).append(
                {"key": f"{p['name']}|{set_name}", "hex": details.get("hex") or "", "set": set_name,
                 "code": str(p.get("productCode") or ""), "colourless": p.get("colourless") is True}
            )
    return {name: found[0] for name, found in by_name.items() if len(found) == 1}


def make_client(brand_cfg: dict) -> PoliteClient:
    # `rps` per brand, default 0.2 (one request every 5 s) as before. The GW brands set 0.5, the
    # 2 s spacing their storefront source (mfr-gw-webstore-paints) already uses on the same host.
    # The first full tile pass, on 2026-12-20, fetched 470 images (citadel-colour 34,
    # warhammer-colour 436): about 16 min at 0.5 against 39 min at 0.2. A later pass fetches a tile
    # only when its committed entry has no measurement of that imageUrl under the set's layout.
    return PoliteClient(
        None,
        rps=float(brand_cfg.get("rps", 0.2)),
        user_agent=BROWSER_UA if brand_cfg.get("uaProfile") == "browser" else UA,
        timeout=120.0,
    )


def contact_sheet(swatches, renders, out_path: Path, *, row_h: int = 44, crop_w: int = 120) -> None:
    # Grid charts pass a larger row_h/crop_w: their crop is the FULL cell whose printed code
    # must stay legible (the sheet's self-verification), so it must not be thumbnailed down.
    from PIL import Image, ImageDraw

    if not swatches:
        return
    color_w, text_w, pad = 90, 90, 6
    width = text_w + crop_w + color_w + 4 * pad
    sheet = Image.new("RGB", (width, row_h * len(swatches) + pad), "white")
    draw = ImageDraw.Draw(sheet)
    for i, sw in enumerate(sorted(swatches, key=lambda s: s.code)):
        y = i * row_h + pad
        draw.text((pad, y + 8), f"{sw.code} p{sw.page}", fill="black")
        draw.text((pad, y + 22), f"{sw.hex} {sw.confidence}", fill="gray")
        crop = renders[sw.page].crop(sw.crop_box_px)
        crop.thumbnail((crop_w, row_h - 2 * pad))
        sheet.paste(crop, (text_w + pad, y))
        draw.rectangle(
            (text_w + crop_w + 2 * pad, y, text_w + crop_w + 2 * pad + color_w, y + row_h - 2 * pad),
            fill=sw.rgb,
        )
    out_path.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(out_path, quality=82)


def _run_item_image(slug, spec, catalog, client, applied, cross_checks, unmatched) -> None:
    """One image per code: fill every colour-less catalog paint the spec covers, and sample a
    deterministic slice of already-coloured ones as the calibration cross-check.

    `spec.skip_codes` is the third case -- sampled for the sheet, never filled."""
    from PIL import Image

    targets = []       # (code, entry, url, mode) -- "fill" | "check" | "sheet"
    check_budget = 40  # coloured paints sampled for the distance distribution
    for code in sorted(catalog):
        entry = catalog[code]
        if entry["colourless"]:
            continue  # a clear coat's picture shows what is behind it
        url = template_url(spec, code, entry["key"].rpartition("|")[0]) if spec.url_template else entry["imageUrl"]
        if not url:
            continue
        # A skipped code is never FILLED -- see ItemImageSpec.skip_codes. It is still sampled,
        # so it keeps its contact-sheet row: the artifact a reviewer uses to judge whether the
        # skip was right has to show what the sample would have been. "sheet" rather than
        # "check" because a colour-less paint has no catalog hex to measure a distance against.
        if code in spec.skip_codes:
            targets.append((code, entry, url, "check" if entry["hex"] else "sheet"))
        elif not entry["hex"]:
            targets.append((code, entry, url, "fill"))
        elif check_budget > 0:
            targets.append((code, entry, url, "check"))
            check_budget -= 1

    rows = []  # (swatch, crop PIL) for the sheet
    filled = checked = fetch_misses = rejected = skipped = 0
    distances = []
    for code, entry, url, mode in targets:
        try:
            raw = client.get_response(url).content
            image = Image.open(io.BytesIO(raw))
        except (FetchError, OSError):
            fetch_misses += 1
            unmatched.append(f"{spec.chart_id}: {code} image unavailable ({url})")
            continue
        swatch, reason = sample_item(image, code, spec)
        if swatch is None:
            rejected += 1
            unmatched.append(f"{spec.chart_id}: {code} rejected -- {reason}")
            continue
        rows.append((swatch, image.convert("RGB").crop(swatch.crop_box_px)))
        if mode == "sheet":
            skipped += 1
            unmatched.append(
                f"{spec.chart_id}: {code} not filled (skipCodes) -- would have been {swatch.hex}"
            )
        elif mode == "fill":
            filled += 1
            applied.setdefault(
                f"{entry['key']}|{code}",
                {
                    "hex": swatch.hex,
                    "code": code,
                    "method": "item-image",
                    "chart": spec.chart_id,
                    "source": url if spec.url_template else "catalog imageUrl",
                    "confidence": swatch.confidence,
                },
            )
        else:
            checked += 1
            have = entry["hex"].lstrip("#")
            got = swatch.hex.lstrip("#")
            dist = sum(
                (int(have[i : i + 2], 16) - int(got[i : i + 2], 16)) ** 2 for i in (0, 2, 4)
            ) ** 0.5
            distances.append(dist)
            if dist > 40:
                cross_checks.append(
                    f"{spec.chart_id}: {code} sampled {swatch.hex} vs catalog {entry['hex']} (d={dist:.0f})"
                )

    if rows:
        renders = {}
        sheet_swatches = []
        for i, (sw, crop) in enumerate(rows):
            # contact_sheet crops renders[page] by crop_box; give each row its own page image
            fake = sw.__class__(**{**sw.__dict__, "page": i, "crop_box_px": (0, 0, *crop.size)})
            renders[i] = crop
            sheet_swatches.append(fake)
        contact_sheet(sheet_swatches, renders, REVIEW_DIR / f"{slug}-{spec.chart_id}.jpg")

    stats = ""
    if distances:
        distances.sort()
        med = distances[len(distances) // 2]
        within = sum(1 for d in distances if d <= 40) / len(distances) * 100
        stats = f" calibration: median d={med:.1f}, {within:.0f}% within 40 (n={len(distances)})"
    print(
        f"{slug}/{spec.chart_id}: filled={filled} cross-checked={checked} "
        f"misses={fetch_misses} rejected={rejected}"
        f"{f' skipped={skipped}' if skipped else ''}{stats}"
    )


# --- gw-tiles ----------------------------------------------------------------------------------------


def _resolve(path_text: str) -> Path:
    path = Path(path_text)
    return path if path.is_absolute() else REPO / path


def load_roster(path: Path) -> dict[str, dict]:
    """releaseKey -> release, from a roster written by gen_gw_paint_roster.py."""
    data = read_yaml(path) or {}
    releases: dict[str, dict] = {}
    for release in data.get("releases") or []:
        key = str(release.get("releaseKey") or "")
        if not key:
            raise SystemExit(f"{path}: a release has no releaseKey")
        if key in releases:
            raise SystemExit(f"{path}: duplicate releaseKey {key}")
        releases[key] = release
    return releases


def load_committed(slug: str) -> dict[str, dict]:
    path = OUT_DIR / f"{slug}.yaml"
    if not path.exists():
        return {}
    return (yaml.safe_load(path.read_text(encoding="utf-8")) or {}).get(slug) or {}


def _relabel_partners(release: dict) -> list[tuple[str, str]]:
    """(brandSlug, releaseKey) of every `relabel` link, either direction. `supersededBy` is a
    single link in the roster contract; a list is read the same way."""
    partners: set[tuple[str, str]] = set()
    for name in ("supersedes", "supersededBy"):
        links = release.get(name)
        if isinstance(links, dict):
            links = [links]
        for link in links or []:
            if (
                isinstance(link, dict)
                and link.get("reason") == "relabel"
                and link.get("brandSlug")
                and link.get("releaseKey")
            ):
                partners.add((str(link["brandSlug"]), str(link["releaseKey"])))
    return sorted(partners)


def _tile_code(release: dict) -> str:
    listed = sorted(
        str(s["code"]) for s in release.get("skus") or [] if isinstance(s, dict) and s.get("listed") and s.get("code")
    )
    return listed[0] if listed else str(release.get("productCode") or "")


def _hex_or_none(value) -> str | None:
    try:
        return rgb_to_hex(hex_to_rgb(str(value))) if value else None
    except ValueError:
        return None


@dataclass(frozen=True)
class Reference:
    hex: str | None  # the reference colour: the release's own record, else a relabel partner's
    source: str  # "archive" | "relabel:<brandSlug>" | "none"
    self_filled: bool = False  # `hex` is a fill this generator emitted: never a calibration reference
    basis: str | None = None  # the record's details.hexBasis, when it has one


def _hex_basis(details: dict, brand: str, release_key: str) -> str | None:
    """A record's `details.hexBasis`, or None when it has none. A value outside the vocabulary stops
    the run: whether an unknown basis is this generator's own fill or a reference cannot be guessed,
    and either guess is harmful (a reference treated as ours could be overwritten by a sticky hex;
    a fill of ours treated as a reference would let the calibration confirm itself)."""
    value = details.get("hexBasis")
    basis = "" if value is None else str(value).strip()
    if not basis:
        return None
    if basis not in OWN_FILL_BASES | REFERENCE_BASES:
        raise SystemExit(
            f"{BRANDS_DIR / (brand + '.yaml')}: release {release_key} has hexBasis {basis!r}; gen_paint_swatches.py "
            f"knows {sorted(OWN_FILL_BASES)} (its own fills) and {sorted(REFERENCE_BASES)} (references). "
            "Place the new basis in OWN_FILL_BASES or REFERENCE_BASES."
        )
    return basis


@dataclass(frozen=True)
class StatedSpec:
    """A source whose rows state the colour as a number (`hints.hex`): `type: stated`, `source: <id>`."""

    chart_id: str
    source: str


def _run_stated(slug: str, spec: StatedSpec, catalog: dict[str, dict], applied: dict[str, dict], unmatched: list[str]) -> None:
    """Fill from the committed evidence: nothing is fetched and nothing is measured, so there is no sheet."""
    filled = 0
    for line in (EVIDENCE_DIR / spec.source / "observations.jsonl").read_text(encoding="utf-8").splitlines():
        row = json.loads(line)
        code, colour = str(row.get("sku") or ""), (row.get("hints") or {}).get("hex")
        if not colour:
            continue
        entry = catalog.get(code)
        if entry is None:
            unmatched.append(f"{spec.chart_id}: {code} is not in the catalog")
        elif not entry["colourless"]:
            filled += 1
            applied.setdefault(f"{entry['key']}|{code}", {"hex": colour.upper(), "code": code, "method": "stated",
                                                          "chart": spec.chart_id, "source": row["url"], "confidence": "high"})
    print(f"{slug}/{spec.chart_id}: filled={filled}")


class _GwContext:
    """Archive records by releaseKey and this generator's own committed fills, per brand, read once
    per run (both are inputs; nothing a run writes is read back by the same run)."""

    def __init__(self) -> None:
        self._archives: dict[str, dict[str, dict]] = {}
        self._fills: dict[str, dict[str, str]] = {}

    def archive(self, slug: str) -> dict[str, dict]:
        if slug not in self._archives:
            path = BRANDS_DIR / f"{slug}.yaml"
            records: dict[str, dict] = {}
            if path.exists():
                for paint in (read_yaml(path) or {}).get("paints") or []:
                    key = str(paint.get("releaseKey") or "")
                    if key:
                        records.setdefault(key, paint)
            self._archives[slug] = records
        return self._archives[slug]

    def fills(self, slug: str) -> dict[str, str]:
        if slug not in self._fills:
            fills: dict[str, str] = {}
            for key, entry in load_committed(slug).items():
                hex_value = _hex_or_none((entry or {}).get("hex"))
                if key.startswith(RELEASE_PREFIX) and hex_value:
                    fills[key[len(RELEASE_PREFIX):]] = hex_value
            self._fills[slug] = fills
        return self._fills[slug]

    def reference(self, slug: str, release_key: str, release: dict) -> Reference:
        """The colour this release is judged against: the hex of the record holding its releaseKey
        in the brand's archive, else of a relabel partner's record (issue #252); none otherwise.

        A hex this generator put there is flagged `self_filled`. Once the paint tool has applied a
        tile fill the archive holds it, and counting it as a reference would let the calibration
        confirm itself. The record's `details.hexBasis` decides when present: `gw-tile` /
        `svg-fill` are ours, `chart` / `override` are references whatever their value. Without one
        (an archive written before hexBasis existed), a hex equal to one of this generator's
        committed fills for the release or its relabel partner counts as ours.

        A genuine reference on any candidate outranks a fill of ours on an earlier one: the
        release's own record may hold our old fill while its relabel partner has since gained a
        colour of its own."""
        partners = _relabel_partners(release)
        ours = {h for h in [self.fills(slug).get(release_key)] + [self.fills(b).get(k) for b, k in partners] if h}
        candidates = [((slug, release_key), "archive")] + [((b, k), f"relabel:{b}") for b, k in partners]
        own_fill: Reference | None = None
        for (brand, key), source in candidates:
            details = (self.archive(brand).get(key) or {}).get("details") or {}
            hex_value = _hex_or_none(details.get("hex"))
            if not hex_value:
                continue
            basis = _hex_basis(details, brand, key)
            if not (basis in OWN_FILL_BASES if basis else hex_value in ours):
                return Reference(hex=hex_value, source=source, basis=basis)
            own_fill = own_fill or Reference(hex=hex_value, source=source, self_filled=True, basis=basis)
        return own_fill or Reference(hex=None, source="none")


@dataclass
class _Tile:
    key: str
    release_key: str
    set_name: str
    name: str
    layout: str  # the set's configured layout
    code: str
    image_url: str
    sha256: str | None
    method: str  # gw-tile | svg-fill
    measured: str  # the layout the measurement was taken under ("svg" for svg-fill)
    raw: str | None  # flat/svg: the measured colour
    stops: tuple[GradientStop, ...]  # gradients: the measured stops
    fetched: bool
    image: object | None = None  # the decoded raster, fetched tiles only (contact sheet)


def _tile_from_entry(key: str, rk: str, release: dict, layout: str, entry: dict) -> _Tile | None:
    """A committed entry's measurement, if it is one this layout can use."""
    method, measured = entry.get("method"), entry.get("layout")
    raw = _hex_or_none(entry.get("sample"))
    stops: tuple[GradientStop, ...] = ()
    if method == "svg-fill":
        measured = "svg"
    elif method == "gw-tile" and measured in GRADIENT_LAYOUTS:
        stops, raw = stops_from_dict(entry.get("gradient")), None
    elif not (method == "gw-tile" and measured == "flat"):
        return None
    if not raw and not stops:
        return None
    return _Tile(
        key=key, release_key=rk, set_name=str(release.get("set") or ""), name=str(release.get("name") or ""),
        layout=layout, code=_tile_code(release) or str(entry.get("code") or ""),
        image_url=str(entry.get("imageUrl") or ""), sha256=entry.get("sourceSha256"), method=str(method),
        measured=str(measured), raw=raw, stops=stops, fetched=False,
    )


def _reusable(tile: _Tile | None, layout: str) -> bool:
    # Whether re-downloading could change the measurement: an SVG fill is the same fill whatever the
    # set's layout, a raster measurement is reusable only under its own layout.
    return tile is not None and (tile.method == "svg-fill" or tile.measured == layout)


def _fits_layout(tile: _Tile) -> bool:
    """Whether the set's calibration can judge this measurement: only one taken under the set's
    current layout. A measurement carried over from an older layout (a failed fetch, --offline, a
    release with no image now) is recorded but neither calibrates nor fills. A flat sample says
    nothing about a gradient set's position, a horizontal profile nothing about a vertical one, a
    raster sample was not read by the svg-fill method an svg group vouches for, and an svg fill in a
    flat set waits until the config says its set is svg."""
    return tile.measured == tile.layout


def _measure_payload(payload: bytes, layout: str, spec: GwTilesSpec):
    """(method, measured layout, raw hex, stops, image) or a refusal reason (str)."""
    kind = sniff(payload)
    if kind == "svg":
        fill, reason = svg_fill(payload)
        return ("svg-fill", "svg", fill.hex, (), None) if fill else reason
    if kind is None:
        return "unrecognised content (neither a raster image nor an SVG)"
    if layout == "svg":
        return f"set layout is svg but the tile is a {kind} raster"
    from PIL import Image

    # The bytes come from the network, so ANY decoder failure is a refusal, never a crash: one bad
    # tile must not abort the run, which would write no swatch file and no report and skip every
    # later brand. Pillow raises DecompressionBombError (not an OSError) past 179 M px and only
    # warns from 89.5 M px; the warning is promoted to an error here, and a header bigger than
    # MAX_TILE_PIXELS is refused before a single pixel is decoded.
    try:
        with warnings.catch_warnings():
            warnings.simplefilter("error", Image.DecompressionBombWarning)
            image = Image.open(io.BytesIO(payload))
            width, height = image.size
            if width * height > MAX_TILE_PIXELS:
                return f"{kind} too large for a tile ({width}x{height} > {MAX_TILE_PIXELS} pixels)"
            image.load()
    except Exception as exc:  # noqa: BLE001 -- see above
        return f"unreadable {kind} ({type(exc).__name__}: {exc})"
    measurement, reason = measure_tile(image, layout, max_spread=spec.max_spread)
    if measurement is None:
        return reason
    return ("gw-tile", layout, measurement.hex, measurement.stops, image)


def _fit(pairs: list[tuple[_Tile, tuple[int, int, int]]], layout: str) -> PositionFit:
    """One calibration group's fit from its (tile, reference) pairs: a position along the axis for
    gradient layouts, the plain sample-vs-reference statistics otherwise."""
    if calibration_kind(layout) in GRADIENT_LAYOUTS:
        return calibrate_position([(t.stops, ref) for t, ref in pairs])
    return PositionFit(position=None, stats=calibrate_flat([(hex_to_rgb(t.raw), ref) for t, ref in pairs]))


def _own_stats(pairs: list[tuple[_Tile, tuple[int, int, int]]], fit: PositionFit) -> Stats:
    """A set's own agreement under its group's fit (the errors the group is judged on, restricted to
    the set's own pairs). Reported for a set that borrows a calibration, never gated: it shows
    whether the borrowing still fits the set."""
    if fit.position is not None:
        return summarize([delta_e_rgb(interpolate(t.stops, fit.position), ref) for t, ref in pairs if t.stops])
    return summarize([delta_e_rgb(hex_to_rgb(t.raw), ref) for t, ref in pairs if t.raw])


def _sample(tile: _Tile, fit: PositionFit) -> tuple[str | None, float | None]:
    if tile.stops:
        if fit.position is None or not _fits_layout(tile):
            return None, None  # a position on another axis (or none) says nothing about these stops
        return rgb_to_hex(interpolate(tile.stops, fit.position)), fit.position
    return tile.raw, None


def _r2(value: float | None) -> float | None:
    return None if value is None else round(value, 2)


def _set_slug(name: str) -> str:
    return re.sub(r"[^a-z0-9]+", "-", name.lower()).strip("-") or "unnamed"


def _run_gw_tiles(slug, spec: GwTilesSpec, client, committed, ctx: _GwContext, unmatched, *, refetch: bool):
    """Measure every roster release's tile, calibrate per set, and project entries.

    Returns (entries keyed `release:<releaseKey>`, the releaseKeys whose committed entries the
    ratchet may carry: every roster release except the colourless ones, whose stale colour must
    not outlive the roster saying they have none), or None when the brand has no roster file -- the
    caller must then leave the committed swatch file alone, since the ratchet keeps an entry only
    while its release is in the roster.

    ONE ENTRY PER RELEASE WITH A MEASUREMENT: `code` (the listed SKU), `imageUrl`, `sourceSha256`,
    `method` (gw-tile | svg-fill), `layout`, `sample` (flat/svg: the raw colour; gradients: the
    colour at the set's calibrated `position`) and `gradient` (gradient layouts). `hex` -- the only
    field the paint tool fills from -- is emitted when the set's calibration passes AND neither
    the release's own archive record nor its relabel partner holds a hex (the paint tool shares a
    relabelled pot's colour itself, and a fresh roster hex would overwrite an archive one). A hex
    this generator filled earlier does not count (`_GwContext.reference`).

    A hex once emitted is STICKY while the release stays in the roster and no genuine reference
    appears: the paint tool then holds it in the archive with `hexBasis: gw-tile | svg-fill`,
    which is how `_GwContext.reference` tells it from a genuine reference and excludes it from
    later calibrations. A re-measured tile does not move a sticky hex, and neither does a run
    that finds our earlier fill in the archive without its entry's hex (pruned by hand, or filled
    for the relabel partner): it is left as it is.

    FETCHING. A tile is downloaded only when the committed entry does not already record a
    measurement of the same imageUrl under the same layout (or with --refetch). A failed fetch or a
    refused tile keeps the committed measurement, so one bad night never erases a colour.
    """
    roster_path = _resolve(spec.roster)
    if not roster_path.exists():
        print(f"{slug}/{spec.chart_id}: no roster at {spec.roster}; skipped, committed entries kept")
        return None
    releases = load_roster(roster_path)

    tiles: list[_Tile] = []
    unconfigured: dict[str, int] = {}
    colourless = no_image = fetched = 0
    lines: list[str] = []
    for rk in sorted(releases):
        release = releases[rk]
        set_name = str(release.get("set") or "")
        layout = spec.layout_for(set_name)
        if layout is None:
            unconfigured[set_name] = unconfigured.get(set_name, 0) + 1
            continue
        if release.get("colourless"):
            colourless += 1  # a medium has no colour to measure (cf. p3's skipCodes)
            continue
        key = RELEASE_PREFIX + rk
        entry = committed.get(key) or {}
        prior = _tile_from_entry(key, rk, release, layout, entry) if entry else None
        url = str(release.get("imageUrl") or "")
        tile = prior
        if not url:
            no_image += prior is None
        elif refetch or not _reusable(prior, layout) or entry.get("imageUrl") != url:
            if client is None:
                lines.append(f"{rk}: not fetched (--offline) {url}")
            else:
                try:
                    payload = client.get_response(url).content
                except FetchError as exc:
                    lines.append(f"{rk}: tile unavailable ({exc}) {url}")
                else:
                    fetched += 1
                    result = _measure_payload(payload, layout, spec)
                    if isinstance(result, str):
                        lines.append(f"{rk}: tile refused -- {result} ({url})")
                    else:
                        method, measured, raw, stops, image = result
                        tile = _Tile(
                            key=key, release_key=rk, set_name=set_name, name=str(release.get("name") or ""),
                            layout=layout, code=_tile_code(release), image_url=url,
                            sha256=hashlib.sha256(payload).hexdigest(), method=method, measured=measured,
                            raw=raw, stops=stops, fetched=True, image=image,
                        )
        else:
            tile.code = _tile_code(release) or tile.code
        if tile is not None:
            tiles.append(tile)

    # Calibration: one fit per calibration group (GwTilesSpec.calibration_sets: every svg set with
    # all the svg sets, the rest as `calibrateWith` says), from the tiles with a usable reference.
    refs = {t.key: ctx.reference(slug, t.release_key, releases[t.release_key]) for t in tiles}
    by_set: dict[str, list[_Tile]] = {}
    own_pairs: dict[str, list[tuple[_Tile, tuple[int, int, int]]]] = {}
    for t in tiles:
        by_set.setdefault(t.set_name, []).append(t)
        ref = refs[t.key]
        measured = bool(t.stops) if t.layout in GRADIENT_LAYOUTS else bool(t.raw)
        if ref.hex and not ref.self_filled and _fits_layout(t) and measured:
            own_pairs.setdefault(t.set_name, []).append((t, hex_to_rgb(ref.hex)))
    fits: dict[tuple[str, ...], PositionFit] = {}
    for set_name in sorted(by_set):
        group = spec.calibration_sets(set_name)
        if group not in fits:
            fits[group] = _fit([pair for s in group for pair in own_pairs.get(s, [])], spec.layouts[group[0]])

    entries: dict[str, dict] = {}
    rows: dict[str, list[dict]] = {}
    filled_by_set: dict[str, int] = {}
    for t in tiles:
        group = spec.calibration_sets(t.set_name)
        fit = fits[group]
        verdict = judge(fit.stats, spec.gate)
        sample, position = _sample(t, fit)
        ref = refs[t.key]
        sticky = _hex_or_none(committed.get(t.key, {}).get("hex"))
        if sticky and (not ref.hex or ref.self_filled):
            hex_out, fate = sticky, "filled"
        elif ref.hex and not ref.self_filled:
            # A genuine reference (an override, a chart, a relabel partner's own colour) outranks
            # even a fill this generator made earlier: emitting ours would overwrite it at merge time.
            hex_out, fate = None, f"not filled: reference hex present ({ref.source})"
        elif ref.hex:
            # Our earlier fill is in the archive but no entry of ours carries it any more: the
            # archive keeps it, unmoved by this run's measurement (as a sticky hex would be).
            hex_out, fate = None, f"not filled: the archive already holds our earlier fill ({ref.source})"
        elif not _fits_layout(t):
            # A committed measurement carried over (fetch failed, --offline, no image now) that was
            # taken under a layout the set no longer has: the set's calibration says nothing about it.
            hex_out, fate = None, f"not filled: measured as {t.measured}, set layout is {t.layout}"
        elif sample is None:
            hex_out, fate = None, "not filled: no calibrated position"
        elif verdict:
            hex_out, fate = None, f"not filled: calibration fails ({verdict})"
        else:
            hex_out, fate = sample, "filled"
        if hex_out:
            filled_by_set[t.set_name] = filled_by_set.get(t.set_name, 0) + 1
        entry: dict = {}
        if hex_out:
            entry["hex"] = hex_out
        entry["code"] = t.code
        entry["method"] = t.method
        entry["chart"] = spec.chart_id
        entry["layout"] = t.measured
        entry["imageUrl"] = t.image_url
        if t.sha256:
            entry["sourceSha256"] = t.sha256
        if sample:
            entry["sample"] = sample
        if position is not None:
            entry["position"] = position
        if t.stops:
            entry["gradient"] = gradient_dict(t.measured, t.stops)
        entries[t.key] = entry
        de = delta_e_rgb(hex_to_rgb(sample), hex_to_rgb(ref.hex)) if sample and ref.hex else None
        row = {"releaseKey": t.release_key, "name": t.name, "code": t.code, "method": t.method}
        if sample:
            row["sample"] = sample
        if ref.hex:
            row["reference"] = ref.hex
            row["referenceFrom"] = (
                ref.source
                + (f", hexBasis {ref.basis}" if ref.basis else "")
                + (" (own fill: not a reference)" if ref.self_filled else "")
            )
        if de is not None:
            row["dE00"] = round(de, 2)
        row["hex"] = fate
        rows.setdefault(t.set_name, []).append((de, t, row))

    report_sets: dict[str, dict] = {}
    for set_name in sorted(rows):
        group = spec.calibration_sets(set_name)
        fit = fits[group]
        verdict = judge(fit.stats, spec.gate)
        ordered = sorted(rows[set_name], key=lambda r: (-(r[0] if r[0] is not None else -1.0), r[1].release_key))
        block: dict = {
            "layout": spec.layouts[set_name],
            "calibratedOn": list(group),
            "tiles": len(ordered),
            "n": fit.stats.n,
        }
        if fit.stats.n:
            block.update(median=_r2(fit.stats.median), p90=_r2(fit.stats.p90), max=_r2(fit.stats.max))
        if fit.position is not None:
            block["position"] = fit.position
        if group != (set_name,):
            own = _own_stats(own_pairs.get(set_name, []), fit)
            block["own"] = {"n": own.n}
            if own.n:
                block["own"].update(median=_r2(own.median), p90=_r2(own.p90), max=_r2(own.max))
        block["passed"] = verdict is None
        if verdict:
            block["reason"] = verdict
        block["hexFilled"] = filled_by_set.get(set_name, 0)
        if fit.curve:
            block["curve"] = [{"pos": p, "median": _r2(s.median), "p90": _r2(s.p90)} for p, s in fit.curve]
        block["rows"] = [row for _, _, row in ordered]
        report_sets[set_name] = block
        print(
            f"{slug}/{spec.chart_id}/{set_name}: tiles={len(ordered)} calibration n={fit.stats.n}"
            + (f" median={fit.stats.median:.2f} p90={fit.stats.p90:.2f}" if fit.stats.n else "")
            + (f" at position {fit.position}" if fit.position is not None else "")
            + (" -> passes" if verdict is None else f" -> refused ({verdict})")
            + f"; hex filled={filled_by_set.get(set_name, 0)}"
        )
        if any(t.fetched for _, t, _ in ordered):
            tile_sheet(ordered, spec.gate, REVIEW_DIR / f"{slug}-{spec.chart_id}-{_set_slug(set_name)}.jpg")

    # The report states what the committed tiles say, never what this run did: how many tiles it
    # downloaded, or whether a fill is new or an earlier run's, would change the file on every run
    # that measured nothing new. The print lines carry the run's own numbers.
    report = {
        "brand": slug,
        "chart": spec.chart_id,
        "roster": spec.roster,
        "gate": {"median": spec.gate.median, "p90": spec.gate.p90, "minN": spec.gate.min_n},
        "releases": len(releases),
        "measured": len(tiles),
        "colourless": colourless,
        "withoutImage": no_image,
        "sets": report_sets,
    }
    if unconfigured:
        report["unconfiguredSets"] = dict(sorted(unconfigured.items()))
    if lines:
        report["unusable"] = sorted(lines)
    REVIEW_DIR.mkdir(parents=True, exist_ok=True)
    (REVIEW_DIR / f"{slug}-{spec.chart_id}-calibration.yaml").write_bytes(
        (
            "# GENERATED by tools/acquisition/scripts/gen_paint_swatches.py (gw-tiles) -- do not hand-edit.\n"
            "# Calibration of GW storefront tiles against the archive hexes, per set: n, median, p90 and\n"
            "# max dE00 (CIEDE2000) of the group the set calibrates on (`calibratedOn`; `own` is the set's\n"
            "# own share of it), the calibrated position of gradient sets with the median/p90 curve it\n"
            "# was chosen from, and one row per measured release, worst first.\n"
            + dump_yaml(report)
        ).encode("utf-8")
    )
    unmatched.extend(f"{spec.chart_id}: {line}" for line in sorted(lines))
    print(
        f"{slug}/{spec.chart_id}: releases={len(releases)} measured={len(tiles)} fetched={fetched} "
        f"colourless={colourless} unusable={len(lines)}"
        + (f" unconfigured sets={sorted(unconfigured)}" if unconfigured else "")
    )
    return entries, {rk for rk, release in releases.items() if not release.get("colourless")}


def tile_sheet(rows, gate: CalibrationGate, out_path: Path) -> None:
    """One row per measured tile, worst calibration distance first: the tile (fetched this run: the
    raster, or for an SVG tile the fill it declares, marked "svg"; carried from the committed file:
    "cached"), the measured gradient or colour, the sample and the reference side by side, and the
    numbers. A red frame marks a row beyond the gate's p90."""
    from PIL import Image, ImageDraw

    row_h, pad, thumb_w, strip_w, block_w, text_w = 64, 6, 52, 150, 52, 420
    width = pad + thumb_w + pad + strip_w + pad + block_w + pad + block_w + pad + text_w
    sheet = Image.new("RGB", (width, row_h * len(rows) + pad), "white")
    draw = ImageDraw.Draw(sheet)
    for i, (de, tile, row) in enumerate(rows):
        y = i * row_h + pad
        h = row_h - pad
        x = pad
        if tile.image is not None:
            thumb = tile.image.convert("RGB")
            thumb.thumbnail((thumb_w, h))
            sheet.paste(thumb, (x, y))
        elif tile.fetched and tile.method == "svg-fill" and tile.raw:
            # An SVG tile read this run has no raster: what it shows is the fill it declares.
            fill = hex_to_rgb(tile.raw)
            draw.rectangle((x, y, x + thumb_w - 1, y + h - 1), fill=fill, outline=(200, 200, 200))
            ink = (0, 0, 0) if 0.299 * fill[0] + 0.587 * fill[1] + 0.114 * fill[2] > 140 else (255, 255, 255)
            draw.text((x + 4, y + h - 16), "svg", fill=ink)
        else:
            draw.rectangle((x, y, x + thumb_w - 1, y + h - 1), outline=(200, 200, 200))
            draw.text((x + 4, y + h // 2 - 6), "cached", fill=(150, 150, 150))
        x += thumb_w + pad
        if tile.stops:
            for k in range(strip_w):
                draw.line((x + k, y, x + k, y + h - 1), fill=interpolate(tile.stops, tile.stops[0].pos + (tile.stops[-1].pos - tile.stops[0].pos) * k / max(1, strip_w - 1)))
        elif tile.raw:
            draw.rectangle((x, y, x + strip_w - 1, y + h - 1), fill=hex_to_rgb(tile.raw))
        x += strip_w + pad
        for colour in (row.get("sample"), row.get("reference")):
            if colour:
                draw.rectangle((x, y, x + block_w - 1, y + h - 1), fill=hex_to_rgb(colour))
            else:
                draw.rectangle((x, y, x + block_w - 1, y + h - 1), outline=(200, 200, 200))
            x += block_w + pad
        draw.text((x, y + 2), f"{row['name']}  {row['code']}  {row['releaseKey']}", fill="black")
        numbers = f"sample {row.get('sample', '-')}  ref {row.get('reference', '-')}"
        if de is not None:
            numbers += f"  dE00 {de:.2f}"
        draw.text((x, y + 20), numbers, fill="black")
        draw.text((x, y + 38), row["hex"][:70], fill=(90, 90, 90))
        if de is not None and de > gate.p90:
            draw.rectangle((1, y - 2, width - 2, y + h + 1), outline=(220, 0, 0), width=3)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(out_path, quality=82)


# --- driver -------------------------------------------------------------------------------------------


def parse_args(argv: list[str] | None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("brands", nargs="*", help="brand slugs to run (default: every configured brand)")
    parser.add_argument("--config", type=Path, default=None, help="chart config (default: data/paints/swatch-sources.yaml)")
    parser.add_argument("--refetch", action="store_true", help="re-download GW tiles even when the committed entry has the same imageUrl")
    parser.add_argument("--offline", action="store_true", help="fetch nothing: re-project committed gw-tiles measurements, skip other charts")
    return parser.parse_args(argv)


def main(argv: list[str] | None = None, *, client_factory: Callable[[dict], object] | None = None) -> None:
    args = parse_args(sys.argv[1:] if argv is None else argv)
    only_brands = set(args.brands)
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    ctx = _GwContext()
    specs = load_specs(args.config)
    # Snapshot every gw brand's committed fills before any brand file is rewritten, so a brand's
    # result does not depend on which brand ran first.
    for slug, (_, charts) in specs.items():
        if any(isinstance(c, GwTilesSpec) for c in charts):
            ctx.fills(slug)

    for slug, (brand_cfg, charts) in specs.items():
        if only_brands and slug not in only_brands:
            continue
        has_gw = any(isinstance(c, GwTilesSpec) for c in charts)
        catalog = load_catalog(slug)
        if not catalog and not has_gw:
            print(f"{slug}: no catalog file with product codes; skipping")
            continue

        client = None if args.offline else (client_factory or make_client)(brand_cfg)
        committed = load_committed(slug)
        uncoded = load_uncoded(slug)
        applied: dict[str, dict] = {}
        roster_keys: set[str] = set()
        cross_checks: list[str] = []
        unmatched: list[str] = []
        skip_brand = False
        for spec in charts:
            if isinstance(spec, GwTilesSpec):
                result = _run_gw_tiles(slug, spec, client, committed, ctx, unmatched, refetch=args.refetch)
                if result is None:
                    skip_brand = True
                    break
                entries, keys = result
                for key, entry in entries.items():
                    applied.setdefault(key, entry)
                roster_keys |= keys
                continue
            if isinstance(spec, StatedSpec):
                _run_stated(slug, spec, catalog, applied, unmatched)
                continue
            if client is None:
                print(f"{slug}/{spec.chart_id}: skipped (--offline)")
                continue
            if not catalog:
                print(f"{slug}/{spec.chart_id}: no catalog file with product codes; skipped")
                continue
            if isinstance(spec, ItemImageSpec):
                in_set = load_catalog(slug, spec.set_name, spec.set_prefix)
                _run_item_image(slug, spec, in_set, client, applied, cross_checks, unmatched)
                continue
            raw = client.get_response(spec.url).content
            sha = hashlib.sha256(raw).hexdigest()
            if isinstance(spec, GridSpec):
                scale = 1.0
                if spec.page is None:
                    from PIL import Image

                    chart_image = Image.open(io.BytesIO(raw)).convert("RGB")
                else:
                    import pdfplumber

                    scale = RENDER_DPI / 72
                    with pdfplumber.open(io.BytesIO(raw)) as pdf:
                        chart_image = pdf.pages[spec.page].to_image(resolution=RENDER_DPI).original.convert("RGB")
                swatches = extract_grid(chart_image, spec, scale)
                renders = {spec.page or 0: chart_image}  # the page extract_grid stamps on every swatch
                method = "grid-image"
                # Full cells at ~original scale so the printed code stays readable.
                sheet_size = {"row_h": round(spec.cell_h * scale) + 12, "crop_w": round(spec.cell_w * scale) + 16}
            elif isinstance(spec, CellChartSpec):
                import pdfplumber

                with pdfplumber.open(io.BytesIO(raw)) as pdf:
                    swatches, renders = extract_cells(pdf, spec, {canonical_code(c): c for c in catalog})
                method = "pdf-cells"
                sheet_size = {}
            else:
                import pdfplumber

                # A name-anchored chart joins through the CATALOG's own names, restricted to
                # the chart's set. Restricted because a name is not unique across a brand's
                # ranges the way a code is (P3 alone carries `Cygnar Blue|P3 Paints` and
                # `Cygnar Blue Base|Privateer Press Formula P3`); without `set` a chart for
                # one range would silently colour another range's same-named paints.
                names = None
                if spec.anchor_names:
                    if spec.set_name is None:
                        raise SystemExit(
                            f"{slug}/{spec.chart_id}: anchorNames needs `set` -- a name-keyed "
                            "chart with no set can colour a same-named paint in another range."
                        )
                    by_name: dict[str, list[str]] = {}
                    for code, entry in catalog.items():
                        if entry["set"] == spec.set_name:
                            by_name.setdefault(
                                normalize_label(entry["key"].split("|", 1)[0]), []
                            ).append(code)
                    # A name TWO paints in one set answer to names neither of them. Dropped and
                    # reported rather than resolved by dict order -- the same rule the harvest
                    # bridges apply to an ambiguous `{Name}|{Set}` key, for the same reason:
                    # guessing which of two paints a chip belongs to is worse than leaving both
                    # blank. (P3 has none; this is the guard, not a live case.)
                    names = {n: c[0] for n, c in by_name.items() if len(c) == 1}
                    for name, codes in sorted(by_name.items()):
                        if len(codes) > 1:
                            unmatched.append(
                                f"{spec.chart_id}: name {name!r} is ambiguous in set "
                                f"{spec.set_name!r} ({', '.join(sorted(codes))}) -- not anchored"
                            )
                with pdfplumber.open(io.BytesIO(raw)) as pdf:
                    swatches, renders = extract_chart(pdf, spec, names=names)
                method = "pdf-chart"
                sheet_size = {}
            shown = swatches
            if isinstance(spec, CellChartSpec):
                # A maker's whole list: the sheet shows the chips a colour may come from, not the
                # hundreds of paints that have one already.
                shown = [
                    sw for sw in swatches
                    if (entry := catalog.get(sw.code)) is None
                    or not entry["hex"] or f"{entry['key']}|{sw.code}" in committed
                ]
            contact_sheet(shown, renders, REVIEW_DIR / f"{slug}-{spec.chart_id}.jpg", **sheet_size)

            filled = checked = 0
            named = load_named(slug, spec.set_name) if getattr(spec, "names", ()) else None
            for sw in swatches:
                entry = catalog.get(sw.code) if named is None else named.get(sw.code)
                if entry is None:
                    unmatched.append(f"{spec.chart_id}: {sw.code} {sw.hex}")
                    continue
                set_name = getattr(spec, "set_name", None)
                if set_name is not None and entry["set"] != set_name:
                    unmatched.append(
                        f"{spec.chart_id}: {sw.code} -> {entry['key']} (outside set {set_name})"
                    )
                    continue
                if entry["hex"]:
                    checked += 1
                    if entry["hex"].upper() != sw.hex.upper():
                        cross_checks.append(
                            f"{spec.chart_id}: {sw.code} chart {sw.hex} vs catalog {entry['hex']} ({entry['key']})"
                        )
                    continue
                if entry["colourless"]:
                    continue  # a clear coat's chip shows the paper under it
                filled += 1
                # Keyed by {Name}|{Set}|{ProductCode}: variant ranges (TMM) reuse a colour
                # name across 4 coded variants with DIFFERENT chart colours -- a 2-part key
                # would paint all four with one variant's hex.
                code = sw.code if named is None else entry["code"]
                applied.setdefault(
                    f"{entry['key']}|{code}",
                    {
                        "hex": sw.hex,
                        **({"gradient": {"axis": "horizontal", "stops": [{"pos": p, "hex": h} for p, h in sw.stops]}}
                           if sw.stops else {}),
                        **({"code": code} if code else {}),
                        "method": method,
                        "chart": spec.chart_id,
                        "source": spec.url,
                        "sourceSha256": sha,
                        "page": sw.page,
                        "confidence": sw.confidence,
                    },
                )
            print(
                f"{slug}/{spec.chart_id}: swatches={len(swatches)} filled={filled} "
                f"cross-checked={checked} (contact sheet: data/review/swatches/{slug}-{spec.chart_id}.jpg)"
            )

        if skip_brand:
            continue  # a roster brand's file is never rewritten without its roster (see the ratchet)

        # RATCHET (mirrors the harvest-additions ratchet): once a merge lands a fill, the
        # catalog paint has hex, so a regeneration would emit no entry for it -- and the NEXT
        # merge births the harvest addition colour-less again, splitting it from its coloured
        # archive twin (live-hit 2026-07-24: 4 full-identity dupes). Committed entries whose
        # code still exists in the catalog are carried forward verbatim unless this run
        # re-derived them; hand-prune the file to actually retire a fill. A `release:` entry is
        # carried while its release is still in the roster instead, so a code-only change (GW's
        # re-codes, regional SKUs) keeps its entry.
        for key, entry in committed.items():
            if key in applied:
                continue
            if key.startswith(RELEASE_PREFIX):
                if key[len(RELEASE_PREFIX):] in roster_keys:
                    applied[key] = entry
            elif str(entry.get("code") or "") in catalog or ("code" not in entry and key in uncoded):
                applied[key] = entry

        if applied:
            out = OUT_DIR / f"{slug}.yaml"
            content = (
                "# GENERATED by tools/acquisition/scripts/gen_paint_swatches.py -- do not hand-edit.\n"
                "# Colours sampled from manufacturer charts (PDF or raster grid), keyed by the\n"
                "# paint catalog's {Name}|{Set} identity. The C# SwatchApplier fills EMPTY hex\n"
                "# only; overrides win.\n"
                "# Review artifacts: data/review/swatches/*.jpg (crop vs extracted colour per code).\n"
                + (
                    "# GW storefront tiles (gw-tiles) are keyed release:<releaseKey> from the brand's roster and\n"
                    "# record every tile's measurement; `hex` appears only where the set's calibration passes\n"
                    "# (data/review/swatches/<brand>-<chart>-calibration.yaml) and the archive holds no hex\n"
                    "# other than an earlier fill of this generator (details.hexBasis gw-tile / svg-fill).\n"
                    if any(k.startswith(RELEASE_PREFIX) for k in applied)
                    else ""
                )
                # dump_yaml (not yaml.safe_dump) because `code` is a manufacturer part number and
                # some brands' are pure digits -- a leading-zero one would go out BARE wherever it
                # is not valid octal, and the C# SwatchApplier keys its fill on that code. Measured
                # 2026-08-11 across all 7 committed data/paints/swatches/*.yaml: this rewrite is
                # byte-identical (0 changed lines) -- every code in them today is alphanumeric and
                # every hex starts with '#', so nothing needed requoting and there are no sequences
                # to re-indent. That is the point: the shape is safe by accident of the current
                # data, and this makes it safe by rule for the next chart that lands.
                + dump_yaml({slug: {k: applied[k] for k in sorted(applied)}})
            )
            out.write_bytes(content.encode("utf-8"))
            print(f"{slug}: wrote {len(applied)} fills -> {out.relative_to(REPO) if out.is_relative_to(REPO) else out}")
        if cross_checks:
            print(f"{slug}: {len(cross_checks)} cross-check differences (chart vs existing catalog hex; NOT applied):")
            for line in cross_checks[:10]:
                print("   ", line)
        if unmatched:
            print(f"{slug}: {len(unmatched)} chart codes not usable:")
            for line in unmatched[:10]:
                print("   ", line)


if __name__ == "__main__":
    main()
