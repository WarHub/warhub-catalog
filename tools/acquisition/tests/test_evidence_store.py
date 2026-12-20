import json
from pathlib import Path

import pytest

from warhub_acquisition.evidence.store import EvidenceStore, Sidecar, validate_sidecar
from warhub_acquisition.models.observation import Observation


def obs(**kw: object) -> Observation:
    base: dict[str, object] = {
        "key": "ret-goblin:combat-patrol-necrons",
        "name": "Combat Patrol: Necrons",
        "manufacturer": "games-workshop",
        "firstSeen": "2026-07-12",
        "lastSeen": "2026-07-12",
        "extractor": "test@1",
    }
    base.update(kw)
    return Observation(**base)


def test_source_id_property() -> None:
    assert obs().source_id == "ret-goblin"


def test_save_and_load_round_trip(tmp_path: Path) -> None:
    store = EvidenceStore(tmp_path)
    store.upsert("ret-goblin", obs(ean="5011921194285"))
    store.save("ret-goblin")

    reloaded = EvidenceStore(tmp_path).load("ret-goblin")
    assert reloaded["ret-goblin:combat-patrol-necrons"].ean == "5011921194285"


def test_upsert_merges_seen_dates(tmp_path: Path) -> None:
    store = EvidenceStore(tmp_path)
    store.upsert("ret-goblin", obs(firstSeen="2026-07-01", lastSeen="2026-07-01"))
    store.upsert("ret-goblin", obs(firstSeen="2026-07-12", lastSeen="2026-07-12", ean="5011921194285"))

    merged = store.load("ret-goblin")["ret-goblin:combat-patrol-necrons"]
    assert merged.firstSeen == "2026-07-01"   # never moves forward
    assert merged.lastSeen == "2026-07-12"
    assert merged.ean == "5011921194285"


def test_file_is_sorted_and_stable(tmp_path: Path) -> None:
    store = EvidenceStore(tmp_path)
    store.upsert("ret-goblin", obs(key="ret-goblin:zzz", name="Z"))
    store.upsert("ret-goblin", obs(key="ret-goblin:aaa", name="A"))
    store.save("ret-goblin")

    path = tmp_path / "ret-goblin" / "observations.jsonl"
    text = path.read_text(encoding="utf-8")
    lines = text.strip().split("\n")
    assert '"ret-goblin:aaa"' in lines[0]
    assert text.endswith("\n")

    store2 = EvidenceStore(tmp_path)
    store2.load("ret-goblin")
    store2.save("ret-goblin")
    assert path.read_text(encoding="utf-8") == text  # byte-stable rewrite


def test_load_all(tmp_path: Path) -> None:
    store = EvidenceStore(tmp_path)
    store.upsert("b-src", obs(key="b-src:x"))
    store.upsert("a-src", obs(key="a-src:y"))
    store.save("b-src")
    store.save("a-src")

    all_sources = EvidenceStore(tmp_path).load_all()
    assert list(all_sources) == ["a-src", "b-src"]


# --- sidecars ------------------------------------------------------------------------------------


def register_sidecar(rows: list[dict]) -> Sidecar:
    return Sidecar(rows=rows, mode="union-jsonl", key=("event", "unitCode", "date"), sort=("unitCode", "date", "event"))


def test_a_union_sidecar_folds_rows_on_their_key_and_never_drops_one(tmp_path: Path) -> None:
    store = EvidenceStore(tmp_path)
    first = register_sidecar([
        {"event": "insert", "unitCode": "2", "date": "2026-01-02", "workbook": "a.xlsx", "description": "OLD NAME",
         "notes": ["seen in a"]},
        {"event": "delete", "unitCode": "1", "date": "2026-01-01", "workbook": "a.xlsx"},
    ])
    second = register_sidecar([
        {"event": "insert", "unitCode": "2", "date": "2026-01-02", "workbook": "b.xlsx", "description": "NEW NAME",
         "ssc": "22-03", "notes": ["seen in b"]},
    ])

    assert store.write_sidecar("src", "register.jsonl", first) == {"added": 2, "total": 2}
    assert store.write_sidecar("src", "register.jsonl", second) == {"added": 0, "total": 2}

    rows = [json.loads(line) for line in (tmp_path / "src" / "register.jsonl").read_text(encoding="utf-8").splitlines()]
    assert rows == [
        # not restated by the second run, and kept: the file is append-only
        {"date": "2026-01-01", "event": "delete", "unitCode": "1", "workbook": "a.xlsx"},
        # first-written scalars kept (the first workbook to state the fact), missing field filled, list unioned
        {"date": "2026-01-02", "description": "OLD NAME", "event": "insert", "notes": ["seen in a", "seen in b"],
         "ssc": "22-03", "unitCode": "2", "workbook": "a.xlsx"},
    ]


def test_a_union_sidecar_is_sorted_null_free_and_lf_only(tmp_path: Path) -> None:
    store = EvidenceStore(tmp_path)
    store.write_sidecar("src", "register.jsonl", register_sidecar([
        {"event": "recode", "unitCode": "9", "date": "2026-03-09", "oldUnitCode": "8", "workbook": "a"},
        {"event": "insert", "unitCode": "10", "date": "2026-01-01", "oldUnitCode": None, "workbook": "a"},
    ]))

    raw = (tmp_path / "src" / "register.jsonl").read_bytes()
    assert b"\r\n" not in raw and raw.endswith(b"\n")
    assert raw.decode("utf-8").splitlines() == [
        '{"date":"2026-01-01","event":"insert","unitCode":"10","workbook":"a"}',
        '{"date":"2026-03-09","event":"recode","oldUnitCode":"8","unitCode":"9","workbook":"a"}',
    ]  # sorted as text by `sort`; a null is never written


