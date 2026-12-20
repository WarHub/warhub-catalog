"""swatch/svg_fill.py: exact colours from GW's Dry/Spray SVG tiles, and payload sniffing.

Stdlib only (xml.etree), so these run without the `swatch` extra. The template below reproduces the
STRUCTURE of GW's real tile (`99189952001_dryHexosPalesun.svg`, fetched 2026-12-19) -- both clip
paths defined, the paint as a rect inside `<g fill="" clip-path="url(#pot)">`, the DRY lettering as
a separate `#292929` group, an unreferenced empty linearGradient -- with simplified geometry: the
downloaded file itself is not committed.
"""
import pytest

from warhub_acquisition.swatch.svg_fill import MAX_BYTES, sniff, svg_fill

TEMPLATE = (
    '<svg id="99189952001_dryHexosPalesun" class="record-detail__icon" viewBox="-1 0 52 62" '
    'xmlns="http://www.w3.org/2000/svg">'
    '<defs><clipPath id="pot"><path d="M0 0H50V62H0z"/></clipPath>'
    '<clipPath id="spray"><path d="M5 0H43V60H5z"/></clipPath></defs>'
    "{body}"
    '<g transform="translate(16 48), scale(.5 .5)" fill="#292929">'
    '<g clip-path="url(#clip_dry)"><path d="M3.9.1c5 0 7.6 2.4 7.6 7z"/></g>'
    '<defs><clipPath id="clip_dry"><path d="M0 0h35v15H0z"/></clipPath></defs></g>'
    '<defs><linearGradient id="gradient__" y1="100%" x1="0%" x2="0%" y2="0%">'
    '<stop offset="0%" style="stop-opacity: 1;"/><stop offset="100%" style="stop-opacity: 1;"/>'
    "</linearGradient></defs></svg>"
)


def tile(body: str) -> bytes:
    return TEMPLATE.format(body=body).encode("utf-8")


POT = '<g fill="" clip-path="url(#pot)"><rect height="100%" width="100%" fill="#FFF55A"/></g>'


def test_pot_rect_fill_wins_over_label_lettering() -> None:
    fill, reason = svg_fill(tile(POT))
    assert reason is None
    assert fill.hex == "#FFF55A"  # Hexos Palesun, exactly the archive hex
    assert fill.rgb == (255, 245, 90)
    assert fill.clip_id == "pot"
    assert fill.shapes == 1  # the #292929 lettering is outside the clip group and never counted


def test_spray_clip_accepted() -> None:
    body = '<g clip-path="url(#spray)"><rect width="100%" height="100%" fill="#000000"/></g>'
    fill, reason = svg_fill(tile(body))
    assert reason is None
    assert (fill.hex, fill.clip_id) == ("#000000", "spray")


def test_three_digit_hex_expanded_and_upper_cased() -> None:
    body = '<g clip-path="url(#pot)"><rect width="100%" height="100%" fill="#fa0"/></g>'
    fill, _ = svg_fill(tile(body))
    assert fill.hex == "#FFAA00"


def test_rgb_function_fill_read() -> None:
    body = '<g clip-path="url(#pot)"><rect width="100%" height="100%" fill="rgb(255, 245, 90)"/></g>'
    assert svg_fill(tile(body))[0].hex == "#FFF55A"


def test_fill_inherited_from_the_clip_group() -> None:
    body = '<g clip-path="url(#pot)" fill="#123456"><rect width="100%" height="100%"/></g>'
    assert svg_fill(tile(body))[0].hex == "#123456"


def test_inline_style_wins_over_the_fill_attribute() -> None:
    body = '<g clip-path="url(#pot)"><rect width="100%" height="100%" fill="#111111" style="fill: #ABCDEF"/></g>'
    assert svg_fill(tile(body))[0].hex == "#ABCDEF"


def test_clip_path_given_in_style_and_quoted_url() -> None:
    body = "<g style=\"clip-path: url('#pot')\"><rect width=\"100%\" height=\"100%\" fill=\"#0A0B0C\"/></g>"
    assert svg_fill(tile(body))[0].hex == "#0A0B0C"


