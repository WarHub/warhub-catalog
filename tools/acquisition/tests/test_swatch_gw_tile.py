"""swatch/gw_tile.py: GW storefront tiles -> flat colours / gradients, and the set calibration.

The tile tests draw SYNTHETIC tiles with Pillow in GW's template geometry (white margin, 1-px dark
outline at NOMINAL_TILE, a pot outline bottom-right, optionally Tone Pro's numeral and "16+" mark)
and need the `swatch` extra; without it they skip, while the calibration tests -- pure arithmetic --
still run. No downloaded tile is committed; the real-tile measurements are in the module docstring
and in data/paints/swatch-sources.yaml.
"""
import pytest

from warhub_acquisition.swatch.colour import delta_e_rgb, rgb_to_hex
from warhub_acquisition.swatch.gw_tile import (
    AGE_ZONE,
    CORE,
    FLAT_MAX_SPREAD,
    HORIZONTAL_BAND,
    NOMINAL_TILE,
    POT_ZONE,
    PROFILE_POSITIONS,
    STRIP_HALF_WIDTH,
    VERTICAL_BAND,
    CalibrationGate,
    GradientStop,
    GwTilesSpec,
    Region,
    Stats,
    calibrate_flat,
    calibrate_position,
    find_tile_box,
    gradient_dict,
    interpolate,
    judge,
    measure_tile,
    profile_fit_error,
    select_stops,
    stops_from_dict,
    summarize,
)

try:
    from PIL import Image, ImageDraw
except ImportError:  # the base install: no `swatch` extra
    Image = ImageDraw = None

needs_pil = pytest.mark.skipif(Image is None, reason="needs Pillow (the `swatch` extra)")


def lerp(a, b, t):
    return tuple(round(x + (y - x) * t) for x, y in zip(a, b))


