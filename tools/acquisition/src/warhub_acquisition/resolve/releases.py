# tools/acquisition/src/warhub_acquisition/resolve/releases.py
"""Which of the maker's codes are releases of one product, read from the maker's own store.

A store that keeps one page id for a product while the product code on it changes has said the two
codes are one product, and that is a stronger statement than any similarity of names. Games
Workshop's is one: its rows are keyed `<page id>-<product code>`, the ledger keeps a row per code,
and a repackaged kit is the same id with a new code behind it. `SourceDescriptor.idOutlivesCode`
declares it.

WHAT THE STORE DOES NOT SAY IS THE ORDER. "The code listed now is the newest" is usually true and
not always: the store relists an older box while it has stock, as it did for 2 of the 89 ids that had
carried more than one code by 2026-12-21. Barcodes are what settles it. A maker takes them from its GS1 block
in turn, so along one product a later release has a higher number (`Manufacturer.barcodesRise`
names the part of the block this holds for). A code without such a barcode is placed by when the
store first listed it, and only where that does not contradict the barcodes around it.
"""
import re
from collections.abc import Iterable, Mapping
from dataclasses import dataclass, field

from warhub_acquisition.models.observation import Observation


@dataclass
class Releases:
    # `{older entity id: the release after it}`
    links: dict[str, str] = field(default_factory=dict)
    # Page ids whose codes could not be put in order.
    unordered: list[dict] = field(default_factory=list)


def _in_order(
    codes: Mapping[str, str], numbers: Mapping[str, int | None]
) -> list[str] | None:
    """`codes` (code -> the day the store first listed it) from the oldest release to the newest,
    or None where the evidence does not say."""
    ordered = sorted((c for c in codes if numbers[c] is not None), key=lambda c: numbers[c])
    for code in sorted((c for c in codes if numbers[c] is None), key=lambda c: (codes[c], c)):
        if any(codes[code] == codes[other] for other in codes if other != code):
            return None
        earlier = [codes[other] < codes[code] for other in ordered]
        position = sum(earlier)
        # Everything the store listed before it must also be everything the barcodes put before it.
        if earlier != [True] * position + [False] * (len(ordered) - position):
            return None
        ordered.insert(position, code)
    return ordered


def _reaches(start: str, target: str, links: Mapping[str, str]) -> bool:
    seen: set[str] = set()
    while start in links and start not in seen:
        seen.add(start)
        start = links[start]
        if start == target:
            return True
    return False


def store_releases(
    observations: Iterable[Observation],
    id_outlives_code: Mapping[str, bool],
    codes: Mapping[str, str | None],
    barcodes: Mapping[tuple[str, str], set[str]],
    barcodes_rise: Mapping[str, str],
    declared: Mapping[str, str],
) -> Releases:
    """Link the codes each page id has carried, oldest to newest.

    `barcodes` is `(manufacturer, code) -> the barcodes asserted for it`. A DECLARED link wins:
    where `matches.yaml` already says what replaced a code, nothing is added for that code, and no
    derived link may close a circle with the declared ones.
    """
    pages: dict[tuple[str, str, str], dict[str, Observation]] = {}
    for observation in observations:
        code = codes.get(observation.key)
        suffix = f"-{observation.sku}"
        if (
            code is None
            or not id_outlives_code.get(observation.source_id)
            or not observation.key.endswith(suffix)
        ):
            continue
        page = observation.key.removesuffix(suffix)
        pages.setdefault((observation.source_id, observation.manufacturer, page), {})[code] = observation

    def number(manufacturer: str, code: str) -> int | None:
        pattern = barcodes_rise.get(manufacturer)
        rising = {
            ean for ean in barcodes.get((manufacturer, code), ()) if pattern and re.match(pattern, ean)
        }
        return int(next(iter(rising))) if len(rising) == 1 else None

    releases = Releases()
    for (_, manufacturer, page), rows in sorted(pages.items()):
        last_seen = max(row.lastSeen for row in rows.values())
        # Codes on sale side by side under one id are variants of a page, not releases.
        if len(rows) < 2 or sum(row.lastSeen == last_seen for row in rows.values()) > 1:
            continue
        ordered = _in_order(
            {code: row.firstSeen for code, row in rows.items()},
            {code: number(manufacturer, code) for code in rows},
        )
        if ordered is None:
            releases.unordered.append(
                {
                    "type": "unordered-releases",
                    "page": page,
                    "codes": sorted(rows),
                    "keys": sorted(row.key for row in rows.values()),
                }
            )
            continue
        for older, newer in zip(ordered, ordered[1:]):
            retired, surviving = f"{manufacturer}/{older}", f"{manufacturer}/{newer}"
            if retired in declared or retired in releases.links:
                continue
            if _reaches(surviving, retired, {**releases.links, **declared}):
                continue
            releases.links[retired] = surviving
    return releases
