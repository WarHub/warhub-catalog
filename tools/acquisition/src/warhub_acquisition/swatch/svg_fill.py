"""Exact paint colours from GW's SVG storefront tiles, and content sniffing for tile payloads.

GW draws its Dry and Spray storefront tiles as small SVGs rather than renders, e.g.
`/app/resources/catalog/product/920x950/99189952001_dryHexosPalesun.svg` (3,231 bytes, fetched
2026-12-19). The pot is a clip path and the paint is a single flat fill painted through it:

    <defs><clipPath id="pot">...</clipPath><clipPath id="spray">...</clipPath></defs>
    <g fill="" clip-path="url(#pot)"><rect height="100%" width="100%" fill="#FFF55A"/></g>
    <g transform="..." fill="#292929">...the DRY lettering...</g>

So the colour is not sampled at all: it is read. `#FFF55A` is exactly the archive hex of
`Hexos Palesun|Dry` (data/paints/brands/citadel-colour.yaml; dE00 0.00).

SELECTION IS BY THE CLIP GROUP, never "the first fill in the file". The lettering group carries
its own fill (`#292929`), the template defines both the `#pot` and the `#spray` clip paths whichever
one it uses, and it ships an empty `linearGradient` that nothing references. Only shapes inside an
element clipped by `url(#pot)` or `url(#spray)` count, and each shape's fill is resolved the way a
renderer would: its own `fill` (attribute or inline `style`), else the nearest ancestor's. An empty
attribute (`fill=""` on the group above) is invalid SVG and therefore inherits, as browsers do.

REFUSAL, NOT GUESSING. The extractor returns a reason instead of a colour when:
- the payload is over 64 KB (a tile is ~3 KB; a large file is not this template);
- it is not UTF-8, or declares a DOCTYPE or ENTITY (no external entities, no entity expansion --
  defusedxml is not a dependency, so these are refused before the parser sees them);
- the root is not `<svg>`, or the document styles fills through a `<style>` sheet (class-based
  fills cannot be resolved without a CSS engine);
- a pot shape's fill is a `url(#...)` paint server (gradient/pattern), `currentColor`, a named
  colour, has alpha, or is translucent through `opacity` / `fill-opacity`;
- a pot shape has no explicit fill anywhere up its ancestry (a renderer would paint the default
  black; that is a template defect, not a black paint);
- the pot group embeds a raster `<image>`;
- there is no pot fill at all, or more than one DISTINCT one (ambiguous).

`sniff()` decides whether a downloaded tile is a raster or an SVG from its bytes, never from the URL:
GW's file names lie about case and type (`99189961278_CarmineBlades3.Jpg`).

Stdlib only (xml.etree): the base install imports this module.
"""
from __future__ import annotations

import re
import xml.etree.ElementTree as ET
from dataclasses import dataclass

MAX_BYTES = 64 * 1024
CLIP_IDS: tuple[str, ...] = ("pot", "spray")
SVG_NS = "http://www.w3.org/2000/svg"

_CLIP_URL = re.compile(r"""^url\(\s*['"]?#([^'")\s]+)['"]?\s*\)$""")
_HEX = re.compile(r"^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6})$")
_RGB_FN = re.compile(r"^rgb\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*\)$", re.IGNORECASE)
# Elements that paint with `fill`. A <g> paints nothing itself; <image> is refused separately.
_SHAPES = frozenset(
    {"rect", "path", "circle", "ellipse", "polygon", "polyline", "line", "use", "text", "tspan"}
)
_PROLOG = re.compile(r"^(?:\s+|<\?xml[^>]*\?>|<!--.*?-->|<!doctype\s+svg[^>]*>)*", re.IGNORECASE | re.DOTALL)


@dataclass(frozen=True)
class SvgFill:
    hex: str  # upper-case #RRGGBB
    rgb: tuple[int, int, int]
    clip_id: str  # which clip path carried it ("pot" | "spray")
    shapes: int  # how many painted shapes agreed on it


def sniff(data: bytes) -> str | None:
    """'jpeg' | 'png' | 'webp' | 'gif' | 'svg', or None for anything else (an HTML error page
    served with a 200, an empty body). Decided by content only."""
    if data[:3] == b"\xff\xd8\xff":
        return "jpeg"
    if data[:8] == b"\x89PNG\r\n\x1a\n":
        return "png"
    if data[:4] == b"RIFF" and data[8:12] == b"WEBP":
        return "webp"
    if data[:6] in (b"GIF87a", b"GIF89a"):
        return "gif"
    head = data[:4096]
    if head.startswith(b"\xef\xbb\xbf"):
        head = head[3:]
    text = head.decode("utf-8", errors="ignore")
    rest = text[_PROLOG.match(text).end():]
    return "svg" if rest[:4].lower() == "<svg" else None


def _local(tag: str) -> str:
    return tag.rsplit("}", 1)[-1] if isinstance(tag, str) else ""


