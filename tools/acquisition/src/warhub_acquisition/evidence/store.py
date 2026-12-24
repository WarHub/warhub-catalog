"""JSONL evidence store: one observations.jsonl per source, sorted by key, plus optional sidecars."""
import json
from dataclasses import dataclass
from pathlib import Path

from warhub_acquisition.models.observation import Observation
from warhub_acquisition.yamlio import dump_yaml, write_text_atomic

SIDECAR_MODES: tuple[str, ...] = ("union-jsonl", "replace-yaml")

# File names a sidecar may never take: they belong to the store and the cursor.
_RESERVED_SIDECAR_NAMES = frozenset({"observations.jsonl", "cursor.yaml"})


@dataclass
class Sidecar:
    """Evidence a strategy keeps BESIDE `observations.jsonl`, in the same source directory.

    Only `observations.jsonl` is read by `load_all`, so nothing in resolve, categorize or classify
    ever sees a sidecar: it is a channel for facts that must be kept without changing what the
    product catalog is built from (the GW trade register's dated lifecycle rows are the first).

    `mode`:

    - `union-jsonl` -- APPEND-ONLY. Fresh rows are folded into the file already on disk: rows
      sharing `key` (a tuple of field names) are one row, whose scalars keep the value written
      first (a later run only fills a field the row lacked) and whose list fields are unioned and
      sorted. No row is ever removed, so a fact the source stops restating is kept forever. The
      file is sorted by `sort` (field names; a missing field sorts as ""), one JSON object per
      line, keys sorted, null values omitted, LF.
    - `replace-yaml` -- `rows` overwrite the file as a YAML list, in the order given, below
      `header` (comment lines) when one is set.
    """

    rows: list[dict]
    mode: str
    key: tuple[str, ...] = ()
    sort: tuple[str, ...] = ()
    header: str | None = None


def validate_sidecar(name: str, sidecar: Sidecar) -> None:
    """Refuse a sidecar the store cannot write safely -- called before ANY write of the run."""
    if sidecar.mode not in SIDECAR_MODES:
        raise ValueError(f"sidecar {name!r}: unknown mode {sidecar.mode!r} (expected one of {SIDECAR_MODES})")
    if not name or "/" in name or "\\" in name or name.startswith(".") or name in _RESERVED_SIDECAR_NAMES:
        raise ValueError(f"sidecar name {name!r} must be a plain file name other than {sorted(_RESERVED_SIDECAR_NAMES)}")
    suffix = ".jsonl" if sidecar.mode == "union-jsonl" else ".yaml"
    if not name.endswith(suffix):
        raise ValueError(f"sidecar {name!r}: mode {sidecar.mode} writes a {suffix} file")
    if sidecar.mode == "union-jsonl" and not sidecar.key:
        raise ValueError(f"sidecar {name!r}: a union-jsonl sidecar needs a key to fold rows on")


def _sidecar_line(row: dict) -> str:
    return json.dumps(row, sort_keys=True, ensure_ascii=False, separators=(",", ":"))


def _without_nulls(row: dict) -> dict:
    return {key: value for key, value in row.items() if value is not None}


def _fold(existing: dict, fresh: dict) -> dict:
    """One union-jsonl row from two sharing a key: first-written scalars win, lists are unioned."""
    merged = dict(existing)
    for field_name, value in fresh.items():
        if field_name not in merged:
            merged[field_name] = value
        elif isinstance(merged[field_name], list) and isinstance(value, list):
            try:
                merged[field_name] = sorted(set(merged[field_name]) | set(value))
            except TypeError:  # unhashable or unorderable items: keep order, append the unseen
                merged[field_name] = [*merged[field_name], *(v for v in value if v not in merged[field_name])]
    return merged


@dataclass
class PreparedSidecar:
    """A sidecar folded with the file already on disk, ready to write (`EvidenceStore.commit_sidecar`)."""

    path: Path
    text: str | None  # None: leave the file as it is
    counts: dict[str, int]


