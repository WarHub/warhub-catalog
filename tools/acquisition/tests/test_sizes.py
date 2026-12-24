"""The size of a product no source sized: the paint on its barcode, else what the titles agree on."""
from pathlib import Path

import pytest

from warhub_acquisition.categorize.sizes import Size, decide_size, load_paint_sizes, size_from_titles, volume_ml
from warhub_acquisition.yamlio import write_yaml

REPO_ROOT = Path(__file__).resolve().parents[3]


@pytest.mark.parametrize("title, expected", [
    ("White Grey 17ml", 17),
    ("Rust Basecoat 150 ml", 150),
    ("Colour Forge Spray: Matt Black (500ML)", 500),
    ("Fine Gray Gravel 1-3 MM - 100ml", 100),
    ("Quick Gen Medium 60ml, 60 ml", 60),
    ("Compact Paint Rack (Large Pots 30ml-40ml)", None),  # two figures are a range
    ("Gloss Varnish 0ml", None),
    ("Thinner 1.000 ml", None),  # a thousands separator or a decimal: refused, not read as 0
    ("Panzer 1ml1", None),
    ("AMG001 Sturmgeschütz", None),
])
def test_the_millilitres_of_a_title(title: str, expected: int | None) -> None:
    assert volume_ml(title) == expected


@pytest.mark.parametrize("titles, expected", [
    (["Basing Sand – Fine Grit", "Colour Forge Basing Sand – Fine Grit – 400g"], Size(None, 400)),
    (["Quick Cement Extra Thin", "Quick Cement Extra thin - 40ml"], Size(40)),
    # a word that ends in x is not a count
    (["Static Grass – Moss Mix 275ml"], Size(275)),
    (["Decalfix 28ml Bottle"], Size(28)),
    (["Fluorescent Hex 18 ml"], Size(18)),
    # the size of one of several
    (["Set of 16 paints Railway Colors 16 x 18 ml"], Size()),
    (["Signature set by Archiduque - 18 colors - 17ml"], Size()),
    (["Weathering powders mixed pack - 6 x 9ml"], Size()),
    # what fits in it, though only one of the shops says what it is
    (["Modular Organizer 18ml"], Size()),
    (["Wall display for 60 ml", "Wall mount 60 ml"], Size()),
    (["Pipettes 3 ml/0.10 fl oz (8)"], Size()),
])
def test_the_size_the_titles_agree_on(titles: list[str], expected: Size) -> None:
    assert size_from_titles(titles) == (expected, False)


def test_titles_that_disagree_give_no_size() -> None:
    titles = ["AK Flash Spray 200 ml", "Flash Accelerator for CA Glue - 150ml"]
    assert size_from_titles(titles) == (Size(), True)


def test_the_paint_on_the_barcode_outranks_the_titles() -> None:
    paints = {"8435568302143": Size(18), "8429551263023": Size(None, 50)}
    assert decide_size(["8435568302143"], ["White Grey 17ml"], paints) == (Size(18), "paint-archive", False)
    # the maker states a mass, a shop the jar: the paint decides for both fields
    assert decide_size(["8429551263023"], ["Alkaline White - 35ml"], paints) == (Size(None, 50), "paint-archive", False)
    assert decide_size(["0000000000017"], ["White Grey 17ml"], paints) == (Size(17), "title", False)
    assert decide_size([], ["White Grey"], paints) == (Size(), None, False)


def test_the_paint_sizes_are_read_by_every_barcode(tmp_path: Path) -> None:
    write_yaml(tmp_path / "brands" / "x.yaml", {"paints": [
        {"name": "A", "ean": "1", "additionalEans": ["2"], "details": {"volumeMl": 12}},
        {"name": "B", "ean": "3", "details": {"weightG": 23}},
        {"name": "C", "ean": "4", "details": {"set": "Base"}},
        {"name": "D", "details": {"volumeMl": 12}},
    ]})
    assert load_paint_sizes(tmp_path) == {"1": Size(12), "2": Size(12), "3": Size(None, 23)}
    assert load_paint_sizes(tmp_path / "absent") == {}
