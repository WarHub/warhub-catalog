"""sRGB -> CIELAB (D65) and the CIEDE2000 colour difference, in pure Python.

A LINE-FOR-LINE PORT of the paint tool's `tools/WarHub.PaintCatalog.Tool/ColorScience/CieLab.cs`
(`CieLab.FromRgb`) and `ColorScience/DeltaE.cs` (`DeltaE.Ciede2000`, `DeltaE.FromRgb`). It is a port
rather than a library on purpose: the swatch generator gates colour fills on dE00 (see
swatch/gw_tile.py), and the paint tool's equivalence graph measures the same colours with the C#
code (`EquivalenceFinder`: close <= 5.0, substitute <= 10.0). Two implementations of one formula
that disagree in the fourth decimal would make "passes the gate here" and "is close there" two
different questions. So the constants, the branch order and the operation order follow the C#
statement by statement, including its choices where the published formula leaves room:

- the sRGB -> XYZ matrix is the IEC 61966-2-1 one with 7-digit coefficients, and the D65 white is
  (0.95047, 1.00000, 1.08883), exactly as CieLab.cs writes them;
- hue angles are degrees in [0, 360), 0 when a' and b are both 0 (`HueAngle`);
- `dh'` and the mean hue take the `C'1 * C'2 == 0` branch first, then the |dh| <= 180 test;
- kL = kC = kH = 1.

Verified against the CIEDE2000 test data of Sharma, Wu and Dalal (2005), Table 1 -- all 34 pairs
to 4 decimals (tests/test_swatch_colour.py). The C# DeltaETests never checked that table, so the
Python test is the first place the shared formula is pinned to it.

Stdlib only: the base install (no `swatch` extra) imports this module.
"""
from __future__ import annotations

import math

Lab = tuple[float, float, float]
Rgb = tuple[int, int, int]

# D65 reference white point (CieLab.cs: Xn, Yn, Zn)
_XN = 0.95047
_YN = 1.00000
_ZN = 1.08883


def lab_from_rgb(r: float, g: float, b: float) -> Lab:
    """sRGB (0-255 per channel) to CIELAB (L*, a*, b*) -- `CieLab.FromRgb`.

    Channels may be floats (an interpolated gradient colour); the C# takes ints, and for ints the
    two agree exactly."""
    # sRGB to linear RGB
    r_lin = _srgb_to_linear(r / 255.0)
    g_lin = _srgb_to_linear(g / 255.0)
    b_lin = _srgb_to_linear(b / 255.0)

    # Linear RGB to XYZ (sRGB matrix, D65)
    x = 0.4124564 * r_lin + 0.3575761 * g_lin + 0.1804375 * b_lin
    y = 0.2126729 * r_lin + 0.7151522 * g_lin + 0.0721750 * b_lin
    z = 0.0193339 * r_lin + 0.1191920 * g_lin + 0.9503041 * b_lin

    # XYZ to CIELAB
    fx = _lab_f(x / _XN)
    fy = _lab_f(y / _YN)
    fz = _lab_f(z / _ZN)

    l_star = 116.0 * fy - 16.0
    a_star = 500.0 * (fx - fy)
    b_star = 200.0 * (fy - fz)

    return (l_star, a_star, b_star)


def _srgb_to_linear(c: float) -> float:
    """sRGB companding: inverse gamma for sRGB (`SrgbToLinear`)."""
    return c / 12.92 if c <= 0.04045 else math.pow((c + 0.055) / 1.055, 2.4)


def _lab_f(t: float) -> float:
    """CIELAB f(t) function (`LabF`)."""
    delta = 6.0 / 29.0
    delta_cubed = delta * delta * delta  # ~0.008856

    return math.cbrt(t) if t > delta_cubed else t / (3.0 * delta * delta) + 4.0 / 29.0


