"""Which army a product is for, from every shelf its maker has it on.

`data/catalog/taxonomy/armies/<manufacturer>.yaml` holds a maker's armies as a tree and says where in
it each of the maker's shelves, trade categories and code ranges belongs. A product on several shelves
gets the narrowest place that holds them all, or the one of them that the trade form or the code names.
A gunship on the shelf of the Space Marines and on those of nine chapters stays with the Space Marines,
though the trade form has one line per box and names one chapter.
"""

import re
from collections.abc import Collection, Iterable, Sequence
from os.path import commonprefix
from pathlib import Path

from pydantic import BaseModel, ConfigDict, Field

from warhub_acquisition.models.observation import Observation
from warhub_acquisition.yamlio import read_yaml

#: From the root of the tree down to the army.
Place = tuple[str, ...]


class Shelves(BaseModel):
    model_config = ConfigDict(extra="forbid")

    hint: str
    separator: str
    under: dict[str, str | list[str]] = {}
    single: dict[str, str] = Field(default={}, alias="as")


class Codes(BaseModel):
    model_config = ConfigDict(extra="forbid")

    range: str
    games: dict[str, list[str]]
    armies: dict[str, str]


def _in(place: Place, part: Place) -> bool:
    return place[: len(part)] == part


def _words(text: str) -> str:
    """Letters and digits alone: `Emperors Children` and `Emperor's Children` are one shelf."""
    return re.sub(r"[^\w]|_", "", text.casefold())


def _strings(value: object) -> Iterable[str]:
    if isinstance(value, dict):
        return [item for items in value.values() for item in items]
    return value if isinstance(value, list) else [value] if isinstance(value, str) else []


class Armies:
    def __init__(self, data: dict, labels: dict[str, str]) -> None:
        self.manufacturer: str = data["manufacturer"]
        self.sources = {name: Shelves.model_validate(rows) for name, rows in data["sources"].items()}
        self.codes = Codes.model_validate(data["codes"])
        self.places: dict[str, list[Place]] = {}
        self._plant(data["tree"], ())
        if unknown := sorted(set(self.places) - set(labels)):
            raise ValueError(f"armies of {self.manufacturer} that factions.yaml does not have: {unknown}")
        named = {slug for rows in self.sources.values() for slug in rows.single.values()}
        named |= {slug for rows in self.sources.values() for part in rows.under.values() for slug in _strings(part)}
        if unknown := sorted((named | set(self.codes.armies.values())) - set(self.places)):
            raise ValueError(f"armies of {self.manufacturer} that its tree does not have: {unknown}")
        self._label = {slug: _words(labels[slug]) for slug in self.places}
        self._in_name = {
            slug: re.compile(rf"\b{re.escape(labels[slug].casefold())}\b") for slug in self.places
        }

    def _plant(self, tree: dict | list | None, above: Place) -> None:
        for slug in tree or []:
            self.places.setdefault(slug, []).append((*above, slug))
            if isinstance(tree, dict):
                self._plant(tree[slug], (*above, slug))

    def _under(self, place: Place) -> Iterable[tuple[str, Place]]:
        return ((slug, p) for slug, found in self.places.items() for p in found if _in(p, place))

    def filed(self, shelf: str, rows: Shelves) -> tuple[Place, bool]:
        """The place of one shelf, and whether that is only the part of the tree the shelf is in."""
        steps = shelf.split(rows.separator)
        for depth in range(len(steps), 0, -1):
            head = rows.separator.join(steps[:depth])
            if head in rows.single:
                return self.places[rows.single[head]][0], False
            if head not in rows.under:
                continue
            part = rows.under[head]
            for word in steps[depth : depth + 1]:
                for root in _strings(part):
                    for slug, place in self._under(self.places[root][0]):
                        if self._label[slug] == _words(word):
                            return place, False
            return ((), True) if isinstance(part, list) else (self.places[part][0], True)
        return (), True

    def _said_by(self, source: str, members: Sequence[Observation]) -> tuple[Place, list[Place] | None]:
        """The narrowest place that holds every shelf and, where the shelves name several armies, those a
        source that says less may choose from."""
        rows = self.sources[source]
        shelves = {
            " ".join(shelf.split())
            for member in members if member.source_id == source
            for shelf in _strings(member.hints.get(rows.hint))
        }
        # `Chaos` is said again by `Chaos > Death Guard`.
        ends = [s for s in shelves if not any(other.startswith(s + rows.separator) for other in shelves)]
        filed = [self.filed(shelf, rows) for shelf in ends]
        armies = {place for place, only_part in filed if place and not only_part}
        parts = {place for place, only_part in filed if place and only_part}
        places = armies | {part for part in parts if not any(_in(army, part) for army in armies)}
        narrowest = sorted(p for p in places if not any(p != other and _in(other, p) for other in places))
        holder = tuple(commonprefix(narrowest))
        if len(narrowest) < 2:
            return holder, None
        return holder, [] if holder in armies else sorted(places)

    def _of_code(self, code: str | None, games: Collection[str]) -> Place:
        found = re.search(self.codes.range, code or "")
        army = self.codes.armies.get(found[1]) if found else None
        if army is None or not set(games) & set(self.codes.games[found[1][:2]]):
            return ()
        return self.places[army][0]

    def of(
        self, members: Sequence[Observation], code: str | None, name: str, games: Collection[str], stated: str | None
    ) -> str | None:
        """`stated` is the army another shop or an earlier step gave the record."""
        army: Place = ()
        choice: list[Place] | None = None
        for place, several in [*(self._said_by(source, members) for source in self.sources),
                               (self._of_code(code, games), None)]:
            if choice is None and _in(place, army):
                army, choice = place, several
            elif any(_in(place, one) for one in choice or ()):
                army, choice = place, [place]
        if choice is None:
            known = self.places.get(stated or "", [])
            if len(known) == 1 and _in(known[0], army):
                army = known[0]
            if not army:
                return stated
        text = name.casefold().replace("’", "'")
        named = [place for slug, place in self._under(army) if place != army and self._in_name[slug].search(text)]
        found = tuple(commonprefix(named)) or army
        return found[-1] if found else None


def load_armies(taxonomy_dir: Path, labels: dict[str, str]) -> dict[str, Armies]:
    found = [Armies(read_yaml(path), labels) for path in sorted((taxonomy_dir / "armies").glob("*.yaml"))]
    return {armies.manufacturer: armies for armies in found}
