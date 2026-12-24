"""What a box holds, read out of its source's own words: the items, with whatever of code, name and
count each line gives (models/catalog.py::ContentItem). Matching an item to a paint is
scripts/gen_set_contents.py's work.

THREE SOURCES OF WORDS, and one function for each:

- `contents_from_description`: a source whose `description` hint is kept whole. AK Interactive, whose
  pages list a set's paints as bullets with codes, and the AK boxes Warlord resells.
- `contents_from_lines`: the `contentLines` hint, the short lines of a set's own page (extract.py). Kept
  instead of the description where the rest of it is advertising.
- `contents_from_case_sku`: a case pack of one colour, whose code says what it holds.

HERE, and not in the strategy that read the page: a better rule then costs a `warhub-data resolve`
instead of reading the shop again. And not in gen_set_contents.py: the items are on the product record,
so tests/test_set_contents.py can hold the relation against something it did not write itself.

THE AK PATTERN IS AK'S ALONE, because descriptions are kept for every source and only AK's list paints.
A looser one reads `AK-47` off two of Mantic's Walking Dead equipment cards; this one asks for three
digits and allows no separator.
"""
from __future__ import annotations

import html as html_lib
import re

# A code the SOURCE PROSE prints. Anchored to a list item, never free-floating, because AK's own
# copy cross-references retired and companion codes in flowing sentences (live 2026-08-07,
# AK11621: "...in miniature (previously AK3010)") and a whole-text sweep would enrol them as
# members. On committed data the anchor costs nothing -- it captures every token a free-floating
# `\bAK\d{3,5}\b` finds -- so it is pure future-proofing bought at zero present price.
#
# SIX DIGITS ARE ALLOWED THOUGH NO PAINT HAS THAT MANY, which looks wrong and is deliberate. Live
# 2026-08-07, AK11781 lists "- AK111424 - Grey Green": a typo for AK11424, on a properly formed
# bullet. Under `AK\d{3,5}` that line matches nothing and vanishes with no trace anywhere. Under
# `AK\d{3,6}` it becomes a ref that gen_set_contents.py refuses BY NAME, which is what this whole
# relation is for. Widening the ceiling changes exactly one token.
_REF = r"AK\d{3,6}"

# THERE IS DELIBERATELY NO "Contains:" ANCHOR, and that is a reversal worth recording because it
# is the obvious design and it is wrong. Anchoring the scan to a contents header would read well on
# committed sets that use a clean standalone "Contains:" line -- but a header anchor can only earn
# anything by SKIPPING member-shaped lines that precede it, and the only lines it ever skipped were
# real members. AK8253 prints a late "INCLUDES:" sub-header (for the acetate sheet and paper
# posters) BELOW its paints, and a first-header rule silently dropped all of that set's refs.
# Removing the anchor changes exactly one set, and changes it from no members to all of them.
#
# What actually keeps prose out of the membership is the BULLET requirement in _MEMBER, not a
# header: live-verified 2026-08-07, AK11621's copy says "...in miniature (previously AK3010)"
# mid-sentence, and that is excluded because it is not on a list item, with or without an anchor.

# STOP HERE, and this is the correction that matters most in this file. AK enumerates NOT-INCLUDED
# items in exactly the same bulleted, code-bearing shape as real contents. A few sets carry such a
# marker and EVERY member-shaped line after it is a not-included item: AK11701 "*These acrylic
# effects are not included:" and AK8252/8253/8254/8255 "OPTIONAL MATERIALS (not included)". A rule
# that simply harvested every list item in the block would publish those lines as members of the
# box, which is a fabricated claim -- strictly worse than the missing member it is trying to avoid,
# because a refusal is visible and a false membership is not.
_EXCLUDED = re.compile(r"not\s+included|no\s+incluid|optional\s+material", re.I)

# SEPARATOR IS NOT ALWAYS A SPACE, and requiring one silently lost a whole set. The first draft
# was `({_REF})\s+`, which rejects every bullet AK writes with a comma -- measured 2026-08-07,
# ak-interactive/AK11774 "WWII JAPANESE ARMY AFV COLORS" prints `<li>AK11435, IJA KHAKI (Field
# Drab)</li>` for its members. All codes resolve to exactly one archive paint, but the set fell
# below the two-distinct-codes floor, `contents_from_description` returned None, and the refs
# appeared in NEITHER `members` NOR `unresolved` -- the exact vanishing the relation's own
# invariant forbids, and invisible because the set simply was not in the file.
#
# A punctuation separator OR whitespace, never neither: `AK11435IJA` must not split into a code
# and a name, so the alternation requires at least one of the two.
#
# QUANTITY PREFIX. AK writes `- 2x AK17080 - MEDIUM FOR QUICK GEN PAINTS (18ml)`. The anchored
# rule rejected that line outright, so it vanished rather than landing without its count -- and
# `counts.quantified: 0` is documented as "the source did not say", which would have been false
# the moment a PAINT bullet carried one.
_MEMBER = re.compile(
    rf"^[-*•]\s*(?:(\d+)\s*[xX×]\s*)?({_REF})(?:\s*[,;:\-–—]\s*|\s+)(\S.*)$"
)