def test_same_fill_on_two_shapes_is_not_ambiguous() -> None:
    body = (
        '<g clip-path="url(#pot)"><rect width="50%" height="100%" fill="#FFF55A"/>'
        '<path d="M25 0H50V62H25z" fill="#fff55a"/></g>'
    )
    fill, reason = svg_fill(tile(body))
    assert reason is None and fill.shapes == 2


def test_two_distinct_pot_fills_refused() -> None:
    body = (
        '<g clip-path="url(#pot)"><rect width="50%" height="100%" fill="#FFF55A"/>'
        '<rect x="50%" width="50%" height="100%" fill="#00FF00"/></g>'
    )
    fill, reason = svg_fill(tile(body))
    assert fill is None and "ambiguous" in reason and "#00FF00" in reason


def test_pot_and_spray_groups_disagreeing_is_ambiguous() -> None:
    body = POT + '<g clip-path="url(#spray)"><rect width="100%" height="100%" fill="#101010"/></g>'
    fill, reason = svg_fill(tile(body))
    assert fill is None and "ambiguous" in reason


def test_gradient_url_fill_refused() -> None:
    body = '<g clip-path="url(#pot)"><rect width="100%" height="100%" fill="url(#gradient__)"/></g>'
    fill, reason = svg_fill(tile(body))
    assert fill is None and "paint server" in reason


def test_unreferenced_gradient_definitions_do_not_matter() -> None:
    # Every real tile ships the empty `gradient__`; only a pot shape USING it is refused.
    assert b"linearGradient" in tile(POT)
    assert svg_fill(tile(POT))[1] is None


@pytest.mark.parametrize("value", ["currentColor", "white", "#FFF55A80", "hsl(0, 0%, 0%)"])
def test_unsupported_fill_values_refused(value: str) -> None:
    body = f'<g clip-path="url(#pot)"><rect width="100%" height="100%" fill="{value}"/></g>'
    fill, reason = svg_fill(tile(body))
    assert fill is None and "unsupported pot fill" in reason


@pytest.mark.parametrize(
    "attrs", ['fill-opacity="0.5"', 'opacity="0.9"', 'style="opacity: 50%"', 'opacity="bogus"']
)
def test_translucent_pot_refused(attrs: str) -> None:
    body = f'<g clip-path="url(#pot)" {attrs}><rect width="100%" height="100%" fill="#FFF55A"/></g>'
    fill, reason = svg_fill(tile(body))
    assert fill is None and "translucent" in reason


def test_opacity_one_is_fine() -> None:
    body = '<g clip-path="url(#pot)" opacity="1"><rect width="100%" height="100%" fill="#FFF55A" fill-opacity="100%"/></g>'
    assert svg_fill(tile(body))[1] is None


def test_shape_with_no_fill_anywhere_refused() -> None:
    # A renderer would paint SVG's default black -- that is a template defect, not a black paint.
    body = '<g fill="" clip-path="url(#pot)"><rect width="100%" height="100%"/></g>'
    fill, reason = svg_fill(tile(body))
    assert fill is None and "no explicit fill" in reason


def test_fill_none_shapes_are_ignored() -> None:
    body = (
        '<g clip-path="url(#pot)"><rect width="100%" height="100%" fill="none" stroke="#000"/>'
        '<rect width="100%" height="100%" fill="#FFF55A"/></g>'
    )
    assert svg_fill(tile(body))[0].hex == "#FFF55A"


def test_no_pot_group_refused() -> None:
    body = '<g><rect width="100%" height="100%" fill="#FFF55A"/></g>'
    fill, reason = svg_fill(tile(body))
    assert fill is None and reason == "no pot fill"


def test_other_clip_ids_are_not_pots() -> None:
    body = '<g clip-path="url(#clip_dry)"><rect width="100%" height="100%" fill="#FFF55A"/></g>'
    assert svg_fill(tile(body))[1] == "no pot fill"


