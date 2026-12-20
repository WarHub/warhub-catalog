"""swatch/colour.py: the pure-Python CIEDE2000 the GW tile calibration gates on.

Stdlib only, so these run without the `swatch` extra. The module is a line-for-line port of the
paint tool's ColorScience/CieLab.cs + DeltaE.cs, and two things are pinned here: the published
formula (Sharma, Wu & Dalal 2005, Table 1, all 34 pairs) and the C# itself (values printed by the
C# implementation, so a "fix" on one side alone shows up as a failure on the other).
"""
import pytest

from warhub_acquisition.swatch.colour import (
    ciede2000,
    delta_e_hex,
    delta_e_rgb,
    hex_to_rgb,
    lab_from_rgb,
    rgb_to_hex,
)

# Sharma, Wu, Dalal, "The CIEDE2000 Color-Difference Formula: Implementation Notes, Supplementary
# Test Data, and Mathematical Observations", Color Res. Appl. 30 (2005), Table 1:
# (L1, a1, b1), (L2, a2, b2), dE00 to 4 decimals.
SHARMA_2005 = [
    ((50.0000, 2.6772, -79.7751), (50.0000, 0.0000, -82.7485), 2.0425),
    ((50.0000, 3.1571, -77.2803), (50.0000, 0.0000, -82.7485), 2.8615),
    ((50.0000, 2.8361, -74.0200), (50.0000, 0.0000, -82.7485), 3.4412),
    ((50.0000, -1.3802, -84.2814), (50.0000, 0.0000, -82.7485), 1.0000),
    ((50.0000, -1.1848, -84.8006), (50.0000, 0.0000, -82.7485), 1.0000),
    ((50.0000, -0.9009, -85.5211), (50.0000, 0.0000, -82.7485), 1.0000),
    ((50.0000, 0.0000, 0.0000), (50.0000, -1.0000, 2.0000), 2.3669),
    ((50.0000, -1.0000, 2.0000), (50.0000, 0.0000, 0.0000), 2.3669),
    ((50.0000, 2.4900, -0.0010), (50.0000, -2.4900, 0.0009), 7.1792),
    ((50.0000, 2.4900, -0.0010), (50.0000, -2.4900, 0.0010), 7.1792),
    ((50.0000, 2.4900, -0.0010), (50.0000, -2.4900, 0.0011), 7.2195),
    ((50.0000, 2.4900, -0.0010), (50.0000, -2.4900, 0.0012), 7.2195),
    ((50.0000, -0.0010, 2.4900), (50.0000, 0.0009, -2.4900), 4.8045),
    ((50.0000, -0.0010, 2.4900), (50.0000, 0.0010, -2.4900), 4.8045),
    ((50.0000, -0.0010, 2.4900), (50.0000, 0.0011, -2.4900), 4.7461),
    ((50.0000, 2.5000, 0.0000), (50.0000, 0.0000, -2.5000), 4.3065),
    ((50.0000, 2.5000, 0.0000), (73.0000, 25.0000, -18.0000), 27.1492),
    ((50.0000, 2.5000, 0.0000), (61.0000, -5.0000, 29.0000), 22.8977),
    ((50.0000, 2.5000, 0.0000), (56.0000, -27.0000, -3.0000), 31.9030),
    ((50.0000, 2.5000, 0.0000), (58.0000, 24.0000, 15.0000), 19.4535),
    ((50.0000, 2.5000, 0.0000), (50.0000, 3.1736, 0.5854), 1.0000),
    ((50.0000, 2.5000, 0.0000), (50.0000, 3.2972, 0.0000), 1.0000),
    ((50.0000, 2.5000, 0.0000), (50.0000, 1.8634, 0.5757), 1.0000),
    ((50.0000, 2.5000, 0.0000), (50.0000, 3.2592, 0.3350), 1.0000),
    ((60.2574, -34.0099, 36.2677), (60.4626, -34.1751, 39.4387), 1.2644),
    ((63.0109, -31.0961, -5.8663), (62.8187, -29.7946, -4.0864), 1.2630),
    ((61.2901, 3.7196, -5.3901), (61.4292, 2.2480, -4.9620), 1.8731),
    ((35.0831, -44.1164, 3.7933), (35.0232, -40.0716, 1.5901), 1.8645),
    ((22.7233, 20.0904, -46.6940), (23.0331, 14.9730, -42.5619), 2.0373),
    ((36.4612, 47.8580, 18.3852), (36.2715, 50.5065, 21.2231), 1.4146),
    ((90.8027, -2.0831, 1.4410), (91.1528, -1.6435, 0.0447), 1.4441),
    ((90.9257, -0.5406, -0.9208), (88.6381, -0.8985, -0.7239), 1.5381),
    ((6.7747, -0.2908, -2.4247), (5.8714, -0.0985, -2.2286), 0.6377),
    ((2.0776, 0.0795, -1.1350), (0.9033, -0.0636, -0.5514), 0.9082),
]


