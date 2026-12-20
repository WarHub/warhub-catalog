"""Paint colours from Games Workshop's storefront tiles, and the calibration that gates them.

Every Citadel / Warhammer Colour product on warhammer.com leads with a TILE: a rounded square of
the paint's colour with a 1-px dark outline, a pot outline drawn in the bottom-right corner, and on
Tone Pro tiles a tone numeral inside the pot plus a "16+" mark bottom-left. Measured 2026-12-20 on
the eight tiles the research saved (Base x3, Layer, Contrast x2, Shade, Tone Pro; all 1840x1900
although GW's URL path says 920x950): the tile, outline included, spans x 59..1781 and y 58..1839,
i.e. image fractions (0.032, 0.031, 0.968, 0.968) on every one of them, inside a pure-white
margin. The earlier quarter-resolution estimate (0.030, 0.029, 0.967, 0.966) agrees within its
resolution, and a 920x950 re-encode of the same tiles gives the same flat samples and Contrast stops.

THREE RENDERINGS, one per range family, named by `layout` in data/paints/swatch-sources.yaml:

- `flat` (Base, Layer, Air, Technical, Tone Pro): one colour. The sample is the per-channel
  median of the CORE region, which stays clear of the pot outline (x >= 0.78, y >= 0.72 of the
  tile; spread 13-35 on flat tiles, 56 on Tone Pro where it holds the numeral) and of the "16+"
  zone (x <= 0.15, y >= 0.90; spread 60 on Tone Pro). A core whose spread exceeds `max_spread`
  is not a flat colour (a texture render, a badge, the wrong layout) and is refused.
- `horizontal` (Contrast): a flat run of the dark colour that fades to a light tint towards the
  right. Profiled column by column across a band (y 0.08-0.60) that avoids both zones.
- `vertical` (Shade): a wash from near-white at the top to the paint's dark at the bottom, uniform
  across x. Profiled row by row across x 0.17-0.70, which avoids both zones too.

A gradient reading is refused unless it is uniform ACROSS its axis and moves ALONG it, so each
layout refuses the other two's tiles (the numbers are beside FLAT_MAX_SPREAD below). The layouts in
the config stay the primary control; these guards catch a misconfigured set or a GW template change.

A gradient is kept as a GRADIENT -- five stops `{pos, hex}`, positions in tile fractions to three
decimals -- chosen greedily from a 49-point profile (0.02..0.98) so the piecewise-linear sRGB curve
through them stays closest to the measured one: both ends, then repeatedly the profile point the
current stops misrepresent most (dE00). That puts a stop on the Contrast "knee" where the flat run
ends instead of halfway down a fade. A gradient's single representative colour is NOT obvious (the
Contrast archive hexes sit darker than any point on the tile: Blood Angels Red's best match anywhere
on its tile is dE00 5.04), so it is calibrated rather than chosen:

CALIBRATION. `calibrate_position` evaluates every profile position against the releases that
already carry a reference hex and picks the position with the lowest MEDIAN dE00 (ties: lower p90,
then the smaller position). The position is evaluated on the five stored stops, never on the raw
profile, so a calibration can be re-run from the committed swatch file alone, offline, and gives
the same answer whether or not a tile was re-downloaded this run. A set may emit hexes only when its
calibration passes the gate (`CalibrationGate`: median <= 2.5, p90 <= 5.0, n >= 10 by default; p90
5.0 is the paint tool's `close` equivalence tier). Which sets' pairs calibrate which is
`GwTilesSpec.calibration_sets`: the svg sets always calibrate together, and the config's
`calibrateWith` groups the rest (at GW every flat set calibrates on Base + Layer).

Statistics: median is the ordinary median (mean of the middle two for even n); p90 is the
nearest-rank 90th percentile (the ceil(0.9 n)-th smallest error).

Pure: images in, numbers out. PIL is never imported here -- callers pass PIL images, exactly as
item_image.py receives them -- so the base install (no `swatch` extra) can import the calibration
half of this module.
"""
from __future__ import annotations

import math
import statistics
from dataclasses import dataclass, field
from typing import Mapping, Sequence

from warhub_acquisition.swatch.colour import delta_e_rgb, hex_to_rgb, rgb_to_hex

Rgb = tuple[int, int, int]

LAYOUTS = ("flat", "horizontal", "vertical", "svg")
GRADIENT_LAYOUTS = ("horizontal", "vertical")