def test_embedded_raster_in_the_pot_refused() -> None:
    body = '<g clip-path="url(#pot)"><image href="data:image/png;base64,AAAA" width="10" height="10"/></g>'
    fill, reason = svg_fill(tile(body))
    assert fill is None and "<image>" in reason


def test_css_styled_fills_refused() -> None:
    body = '<style>.paint { fill: #FFF55A; }</style><g clip-path="url(#pot)"><rect class="paint" width="100%" height="100%"/></g>'
    fill, reason = svg_fill(tile(body))
    assert fill is None and "<style>" in reason


def test_a_style_sheet_without_fills_is_refused_too() -> None:
    # A sheet can hide or recolour the pot without naming `fill`; it cannot be resolved without CSS.
    body = '<style>.x { display: none }</style><g clip-path="url(#pot)"><rect class="x" width="100%" height="100%" fill="#FF0000"/></g>'
    fill, reason = svg_fill(tile(body))
    assert fill is None and "<style>" in reason


# --- constructs that make the tile show something other than the declared fill (review, 2026-12-20).
# Each returned a colour before: the <use> cases the fill the <use> inherits (#00FF00) where a browser
# paints the referenced element's own (#FF0000), the others the declared #FF0000 of a pot that is
# hidden, recoloured, masked or blended.

USE_DEFS = '<defs><rect id="paint" width="100%" height="100%" fill="#FF0000"/></defs>'


@pytest.mark.parametrize(
    "body",
    [
        USE_DEFS + '<g clip-path="url(#pot)" fill="#00FF00"><use href="#paint"/></g>',
        '<defs><symbol id="s"><path d="M0 0H50V62H0z" fill="#FF0000"/></symbol></defs>'
        '<g clip-path="url(#pot)" fill="#00FF00"><use xmlns:xlink="http://www.w3.org/1999/xlink" xlink:href="#s"/></g>',
        USE_DEFS + '<use href="#paint" clip-path="url(#pot)" fill="#00FF00"/>',  # the <use> is the clip group
    ],
    ids=["href", "xlink-symbol", "use-is-the-clip-group"],
)
def test_use_inside_a_pot_group_is_refused(body: str) -> None:
    fill, reason = svg_fill(tile(body))
    assert fill is None and "<use>" in reason


@pytest.mark.parametrize(
    ("group_attrs", "shape_attrs", "expected"),
    [
        ("", 'display="none"', "display: none"),
        ('style="display: none"', "", "display: none"),
        ("", 'visibility="hidden"', "visibility: hidden"),
        ('style="visibility: collapse"', "", "visibility: collapse"),
        ('filter="url(#f)"', "", "filter"),
        ("", 'style="filter: hue-rotate(180deg)"', "filter"),
        ('mask="url(#m)"', "", "mask"),
        ("", 'style="mix-blend-mode: multiply"', "mix-blend-mode"),
    ],
)
def test_a_hidden_or_altered_pot_is_refused(group_attrs: str, shape_attrs: str, expected: str) -> None:
    body = (
        '<defs><filter id="f"><feColorMatrix type="hueRotate" values="180"/></filter>'
        '<mask id="m"><rect width="100%" height="100%" fill="#000"/></mask></defs>'
        f'<g clip-path="url(#pot)" {group_attrs}><rect width="100%" height="100%" fill="#FF0000" {shape_attrs}/></g>'
    )
    fill, reason = svg_fill(tile(body))
    assert fill is None and expected in reason


def test_display_none_on_the_root_hides_the_pot() -> None:
    data = tile(POT).replace(b'class="record-detail__icon"', b'class="record-detail__icon" display="none"', 1)
    fill, reason = svg_fill(data)
    assert fill is None and "display: none" in reason


