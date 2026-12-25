"""acquire/extract.py::box_contents: what a boxed set's own page says it holds."""
import pytest

from warhub_acquisition.acquire.extract import box_contents
from warhub_acquisition.models.descriptor import Crossover, SourceDescriptor

# Turbo Dork's listing, 2026-12-23, shortened.
NAMES = """<p>Six dazzling metallics for your first steps into the shimmering world of Turbo Dork paints.</p>
<p>Includes:</p><p>Bullion<br>Cool&nbsp;Ranch<br/>Gordian Knot</p><p>Ready to shine!</p>"""
# Vallejo's, 2026-12-23, shortened.
LINES = """<p>Contents:</p><p>8 x 18 ml/0.6 fl oz Game Color</p><ul><li>72.098  Elven Flesh</li>
<li><b>72.003</b> Pale Flesh</li></ul><p>""" + "A long paragraph that praises the colours. " * 3 + "</p>"


# Kimera's, 2026-12-24, shortened.
AFTER = """<p>Velvet Inks Primaries SET</p><p>Color List</p><h3>🎨 Included Colors:</h3><ul><li>PR170 – Red</li><li>PY151 – Yellow</li></ul>
<br clear="all" />Each bottle contains 15 ml of highly concentrated ink.<p>Ben Komets</p><p>Fabrizio Russo</p>"""

# Andrea's, 2026-12-24, shortened.
CODES = """CONTENTS:<br />\n• WS-36 Ainariël Arrow of Light II (kit).<br />\n• Andrea Colors (XNAC-01, XNAC-03, XNAC-05).<br />
• PE-03 Cyanoacrylate.<br />"""


def source(style: str | None, after: str | None = None, code: str | None = None) -> SourceDescriptor:
    return SourceDescriptor(
        id="mfr-test", kind="manufacturer", strategy="shopify-paints", baseUrl="https://example.test", catalog="paints",
        scope={"contents": style, "contentsAfter": after, "contentsCode": code} if style else {},
        crossoverToProducts=Crossover(category="paint-set", reason="x", anyOf=[
            {"nameMatches": "SET"}, {"nameMatches": "BRUSH", "category": "hobby-auxiliary"}]),
    )


def row(name: str) -> dict:
    return {"name": name, "sku": "T1", "hints": {}}


def test_every_short_line_is_kept_as_printed() -> None:
    assert box_contents(source("lines"), row("Elf SET"), LINES) == {"contentLines": [
        "Contents:", "8 x 18 ml/0.6 fl oz Game Color", "72.098 Elven Flesh", "72.003 Pale Flesh"]}


def test_names_leave_out_what_ends_like_a_sentence_or_a_heading() -> None:
    assert box_contents(source("names"), row("Metallic SET"), NAMES) == {
        "contentNames": ["Bullion", "Cool Ranch", "Gordian Knot"]}


def test_a_list_among_others_is_the_one_after_its_heading() -> None:
    assert box_contents(source("names", "Included Colors:$"), row("Primaries SET"), AFTER) == {
        "contentNames": ["PR170 – Red", "PY151 – Yellow"]}
    assert box_contents(source("names", "COLOR LIST:$"), row("Primaries SET"), AFTER) == {}


def test_a_short_line_that_is_no_item_can_be_named() -> None:
    # Secret Weapon's washes, archived 2021, shortened.
    shop = source("names")
    shop.scope["contentsNot"] = "^made in the USA$"
    text = "Parchment<br />Stone<br />Made in the USA<br />\"Our washes are non toxic.\""
    assert box_contents(shop, row("Wash SET"), text) == {"contentNames": ["Parchment", "Stone"]}


@pytest.mark.parametrize("code", [r"XNAC-\d\d", r"(XNAC-\d\d)[,)]"])
def test_codes_are_found_inside_a_sentence(code: str) -> None:
    assert box_contents(source("codes", code=code), row("Fantasy SET"), CODES) == {
        "contentCodes": ["XNAC-01", "XNAC-03", "XNAC-05"]}
    assert box_contents(source("codes", code=code), row("Fantasy SET"), "Six bottles, XNAC-01 among them.") == {}


@pytest.mark.parametrize("style, name, text", [
    (None, "Elf SET", LINES),  # the source does not ask for it
    ("lines", "Elven Flesh", LINES),  # a single paint
    ("lines", "BRUSH kit", LINES),  # crosses over, but not as a box of paints
    ("lines", "Elf SET", None),
    ("names", "Elf SET", "<p>Bullion</p>"),  # one line is not a list
])
def test_anything_else_says_nothing(style: str | None, name: str, text: str | None) -> None:
    assert box_contents(source(style), row(name), text) == {}
