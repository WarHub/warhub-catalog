"""Grid-anchored swatch sampling from raster colour-chart images, and from PDF pages whose codes are
drawn instead of written.

Some manufacturers publish their master chart as a plain JPG/PNG: a regular grid of colour
cells with the product code printed on each cell (AK's 235-colour briefcase chart). There is
no text layer to anchor on -- but there is something just as exact: the grid itself. Codes
run sequentially left-to-right, top-to-bottom, so a cell's POSITION determines its code:

    per-chart configured geometry (origin, cell pitch, cols/rows) -> enumerate cells ->
    assign codes from the sequence spec -> sample a sub-region of each cell -> robust colour.

The sub-region (relative fractions of the cell) dodges the printed code/name text; the
median makes any residual text bleed irrelevant. A blank-cell guard drops grid positions
that carry no print at all (whitespace past the last cell -- an overshooting maxCount),
but logo art or other non-cell CONTENT is not detectable by colour: `max_count`/`skip_cells`
are the mechanism for stopping before those, calibrated against the contact sheet.

The contact-sheet crop is the FULL cell -- printed code text included -- while the colour
comes from the sub-region only. The sheet is therefore self-verifying: a human reads the
printed code right next to the code the extractor assigned to that cell.

Colour note: chart JPGs are print-intent exports with JPEG quantisation on top; sampled
colours approximate sRGB the same way pdf_chart's pdfium renders do. Provenance is recorded
so a later colour-managed pass could re-derive from the same materials.
"""
from __future__ import annotations

from dataclasses import dataclass
from typing import Iterator

from warhub_acquisition.swatch.pdf_chart import (
    Swatch,
    _channel_spread,
    _median_rgb,
    _rgb_hex,
)


@dataclass(frozen=True)
class CellSample:
    """Sampling sub-region as fractions of the cell rectangle (0..1 in each axis).

    Chosen to sit strictly between the printed code text (top of the cell) and name text
    (bottom): on the AK briefcase layout the code occupies ~y 0.10-0.25 and the name
    ~y 0.63-0.75, so y 0.30-0.58 samples pure fill.
    """

    x0: float = 0.10
    y0: float = 0.30
    x1: float = 0.90
    y1: float = 0.58


@dataclass(frozen=True)
class GridSpec:
    """One raster chart: grid geometry plus the code sequence the cells spell out.

    Cell (row, col) covers pixels (origin_x + col*cell_w, origin_y + row*cell_h) to
    (+cell_w, +cell_h); pitches are floats because charts are seldom pixel-exact
    (AK: 810 px / 12 rows = 67.5). Codes are `prefix` + zero-padded counter starting at
    `code_start` and advance only over cells that EXIST on the print: `skip_cells` names
    grid positions (row*cols + col) that hold no swatch without consuming a code, and
    `max_count` stops after that many codes -- the guard against logo-covered or absent
    trailing cells, which look like anything BUT a swatch and cannot be auto-detected.
    """

    chart_id: str
    url: str
    origin_x: float
    origin_y: float
    cell_w: float
    cell_h: float
    cols: int
    rows: int
    code_prefix: str = ""
    code_start: int = 0
    code_pad: int = 0
    # What the cells print where they print names and no codes, in reading order. Each stands in for
    # the code, and the caller joins it on the name.
    names: tuple[str, ...] = ()
    # The codes themselves in reading order, for a chart whose codes do not run in sequence.
    codes: tuple[str, ...] = ()
    max_count: int | None = None
    skip_cells: frozenset[int] = frozenset()
    sample: CellSample = CellSample()
    set_name: str | None = None  # optional: restrict catalog matching to this set
    # How many tones to read from left to right where the chart draws each paint as a run of them.
    gradient_stops: int = 0
    # The page, counted from 0, when the chart is a PDF. The geometry is then in points, and the caller
    # renders the page and passes `extract_grid` its pixels per point.
    page: int | None = None


def iter_cells(spec: GridSpec) -> Iterator[tuple[int, int, int, str]]:
    """Yield (grid_position, row, col, code) for every code-bearing cell, reading order."""
    emitted = 0
    listed = spec.names or spec.codes
    count = len(listed) if listed else spec.max_count
    for position in range(spec.cols * spec.rows):
        if count is not None and emitted >= count:
            return
        if position in spec.skip_cells:
            continue
        row, col = divmod(position, spec.cols)
        code = listed[emitted] if listed else f"{spec.code_prefix}{spec.code_start + emitted:0{spec.code_pad}d}"
        yield position, row, col, code
        emitted += 1


def extract_grid(image, spec: GridSpec, scale: float = 1.0) -> list[Swatch]:
    """Sample every configured cell of a PIL chart image, `scale` pixels to the unit of the geometry.

    Returned swatches carry the chart's page (0 for a raster chart, a single "page"; the bridge
    keys its render dict accordingly), the cell's top-left pixel as label_x0/label_top, and the FULL
    cell rectangle as crop_box_px -- the contact-sheet contract described in the module
    docstring. Colour and confidence come from the sub-region alone.
    """
    image = image.convert("RGB")
    width_px, height_px = image.size

    cell_w, cell_h = spec.cell_w * scale, spec.cell_h * scale

    swatches: list[Swatch] = []
    for _position, row, col, code in iter_cells(spec):
        x0 = spec.origin_x * scale + col * cell_w
        y0 = spec.origin_y * scale + row * cell_h
        cell_box = (round(x0), round(y0), round(x0 + cell_w), round(y0 + cell_h))
        if cell_box[0] < 0 or cell_box[1] < 0 or cell_box[2] > width_px or cell_box[3] > height_px:
            continue  # geometry overshoots the image: mis-set rows/cols, nothing to sample

        s = spec.sample
        sample_box = (
            round(x0 + s.x0 * cell_w),
            round(y0 + s.y0 * cell_h),
            round(x0 + s.x1 * cell_w),
            round(y0 + s.y1 * cell_h),
        )
        if sample_box[2] - sample_box[0] < 4 or sample_box[3] - sample_box[1] < 4:
            continue

        # Blank-cell guard: every REAL cell carries printed code/name text, so the full
        # cell always has contrast. A near-uniform cell is unprinted whitespace (grid
        # overshoot past the chart's last cell), not a colour -- e.g. reading the AK
        # briefcase as its marketed "236 colours" when only 235 are printed.
        cell_pixels = list(image.crop(cell_box).get_flattened_data())
        if _channel_spread(cell_pixels) < 4.0:
            continue

        pixels = list(image.crop(sample_box).get_flattened_data())
        rgb = _median_rgb(pixels)
        stops: list[tuple[float, str]] = []
        for i in range(spec.gradient_stops):
            left, right = (
                round(sample_box[0] + (sample_box[2] - sample_box[0]) * n / spec.gradient_stops) for n in (i, i + 1)
            )
            tone = image.crop((left, sample_box[1], right, sample_box[3])).get_flattened_data()
            stops.append((round((i + 0.5) / spec.gradient_stops, 3), _rgb_hex(_median_rgb(list(tone)))))
        spread = _channel_spread(pixels)
        swatches.append(
            Swatch(
                code=code,
                page=spec.page or 0,
                hex=_rgb_hex(rgb),
                rgb=rgb,
                # Same bar as pdf_chart. A run of tones is spread on purpose.
                confidence="high" if stops or spread < 18.0 else "medium",
                stops=tuple(stops),
                label_x0=x0,
                label_top=y0,
                crop_box_px=cell_box,
            )
        )
    return swatches
