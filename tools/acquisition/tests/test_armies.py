from pathlib import Path

import pytest

from warhub_acquisition.categorize.armies import Armies, load_armies
from warhub_acquisition.models.observation import Observation
from warhub_acquisition.taxonomy import load_labels

LABELS = {
    "space-marines": "Space Marines", "blood-angels": "Blood Angels", "deathwatch": "Deathwatch",
    "ultramarines": "Ultramarines", "armies-of-chaos": "Armies of Chaos", "death-guard": "Death Guard",
    "orks": "Orks", "necrons": "Necrons", "legiones-astartes": "Legiones Astartes", "titan-legions": "Titan Legions",
    "mechanicum": "Mechanicum",
}
DATA = {
    "manufacturer": "maker",
    "tree": {
        "space-marines": ["blood-angels", "deathwatch", "ultramarines"],
        "armies-of-chaos": ["death-guard"],
        "orks": None, "necrons": None, "titan-legions": None, "mechanicum": None,
        "legiones-astartes": ["blood-angels", "death-guard"],
    },
    "sources": {
        "shop": {
            "hint": "hierarchy", "separator": " > ",
            "under": {
                "40K > Space Marines": "space-marines", "40K > Chaos": "armies-of-chaos",
                "40K > Xenos": ["orks", "necrons"], "Heresy > Legions": "legiones-astartes",
                "Heresy > Mechanicum": "mechanicum",
            },
            "as": {"Heresy > Mechanicum > Titans": "titan-legions"},
        },
        "form": {"hint": "category", "separator": " - ", "under": {"SM": "space-marines"}, "as": {"Greenskins": "orks"}},
    },
    "codes": {
        "range": r"^\d{4}(\d{4})\d{3}$", "games": {"01": ["40k"]},
        "armies": {"0101": "space-marines", "0103": "orks", "0109": "deathwatch"},
    },
}


def _row(source: str, **hints: object) -> Observation:
    return Observation(
        key=f"{source}:1", manufacturer="maker", name="x", firstSeen="2026-01-01", lastSeen="2026-01-01",
        extractor="t@1", hints=hints,
    )


def _army(
    *rows: Observation, code: str = "", name: str = "x", games: tuple[str, ...] = ("40k",), stated: str | None = None
) -> str | None:
    return Armies(DATA, LABELS).of(rows, code, name, games, stated)


def _shelves(*shelves: str) -> Observation:
    return _row("shop", hierarchy={"lvl1": sorted({" > ".join(s.split(" > ")[:2]) for s in shelves}), "lvl2": list(shelves)})


def test_one_shelf_is_the_army_and_several_are_what_holds_them_all() -> None:
    assert _army(_shelves("40K > Space Marines > Blood Angels")) == "blood-angels"
    assert _army(_shelves("40K > Space Marines > Blood Angels", "40K > Space Marines > Ultramarines")) == "space-marines"
    assert _army(_shelves("Heresy > Legions > Blood Angels")) == "blood-angels"
    # A shelf for a kind of unit says no more than the part it is in, and nothing beside a real one.
    assert _army(_shelves("40K > Space Marines > Unit Type")) == "space-marines"
    assert _army(_shelves("40K > Space Marines > Unit Type", "40K > Space Marines > Blood Angels")) == "blood-angels"
    assert _army(_shelves("40K > Unit Type > Vehicle")) is None
    # One that is not listed under a group of whole armies says nothing.
    assert _army(_shelves("40K > Xenos > Orks")) == "orks"
    assert _army(_shelves("40K > Xenos > Somebody New")) is None
    # The shelf above is said again by the one below it, wherever that belongs.
    assert _army(_shelves("Heresy > Mechanicum > Titans")) == "titan-legions"


def test_a_product_of_two_armies_has_none() -> None:
    both = _shelves("40K > Xenos > Orks", "40K > Xenos > Necrons")
    assert _army(both) is None
    assert _army(both, _row("form", category="Greenskins")) == "orks"


def test_several_armies_are_a_choice_only_among_themselves() -> None:
    both = _shelves("40K > Space Marines > Blood Angels", "40K > Space Marines > Deathwatch")
    assert _army(both, _row("form", category="SM - Death Watch")) == "deathwatch"
    assert _army(both, _row("form", category="SM - Ultramarines")) == "space-marines"
    assert _army(both, stated="ultramarines") == "space-marines"
    # On the shelf of them all as well, the box is for them all.
    every = _shelves("40K > Space Marines > Space Marines", "40K > Space Marines > Blood Angels", "40K > Space Marines > Deathwatch")
    assert _army(every, _row("form", category="SM - Death Watch")) == "space-marines"


def test_a_later_source_narrows_and_never_moves() -> None:
    marines = _shelves("40K > Space Marines > Unit Type")
    assert _army(marines, _row("form", category="SM - Death Watch")) == "deathwatch"
    assert _army(marines, _row("form", category="Greenskins")) == "space-marines"
    assert _army(marines, code="99120109001") == "deathwatch"
    assert _army(marines, code="99120103001") == "space-marines"
    assert _army(marines, stated="ultramarines") == "ultramarines"
    assert _army(marines, stated="orks") == "space-marines"


def test_a_code_range_counts_for_its_own_games() -> None:
    assert _army(code="99120103001") == "orks"
    assert _army(code="99120103001", games=("blood-bowl",)) is None
    assert _army(code="99120103001", games=()) is None
    assert _army(code="99120199001") is None


def test_the_name_narrows_what_is_known() -> None:
    assert _army(code="60030101001", name="Codex: Blood Angels (Français)") == "blood-angels"
    assert _army(code="60030101001", name="Codex: Orks") == "space-marines"
    assert _army(name="Codex: Orks") is None
    # Two of them are what holds both.
    assert _army(code="60030101001", name="Blood Angels and Ultramarines Transfers") == "space-marines"


def test_an_army_outside_the_tree_stands() -> None:
    assert _army(stated="somebody-else") == "somebody-else"
    # Two places have this one, and without a shelf nothing says which.
    assert _army(stated="blood-angels") == "blood-angels"


def test_a_tree_and_its_shelves_name_only_known_armies() -> None:
    with pytest.raises(ValueError, match="factions.yaml does not have: .'orks'"):
        Armies(DATA, {k: v for k, v in LABELS.items() if k != "orks"})
    with pytest.raises(ValueError, match="its tree does not have: .'elves'"):
        Armies({**DATA, "codes": {**DATA["codes"], "armies": {"0104": "elves"}}}, LABELS)


def test_the_committed_armies() -> None:
    taxonomy = Path(__file__).resolve().parents[3] / "data" / "catalog" / "taxonomy"
    armies = load_armies(taxonomy, load_labels(taxonomy)[1])["games-workshop"]
    rhino = _row("mfr-gw-algolia", hierarchy={"lvl2": [
        f"Warhammer 40,000 > Space Marines > {chapter}" for chapter in ("Space Marines", "Dark Angels", "Raven Guard")]})
    assert armies.of([rhino], "99120101339", "Stormraven Gunship", ["warhammer-40k"], None) == "space-marines"
    assert armies.of([], "60030102033", "Codex: Thousand Sons", ["warhammer-40k"], None) == "thousand-sons"
