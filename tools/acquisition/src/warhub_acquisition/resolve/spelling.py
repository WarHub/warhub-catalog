# tools/acquisition/src/warhub_acquisition/resolve/spelling.py
"""How a name that its source prints in capitals is written.

GW's trade sheets print every name in capitals: `KILL TEAM: CORSAIR VOIDSCARRED`. The words are GW's.
The capitals are the sheet's. GW's own stores and its resellers write the same words the usual way,
so each word is written as most names of that maker's products write it, and where none does, as most
names of all products do. Its form at the start of a phrase and its form within one are counted apart
(`The` and `the`). A name that reads as a sentence (`Union Infantry in sack coats skirmishing`) does not say
how a title writes its small letters. A word nobody writes gets a capital first letter, or stays as it is where it is
short enough to be an abbreviation.

A source says that it prints names like this with `namesInCapitals` in its descriptor. A name in
capitals from any other source is what its maker calls the thing (CMON's `HATE`).
"""
import re
from collections import Counter, defaultdict
from collections.abc import Iterable, Mapping
from itertools import groupby

from warhub_acquisition.models.descriptor import SourceDescriptor
from warhub_acquisition.models.observation import Observation

_WORD = re.compile(r"[^\W_]+(?:['’][^\W_]+)*")
_STARTS_A_PHRASE = re.compile(r"[:(/!?.\"“–—]|- ")
_MEASURE = re.compile(r"((?:\d+x)?\d+)(ML|CM|MM)", re.IGNORECASE)
_ELISION = re.compile(r"(D|L|DELL|ALL|NELL|SULL|QU)(['’])(\w+)")
# The bindings and languages a sheet puts after a title.
_TAGS = frozenset(
    "HB PB SB ENG FRA FRE FR DEU GER ITA IT ESP SPA CHN JPN POL POR RUS CZE CZ HUN ROM LAT DUT SLV ROW ROE JUC".split()
)
# Small words of the other languages GW prints in. The English ones are in everybody's names, but one.
_SMALL = frozenset(
    "de du des la le les et au aux pour sur di da del dei della delle degli dello il lo gli con per "
    "y el los las en para por der die das den dem und von vom zu zum zur im our".split()
)
# Languages, which shops like to print in capitals after a name that is not.
_LANGUAGES = {word.lower(): word for word in ("English", "Deutsch", "Français", "Italiano", "Español")}
_LANGUAGES["francais"] = "Français"
_LAST_BRACKET = re.compile(r"\((\w+?)(?:_|\)+)?$")
# A word of four letters or more that some write in capitals and some do not is an abbreviation from
# this many of the first on, if they are more.
_ABBREVIATION = 3


def _shouted(word: str) -> bool:
    return word == word.upper() and sum(map(str.isalpha, word)) > 3


def in_capitals(name: str) -> bool:
    return name == name.upper() and re.search(r"[^\W\d_]{3}", name) is not None


def closed(name: str) -> str:
    """A name whose last bracket holds a binding or a language, with the bracket closed. Such a sheet cuts long
    names (`THE CODEX (DEU`), and a few hands put something else for the end of it, or a second one."""
    last = _LAST_BRACKET.search(name)
    if not last or name.count("(") == name.count(")") or not (last[1] in _TAGS or last[1].lower() in _LANGUAGES):
        return name
    return name[: last.end(1)] + ")"


def _words(name: str) -> list[tuple[str, str, bool]]:
    """Each word with what stands before it, and whether it is written as one that starts a phrase."""
    words, end = [], 0
    for match in _WORD.finditer(name):
        before = name[end : match.start()]
        # A letter with a word tied to it is no small word: `Snowman's A-Bomb`.
        letter = len(match[0]) == 1 and name[match.end() : match.end() + 1] == "-" and before != "-"
        words.append((before, match[0], not match.start() or letter or _STARTS_A_PHRASE.search(before) is not None))
        end = match.end()
    return [*words, (name[end:], "", False)]