_TAG = re.compile(r"<[^>]+>")
_LIST_ITEM_OPEN = re.compile(r"<li\b[^>]*>", re.I)
_LINE_BREAK = re.compile(r"</(?:li|p|ul|ol|div|h[1-6])\s*>|<br\s*/?>", re.I)
# The accordion AK wraps every description in. See _first_language_block.
_LANGUAGE_BLOCK = re.compile(r"<span[^>]*class=\"[^\"]*collapseomatic", re.I)


def _first_language_block(description: str) -> str:
    """The first of the source's language blocks, or the whole text when there is only one.

    THE SINGLE MOST LOAD-BEARING BOUND HERE. Live-verified 2026-08-07 on AK's `paints-acrylics`
    rows: `short_description` is a collapseomatic accordion carrying the FULL ENGLISH BLOCK AND THE
    FULL SPANISH BLOCK in one field, each with its own `<ul>` of the SAME codes under its own
    header ("Contains:" / "Contiene:"). Boxed-set rows carry both markers and English is first --
    which is also what the descriptor asks for (`scope.extraParams.lang: en`). Without this cut
    every AK set would report its members exactly twice, and gen_set_contents.py's within-set
    repeat rule would then refuse half of them.

    Cut on the SECOND accordion span rather than on `id="esplang"`: the position is what we know
    (English first, because we asked for English), and a language-specific id would silently take
    the whole thing the day AK adds a third language or renames the container.
    """
    blocks = list(_LANGUAGE_BLOCK.finditer(description))
    return description[: blocks[1].start()] if len(blocks) > 1 else description


def _to_lines(description: str) -> list[str]:
    """Flatten a description to plain text lines, whether it arrived as markdown or as HTML.

    MECHANICAL, NOT INTERPRETIVE -- it renames `<li>` to `- ` and drops tags, which is the same
    thing a browser does to lay the prose out. It is here rather than in the strategy so the
    stored evidence stays byte-verbatim: AK's Store API answers `short_description` as raw HTML
    (live-verified 2026-08-07) while `legacy-catalog`'s frozen import holds the markdown a human
    curated, and both must reach one rule.
    """
    text = _LIST_ITEM_OPEN.sub("\n- ", description)
    text = _LINE_BREAK.sub("\n", text)
    return [html_lib.unescape(_TAG.sub("", line)).strip() for line in text.split("\n")]


def enumerated_members(description: str | None) -> list[tuple[str, str, int | None]]:
    """`(code, stated name, quantity or None)` per enumerated line, SOURCE ORDER, duplicates KEPT.

    Every member-shaped line in the first language block, up to the first not-included marker. NOT
    a single contiguous run: some AK sets split their contents over several lists under sub-headings
    ("3Gen Acrylics:", "Enamel Effects:", "Brushes:"), and a run-based rule would truncate
    AK11757 and AK11763 early. Interleaved prose is skipped rather than treated as a terminator,
    which also means one malformed bullet no longer silently ends the list -- measured,
    AK11781's "AK111424" typo did exactly that.

    DUPLICATES ARE KEPT rather than collapsed, and that is the point of capturing the stated name
    even though nothing joins on it. warlord-games/AK17522 lists AK17068 twice -- as "OLD GOLD"
    (which the archive confirms) and as "COLD STEEL" (which the archive holds at AK17070). A
    de-duplicating rule silently drops Cold Steel with no trace anywhere in the relation; keeping
    the repeat lets gen_set_contents.py refuse it by name, which is the whole reason that file
    exists.
    """
    lines = _to_lines(_first_language_block(description or ""))
    end = next((i for i, line in enumerate(lines) if _EXCLUDED.search(line)), len(lines))
    return [
        (match.group(2), match.group(3).strip(), int(match.group(1)) if match.group(1) else None)
        for match in (_MEMBER.match(line) for line in lines[:end])
        if match
    ]


def _item(code: str | None = None, name: str | None = None, quantity: int | None = None) -> dict:
    stated = {"code": code, "name": name, "quantity": quantity}
    return {key: value for key, value in stated.items() if value is not None}


def contents_from_description(description: str | None) -> list[dict] | None:
    """The items a description enumerates, or None when it enumerates no box.

    AT LEAST TWO DIFFERENT CODES. One code on a bullet is a cross-reference ("pairs well with..."), and
    calling it a box would publish a one-item set for every page that mentions a companion pot.
    """
    members = enumerated_members(description)
    if len({code for code, _name, _quantity in members}) < 2:
        return None
    return [_item(*member) for member in members]