def test_neutral_values_of_those_properties_are_read() -> None:
    body = (
        '<g clip-path="url(#pot)" display="inline" filter="none" mask="none" style="mix-blend-mode: normal">'
        '<rect width="100%" height="100%" fill="#FFF55A" visibility="visible"/></g>'
    )
    fill, reason = svg_fill(tile(body))
    assert reason is None and fill.hex == "#FFF55A"


def test_a_pot_group_kept_in_defs_is_not_painted() -> None:
    body = '<defs><g id="pot-art" clip-path="url(#pot)"><rect width="100%" height="100%" fill="#FF0000"/></g></defs>'
    fill, reason = svg_fill(tile(body))
    assert fill is None and reason == "no pot fill"


def test_definitions_inside_a_pot_group_are_skipped() -> None:
    # Neither the defs' rect nor the <use> beside it in defs is painted where it stands.
    body = (
        '<g clip-path="url(#pot)"><defs><rect id="spare" width="10" height="10" fill="#FF0000"/><use href="#spare"/></defs>'
        '<rect width="100%" height="100%" fill="#FFF55A"/></g>'
    )
    fill, reason = svg_fill(tile(body))
    assert reason is None and (fill.hex, fill.shapes) == ("#FFF55A", 1)


def test_foreign_object_in_the_pot_refused() -> None:
    body = '<g clip-path="url(#pot)"><foreignObject width="50" height="62"><div xmlns="http://www.w3.org/1999/xhtml"/></foreignObject></g>'
    fill, reason = svg_fill(tile(body))
    assert fill is None and "<foreignObject>" in reason


@pytest.mark.parametrize(
    "prefix",
    [
        '<!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd">',
        '<!DOCTYPE svg [<!ENTITY lol "lol">]>',
        "<!doctype svg>",
    ],
)
def test_doctype_or_entity_refused(prefix: str) -> None:
    fill, reason = svg_fill(prefix.encode() + tile(POT))
    assert fill is None and "DOCTYPE/ENTITY" in reason


def test_oversize_refused_before_parsing() -> None:
    padding = "<!--" + "x" * MAX_BYTES + "-->"
    fill, reason = svg_fill(tile(POT + padding))
    assert fill is None and "too large" in reason


def test_not_utf8_refused() -> None:
    fill, reason = svg_fill(tile(POT).replace(b"record-detail", b"record-\xff\xfe"))
    assert fill is None and "UTF-8" in reason


def test_unparseable_and_non_svg_roots_refused() -> None:
    assert "unparseable" in svg_fill(b"<svg xmlns='http://www.w3.org/2000/svg'><g>")[1]
    assert "not <svg>" in svg_fill(b"<html><body>Not found</body></html>")[1]
    assert "not <svg>" in svg_fill(b"<svg xmlns='urn:example:other'/>")[1]


def test_xml_declaration_and_bom_accepted() -> None:
    data = b"\xef\xbb\xbf" + b'<?xml version="1.0" encoding="UTF-8"?>\n' + tile(POT)
    assert svg_fill(data)[0].hex == "#FFF55A"


def test_sniff_decides_by_content_not_extension() -> None:
    assert sniff(b"\xff\xd8\xff\xe0\x00\x10JFIF") == "jpeg"
    assert sniff(b"\x89PNG\r\n\x1a\n....") == "png"
    assert sniff(b"RIFF\x00\x00\x00\x00WEBPVP8 ") == "webp"
    assert sniff(b"GIF89a....") == "gif"
    assert sniff(tile(POT)) == "svg"
    assert sniff(b'\xef\xbb\xbf<?xml version="1.0"?>\n<!-- generator -->\n<svg xmlns="http://www.w3.org/2000/svg"/>') == "svg"
    assert sniff(b'<!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "x.dtd"><svg/>') == "svg"
    # An HTML error page served with a 200, robots.txt, nothing at all: not a tile.
    assert sniff(b"<!DOCTYPE html><html><body><svg/></body></html>") is None
    assert sniff(b"User-Agent: *\r\nAllow: /\r\n") is None
    assert sniff(b"") is None