def ciede2000(lab1: Lab, lab2: Lab) -> float:
    """CIEDE2000 Delta E between two CIELAB colours (`DeltaE.Ciede2000`)."""
    l1, a1, b1 = lab1
    l2, a2, b2 = lab2

    # Step 1: Calculate C'ab and h'ab
    cab1 = math.sqrt(a1 * a1 + b1 * b1)
    cab2 = math.sqrt(a2 * a2 + b2 * b2)
    cab_mean = (cab1 + cab2) / 2.0

    cab_mean7 = math.pow(cab_mean, 7)
    g = 0.5 * (1.0 - math.sqrt(cab_mean7 / (cab_mean7 + math.pow(25, 7))))

    ap1 = a1 * (1.0 + g)
    ap2 = a2 * (1.0 + g)

    cp1 = math.sqrt(ap1 * ap1 + b1 * b1)
    cp2 = math.sqrt(ap2 * ap2 + b2 * b2)

    hp1 = _hue_angle(ap1, b1)
    hp2 = _hue_angle(ap2, b2)

    # Step 2: Calculate Delta L', Delta C', Delta H'
    d_lp = l2 - l1
    d_cp = cp2 - cp1

    if cp1 * cp2 == 0:
        dhp = 0.0
    elif abs(hp2 - hp1) <= 180:
        dhp = hp2 - hp1
    elif hp2 - hp1 > 180:
        dhp = hp2 - hp1 - 360
    else:
        dhp = hp2 - hp1 + 360

    d_hp = 2.0 * math.sqrt(cp1 * cp2) * math.sin(_to_rad(dhp / 2.0))

    # Step 3: Calculate CIEDE2000 components
    l_mean = (l1 + l2) / 2.0
    cp_mean = (cp1 + cp2) / 2.0

    if cp1 * cp2 == 0:
        hp_mean = hp1 + hp2
    elif abs(hp1 - hp2) <= 180:
        hp_mean = (hp1 + hp2) / 2.0
    elif hp1 + hp2 < 360:
        hp_mean = (hp1 + hp2 + 360) / 2.0
    else:
        hp_mean = (hp1 + hp2 - 360) / 2.0

    t = (
        1.0
        - 0.17 * math.cos(_to_rad(hp_mean - 30))
        + 0.24 * math.cos(_to_rad(2 * hp_mean))
        + 0.32 * math.cos(_to_rad(3 * hp_mean + 6))
        - 0.20 * math.cos(_to_rad(4 * hp_mean - 63))
    )

    l_mean_minus50_sq = (l_mean - 50) * (l_mean - 50)
    sl = 1.0 + 0.015 * l_mean_minus50_sq / math.sqrt(20.0 + l_mean_minus50_sq)
    sc = 1.0 + 0.045 * cp_mean
    sh = 1.0 + 0.015 * cp_mean * t

    cp_mean7 = math.pow(cp_mean, 7)
    rc = 2.0 * math.sqrt(cp_mean7 / (cp_mean7 + math.pow(25, 7)))

    d_theta = 30.0 * math.exp(-((hp_mean - 275) / 25.0) * ((hp_mean - 275) / 25.0))
    rt = -math.sin(_to_rad(2 * d_theta)) * rc

    # Parametric weighting factors (all 1 for standard CIEDE2000)
    kl = 1.0
    kc = 1.0
    kh = 1.0

    return math.sqrt(
        (d_lp / (kl * sl)) * (d_lp / (kl * sl))
        + (d_cp / (kc * sc)) * (d_cp / (kc * sc))
        + (d_hp / (kh * sh)) * (d_hp / (kh * sh))
        + rt * (d_cp / (kc * sc)) * (d_hp / (kh * sh))
    )


def delta_e_rgb(rgb1: tuple[float, float, float], rgb2: tuple[float, float, float]) -> float:
    """CIEDE2000 Delta E directly from sRGB triples (`DeltaE.FromRgb`)."""
    return ciede2000(lab_from_rgb(*rgb1), lab_from_rgb(*rgb2))


def _hue_angle(a: float, b: float) -> float:
    if a == 0 and b == 0:
        return 0.0
    h = math.atan2(b, a) * (180.0 / math.pi)
    return h if h >= 0 else h + 360.0


def _to_rad(degrees: float) -> float:
    return degrees * (math.pi / 180.0)


# --- hex helpers shared by the swatch extractors -------------------------------------------------


def hex_to_rgb(value: str) -> Rgb:
    """`#RRGGBB` / `RRGGBB` / `#RGB` to an (r, g, b) triple. Raises ValueError otherwise."""
    digits = (value or "").strip().lstrip("#")
    if len(digits) == 3:
        digits = "".join(c * 2 for c in digits)
    if len(digits) != 6:
        raise ValueError(f"not a hex colour: {value!r}")
    return (int(digits[0:2], 16), int(digits[2:4], 16), int(digits[4:6], 16))


def rgb_to_hex(rgb: tuple[int, int, int]) -> str:
    """Upper-case `#RRGGBB`, the spelling every swatch file and archive uses."""
    return "#{:02X}{:02X}{:02X}".format(*rgb)


def delta_e_hex(hex1: str, hex2: str) -> float:
    return delta_e_rgb(hex_to_rgb(hex1), hex_to_rgb(hex2))