@dataclass(frozen=True)
class Region:
    """A rectangle as fractions (0..1) of the tile box."""

    x0: float
    y0: float
    x1: float
    y1: float

    def intersects(self, other: "Region") -> bool:
        return self.x0 < other.x1 and other.x0 < self.x1 and self.y0 < other.y1 and other.y0 < self.y1


# --- template geometry (measured 2026-12-20, see the module docstring) ----------------------------
TEMPLATE_SIZE = (1840, 1900)
TEMPLATE_ASPECT = TEMPLATE_SIZE[0] / TEMPLATE_SIZE[1]
# Largest raster a caller should decode as a tile: 4x GW's served resolution each way (55.9 M px).
# A bigger header is not this template, and decoding it would allocate hundreds of MB. Pillow's own
# decompression-bomb warning starts at 89.5 M px and its error at 179 M px.
MAX_TILE_PIXELS = 16 * TEMPLATE_SIZE[0] * TEMPLATE_SIZE[1]
ASPECT_TOLERANCE = 0.02
NOMINAL_TILE = Region(0.032, 0.031, 0.968, 0.968)  # outline-inclusive tile box, image fractions
TILE_TOLERANCE = 0.012  # +-22 px at 1840 wide; a template change moves the box further than that
MIN_WIDTH = 200
# The margin must read as white; anything else is a product photo or a different template.
MARGIN_DISTANCE = 12.0
# A pixel differing from the margin by more than this (max over channels) is outline or tile.
# The outline measures (0,0,0) on saturated tiles and (41,41,41) against a near-white Shade top;
# JPEG ringing in the margin stays within 6.
EDGE_THRESHOLD = 48
# Zones holding template art rather than paint (tile fractions), and the regions sampled clear of
# them. tests/test_swatch_gw_tile.py pins that the sampled regions never touch either zone.
POT_ZONE = Region(0.78, 0.72, 0.97, 0.98)
AGE_ZONE = Region(0.02, 0.90, 0.15, 0.99)
CORE = Region(0.08, 0.08, 0.72, 0.68)
HORIZONTAL_BAND = (0.08, 0.60)  # y extent of every column strip of a horizontal profile
# x extent of every row strip of a vertical profile: right of the "16+" zone, left of the pot.
VERTICAL_BAND = (0.17, 0.70)
PROFILE_POSITIONS: tuple[float, ...] = tuple(round(0.02 + 0.02 * i, 3) for i in range(49))
STRIP_HALF_WIDTH = 0.01
STOP_COUNT = 5
# Work at about this tile width: big enough that a 2%-wide strip is several pixels, small enough
# that pure-Python medians stay fast (the 1722-px tile is box-reduced 4x).
WORK_WIDTH = 430
# Layout guards, measured 2026-12-20 on the saved tiles under every layout (a wrong layout must be
# refused, not sampled). Read right, flat cores spread 0.0-0.25 and gradient strips 0.59-1.68 across
# their axis while the profile moves 29-63 dE00 along it. Read wrong: Contrast as flat spreads 11.5
# (Baal Red, a pale fade) and 14.4 (Blood Angels Red), Shade as flat 46.7; Contrast as vertical
# spreads 10.8-13.4 across and moves 0.00-0.15 along; Shade as horizontal 42.9 across and 1.82
# along; a flat tile under either gradient layout moves 0.00. So: 6 for both spreads (refuses
# every wrong reading, 3.5x above the noisiest right one), and a gradient must move at least 3
# along its axis -- low on purpose, so that a pale Contrast fade is never refused for being pale.
FLAT_MAX_SPREAD = 6.0
CROSS_MAX_SPREAD = 6.0
MIN_GRADIENT_RANGE = 3.0  # dE00 between the profile's first point and its farthest one
# Stop selection: once no profile point is misrepresented by more than this (dE00), the remaining
# stops go to the middle of the widest gap instead (a near-flat profile gets evenly spaced stops).
KNEE_MIN_ERROR = 0.5


@dataclass(frozen=True)
class GradientStop:
    pos: float  # tile fraction along the gradient axis, 3 decimals
    hex: str

    @property
    def rgb(self) -> Rgb:
        return hex_to_rgb(self.hex)


@dataclass(frozen=True)
class TileMeasurement:
    layout: str  # flat | horizontal | vertical
    rgb: Rgb | None  # flat: the core median; gradients: None (see stops)
    spread: float  # flat: core spread; gradients: median cross-axis spread of the strips
    tile_box_px: tuple[int, int, int, int]
    stops: tuple[GradientStop, ...] = ()
    profile: tuple[tuple[float, Rgb], ...] = ()  # gradients only; not persisted

    @property
    def hex(self) -> str | None:
        return rgb_to_hex(self.rgb) if self.rgb is not None else None