def draw_tile(size=(920, 950), *, fill=None, column=None, row=None, box=NOMINAL_TILE, margin=(255, 255, 255),
              outline=(0, 0, 0), pot=(255, 255, 255), age=False, numeral=False):
    """A tile in GW's template: `fill` (flat), or `column(fx)` / `row(fy)` colour functions of the
    tile fraction (horizontal / vertical gradients)."""
    w, h = size
    im = Image.new("RGB", size, margin)
    d = ImageDraw.Draw(im)
    x0, y0 = round(w * box.x0), round(h * box.y0)
    x1, y1 = round(w * box.x1) - 1, round(h * box.y1) - 1
    tw, th = x1 - x0 + 1, y1 - y0 + 1
    if fill is not None:
        d.rectangle((x0, y0, x1, y1), fill=fill)
    elif column is not None:
        for x in range(x0, x1 + 1):
            d.line((x, y0, x, y1), fill=column((x - x0 + 0.5) / tw))
    elif row is not None:
        for y in range(y0, y1 + 1):
            d.line((x0, y, x1, y), fill=row((y - y0 + 0.5) / th))
    d.rectangle((x0, y0, x1, y1), outline=outline)
    if pot is not None:  # the pot outline, inside POT_ZONE
        d.rounded_rectangle(
            (x0 + round(tw * 0.80), y0 + round(th * 0.75), x0 + round(tw * 0.95), y0 + round(th * 0.96)),
            radius=round(tw * 0.03), outline=pot, width=max(2, tw // 300),
        )
    if numeral:  # Tone Pro's tone number, inside the pot
        d.rectangle((x0 + round(tw * 0.85), y0 + round(th * 0.80), x0 + round(tw * 0.90), y0 + round(th * 0.92)), fill=(255, 255, 255))
    if age:  # the "16+" mark
        d.rectangle((x0 + round(tw * 0.03), y0 + round(th * 0.92), x0 + round(tw * 0.13), y0 + round(th * 0.98)), fill=(255, 255, 255))
    return im


# --- geometry ---------------------------------------------------------------------------------------


def test_sampled_regions_stay_clear_of_the_template_zones() -> None:
    lo, hi = PROFILE_POSITIONS[0] - STRIP_HALF_WIDTH, PROFILE_POSITIONS[-1] + STRIP_HALF_WIDTH
    horizontal = Region(lo, HORIZONTAL_BAND[0], hi, HORIZONTAL_BAND[1])
    vertical = Region(VERTICAL_BAND[0], lo, VERTICAL_BAND[1], hi)
    for zone in (POT_ZONE, AGE_ZONE):
        assert not CORE.intersects(zone)
        assert not horizontal.intersects(zone)
        assert not vertical.intersects(zone)
    assert CORE.intersects(Region(0.3, 0.3, 0.4, 0.4))  # the predicate itself is not vacuous


@needs_pil
@pytest.mark.parametrize("size", [(1840, 1900), (920, 950)])
def test_tile_box_found_at_both_served_resolutions(size) -> None:
    box, reason = find_tile_box(draw_tile(size, fill=(142, 2, 15)))
    assert reason is None
    w, h = size
    fractions = (box[0] / w, box[1] / h, box[2] / w, box[3] / h)
    assert fractions == pytest.approx((NOMINAL_TILE.x0, NOMINAL_TILE.y0, NOMINAL_TILE.x1, NOMINAL_TILE.y1), abs=0.002)


# --- flat ---------------------------------------------------------------------------------------------


@needs_pil
def test_flat_core_ignores_pot_outline_and_age_mark() -> None:
    # Tone Pro's template: white pot outline, numeral and "16+" on a dark red tile.
    im = draw_tile(fill=(117, 17, 27), age=True, numeral=True)
    m, reason = measure_tile(im, "flat")
    assert reason is None
    assert m.rgb == (117, 17, 27) and m.hex == "#75111B"
    assert m.spread == 0.0
    assert m.stops == ()


@needs_pil
def test_white_tile_is_measured_through_its_outline() -> None:
    # 5 current Citadel paints are #FFFFFF. A backdrop guard would reject them; the outline is what
    # locates a white tile on a white margin instead.
    m, reason = measure_tile(draw_tile(fill=(255, 255, 255), pot=(0, 0, 0)), "flat")
    assert reason is None and m.hex == "#FFFFFF"


@needs_pil
def test_flat_refuses_a_textured_core() -> None:
    im = draw_tile(fill=(90, 90, 90))
    d = ImageDraw.Draw(im)
    for x in range(100, 600, 8):
        for y in range(100, 600, 8):
            if (x + y) // 8 % 2:
                d.rectangle((x, y, x + 7, y + 7), fill=(200, 180, 40))
    m, reason = measure_tile(im, "flat")
    assert m is None and "not a flat colour" in reason
    assert measure_tile(im, "flat", max_spread=200.0)[0] is not None  # the ceiling is configurable


@needs_pil
@pytest.mark.parametrize(
    ("image", "expected"),
    [
        (lambda: draw_tile(fill=(10, 120, 40), margin=(128, 128, 128)), "margin"),  # a product photo
        (lambda: Image.new("RGB", (1000, 1000), (255, 255, 255)), "aspect"),  # square
        (lambda: Image.new("RGB", (920, 950), (255, 255, 255)), "no tile outline"),  # blank
        (lambda: draw_tile(fill=(10, 120, 40), box=Region(0.10, 0.10, 0.90, 0.90)), "not the GW template"),
        (lambda: Image.new("RGB", (100, 103), (255, 255, 255)), "too small"),
    ],
    ids=["photo", "square", "blank", "moved", "thumbnail"],
)
def test_non_tile_image_rejected(image, expected) -> None:
    m, reason = measure_tile(image(), "flat")
    assert m is None and expected in reason


@needs_pil
def test_unsupported_colour_handling_refused() -> None:
    cmyk = Image.new("CMYK", (920, 950))
    assert "image mode" in measure_tile(cmyk, "flat")[1]
    p3 = draw_tile(fill=(10, 120, 40))
    p3.info["icc_profile"] = b"\x00\x00\x02\x0cappl desc Display P3"
    assert "not sRGB" in measure_tile(p3, "flat")[1]
    srgb = draw_tile(fill=(10, 120, 40))
    srgb.info["icc_profile"] = b"\x00\x00\x0c\x48Lino desc sRGB IEC61966-2.1"  # what GW embeds
    assert measure_tile(srgb, "flat")[1] is None


@needs_pil
def test_svg_layout_refuses_a_raster_tile() -> None:
    m, reason = measure_tile(draw_tile(fill=(255, 245, 90)), "svg")
    assert m is None and "SVG" in reason


# --- gradients ----------------------------------------------------------------------------------------

DARK, LIGHT = (156, 0, 1), (205, 125, 126)  # Blood Angels Red's measured ends


def contrast(fx: float):
    return DARK if fx <= 0.38 else lerp(DARK, LIGHT, (fx - 0.38) / 0.62)


@needs_pil
def test_horizontal_profile_plateau_then_monotone_fade() -> None:
    m, reason = measure_tile(draw_tile(column=contrast, pot=(0, 0, 0)), "horizontal")
    assert reason is None
    assert m.rgb is None and len(m.profile) == len(PROFILE_POSITIONS)
    positions = [s.pos for s in m.stops]
    assert len(m.stops) == 5 and positions == sorted(positions)
    assert positions[0] == 0.02 and positions[-1] == 0.98
    assert all(p == round(p, 3) for p in positions)
    assert m.stops[0].hex == rgb_to_hex(DARK)  # the flat run
    assert any(0.34 <= p <= 0.42 for p in positions), positions  # a stop on the knee
    assert delta_e_rgb(m.stops[-1].rgb, LIGHT) < 3.0
    greens = [s.rgb[1] for s in m.stops]
    assert greens == sorted(greens)  # fades one way only
    assert profile_fit_error(m.profile, m.stops) < 1.0


@needs_pil
def test_vertical_profile_ignores_pot_zone_and_age_mark() -> None:
    top, bottom = (245, 245, 247), (57, 57, 69)  # Nuln Oil's measured ends
    im = draw_tile(row=lambda fy: lerp(top, bottom, fy), pot=(255, 0, 255), age=True)
    m, reason = measure_tile(im, "vertical")
    assert reason is None
    for pos, rgb in m.profile:
        expected = lerp(top, bottom, pos)
        assert max(abs(a - b) for a, b in zip(rgb, expected)) <= 2, (pos, rgb, expected)
    assert m.stops[0].pos == 0.02 and m.stops[-1].pos == 0.98


@needs_pil
def test_gradient_along_the_other_axis_refused() -> None:
    shade = draw_tile(row=lambda fy: lerp((245, 245, 247), (57, 57, 69), fy))
    m, reason = measure_tile(shade, "horizontal")
    assert m is None and "not a horizontal gradient (cross-axis spread" in reason
    m, reason = measure_tile(draw_tile(column=contrast), "vertical")
    assert m is None and "not a vertical gradient" in reason
    m, reason = measure_tile(draw_tile(column=contrast), "flat")
    assert m is None and "not a flat colour" in reason


@needs_pil
@pytest.mark.parametrize("layout", ["horizontal", "vertical"])
def test_a_flat_tile_is_not_a_gradient(layout) -> None:
    # Uniform across the axis, but it does not move along it either: a flat tile under a
    # gradient layout (a misconfigured set, or GW flattening a template) is refused, not stored
    # as five identical stops.
    m, reason = measure_tile(draw_tile(fill=(117, 17, 27), age=True, numeral=True), layout)
    assert m is None and f"not a {layout} gradient (moves dE00 0.00 < 3" in reason


@needs_pil
def test_a_pale_contrast_fade_is_refused_as_flat_but_kept_as_a_gradient() -> None:
    # Baal Red's ends (measured 2026-12-20): the palest fade of the saved tiles. Its core spread
    # read flat (11.5 on the real tile) is what put FLAT_MAX_SPREAD at 6 rather than 12.
    dark, light = (173, 46, 57), (213, 148, 154)
    pale = draw_tile(column=lambda fx: dark if fx <= 0.45 else lerp(dark, light, (fx - 0.45) / 0.55))
    m, reason = measure_tile(pale, "flat")
    assert m is None and "not a flat colour" in reason
    m, reason = measure_tile(pale, "horizontal")
    assert reason is None and m.stops[0].hex == "#AD2E39"


def test_select_stops_spreads_a_flat_profile_evenly() -> None:
    profile = [(p, (40, 50, 60)) for p in PROFILE_POSITIONS]
    stops = select_stops(profile)
    assert [s.pos for s in stops] == [0.02, 0.26, 0.5, 0.74, 0.98]
    assert {s.hex for s in stops} == {"#28323C"}


def test_select_stops_puts_a_stop_on_the_knee() -> None:
    profile = [(p, contrast(p)) for p in PROFILE_POSITIONS]
    stops = select_stops(profile)
    assert 0.38 in [s.pos for s in stops]
    assert profile_fit_error(profile, stops) < 1.0


def test_interpolate_is_linear_in_srgb_clamped_and_rounds_half_up() -> None:
    stops = (GradientStop(0.2, "#000000"), GradientStop(0.6, "#FF0000"), GradientStop(0.8, "#FF0000"))
    assert interpolate(stops, 0.0) == (0, 0, 0)  # clamped below
    assert interpolate(stops, 1.0) == (255, 0, 0)  # clamped above
    assert interpolate(stops, 0.4) == (128, 0, 0)  # 127.5 rounds up
    assert interpolate(stops, 0.7) == (255, 0, 0)
    with pytest.raises(ValueError):
        interpolate((), 0.5)


def test_gradient_dict_round_trip_and_malformed_input() -> None:
    stops = (GradientStop(0.02, "#9C0001"), GradientStop(0.38, "#9C0001"), GradientStop(0.98, "#CD7D7E"))
    data = gradient_dict("horizontal", stops)
    assert data == {"axis": "horizontal", "stops": [
        {"pos": 0.02, "hex": "#9C0001"}, {"pos": 0.38, "hex": "#9C0001"}, {"pos": 0.98, "hex": "#CD7D7E"}]}
    assert stops_from_dict(data) == stops
    assert stops_from_dict({"axis": "horizontal", "stops": [{"pos": 0.5, "hex": "#fff"}, {"pos": 0.9, "hex": "#000"}]}) == (
        GradientStop(0.5, "#FFFFFF"), GradientStop(0.9, "#000000"))
    for bad in (None, {}, {"stops": [{"pos": 0.1, "hex": "#000000"}]},  # one stop
                {"stops": [{"pos": 0.9, "hex": "#000000"}, {"pos": 0.1, "hex": "#000000"}]},  # unsorted
                {"stops": [{"pos": "x", "hex": "#000000"}, {"pos": 0.5, "hex": "#000000"}]},
                {"stops": [{"pos": 0.1}, {"pos": 0.5, "hex": "#000000"}]}):
        assert stops_from_dict(bad) == ()


# --- calibration --------------------------------------------------------------------------------------


def test_summarize_uses_the_median_and_nearest_rank_p90() -> None:
    assert summarize([]) == Stats(0)
    s = summarize([float(v) for v in range(10, 0, -1)])  # order does not matter
    assert (s.n, s.median, s.p90, s.max) == (10, 5.5, 9.0, 10.0)
    assert summarize([float(v) for v in range(1, 12)]).p90 == 10.0  # ceil(9.9) = 10th
    assert summarize([3.0]).p90 == 3.0


def test_judge_names_the_first_failed_condition() -> None:
    gate = CalibrationGate(median=2.5, p90=5.0, min_n=10)
    assert judge(Stats(4, 1.0, 2.0, 3.0), gate) == "n=4 < 10"
    assert judge(Stats(12, 2.6, 4.0, 9.0), gate) == "median 2.60 > 2.5"
    assert judge(Stats(12, 2.0, 5.1, 9.0), gate) == "p90 5.10 > 5"
    assert judge(Stats(12, 2.5, 5.0, 9.0), gate) is None  # the bar is inclusive


def test_judge_needs_at_least_min_n_references() -> None:
    gate = CalibrationGate(median=2.5, p90=5.0, min_n=10)
    assert judge(Stats(9, 0.0, 0.0, 0.0), gate) == "n=9 < 10"  # perfect agreement does not make up for n
    assert judge(Stats(10, 0.0, 0.0, 0.0), gate) is None


def test_calibrate_flat_measures_every_pair() -> None:
    stats = calibrate_flat([((142, 2, 15), (150, 12, 9)), ((0, 0, 0), (0, 0, 0))])
    assert stats.n == 2 and stats.max == pytest.approx(delta_e_rgb((142, 2, 15), (150, 12, 9)))


def linear(a, b):
    return (GradientStop(0.02, rgb_to_hex(a)), GradientStop(0.98, rgb_to_hex(b)))


def test_calibrate_position_picks_argmin_median() -> None:
    pairs = []
    for dark, light in (((120, 10, 10), (230, 160, 160)), ((10, 60, 120), (170, 210, 240)), ((40, 40, 40), (240, 240, 240))):
        stops = linear(dark, light)
        pairs.append((stops, interpolate(stops, 0.5)))  # the references sit at 0.5 on two tiles...
    pairs[2] = (pairs[2][0], interpolate(pairs[2][0], 0.3))  # ...and at 0.3 on the third
    fit = calibrate_position(pairs)
    assert fit.position == 0.5
    assert fit.stats.n == 3 and fit.stats.median == 0.0
    assert [p for p, _ in fit.curve] == list(PROFILE_POSITIONS)
    assert min(s.median for _, s in fit.curve) == fit.stats.median


def test_calibrate_position_ties_go_to_lower_p90_then_smaller_position() -> None:
    # Constant gradients: every position scores the same, so the smallest position wins.
    flat = [((GradientStop(0.02, "#404040"), GradientStop(0.98, "#404040")), (70, 64, 60))]
    assert calibrate_position(flat).position == 0.02
    # Equal medians at 0.2 and 0.8; the p90 decides, against position order.
    same = (GradientStop(0.0, "#646464"), GradientStop(1.0, "#646464"))
    far_then_near = (GradientStop(0.2, "#C86464"), GradientStop(0.8, "#6A6464"))
    pairs = [(same, (100, 100, 100)), (same, (104, 100, 98)), (far_then_near, (100, 100, 100))]
    d_same = delta_e_rgb((100, 100, 100), (104, 100, 98))
    assert delta_e_rgb((106, 100, 100), (100, 100, 100)) > d_same  # the third pair stays above the median
    fit = calibrate_position(pairs, positions=(0.2, 0.8))
    assert fit.curve[0][1].median == fit.curve[1][1].median == pytest.approx(d_same)
    assert fit.curve[0][1].p90 > fit.curve[1][1].p90
    assert fit.position == 0.8


def test_calibrate_position_without_references() -> None:
    fit = calibrate_position([])
    assert fit.position is None and fit.stats == Stats(0) and fit.curve == ()


def test_gw_tiles_spec_validates_its_layouts_and_groups() -> None:
    layouts = {"Base": "flat", "Layer": "flat", "Tone Pro": "flat", "Contrast": "horizontal", "Shade": "vertical", "Dry": "svg"}
    spec = GwTilesSpec(chart_id="t", roster="r.yaml", layouts=layouts, calibrate_with={"Tone Pro": ("Base", "Layer")})
    assert spec.calibration_sets("Tone Pro") == ("Base", "Layer")
    assert spec.calibration_sets("Contrast") == ("Contrast",)
    assert spec.layout_for("Spray") is None and spec.layout_for(None) is None
    for bad in (
        {"layouts": {"Base": "diagonal"}},
        {"layouts": layouts, "calibrate_with": {"Contrast": ("Base",)}},  # gradient vs flat
        {"layouts": layouts, "calibrate_with": {"Contrast": ("Shade",)}},  # two axes
        {"layouts": layouts, "calibrate_with": {"Tone Pro": ("Glaze",)}},  # no layout
        {"layouts": layouts, "calibrate_with": {"Glaze": ("Base",)}},
        {"layouts": layouts, "calibrate_with": {"Tone Pro": ()}},
        {"layouts": layouts, "calibrate_with": {"Dry": ("Base",)}},  # an svg set borrowing a flat fit
        {"layouts": layouts, "calibrate_with": {"Tone Pro": ("Dry",)}},  # a flat set borrowing the svg fit
    ):
        with pytest.raises(ValueError):
            GwTilesSpec(chart_id="t", roster="r.yaml", **bad)


def test_every_svg_set_calibrates_on_all_the_svg_sets_by_rule() -> None:
    layouts = {"Base": "flat", "Dry": "svg", "Spray": "svg", "Texture": "svg", "Contrast": "horizontal"}
    spec = GwTilesSpec(chart_id="t", roster="r.yaml", layouts=layouts)
    assert spec.svg_sets == ("Dry", "Spray", "Texture")
    for set_name in ("Dry", "Spray", "Texture"):
        assert spec.calibration_sets(set_name) == ("Dry", "Spray", "Texture")
    assert spec.calibration_sets("Base") == ("Base",)
    # The rule is not configurable: even the same grouping spelled out in calibrateWith is refused.
    with pytest.raises(ValueError, match="svg sets"):
        GwTilesSpec(chart_id="t", roster="r.yaml", layouts=layouts, calibrate_with={"Dry": ("Dry", "Spray", "Texture")})


def test_the_flat_ceiling_default() -> None:
    assert GwTilesSpec(chart_id="t", roster="r", layouts={}).max_spread == FLAT_MAX_SPREAD
