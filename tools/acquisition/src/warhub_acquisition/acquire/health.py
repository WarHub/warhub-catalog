"""What became of each source the last time it was acquired.

`data/state/source-health.yaml` holds one entry per source: how its latest run ended, when the source
was last read, that run's numbers, and how its recent runs ended. `acquire` replaces the entries of the
sources it ran and leaves the others alone. `data/review/acquisition-health.md` is drawn from that file.
"""
from collections import Counter
from collections.abc import Iterable
from dataclasses import dataclass, field
from datetime import date
from pathlib import Path

from warhub_acquisition.yamlio import read_yaml, write_yaml

OK = "ok"
# The source was not read, for a reason outside this repo that a later run may outlast: its evidence
# and cursor are as they were. None of these fails a run by itself.
RATE_LIMITED = "rate-limited"  # an HTTP 429, or a 403 from the site's edge, after the client's retries
BLOCKED = "blocked"  # an anti-bot challenge page, which no later run gets past
OUT_OF_TIME = "out-of-time"  # the run's --time-limit ended before the source's listing was read
# The source, its descriptor or this code is at fault: the run fails.
CONTRACT_VIOLATION = "contract-violation"
ERROR = "error"

DEGRADED = frozenset({RATE_LIMITED, BLOCKED, OUT_OF_TIME})

# Two weeks of nightly runs.
HISTORY_LENGTH = 14


@dataclass
class SourceOutcome:
    """How one source's run ended."""

    status: str
    detail: str | None = None  # why it was not read
    last_read: str | None = None  # the newest `lastSeen` in its evidence
    observations: int | None = None
    full_sweep: bool | None = None
    marked_missed: int | None = None
    stats: dict[str, float] = field(default_factory=dict)

    def entry(self, run_date: str) -> dict:
        summary = {"date": run_date, "status": self.status}
        entry: dict = {"status": self.status, "lastRun": run_date, "lastRead": self.last_read}
        if self.detail:
            entry["detail"] = self.detail
        if self.observations is not None:
            summary["observations"] = self.observations
            entry |= {"observations": self.observations, "fullSweep": self.full_sweep,
                      "markedMissed": self.marked_missed}
        if self.stats:
            entry["stats"] = {k: self.stats[k] for k in sorted(self.stats)}
        return entry | {"history": [summary]}


def load_health(path: Path) -> dict[str, dict]:
    """`source id -> entry`; empty when no run has written the file yet."""
    return ((read_yaml(path) or {}).get("sources") or {}) if path.exists() else {}


def save_health(path: Path, entries: dict[str, dict]) -> None:
    write_yaml(path, {"schemaVersion": 1, "sources": {sid: entries[sid] for sid in sorted(entries)}})


def _with_history(entry: dict, other: dict | None) -> dict:
    """`entry` with the runs only `other` knows of added to its history; one line per day."""
    days = {run["date"]: run for run in (other or {}).get("history") or []}
    days |= {run["date"]: run for run in entry.get("history") or []}
    history = [days[day] for day in sorted(days, reverse=True)[:HISTORY_LENGTH]]
    last_read = max((e.get("lastRead") for e in (entry, other or {}) if e.get("lastRead")), default=None)
    return entry | {"lastRead": last_read, "history": history}


def record(entries: dict[str, dict], fresh: dict[str, dict]) -> dict[str, dict]:
    """`entries` with this run's in their place."""
    return entries | {sid: _with_history(entry, entries.get(sid)) for sid, entry in fresh.items()}


def merge(base: dict[str, dict], branch: dict[str, dict], groups: Iterable[dict[str, dict]]) -> dict[str, dict]:
    """The entries after a night whose groups each ran some of the sources on a copy of `base`.

    An entry a group changed is that group's own. The others in its copy are `base`'s, and say nothing.
    `branch` is the unmerged pull request's copy: the days only it knows are kept in the history, and
    so is its entry for a source this night did not run.
    """
    merged = dict(base)
    for sid, entry in branch.items():
        known = merged.get(sid)
        newer = known is None or str(entry.get("lastRun")) > str(known.get("lastRun"))
        merged[sid] = _with_history(entry, known) if newer else _with_history(known, entry)
    for group in groups:
        changed = {sid: entry for sid, entry in group.items() if entry != base.get(sid)}
        merged = record(merged, changed)
    return merged


def describe_last_read(last_read: str | None, run_date: str) -> str:
    """`last read 2026-08-25, 119 days ago`, or `never read` for a source with no evidence.

    One unread night means nothing and a hundred of them mean the source has stopped: ret-goblingaming
    was last read on 2026-08-25, and four months later its row still read like a first bad night."""
    if not last_read:
        return "never read"
    days = (date.fromisoformat(run_date) - date.fromisoformat(last_read)).days
    return f"last read {last_read}, {days} day{'' if days == 1 else 's'} ago"


def _recent(entry: dict) -> str:
    counts = Counter(run["status"] for run in entry.get("history") or [])
    return ", ".join(f"{status} {counts[status]}" for status in sorted(counts, key=lambda s: (s != OK, s)))


def build_health_report(entries: dict[str, dict]) -> str:
    """The report, sources that were not read first."""
    unread = {sid: e for sid, e in entries.items() if e["status"] != OK}
    lines = ["## Acquisition health", ""]
    if unread:
        lines += [
            f"{len(unread)} of {len(entries)} sources were not read by their latest run:",
            "",
            "| source | status | run | why | recent runs |",
            "|---|---|---|---|---|",
        ]
        for sid in sorted(unread):
            entry = unread[sid]
            why = f"{entry['detail']}; " if entry.get("detail") else ""
            why += describe_last_read(entry.get("lastRead"), entry["lastRun"])
            why = why.replace("|", "\\|").replace("\n", " ")
            lines.append(f"| {sid} | {entry['status']} | {entry['lastRun']} | {why} | {_recent(entry)} |")
        lines.append("")
    lines += [
        "| source | run | full sweep | observations | marked missed | recent runs | stats |",
        "|---|---|---|---|---|---|---|",
    ]
    for sid in sorted(entries.keys() - unread.keys()):
        entry = entries[sid]
        stats = ", ".join(f"{k}={v}" for k, v in (entry.get("stats") or {}).items())
        cells = [sid, entry["lastRun"], entry.get("fullSweep"), entry.get("observations"),
                 entry.get("markedMissed"), _recent(entry), stats]
        lines.append("| " + " | ".join("" if cell is None else str(cell) for cell in cells) + " |")
    return "\n".join(lines) + "\n"