def gradient_dict(axis: str, stops: Sequence[GradientStop]) -> dict:
    """The persisted shape -- the paint archive's `PaintGradient {Axis, Stops: [{Pos, Hex}]}`."""
    return {"axis": axis, "stops": [{"pos": s.pos, "hex": s.hex} for s in stops]}


def stops_from_dict(gradient: Mapping | None) -> tuple[GradientStop, ...]:
    """Inverse of `gradient_dict`; () for anything malformed (a hand-edited or truncated entry is
    then simply not calibrated rather than crashing the run)."""
    try:
        stops = tuple(
            GradientStop(pos=round(float(s["pos"]), 3), hex=rgb_to_hex(hex_to_rgb(str(s["hex"]))))
            for s in (gradient or {}).get("stops") or ()
        )
    except (KeyError, TypeError, ValueError):
        return ()
    if len(stops) < 2 or any(b.pos < a.pos for a, b in zip(stops, stops[1:])):
        return ()
    return stops


# --- statistics shared by the extractor and the calibration -----------------------------------------


def _median_rgb(pixels: Sequence[Rgb]) -> Rgb:
    return (
        round(statistics.median(p[0] for p in pixels)),
        round(statistics.median(p[1] for p in pixels)),
        round(statistics.median(p[2] for p in pixels)),
    )


def _spread(pixels: Sequence[Rgb]) -> float:
    """Mean per-channel population stdev -- pdf_chart's `_channel_spread`, computed with float
    sums because `statistics.pstdev` is exact-fraction arithmetic and far too slow on a tile core."""
    n = len(pixels)
    if n < 2:
        return 0.0
    total = 0.0
    for i in range(3):
        s = s2 = 0.0
        for p in pixels:
            v = p[i]
            s += v
            s2 += v * v
        mean = s / n
        total += math.sqrt(max(0.0, s2 / n - mean * mean))
    return total / 3.0


def _is_srgb_profile(icc: bytes) -> bool:
    return b"sRGB" in icc or "sRGB".encode("utf-16-be") in icc


# --- tile geometry ------------------------------------------------------------------------------