# One item of a shop's own list, in the shapes the shops print:
#   "1x Forest Green", "1 x Fluor Lime"                 Green Stuff World
#   "1x BURNING GOLD 1606", "3221 Phanton Violet", "1885-Deck Grey", "4132 - Extra Opaque - NIGHTMARE PURPLE"
#   "1x ref. 1761 Pigments 30ml - DARK RED OXIDE 30ml"
#   "72.098 Elven Flesh"                                Vallejo
#   "MMP-009 Olivgrun RAL 6003"                         Mission Models; the last number is the standard's
_COUNT = re.compile(r"^(\d{1,2})\s?[xX×]\s*(?=\D|\d{3}|\d[A-Za-z])")
_CODE_FIRST = re.compile(r"^(?:ref\.?\s*)?(\d{2}\.\d{3,4}|\d{3,5}|[A-Z]{3}-\d{3})(?![\d.])\s*[-–—:]?\s*(?=\D)", re.I)
_CODE_LAST = re.compile(r"\s(\d{2}\.\d{3,4}|\d{3,5})$")
_SIZE = re.compile(r"\s*\b\d+(?:[.,]\d+)?\s?(?:ml|g)\b\.?", re.I)
# "Contains 6x 17ml.", "8 x 18 ml/0.6 fl oz Game Color", "Content: 8 bottles of 17 ml each": how many of
# what size, which is a statement about the whole box. "Ref. 26.235" under a warning is no item either.
_BOX_SIZE = re.compile(r"\d\s?[xX×]\s?\d+\s?ml|^(?:contents?|contains?)\b|^ref\.?\s*[\d.]+$", re.I)


def _listed_item(line: str) -> dict | None:
    """The item a line lists, or None for a line that lists none: it gives neither a count nor a code."""
    line = line.lstrip("-*• ").strip()
    if _BOX_SIZE.search(line):
        return None
    quantity = code = None
    if count := _COUNT.match(line):
        quantity, line = int(count.group(1)), line[count.end():]
    if first := _CODE_FIRST.match(line):
        code, line = first.group(1), line[first.end():]
    name = _SIZE.sub("", line).strip(" -–—.*")
    if code is None and (last := _CODE_LAST.search(name)):
        code, name = last.group(1), name[: last.start()].strip(" -–—.*")
    return _item(code, name or None, quantity) if (quantity or code) and name else None


def contents_from_lines(lines: list[str] | None) -> list[dict] | None:
    """The items the short lines of a set's page list, or None when they list no box.

    A line counts as an item when it gives a count or a code, and where none does, when a dash starts it
    ("- Clear Snot Effect"). At least two of them, for the reason `contents_from_description` gives.
    """
    items = [item for line in lines or [] if (item := _listed_item(line))]
    items = items or [_item(name=line[2:].strip()) for line in lines or [] if line.startswith("- ")]
    return items if len(items) >= 2 else None


# What Kimera prints around a name: the pigments before it ("PBR25, PBK7 \u2013 Smoke") or its price
# group and the pigment after it ("Dark Ochre \u2013 Series 3 (PBR 48)").
_PIGMENTS = re.compile(r"^P[A-Z]+\d+(?:[:.]\d)?(?:, P[A-Z]+\d+(?:[:.]\d)?)* \u2013 | \u2013 Series \d\b.*$")


def contents_from_names(names: list[str] | None) -> list[dict] | None:
    """A list that is names and nothing else (the `contentNames` hint)."""
    items = [_item(name=_PIGMENTS.sub("", name)) for name in names or []]
    return items if len(items) >= 2 else None


# A CASE PACK states its contents in its OWN SKU, and only Steamforged's P3 does it this way in
# this corpus: the single is `SFP3-N143-S` and the case of six is the same code without the `-S`,
# with `(Pack of 6)` appended to the title. Measured over the committed mfr-warmachine evidence
# (2026-08-13): 222 P3 rows = 110 singles, 110 `(Pack of 6)` cases whose sku is exactly a single's
# minus the suffix, and 2 rows for one starter set.
#
# NARROW ON PURPOSE, exactly like the AK ref pattern above. It requires the suffixed sibling to be
# an SFP3 code AND the title to state the pack size, so a bare sku coincidence in another brand
# cannot enrol anything: nothing else in the corpus pairs `X` with `X-S` under a "(Pack of N)"
# title, and a rule keyed only on the suffix would.
#
# WHAT THIS DOES NOT CLAIM. It says the case holds that one colour, which is what the code states; how
# many stays where the store put it, in the name.
_CASE_PACK_TITLE = re.compile(r"\(pack of \d+\)\s*$", re.IGNORECASE)
_CASE_PACK_SKU = re.compile(r"^SFP3-N\d{3}$")


def contents_from_case_sku(sku: str | None, name: str | None) -> list[dict] | None:
    """The one colour in the case pack `SFP3-N143`, titled `... (Pack of 6)`: `SFP3-N143-S`. Else None."""
    if not sku or not name:
        return None
    if not _CASE_PACK_SKU.fullmatch(sku.strip()) or not _CASE_PACK_TITLE.search(name):
        return None
    return [_item(code=f"{sku.strip()}-S")]