class EvidenceStore:
    def __init__(self, root: Path) -> None:
        self.root = root
        self._sources: dict[str, dict[str, Observation]] = {}

    def _path(self, source_id: str) -> Path:
        return self.root / source_id / "observations.jsonl"

    def load(self, source_id: str) -> dict[str, Observation]:
        if source_id not in self._sources:
            observations: dict[str, Observation] = {}
            path = self._path(source_id)
            if path.exists():
                for line in path.read_text(encoding="utf-8").splitlines():
                    if line:
                        observation = Observation.model_validate_json(line)
                        observations[observation.key] = observation
            self._sources[source_id] = observations
        return self._sources[source_id]

    def upsert(self, source_id: str, fresh: Observation) -> None:
        observations = self.load(source_id)
        old = observations.get(fresh.key)
        if old is not None:
            fresh = fresh.model_copy(
                update={
                    "firstSeen": min(old.firstSeen, fresh.firstSeen),
                    "lastSeen": max(old.lastSeen, fresh.lastSeen),
                }
            )
        observations[fresh.key] = fresh

    def drop(self, source_id: str, keys: set[str]) -> int:
        """Remove records outright. Returns how many were actually present.

        The ONLY deletion path in this store, and deliberately narrow: it exists for rows that were
        never real products, declared (`SourceDescriptor.excludeKeys`, a storefront's test entries)
        or found on reading the same page again (`StrategyResult.no_product`).
        Everything else that stops being observed decays through `mark_missed`/`missStreak`
        instead, because a product disappearing from a source is evidence about the SOURCE, not
        permission to forget the product ever existed.
        """
        observations = self.load(source_id)
        return sum(1 for key in keys if observations.pop(key, None) is not None)

    def mark_missed(self, source_id: str, seen_keys: set[str]) -> int:
        """Increment missStreak on existing records that a source's whole listing does not carry.

        `seen_keys` is every key in that listing. Only the others are touched; a seen key keeps
        whatever missStreak its fresh observation carried (upsert already resets it to 0). Never
        called for a listing read in part -- absence from one says nothing about a product.
        """
        observations = self.load(source_id)
        missed = 0
        for key in sorted(observations):
            if key not in seen_keys:
                observation = observations[key]
                observations[key] = observation.model_copy(update={"missStreak": observation.missStreak + 1})
                missed += 1
        return missed

    def save(self, source_id: str) -> None:
        observations = self.load(source_id)
        lines = [
            json.dumps(
                observations[key].model_dump(mode="json", exclude_none=True),
                sort_keys=True,
                ensure_ascii=False,
                separators=(",", ":"),
            )
            for key in sorted(observations)
        ]
        write_text_atomic(self._path(source_id), "\n".join(lines) + "\n")

    def prepare_sidecar(self, source_id: str, name: str, sidecar: Sidecar) -> PreparedSidecar:
        """Fold one sidecar with the file already under `<root>/<source_id>/<name>`, writing nothing.

        This is the step that can fail on what is ALREADY on disk -- a union file with a line that
        is not a JSON object (a UTF-8 BOM, a merge-conflict marker) -- so the runner prepares every
        sidecar before it writes anything, and a bad file fails the source with nothing written.

        `union-jsonl` counts `added` (rows new to the file) and `total`; a run with no fresh rows
        leaves an existing file untouched and creates no empty one. `replace-yaml` counts `rows`.
        """
        validate_sidecar(name, sidecar)
        path = self.root / source_id / name
        if sidecar.mode == "replace-yaml":
            text = dump_yaml(sidecar.rows)
            if sidecar.header:
                text = "".join(f"# {line}".rstrip() + "\n" for line in sidecar.header.splitlines()) + text
            return PreparedSidecar(path, text, {"rows": len(sidecar.rows)})

        rows: dict[tuple, dict] = {}
        if path.exists():
            for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), start=1):
                if not line.strip():
                    continue
                try:
                    row = json.loads(line)
                except json.JSONDecodeError as exc:
                    raise ValueError(f"{path}:{number}: not a JSON line ({exc.msg}); fix the file, then re-run") from exc
                if not isinstance(row, dict):
                    raise ValueError(f"{path}:{number}: not a JSON object; fix the file, then re-run")
                key = tuple(row.get(field_name) for field_name in sidecar.key)
                rows[key] = _fold(rows[key], row) if key in rows else row
        if not sidecar.rows:
            return PreparedSidecar(path, None, {"added": 0, "total": len(rows)})
        added = 0
        for fresh in sidecar.rows:
            fresh = _without_nulls(fresh)
            key = tuple(fresh.get(field_name) for field_name in sidecar.key)
            if key in rows:
                rows[key] = _fold(rows[key], fresh)
            else:
                rows[key] = fresh
                added += 1

        def order(row: dict) -> tuple:
            return (
                tuple("" if row.get(field_name) is None else str(row[field_name]) for field_name in sidecar.sort),
                _sidecar_line(row),
            )

        lines = [_sidecar_line(row) for row in sorted(rows.values(), key=order)]
        return PreparedSidecar(path, "\n".join(lines) + "\n", {"added": added, "total": len(rows)})

    def commit_sidecar(self, prepared: PreparedSidecar) -> dict[str, int]:
        """Write a prepared sidecar (atomically); returns its counts for the health line."""
        if prepared.text is not None:
            write_text_atomic(prepared.path, prepared.text)
        return prepared.counts

    def write_sidecar(self, source_id: str, name: str, sidecar: Sidecar) -> dict[str, int]:
        """`prepare_sidecar` then `commit_sidecar`, for one sidecar on its own."""
        return self.commit_sidecar(self.prepare_sidecar(source_id, name, sidecar))

    def load_all(self) -> dict[str, dict[str, Observation]]:
        if self.root.exists():
            for child in sorted(self.root.iterdir()):
                if (child / "observations.jsonl").exists():
                    self.load(child.name)
        return {sid: self._sources[sid] for sid in sorted(self._sources)}