@pytest.mark.parametrize(("lab1", "lab2", "expected"), SHARMA_2005)
def test_ciede2000_matches_sharma_2005_table(lab1, lab2, expected) -> None:
    # Both argument orders: pairs 9-15 sit on the hue discontinuity, where an implementation that
    # gets the mean-hue branch wrong is right one way round and wrong the other.
    assert ciede2000(lab1, lab2) == pytest.approx(expected, abs=5e-5)
    assert ciede2000(lab2, lab1) == pytest.approx(expected, abs=5e-5)


# Printed by the C# implementation itself (CieLab.FromRgb / DeltaE.FromRgb, "R" round-trip format)
# from a scratch console project compiling tools/WarHub.PaintCatalog.Tool/ColorScience/*.cs, run
# 2026-12-20 on .NET 11: 2,000 random pairs, every one equal to this port to the last bit on
# Windows. The tolerance below only absorbs libm differences between platforms (CI is Linux).
CSHARP_FROM_RGB = [
    ((96, 194, 233), (100, 199, 229), (74.15764667126584, -17.644123712381443, -28.052104787692823), 3.099306798226005),
    ((50, 242, 53), (222, 146, 96), (84.19190496845117, -77.9447071158909, 71.73164012200782), 52.70459269755015),
    ((104, 202, 60), (127, 227, 76), (73.22542323475624, -53.31510148381891, 59.021242878911686), 6.161372605929958),
    ((172, 148, 17), (176, 143, 11), (61.647762479343854, -3.164808431667554, 62.930313167830086), 2.917736816713054),
    ((56, 212, 161), (78, 162, 175), (76.37342122358112, -51.76729162047311, 13.91626999819704), 24.728440710217175),
    ((198, 30, 127), (11, 246, 186), (44.89976258260842, 68.54410195392569, -11.310000254895725), 91.06145888890792),
]


@pytest.mark.parametrize(("rgb1", "rgb2", "lab1", "de"), CSHARP_FROM_RGB)
def test_port_agrees_with_the_csharp_implementation(rgb1, rgb2, lab1, de) -> None:
    assert lab_from_rgb(*rgb1) == pytest.approx(lab1, abs=1e-9)
    assert delta_e_rgb(rgb1, rgb2) == pytest.approx(de, abs=1e-9)


def test_lab_of_the_srgb_primaries() -> None:
    # The D65 values every sRGB reference table quotes for this matrix and white point.
    assert lab_from_rgb(255, 0, 0) == pytest.approx((53.2408, 80.0925, 67.2032), abs=1e-4)
    assert lab_from_rgb(0, 255, 0) == pytest.approx((87.7347, -86.1827, 83.1793), abs=1e-4)
    assert lab_from_rgb(0, 0, 255) == pytest.approx((32.2970, 79.1875, -107.8602), abs=1e-4)
    assert lab_from_rgb(255, 255, 255) == pytest.approx((100.0, 0.0, 0.0), abs=1e-4)
    assert lab_from_rgb(0, 0, 0) == (0.0, 0.0, 0.0)


def test_identical_colours_are_zero_and_order_does_not_matter() -> None:
    assert delta_e_rgb((154, 14, 5), (154, 14, 5)) == 0.0
    assert delta_e_rgb((154, 14, 5), (129, 4, 4)) == pytest.approx(delta_e_rgb((129, 4, 4), (154, 14, 5)), abs=1e-12)
    # A float channel (an interpolated gradient colour) is accepted and agrees with the int.
    assert delta_e_rgb((154.0, 14.0, 5.0), (129, 4, 4)) == delta_e_rgb((154, 14, 5), (129, 4, 4))


def test_hex_helpers() -> None:
    assert hex_to_rgb("#FFF55A") == (255, 245, 90)
    assert hex_to_rgb("fff55a") == (255, 245, 90)
    assert hex_to_rgb("#abc") == (0xAA, 0xBB, 0xCC)
    assert rgb_to_hex((255, 245, 90)) == "#FFF55A"
    assert delta_e_hex("#000000", "#000000") == 0.0
    for bad in ("", "#12345", "#GGGGGG", "#1234567"):
        with pytest.raises(ValueError):
            hex_to_rgb(bad)