def _loud(words: list[tuple[str, str, bool]]) -> list[bool]:
    """Which words are part of a phrase in capitals, which is a row of them with two of four letters or
    more. `US LCVP Machine Gun Crew` and `Fantasy Forge PREPAINTED` have none."""
    loud: list[bool] = []
    for capital, row in groupby(words, key=lambda word: word[1] == word[1].upper() or _MEASURE.fullmatch(word[1]) is not None):
        row = list(row)
        loud += [capital and sum(_shouted(word) for _, word, _ in row) > 1] * len(row)
    return loud


def _is_title(words: list[tuple[str, str, bool]]) -> bool:
    """Whether two thirds of the words within a phrase have a capital, not counting short ones and the second
    half of a word like `Gore-gruntas`."""
    capital = [word[0].isupper() for before, word, first in words if not first and before != "-" and len(word) > 3]
    return 3 * sum(capital) >= 2 * len(capital)


class Spelling:
    def __init__(self, names: Iterable[str], otherwise: "Spelling | None" = None) -> None:
        self._seen: dict[tuple[str, bool], Counter[str]] = defaultdict(Counter)
        self._otherwise = otherwise
        for name in names:
            words = _words(name)
            if not in_capitals(name):
                title = _is_title(words)
                for (_, word, first), loud in zip(words, _loud(words), strict=True):
                    if not loud and (title or not word[:1].islower()):
                        word = word.replace("’", "'")
                        self._seen[word.lower(), first][word] += 1

    def _usual(self, word: str, first: bool) -> str | None:
        for place in (first, not first):
            seen = self._seen.get((word, place), {})
            quiet = {written: count for written, count in seen.items() if not _shouted(written)}
            loud = max((count for written, count in seen.items() if _shouted(written)), default=0)
            if loud and (not quiet or (loud >= _ABBREVIATION and loud > sum(quiet.values()))):
                return word.upper()
            if quiet:
                # The first of equals by the alphabet, so that a rebuild gives the same name.
                written = min(quiet, key=lambda w: (-quiet[w], w))
                return written[0].upper() + written[1:] if first else written
        return self._otherwise._usual(word, first) if self._otherwise else None

    def _word(self, word: str, first: bool) -> str:
        key = word.lower().replace("’", "'")
        if word in _TAGS:
            return word
        if key in _LANGUAGES:
            return _LANGUAGES[key]
        if measure := _MEASURE.fullmatch(word):
            return measure[1] + measure[2].lower()
        if key in _SMALL:
            return key.capitalize() if first else key
        if usual := self._usual(key, first):
            return usual
        if elision := _ELISION.fullmatch(word):
            article = elision[1].capitalize() if first else elision[1].lower()
            rest = elision[3].lower()
            return article + elision[2] + (self._usual(rest, True) or rest.capitalize())
        return word if len(word) < 4 or any(map(str.isdigit, word)) else key.capitalize()

    def of(self, name: str) -> str:
        """The name with its capitals undone: all of it, or the phrase in capitals of a name that is
        only partly in them (`Crunch Times - RAT ATTACK!`)."""
        words, whole = _words(name), in_capitals(name)
        return "".join(
            before + (self._word(word, first) if word and (whole or loud) else word)
            for (before, word, first), loud in zip(words, _loud(words), strict=True)
        )


def respelled(
    observations: list[Observation],
    evidence: Mapping[str, Mapping[str, Observation]],
    descriptors: Mapping[str, SourceDescriptor],
) -> list[Observation]:
    """The rows of the sources that print names in capitals, with their names written the usual way."""
    capitals = {source_id for source_id, descriptor in descriptors.items() if descriptor.namesInCapitals}
    if not any(row.source_id in capitals for row in observations):
        return observations
    names: dict[str, list[str]] = defaultdict(list)
    for source in evidence.values():
        for row in source.values():
            names[row.manufacturer].append(row.name)
    everybody = Spelling(name for of_maker in names.values() for name in of_maker)
    spellings: dict[str, Spelling] = {}
    rows: list[Observation] = []
    for row in observations:
        if row.source_id in capitals:
            maker = row.manufacturer
            if maker not in spellings:
                spellings[maker] = Spelling(names[maker], otherwise=everybody)
            name = closed(spellings[maker].of(row.name))
            row = row if name == row.name else row.model_copy(update={"name": name})
        rows.append(row)
    return rows