def _style(element: ET.Element) -> dict[str, str]:
    declarations: dict[str, str] = {}
    for part in (element.get("style") or "").split(";"):
        name, sep, value = part.partition(":")
        if sep:
            declarations[name.strip().lower()] = value.replace("!important", "").strip()
    return declarations


def _property(element: ET.Element, name: str) -> str | None:
    """A presentation property as the renderer sees it on THIS element: the inline style wins over
    the attribute, and an empty value is no value (it inherits)."""
    value = _style(element).get(name)
    if not value:
        value = (element.get(name) or "").strip()
    return value or None


def _parse_colour(value: str) -> tuple[tuple[int, int, int] | None, str | None]:
    v = value.strip()
    if _HEX.match(v):
        digits = v[1:]
        if len(digits) == 3:
            digits = "".join(c * 2 for c in digits)
        return (int(digits[0:2], 16), int(digits[2:4], 16), int(digits[4:6], 16)), None
    m = _RGB_FN.match(v)
    if m:
        channels = tuple(int(c) for c in m.groups())
        if all(0 <= c <= 255 for c in channels):
            return channels, None  # type: ignore[return-value]
    if v.lower().startswith("url("):
        return None, f"pot fill is a paint server ({v}), not a flat colour"
    return None, f"unsupported pot fill {v!r}"


def _translucent(value: str | None) -> bool:
    if value is None:
        return False
    try:
        number = float(value[:-1]) / 100.0 if value.endswith("%") else float(value)
    except ValueError:
        return True  # unreadable opacity: do not assume it is 1
    return number < 1.0


def svg_fill(
    data: bytes, *, clip_ids: tuple[str, ...] = CLIP_IDS, max_bytes: int = MAX_BYTES
) -> tuple[SvgFill | None, str | None]:
    """Read the single fill painted through the tile's pot/spray clip path.

    Returns (fill, None), or (None, reason) when the document is refused -- see the module
    docstring for every refusal and why."""
    if len(data) > max_bytes:
        return None, f"svg too large ({len(data)} bytes > {max_bytes})"
    body = data[3:] if data.startswith(b"\xef\xbb\xbf") else data
    try:
        text = body.decode("utf-8")
    except UnicodeDecodeError:
        return None, "svg is not UTF-8"
    lowered = text.lower()
    if "<!doctype" in lowered or "<!entity" in lowered:
        return None, "svg declares a DOCTYPE/ENTITY"
    try:
        root = ET.fromstring(body)
    except ET.ParseError as exc:
        return None, f"unparseable svg ({exc})"
    if _local(root.tag) != "svg" or root.tag not in ("svg", f"{{{SVG_NS}}}svg"):
        return None, f"root element is {root.tag!r}, not <svg>"
    for element in root.iter():
        if _local(element.tag) == "style" and "fill" in (element.text or "").lower():
            return None, "svg styles fills through a <style> sheet"

    parents = {child: parent for parent in root.iter() for child in parent}
    wanted = set(clip_ids)

    def clip_of(element: ET.Element) -> str | None:
        value = _property(element, "clip-path")
        if value is None:
            return None
        m = _CLIP_URL.match(value)
        return m.group(1) if m and m.group(1) in wanted else None

    fills: dict[str, list[str]] = {}  # hex -> clip ids it was painted through, one per shape
    seen: set[int] = set()
    for group in root.iter():
        clip = clip_of(group)
        if clip is None:
            continue
        for element in group.iter():
            if id(element) in seen:
                continue  # a clip group nested inside another: count each shape once
            name = _local(element.tag)
            if name == "image":
                return None, "pot group embeds a raster <image>"
            if name not in _SHAPES:
                continue
            seen.add(id(element))
            fill = None
            node: ET.Element | None = element
            while node is not None:
                if _translucent(_property(node, "opacity")) or _translucent(_property(node, "fill-opacity")):
                    return None, "pot fill is translucent (opacity/fill-opacity below 1)"
                if fill is None:
                    fill = _property(node, "fill")
                node = parents.get(node)
            if fill is None:
                return None, "pot shape has no explicit fill (a renderer would paint default black)"
            if fill.lower() == "none":
                continue  # paints nothing
            rgb, reason = _parse_colour(fill)
            if rgb is None:
                return None, reason
            fills.setdefault("#{:02X}{:02X}{:02X}".format(*rgb), []).append(clip)

    if not fills:
        return None, "no pot fill"
    if len(fills) > 1:
        return None, f"ambiguous pot fills: {', '.join(sorted(fills))}"
    (hex_value, clips), = fills.items()
    digits = hex_value[1:]
    rgb = (int(digits[0:2], 16), int(digits[2:4], 16), int(digits[4:6], 16))
    return SvgFill(hex=hex_value, rgb=rgb, clip_id=sorted(set(clips))[0], shapes=len(clips)), None
