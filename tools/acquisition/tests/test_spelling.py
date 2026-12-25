"""resolve/spelling.py: a name its source prints in capitals is written the way other names write its words."""
import pytest

from warhub_acquisition.resolve.spelling import Spelling, closed, in_capitals

EVERYBODY = Spelling(["The Lord of the Rings", "German Set of Dice", "Rat in a Trap"])
GW = Spelling(
    [
        "Kill Team: Corsair Voidscarred",
        "US LCVP Crew",
        "The Army of the Dead",
        "T’au Empire",
        "Marauder Bombers",
        "Marauder BOMBERS",
        "LOTR: Moria",
        "LOTR: Edoras",
        "LOTR: Rohan",
        "BLOOD BOWL TEAM",
        # In capitals for all but the size of the pot, three times over.
        "DUAL EXO SCENERY 60ml",
        "DUAL EXO SCENERY 60ml",
        "DUAL EXO SCENERY 60ml",
    ],
    otherwise=EVERYBODY,
)


@pytest.mark.parametrize(
    "printed, written",
    [
        ("KILL TEAM: CORSAIR VOIDSCARRED", "Kill Team: Corsair Voidscarred"),
        # A small word is small within a phrase and not at its start.
        ("THE DEAD OF THE EMPIRE: THE ARMY", "The Dead of the Empire: The Army"),
        ("T'AU EMPIRE", "T'au Empire"),
        # Unless it is a letter with a word tied to it.
        ("THE EMPIRE'S A-BOMB OF A DICE", "The Empire's A-Bomb of a Dice"),
        # One name shouts it and one does not.
        ("MARAUDER BOMBERS", "Marauder Bombers"),
        # Every name writes it so.
        ("LOTR: ARMY OF THE DEAD", "LOTR: Army of the Dead"),
        # Nobody of this maker writes it, somebody else does.
        ("GERMAN DICE", "German Dice"),
        # Nobody writes it at all: a word, an abbreviation, a number with a letter.
        ("SKRAGROTT WHQ XV88", "Skragrott WHQ XV88"),
        ("EMPIRE (24ML) (HB) (ENG)", "Empire (24ml) (HB) (ENG)"),
        ("SET D'ARM\u00c9E: EMPIRE DE LA RAGE (FRA)", "Set d'Arm\u00e9e: Empire de la Rage (FRA)"),
        ("DUAL SCENERY 60ml", "Dual Scenery 60ml"),
        ("HORUS HERESY (FRANCAIS)", "Horus Heresy (Français)"),
        ("SPINE E OSSA DELLA GUERRA", "Spine E Ossa della Guerra"),
        # Only a part of it is in capitals.
        ("Crunch Times - DICE TRAP!", "Crunch Times - Dice Trap!"),
        # One word in capitals is an abbreviation or an emphasis.
        ("US LCVP Machine Gun Crew", "US LCVP Machine Gun Crew"),
        ("Fantasy Forge PREPAINTED", "Fantasy Forge PREPAINTED"),
        ("LCVP DICE", "LCVP Dice"),
        ("GERMAN 60x35MM DICE", "German 60x35mm Dice"),
        ("L'ÂGE", "L'Âge"),
        ("Corsair Voidscarred", "Corsair Voidscarred"),
    ],
)
def test_capitals_are_undone(printed: str, written: str) -> None:
    assert GW.of(printed) == written


def test_a_name_that_reads_as_a_sentence_has_no_say_in_small_letters() -> None:
    names = ["Uniform Colors", "Infantry in full dress uniform, resting", "Two men in uniform", "Boar-gruntas in SEAC uniform",
             "Boar-gruntas Set", "SEAC Set", "SEAC Dice"]
    assert Spelling(names).of("BRITISH UNIFORM DICE") == "British Uniform Dice"
    assert Spelling(names).of("SEAC BOAR-GRUNTAS") == "SEAC Boar-gruntas"


def test_only_a_name_with_a_word_in_it_is_in_capitals() -> None:
    assert in_capitals("ORKS")
    assert not in_capitals("XV8")
    assert not in_capitals("Orks")


@pytest.mark.parametrize(
    "printed, written",
    [
        ("Kriegsbuch: Skaven (DEU", "Kriegsbuch: Skaven (DEU)"),
        ("Kriegsbuch: Skaven (Deutsch", "Kriegsbuch: Skaven (Deutsch)"),
        ("Cartes Techniques: Aeldari (Français_", "Cartes Techniques: Aeldari (Français)"),
        ("Codex: Space Marines (HB) (Español))", "Codex: Space Marines (HB) (Español)"),
        ("Codex: Space Marines (HB", "Codex: Space Marines (HB)"),
        ("Codex: Space Marines (HB) (ENG)", "Codex: Space Marines (HB) (ENG)"),
        # Cut within the bracket: what it held is not known.
        ("Kriegsbuch: Daughters of Khaine (Deu", "Kriegsbuch: Daughters of Khaine (Deu"),
        ("Tomo de Batalla: Español)", "Tomo de Batalla: Español)"),
    ],
)
def test_a_bracket_the_sheet_cut_off_is_closed(printed: str, written: str) -> None:
    assert closed(printed) == written