def test_a_union_sidecar_with_no_rows_creates_no_file_and_keeps_an_existing_one(tmp_path: Path) -> None:
    store = EvidenceStore(tmp_path)
    assert store.write_sidecar("src", "register.jsonl", register_sidecar([])) == {"added": 0, "total": 0}
    assert not (tmp_path / "src" / "register.jsonl").exists()

    store.write_sidecar("src", "register.jsonl", register_sidecar([{"event": "insert", "unitCode": "1", "date": "d"}]))
    before = (tmp_path / "src" / "register.jsonl").read_bytes()
    assert store.write_sidecar("src", "register.jsonl", register_sidecar([])) == {"added": 0, "total": 1}
    assert (tmp_path / "src" / "register.jsonl").read_bytes() == before


@pytest.mark.parametrize(
    "existing,line,message",
    [
        ('\ufeff{"date":"d","event":"insert","unitCode":"1"}\n', 1, "not a JSON line"),  # an editor's BOM
        ('{"date":"d","event":"insert","unitCode":"1"}\n<<<<<<< HEAD\n', 2, "not a JSON line"),
        ('["insert","1"]\n', 1, "not a JSON object"),
    ],
)
def test_a_union_sidecar_line_the_store_cannot_read_is_refused_by_line_and_left_alone(
    tmp_path: Path, existing: str, line: int, message: str
) -> None:
    store = EvidenceStore(tmp_path)
    path = tmp_path / "src" / "register.jsonl"
    path.parent.mkdir()
    path.write_text(existing, encoding="utf-8")

    with pytest.raises(ValueError, match=rf"register\.jsonl:{line}: {message}"):
        store.prepare_sidecar("src", "register.jsonl", register_sidecar([{"event": "insert", "unitCode": "2",
                                                                          "date": "d"}]))
    assert path.read_text(encoding="utf-8") == existing


def test_preparing_a_sidecar_writes_nothing_and_committing_writes_the_fold(tmp_path: Path) -> None:
    store = EvidenceStore(tmp_path)
    prepared = store.prepare_sidecar("src", "register.jsonl", register_sidecar([{"event": "insert", "unitCode": "1",
                                                                                 "date": "d"}]))
    assert not (tmp_path / "src").exists()

    assert store.commit_sidecar(prepared) == {"added": 1, "total": 1}
    assert (tmp_path / "src" / "register.jsonl").read_text(encoding="utf-8") == (
        '{"date":"d","event":"insert","unitCode":"1"}\n')
    assert sorted(p.name for p in (tmp_path / "src").iterdir()) == ["register.jsonl"]  # no temporary left


def test_a_replace_sidecar_overwrites_its_file_below_a_comment_header(tmp_path: Path) -> None:
    store = EvidenceStore(tmp_path)
    sidecar = Sidecar(rows=[{"fileName": "a.xlsx", "status": "parsed", "sheets": {"Paint": "tone-pro"}}],
                      mode="replace-yaml", header="Generated.\nNever hand-edited.")
    store.write_sidecar("src", "inventory.yaml", sidecar)
    store.write_sidecar("src", "inventory.yaml", sidecar)

    assert (tmp_path / "src" / "inventory.yaml").read_text(encoding="utf-8") == (
        "# Generated.\n# Never hand-edited.\n- fileName: a.xlsx\n  status: parsed\n  sheets:\n    Paint: tone-pro\n"
    )


def test_sidecars_are_invisible_to_the_ledger(tmp_path: Path) -> None:
    store = EvidenceStore(tmp_path)
    store.upsert("ret-goblin", obs())
    store.save("ret-goblin")
    store.write_sidecar("ret-goblin", "register.jsonl", register_sidecar([{"event": "insert", "unitCode": "1", "date": "d"}]))

    assert list(EvidenceStore(tmp_path).load_all()["ret-goblin"]) == ["ret-goblin:combat-patrol-necrons"]


@pytest.mark.parametrize(
    "name,sidecar,message",
    [
        ("register.jsonl", Sidecar(rows=[], mode="append"), "unknown mode"),
        ("observations.jsonl", Sidecar(rows=[], mode="union-jsonl", key=("k",)), "plain file name"),
        ("cursor.yaml", Sidecar(rows=[], mode="replace-yaml"), "plain file name"),
        ("../register.jsonl", Sidecar(rows=[], mode="union-jsonl", key=("k",)), "plain file name"),
        ("sub\\register.jsonl", Sidecar(rows=[], mode="union-jsonl", key=("k",)), "plain file name"),
        (".register.jsonl", Sidecar(rows=[], mode="union-jsonl", key=("k",)), "plain file name"),
        ("register.yaml", Sidecar(rows=[], mode="union-jsonl", key=("k",)), "writes a .jsonl file"),
        ("inventory.jsonl", Sidecar(rows=[], mode="replace-yaml"), "writes a .yaml file"),
        ("register.jsonl", Sidecar(rows=[], mode="union-jsonl"), "needs a key"),
    ],
)
def test_a_sidecar_the_store_cannot_write_safely_is_refused(name: str, sidecar: Sidecar, message: str) -> None:
    with pytest.raises(ValueError, match=message):
        validate_sidecar(name, sidecar)