def find_tile_box(image) -> tuple[tuple[int, int, int, int] | None, str | None]:
    """Locate the tile's outline-inclusive box in pixels, or refuse the image.

    Refuses anything that is not this template: a wrong aspect ratio, no white margin, no outline
    on one of the four sides, or an outline more than TILE_TOLERANCE away from NOMINAL_TILE. The
    outline is what makes a WHITE paint's tile measurable at all (white tile on a white margin)."""
    rgb = image.convert("RGB")
    w, h = rgb.size
    if w < MIN_WIDTH:
        return None, f"image too small ({w}x{h})"
    if abs((w / h) / TEMPLATE_ASPECT - 1.0) > ASPECT_TOLERANCE:
        return None, f"not a GW tile (aspect {w}x{h})"
    px = rgb.load()
    m = max(2, min(w, h) // 100)
    corners: list[Rgb] = []
    for x0, y0 in ((0, 0), (w - m, 0), (0, h - m), (w - m, h - m)):
        corners.extend(px[x, y] for y in range(y0, y0 + m) for x in range(x0, x0 + m))
    margin = _median_rgb(corners)
    if max(255 - c for c in margin) > MARGIN_DISTANCE:
        return None, f"not a GW tile (margin {rgb_to_hex(margin)} is not white)"

    def differs(p: Rgb) -> bool:
        return max(abs(a - b) for a, b in zip(p, margin)) > EDGE_THRESHOLD

    def scan(points) -> int | None:
        for i, (x, y) in points:
            if differs(px[x, y]):
                return i
        return None

    sides: dict[str, list[int | None]] = {"left": [], "right": [], "top": [], "bottom": []}
    for fy in (0.35, 0.50, 0.65):  # rows clear of the pot (y >= 0.72) and of the corners
        y = round(h * fy)
        sides["left"].append(scan((x, (x, y)) for x in range(0, w // 2)))
        sides["right"].append(scan((x, (x, y)) for x in range(w - 1, w // 2, -1)))
    for fx in (0.25, 0.40, 0.55):  # columns clear of the pot (x >= 0.78) and of "16+" (x <= 0.15)
        x = round(w * fx)
        sides["top"].append(scan((y, (x, y)) for y in range(0, h // 2)))
        sides["bottom"].append(scan((y, (x, y)) for y in range(h - 1, h // 2, -1)))
    found: dict[str, int] = {}
    for side, hits in sides.items():
        if any(v is None for v in hits):
            return None, f"no tile outline on the {side} side"
        found[side] = int(statistics.median(hits))  # type: ignore[arg-type]
    box = (found["left"], found["top"], found["right"] + 1, found["bottom"] + 1)
    fractions = (box[0] / w, box[1] / h, box[2] / w, box[3] / h)
    nominal = (NOMINAL_TILE.x0, NOMINAL_TILE.y0, NOMINAL_TILE.x1, NOMINAL_TILE.y1)
    if any(abs(a - b) > TILE_TOLERANCE for a, b in zip(fractions, nominal)):
        shown = ", ".join(f"{v:.3f}" for v in fractions)
        return None, f"tile box ({shown}) is not the GW template's"
    return box, None


def _work_tile(image, box: tuple[int, int, int, int]):
    tile = image.convert("RGB").crop(box)
    factor = max(1, tile.size[0] // WORK_WIDTH)
    return tile.reduce(factor) if factor > 1 else tile


def _pixels(image) -> list[Rgb]:
    # `getdata` is deprecated from Pillow 13 (removed in 14); `get_flattened_data` (12.1+) is the
    # replacement with the same per-pixel tuples. pyproject allows Pillow >= 10, so fall back.
    flattened = getattr(image, "get_flattened_data", None)
    return list(flattened() if flattened is not None else image.getdata())


def _crop_pixels(tile, region: tuple[float, float, float, float]) -> list[Rgb]:
    w, h = tile.size
    x0, y0, x1, y1 = region
    box = (round(w * x0), round(h * y0), round(w * x1), round(h * y1))
    box = (box[0], box[1], max(box[2], box[0] + 1), max(box[3], box[1] + 1))
    return _pixels(tile.crop(box))


def measure_tile(
    image, layout: str, *, max_spread: float = FLAT_MAX_SPREAD
) -> tuple[TileMeasurement | None, str | None]:
    """Measure one raster tile under its set's layout. Returns (measurement, None) or (None,
    reason). `svg` is not a raster layout: an SVG set's tile arriving as a raster is refused
    rather than sampled under a guessed geometry."""
    if layout not in ("flat", "horizontal", "vertical"):
        return None, f"layout {layout!r} expects an SVG tile, got a raster"
    if image.mode not in ("RGB", "RGBA", "L", "P"):
        return None, f"unsupported image mode {image.mode}"
    icc = image.info.get("icc_profile")
    if icc and not _is_srgb_profile(icc):
        return None, "embedded ICC profile is not sRGB"
    box, reason = find_tile_box(image)
    if box is None:
        return None, reason
    tile = _work_tile(image, box)

    if layout == "flat":
        pixels = _crop_pixels(tile, (CORE.x0, CORE.y0, CORE.x1, CORE.y1))
        spread = _spread(pixels)
        if spread > max_spread:
            return None, f"core is not a flat colour (spread {spread:.1f} > {max_spread:g})"
        return TileMeasurement(layout=layout, rgb=_median_rgb(pixels), spread=round(spread, 2), tile_box_px=box), None

    profile: list[tuple[float, Rgb]] = []
    spreads: list[float] = []
    lo, hi = HORIZONTAL_BAND if layout == "horizontal" else VERTICAL_BAND
    for pos in PROFILE_POSITIONS:
        a, b = pos - STRIP_HALF_WIDTH, pos + STRIP_HALF_WIDTH
        region = (a, lo, b, hi) if layout == "horizontal" else (lo, a, hi, b)
        pixels = _crop_pixels(tile, region)
        profile.append((pos, _median_rgb(pixels)))
        spreads.append(_spread(pixels))
    cross = statistics.median(spreads)
    if cross > CROSS_MAX_SPREAD:
        return None, f"not a {layout} gradient (cross-axis spread {cross:.1f} > {CROSS_MAX_SPREAD:g})"
    along = max(delta_e_rgb(profile[0][1], rgb) for _, rgb in profile)
    if along < MIN_GRADIENT_RANGE:
        return None, f"not a {layout} gradient (moves dE00 {along:.2f} < {MIN_GRADIENT_RANGE:g} along its axis)"
    return (
        TileMeasurement(
            layout=layout,
            rgb=None,
            spread=round(cross, 2),
            tile_box_px=box,
            stops=select_stops(profile),
            profile=tuple(profile),
        ),
        None,
    )


# --- gradients ------------------------------------------------------------------------------------


def _lerp(a: Sequence[float], b: Sequence[float], t: float) -> tuple[float, float, float]:
    return (a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t)


def select_stops(profile: Sequence[tuple[float, Rgb]], count: int = STOP_COUNT) -> tuple[GradientStop, ...]:
    """`count` stops from a profile: both ends, then greedily the point worst represented by
    linear sRGB interpolation between the stops chosen so far (ties: the lower position). Once
    nothing is off by KNEE_MIN_ERROR, the midpoint of the widest gap instead."""
    n = len(profile)
    if n == 0:
        return ()
    chosen = sorted({0, n - 1})
    while len(chosen) < min(count, n):
        worst_error, worst = -1.0, None
        for i in range(n):
            if i in chosen:
                continue
            lo = max(c for c in chosen if c < i)
            hi = min(c for c in chosen if c > i)
            (p_lo, c_lo), (p_hi, c_hi), (p, c) = profile[lo], profile[hi], profile[i]
            t = (p - p_lo) / (p_hi - p_lo) if p_hi != p_lo else 0.0
            error = delta_e_rgb(c, _lerp(c_lo, c_hi, t))
            if error > worst_error + 1e-9:
                worst_error, worst = error, i
        if worst is None:
            break
        if worst_error < KNEE_MIN_ERROR:
            gaps = [(chosen[k + 1] - chosen[k], -chosen[k], k) for k in range(len(chosen) - 1)]
            width, _, k = max(gaps)
            if width < 2:
                break
            worst = chosen[k] + width // 2
        chosen = sorted(set(chosen) | {worst})
    return tuple(GradientStop(pos=round(profile[i][0], 3), hex=rgb_to_hex(profile[i][1])) for i in chosen)


def interpolate(stops: Sequence[GradientStop], pos: float) -> Rgb:
    """The colour of a stop gradient at `pos`: linear in sRGB between neighbouring stops (what CSS
    renders by default), clamped to the end stops, rounded half up to integer channels."""
    if not stops:
        raise ValueError("no stops")
    if pos <= stops[0].pos:
        return stops[0].rgb
    if pos >= stops[-1].pos:
        return stops[-1].rgb
    for a, b in zip(stops, stops[1:]):
        if a.pos <= pos <= b.pos:
            t = (pos - a.pos) / (b.pos - a.pos) if b.pos != a.pos else 0.0
            c = _lerp(a.rgb, b.rgb, t)
            return (int(math.floor(c[0] + 0.5)), int(math.floor(c[1] + 0.5)), int(math.floor(c[2] + 0.5)))
    return stops[-1].rgb  # unreachable for sorted stops


def profile_fit_error(profile: Sequence[tuple[float, Rgb]], stops: Sequence[GradientStop]) -> float:
    """Worst dE00 between a measured profile and its stop gradient (a measure of what five stops
    lose; reported, never gated)."""
    return max((delta_e_rgb(c, interpolate(stops, p)) for p, c in profile), default=0.0)


# --- calibration ----------------------------------------------------------------------------------


@dataclass(frozen=True)
class CalibrationGate:
    median: float = 2.5
    p90: float = 5.0
    min_n: int = 10


@dataclass(frozen=True)
class Stats:
    n: int
    median: float | None = None
    p90: float | None = None
    max: float | None = None


def summarize(errors: Sequence[float]) -> Stats:
    if not errors:
        return Stats(0)
    ordered = sorted(errors)
    rank = max(1, math.ceil(0.9 * len(ordered)))
    return Stats(n=len(ordered), median=statistics.median(ordered), p90=ordered[rank - 1], max=ordered[-1])


def judge(stats: Stats, gate: CalibrationGate) -> str | None:
    """None when the stats pass the gate, else the first failed condition, spelled out."""
    if stats.n < gate.min_n:
        return f"n={stats.n} < {gate.min_n}"
    assert stats.median is not None and stats.p90 is not None
    if stats.median > gate.median:
        return f"median {stats.median:.2f} > {gate.median:g}"
    if stats.p90 > gate.p90:
        return f"p90 {stats.p90:.2f} > {gate.p90:g}"
    return None


@dataclass(frozen=True)
class PositionFit:
    position: float | None
    stats: Stats
    curve: tuple[tuple[float, Stats], ...] = ()


def calibrate_flat(pairs: Sequence[tuple[Rgb, Rgb]]) -> Stats:
    """dE00 statistics of (sample, reference) pairs."""
    return summarize([delta_e_rgb(sample, ref) for sample, ref in pairs])


def calibrate_position(
    pairs: Sequence[tuple[Sequence[GradientStop], Rgb]],
    positions: Sequence[float] = PROFILE_POSITIONS,
) -> PositionFit:
    """The representative position of a gradient set: argmin over `positions` of the median dE00
    between each release's stop gradient read at that position and its reference hex. Ties (to 4
    decimals) go to the lower p90, then to the smaller position."""
    usable = [(stops, ref) for stops, ref in pairs if stops]
    if not usable:
        return PositionFit(position=None, stats=Stats(0))
    curve: list[tuple[float, Stats]] = []
    best: tuple[tuple[float, float, float], float, Stats] | None = None
    for pos in positions:
        stats = summarize([delta_e_rgb(interpolate(stops, pos), ref) for stops, ref in usable])
        curve.append((pos, stats))
        key = (round(stats.median or 0.0, 4), round(stats.p90 or 0.0, 4), pos)
        if best is None or key < best[0]:
            best = (key, pos, stats)
    assert best is not None
    return PositionFit(position=best[1], stats=best[2], curve=tuple(curve))


# --- the chart spec -------------------------------------------------------------------------------


@dataclass(frozen=True)
class GwTilesSpec:
    """One `type: gw-tiles` chart of data/paints/swatch-sources.yaml.

    `layouts` maps a roster `set` to its tile layout; a set absent from it is not sampled.
    `calibrate_with` maps a set to the sets whose (tile, reference) pairs gate it -- by default a
    set calibrates on its own releases. Every set in one calibration group must share the gradient
    axis (a position on a horizontal tile means nothing on a vertical one).

    SVG sets are grouped by rule, not by config: every `svg` set calibrates on ALL the svg sets
    (Dry + Spray at GW). svg-fill reads GW's declared fill exactly -- Hexos Palesun's tile is its
    archive hex, dE00 0.00 -- so how well those fills agree with the archive is a property of the
    method, not of one range (issue #252), and neither range alone has to reach minN.
    `calibrate_with` may therefore not name an svg set, on either side."""

    chart_id: str
    roster: str  # repo-relative path of the brand's roster file
    layouts: Mapping[str, str]
    calibrate_with: Mapping[str, tuple[str, ...]] = field(default_factory=dict)
    gate: CalibrationGate = CalibrationGate()
    max_spread: float = FLAT_MAX_SPREAD

    def __post_init__(self) -> None:
        for set_name, layout in self.layouts.items():
            if layout not in LAYOUTS:
                raise ValueError(f"{self.chart_id}: set {set_name!r} has unknown layout {layout!r}")
        svg = set(self.svg_sets)
        for set_name, group in self.calibrate_with.items():
            if set_name not in self.layouts:
                raise ValueError(f"{self.chart_id}: calibrateWith names set {set_name!r}, which has no layout")
            missing = [s for s in group if s not in self.layouts]
            if missing or not group:
                raise ValueError(f"{self.chart_id}: {set_name!r} calibrates with sets without a layout: {missing}")
            regrouped = sorted(svg & {set_name, *group})
            if regrouped:
                raise ValueError(
                    f"{self.chart_id}: calibrateWith of {set_name!r} names svg sets {regrouped}; every svg set "
                    "calibrates on all the svg sets, by rule"
                )
            kinds = {_calibration_kind(self.layouts[s]) for s in (set_name, *group)}
            if len(kinds) > 1:
                raise ValueError(f"{self.chart_id}: {set_name!r} mixes layouts in its calibration group {list(group)}")

    @property
    def svg_sets(self) -> tuple[str, ...]:
        return tuple(sorted(s for s, layout in self.layouts.items() if layout == "svg"))

    def layout_for(self, set_name: str | None) -> str | None:
        return self.layouts.get(set_name or "")

    def calibration_sets(self, set_name: str) -> tuple[str, ...]:
        if self.layouts.get(set_name) == "svg":
            return self.svg_sets
        return tuple(self.calibrate_with.get(set_name) or (set_name,))


def _calibration_kind(layout: str) -> str:
    """The calibration arithmetic a layout needs: one colour per tile ("point": flat and svg alike,
    though svg sets only ever calibrate among themselves) or a position along one gradient axis."""
    return layout if layout in GRADIENT_LAYOUTS else "point"


def calibration_kind(layout: str) -> str:
    return _calibration_kind(layout)
