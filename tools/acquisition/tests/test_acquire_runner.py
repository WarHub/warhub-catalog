"""run_source: contract enforcement gates evidence writes; missStreak sweep semantics."""
from pathlib import Path

import httpx
import pytest

from warhub_acquisition.acquire.cursor import CursorStore
from warhub_acquisition.acquire.runner import (
    STRATEGIES,
    AcquireContext,
    SourceContractError,
    SourceHealth,
    StrategyResult,
    load_mappings,
    run_source,
)
from warhub_acquisition.evidence.store import EvidenceStore, Sidecar
from warhub_acquisition.models.descriptor import Contract, SourceDescriptor
from warhub_acquisition.models.observation import Observation
from warhub_acquisition.resolve.resolver import DataPaths
from warhub_acquisition.taxonomy import Taxonomy
from warhub_acquisition.yamlio import write_yaml


def obs(key: str, **kw: object) -> Observation:
    base: dict[str, object] = {
        "key": key,
        "name": f"Product {key}",
        "firstSeen": "2000-01-01",
        "lastSeen": "2000-01-01",
        "extractor": "toy@1",
    }
    base.update(kw)
    return Observation(**base)


def descriptor(source_id: str = "toy-src", **contract_kw: object) -> SourceDescriptor:
    contract = Contract(**contract_kw) if contract_kw else None
    return SourceDescriptor(id=source_id, kind="manufacturer", strategy=source_id, contract=contract)


def context(tmp_path: Path, budget: int | None = None) -> AcquireContext:
    return AcquireContext(taxonomy=Taxonomy({}), mappings={}, run_date="2026-07-13", budget=budget)


def register(name: str, result: StrategyResult, monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setitem(STRATEGIES, name, lambda desc, client, cursor, ctx: result)


def test_contract_min_count_violation_raises_and_writes_nothing(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    result = StrategyResult(
        observations=[obs("toy-src:a"), obs("toy-src:b")],
        full_sweep=True,
        stats={"fetched": 2},
        cursor={},
    )
    register("toy-src", result, monkeypatch)
    desc = descriptor(minCount=100)
    paths = DataPaths(tmp_path)

    with pytest.raises(SourceContractError) as excinfo:
        run_source(desc, paths, context(tmp_path))

    assert excinfo.value.details["type"] == "min-count"
    assert excinfo.value.details["expected"] == 100
    assert excinfo.value.details["actual"] == 2
    assert not (paths.evidence_products / "toy-src" / "observations.jsonl").exists()
    assert not (paths.evidence_products / "toy-src" / "cursor.yaml").exists()


def test_unconditional_min_count_applies_on_budgeted_partial_run(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    """minCount must be checked on EVERY run, not only full-sweep ones: a store past Shopify's
    25k-product cap never has a full sweep, and a partial enumeration collapse (e.g. the bulk listing
    itself shrinking) would be silent there."""
    result = StrategyResult(
        observations=[obs("toy-src:a")],
        full_sweep=False,
        stats={"fetched": 1},
        cursor={"pending": ["b", "c"]},
    )
    register("toy-src", result, monkeypatch)
    desc = descriptor(minCount=10)
    paths = DataPaths(tmp_path)

    with pytest.raises(SourceContractError) as excinfo:
        run_source(desc, paths, context(tmp_path, budget=1))

    assert excinfo.value.details["type"] == "min-count"
    assert excinfo.value.details["expected"] == 10
    assert excinfo.value.details["actual"] == 1
    assert not (paths.evidence_products / "toy-src" / "observations.jsonl").exists()
    assert not (paths.evidence_products / "toy-src" / "cursor.yaml").exists()


def test_unconditional_min_count_zero_is_a_noop_on_partial_run(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    """A minCount of 0 (sitemap_sd.py's descriptors, by design: partial-by-design coverage) must
    stay a no-op on a budgeted/partial run -- this is the sitemap-source escape hatch the
    unconditional minCount check relies on."""
    result = StrategyResult(
        observations=[],
        full_sweep=False,
        stats={"fetched": 0},
        cursor={"fetched": {}},
    )
    register("toy-src", result, monkeypatch)
    desc = descriptor(minCount=0)
    paths = DataPaths(tmp_path)

    health = run_source(desc, paths, context(tmp_path, budget=1))

    assert health.contract_ok is True
    assert health.observation_count == 0


def test_healthy_full_sweep_writes_evidence_and_updates_miss_streaks(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    paths = DataPaths(tmp_path)
    store = EvidenceStore(paths.evidence_products)
    store.upsert("toy-src", obs("toy-src:seen", missStreak=3, firstSeen="1999-01-01", lastSeen="1999-01-01"))
    store.upsert("toy-src", obs("toy-src:unseen", missStreak=1, firstSeen="1999-01-01", lastSeen="1999-01-01"))
    store.save("toy-src")

    result = StrategyResult(
        observations=[obs("toy-src:seen", ean="123"), obs("toy-src:new")],
        full_sweep=True,
        stats={"fetched": 2, "skipped_unknown_vendor": 0},
        cursor={"page": 3},
    )
    register("toy-src", result, monkeypatch)
    desc = descriptor(minCount=1)

    health = run_source(desc, paths, context(tmp_path))

    assert isinstance(health, SourceHealth)
    assert health.source_id == "toy-src"
    assert health.full_sweep is True
    assert health.contract_ok is True
    assert health.observation_count == 2
    assert health.stats == {"fetched": 2, "skipped_unknown_vendor": 0}
    assert health.marked_missed == 1  # only toy-src:unseen was not observed this sweep

    reloaded = EvidenceStore(paths.evidence_products).load("toy-src")
    assert reloaded["toy-src:seen"].missStreak == 0
    assert reloaded["toy-src:seen"].ean == "123"
    assert reloaded["toy-src:seen"].firstSeen == "1999-01-01"  # older firstSeen preserved
    assert reloaded["toy-src:seen"].lastSeen == "2026-07-13"
    assert reloaded["toy-src:unseen"].missStreak == 2  # incremented: not observed this sweep
    assert reloaded["toy-src:new"].missStreak == 0
    assert reloaded["toy-src:new"].firstSeen == "2026-07-13"

    cursor = CursorStore(paths.evidence_products).load("toy-src")
    assert cursor["page"] == 3
    assert cursor["last_good_count"] == 2
    assert cursor["last_run_date"] == "2026-07-13"


def test_a_product_the_listing_carries_is_not_missed_though_the_run_observes_nothing_of_it(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    paths = DataPaths(tmp_path)
    store = EvidenceStore(paths.evidence_products)
    store.upsert("toy-src", obs("toy-src:skipped"))
    store.upsert("toy-src", obs("toy-src:dropped"))
    store.save("toy-src")
    result = StrategyResult(
        observations=[obs("toy-src:a")], full_sweep=True, stats={}, cursor={},
        listed=frozenset({"toy-src:a", "toy-src:skipped"}),
    )
    register("toy-src", result, monkeypatch)

    assert run_source(descriptor(minCount=1), paths, context(tmp_path)).marked_missed == 1
    streaks = {key: row.missStreak for key, row in EvidenceStore(paths.evidence_products).load("toy-src").items()}
    assert streaks == {"toy-src:a": 0, "toy-src:skipped": 0, "toy-src:dropped": 1}


def test_budgeted_partial_run_never_increments_miss_streak(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    paths = DataPaths(tmp_path)
    store = EvidenceStore(paths.evidence_products)
    store.upsert("toy-src", obs("toy-src:unseen", missStreak=0, firstSeen="1999-01-01", lastSeen="1999-01-01"))
    store.save("toy-src")
    CursorStore(paths.evidence_products).save("toy-src", {"last_good_count": 999, "last_run_date": "2020-01-01"})

    result = StrategyResult(
        observations=[obs("toy-src:new")],
        full_sweep=False,
        stats={"fetched": 1},
        cursor={"pending": ["x"]},
    )
    register("toy-src", result, monkeypatch)
    # minCount=0: this test is about mark_missed/missStreak gating on full_sweep, not minCount
    # (which is now checked unconditionally, final fix wave item 3 -- see the dedicated
    # test_unconditional_min_count_* tests below for that behavior).
    desc = descriptor(minCount=0)

    health = run_source(desc, paths, context(tmp_path, budget=1))

    assert health.full_sweep is False
    assert health.marked_missed == 0  # mark_missed is never invoked on a partial run
    reloaded = EvidenceStore(paths.evidence_products).load("toy-src")
    assert reloaded["toy-src:unseen"].missStreak == 0  # untouched by a partial sweep

    cursor = CursorStore(paths.evidence_products).load("toy-src")
    assert cursor["pending"] == ["x"]
    assert cursor["last_good_count"] == 999  # preserved -- not a full-sweep baseline
    assert cursor["last_run_date"] == "2026-07-13"


def test_drop_exceeding_max_drop_pct_on_full_sweep_raises_and_writes_nothing(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    paths = DataPaths(tmp_path)
    store = EvidenceStore(paths.evidence_products)
    store.upsert("toy-src", obs("toy-src:existing"))
    store.save("toy-src")
    before = (paths.evidence_products / "toy-src" / "observations.jsonl").read_bytes()
    CursorStore(paths.evidence_products).save("toy-src", {"last_good_count": 100, "last_run_date": "2020-01-01"})

    result = StrategyResult(
        observations=[obs(f"toy-src:{i}") for i in range(40)],  # 60% drop vs last_good_count=100
        full_sweep=True,
        stats={"fetched": 40},
        cursor={},
    )
    register("toy-src", result, monkeypatch)
    desc = descriptor(minCount=0, maxDropPct=50.0)

    with pytest.raises(SourceContractError) as excinfo:
        run_source(desc, paths, context(tmp_path))

    assert excinfo.value.details["type"] == "drop"
    assert excinfo.value.details["last_good_count"] == 100
    assert excinfo.value.details["actual"] == 40

    assert (paths.evidence_products / "toy-src" / "observations.jsonl").read_bytes() == before
    cursor = CursorStore(paths.evidence_products).load("toy-src")
    assert cursor["last_good_count"] == 100  # untouched


def test_required_field_rate_violation_applies_regardless_of_full_sweep(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    paths = DataPaths(tmp_path)
    result = StrategyResult(
        observations=[obs("toy-src:a", ean="123"), obs("toy-src:b"), obs("toy-src:c")],
        full_sweep=False,
        stats={"fetched": 3},
        cursor={},
    )
    register("toy-src", result, monkeypatch)
    desc = descriptor(requiredFieldRates={"ean": 0.5})  # only 1/3 have ean

    with pytest.raises(SourceContractError) as excinfo:
        run_source(desc, paths, context(tmp_path))

    assert excinfo.value.details["type"] == "field-fill-rate"
    assert excinfo.value.details["field"] == "ean"
    assert not (paths.evidence_products / "toy-src" / "observations.jsonl").exists()


def test_field_rate_is_measured_over_observed_records_not_derived_ones(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    """A retired code minted from its successor's row may have no barcode; that is not drift."""
    paths = DataPaths(tmp_path)
    derived = obs("toy-src:old", hints={"lineageDerived": True}, archived=True)
    result = StrategyResult(
        observations=[obs("toy-src:a", ean="123"), derived], full_sweep=True, stats={"fetched": 2}, cursor={}
    )
    register("toy-src", result, monkeypatch)

    health = run_source(descriptor(requiredFieldRates={"ean": 1.0}), paths, context(tmp_path))

    assert health.observation_count == 2
    assert (paths.evidence_products / "toy-src" / "observations.jsonl").exists()


def test_derived_records_do_not_hide_an_observed_record_missing_the_field(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    paths = DataPaths(tmp_path)
    derived = [obs(f"toy-src:old{i}", ean="456", hints={"lineageDerived": True}, archived=True) for i in range(9)]
    result = StrategyResult(
        observations=[obs("toy-src:a", ean="123"), obs("toy-src:b"), *derived],
        full_sweep=True,
        stats={"fetched": 11},
        cursor={},
    )
    register("toy-src", result, monkeypatch)

    with pytest.raises(SourceContractError) as excinfo:
        run_source(descriptor(requiredFieldRates={"ean": 0.9}), paths, context(tmp_path))

    assert excinfo.value.details["rate"] == 0.5


def test_empty_fetched_set_skips_field_rate_check(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    paths = DataPaths(tmp_path)
    result = StrategyResult(observations=[], full_sweep=False, stats={"fetched": 0}, cursor={})
    register("toy-src", result, monkeypatch)
    desc = descriptor(requiredFieldRates={"ean": 0.5})

    health = run_source(desc, paths, context(tmp_path))
    assert health.observation_count == 0


def test_load_mappings_reads_every_file_keyed_by_source_id(tmp_path: Path) -> None:
    write_yaml(tmp_path / "mfr-warlord-store.yaml", {"gameSystem": {"Bolt Action": "bolt-action"}, "faction": {}})
    write_yaml(tmp_path / "ret-goblingaming.yaml", {"gameSystem": {}, "faction": {}})

    mappings = load_mappings(tmp_path)

    assert set(mappings) == {"mfr-warlord-store", "ret-goblingaming"}
    assert mappings["mfr-warlord-store"]["gameSystem"] == {"Bolt Action": "bolt-action"}
    assert mappings["ret-goblingaming"] == {"gameSystem": {}, "faction": {}}


def test_load_mappings_missing_directory_returns_empty_dict(tmp_path: Path) -> None:
    assert load_mappings(tmp_path / "does-not-exist") == {}


def _capture_client_strategy(captured: dict) -> object:
    def strategy(desc, client, cursor, ctx):
        captured["client"] = client
        return StrategyResult(observations=[], full_sweep=False, stats={}, cursor={})

    return strategy


def _permissive_robots_transport() -> httpx.MockTransport:
    """404 on /robots.txt (permissive -- "no restrictions published", see robots.py) so tests
    about unrelated run_source behavior (timeouts, here) don't have to think about robots.txt."""

    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.path == "/robots.txt":
            return httpx.Response(404)
        raise AssertionError(f"unexpected request: {request.url}")

    return httpx.MockTransport(handler)


def test_runner_passes_politeness_timeout_seconds_to_client(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    """Fix wave 2 (live-run defect, 2026-07-13): descriptors can raise the HTTP timeout for slow
    bulk endpoints (Wayback CDX pages: 200KB+, 3-7s+ live) via `politeness.timeoutSeconds` --
    run_source must wire it into the PoliteClient it constructs."""
    captured: dict = {}
    monkeypatch.setitem(STRATEGIES, "toy-timeout", _capture_client_strategy(captured))
    desc = SourceDescriptor(
        id="toy-timeout",
        kind="archive",
        strategy="toy-timeout",
        baseUrl="https://example.test",
        politeness={"rps": 1.0, "timeoutSeconds": 60},
    )

    run_source(desc, DataPaths(tmp_path), context(tmp_path), transport=_permissive_robots_transport())

    assert captured["client"]._client.timeout == httpx.Timeout(60.0)


def test_runner_default_timeout_is_30_seconds_when_unspecified(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    captured: dict = {}
    monkeypatch.setitem(STRATEGIES, "toy-timeout", _capture_client_strategy(captured))
    desc = SourceDescriptor(
        id="toy-timeout", kind="manufacturer", strategy="toy-timeout", baseUrl="https://example.test"
    )

    run_source(desc, DataPaths(tmp_path), context(tmp_path), transport=_permissive_robots_transport())

    assert captured["client"]._client.timeout == httpx.Timeout(30.0)


def test_exclude_keys_drops_the_row_before_the_contract_measures_it(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    """An excluded row must not prop up minCount. Applying the exclusion after the contract would
    let a source pass its floor on rows it then throws away -- the floor would be measuring a
    population that never reaches the catalog."""
    result = StrategyResult(
        observations=[obs("toy-src:a"), obs("toy-src:b"), obs("toy-src:test-product")],
        full_sweep=True,
        stats={},
        cursor={},
    )
    register("toy-src", result, monkeypatch)
    desc = SourceDescriptor(
        id="toy-src",
        kind="manufacturer",
        strategy="toy-src",
        excludeKeys=["test-product"],
        contract=Contract(minCount=3),
    )
    paths = DataPaths(tmp_path)

    with pytest.raises(SourceContractError) as excinfo:
        run_source(desc, paths, context(tmp_path))

    assert excinfo.value.details["actual"] == 2  # not 3
    assert not (paths.evidence_products / "toy-src" / "observations.jsonl").exists()


def test_exclude_keys_retracts_a_previously_harvested_copy(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    """Declaring the key must also REMOVE the copy an earlier run already wrote. Filtering only
    the fresh list would leave it in observations.jsonl forever: `save` rewrites whatever `load`
    holds and `mark_missed` only increments missStreak, so nothing else here can delete a record.
    This is what lets the descriptor be the single source of truth, with no hand-edit to remember.
    """
    paths = DataPaths(tmp_path)
    seeded = EvidenceStore(paths.evidence_products)
    seeded.upsert("toy-src", obs("toy-src:a"))
    seeded.upsert("toy-src", obs("toy-src:test-product", name="Test Product"))
    seeded.save("toy-src")

    result = StrategyResult(observations=[obs("toy-src:a")], full_sweep=True, stats={}, cursor={})
    register("toy-src", result, monkeypatch)
    desc = SourceDescriptor(
        id="toy-src", kind="manufacturer", strategy="toy-src", excludeKeys=["test-product"]
    )

    health = run_source(desc, paths, context(tmp_path))

    stored = EvidenceStore(paths.evidence_products).load("toy-src")
    assert set(stored) == {"toy-src:a"}
    assert health.stats["excluded_retracted"] == 1
    # and it stays gone on a later run that no longer sees it at all
    run_source(desc, paths, context(tmp_path))
    assert set(EvidenceStore(paths.evidence_products).load("toy-src")) == {"toy-src:a"}


def test_exclude_keys_is_scoped_to_its_own_source(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    """`excludeKeys` entries are bare suffixes, so they must be qualified with the declaring
    source's id before matching -- a key another source happens to share is untouched."""
    paths = DataPaths(tmp_path)
    seeded = EvidenceStore(paths.evidence_products)
    seeded.upsert("other-src", obs("other-src:test-product"))
    seeded.save("other-src")

    result = StrategyResult(observations=[obs("toy-src:a")], full_sweep=True, stats={}, cursor={})
    register("toy-src", result, monkeypatch)
    desc = SourceDescriptor(
        id="toy-src", kind="manufacturer", strategy="toy-src", excludeKeys=["test-product"]
    )

    run_source(desc, paths, context(tmp_path))

    assert set(EvidenceStore(paths.evidence_products).load("other-src")) == {"other-src:test-product"}


# --- sidecars: written beside the evidence, and only once the contract has passed ---------------


def register_sidecar(rows: list[dict]) -> Sidecar:
    return Sidecar(rows=rows, mode="union-jsonl", key=("event", "unitCode", "date"), sort=("unitCode", "date"))


def test_sidecars_are_written_beside_the_evidence_once_the_contract_passes(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    result = StrategyResult(
        observations=[obs("toy-src:a")],
        full_sweep=False,
        stats={"fetched": 1},
        cursor={},
        sidecars={
            "register.jsonl": register_sidecar([{"event": "insert", "unitCode": "1", "date": "2026-07-01", "workbook": "a"}]),
            "inventory.yaml": Sidecar(rows=[{"fileName": "a.xlsx", "status": "parsed"}], mode="replace-yaml",
                                      header="generated"),
        },
    )
    register("toy-src", result, monkeypatch)
    paths = DataPaths(tmp_path)

    health = run_source(descriptor(minCount=1), paths, context(tmp_path))

    source_dir = paths.evidence_products / "toy-src"
    assert (source_dir / "register.jsonl").read_text(encoding="utf-8") == (
        '{"date":"2026-07-01","event":"insert","unitCode":"1","workbook":"a"}\n')
    assert (source_dir / "inventory.yaml").read_text(encoding="utf-8") == "# generated\n- fileName: a.xlsx\n  status: parsed\n"
    assert (health.stats["sidecar_register_added"], health.stats["sidecar_register_total"],
            health.stats["sidecar_inventory_rows"]) == (1, 1, 1)
    # and nothing that reads the ledger sees them
    assert list(EvidenceStore(paths.evidence_products).load_all()["toy-src"]) == ["toy-src:a"]


def test_a_failed_contract_writes_no_sidecar_and_leaves_an_existing_one_alone(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    paths = DataPaths(tmp_path)
    existing = paths.evidence_products / "toy-src" / "register.jsonl"
    existing.parent.mkdir(parents=True)
    existing.write_text('{"date":"2026-01-01","event":"delete","unitCode":"0","workbook":"old"}\n', encoding="utf-8")
    result = StrategyResult(
        observations=[obs("toy-src:a")],
        full_sweep=False,
        stats={"fetched": 1},
        cursor={},
        sidecars={
            "register.jsonl": register_sidecar([{"event": "insert", "unitCode": "1", "date": "2026-07-01", "workbook": "a"}]),
            "inventory.yaml": Sidecar(rows=[{"fileName": "a.xlsx", "status": "parsed"}], mode="replace-yaml"),
        },
    )
    register("toy-src", result, monkeypatch)

    with pytest.raises(SourceContractError):
        run_source(descriptor(minCount=100), paths, context(tmp_path))

    assert existing.read_text(encoding="utf-8") == '{"date":"2026-01-01","event":"delete","unitCode":"0","workbook":"old"}\n'
    assert not (paths.evidence_products / "toy-src" / "inventory.yaml").exists()
    assert not (paths.evidence_products / "toy-src" / "observations.jsonl").exists()


def test_a_union_sidecar_accumulates_across_runs(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    """A register generation that stops restating an old row must not erase it: the second run
    adds what is new, keeps the first-written values of what it restates -- `workbook` names the
    first register that stated the fact -- and keeps the rest."""
    paths = DataPaths(tmp_path)
    for rows in (
        [{"event": "delete", "unitCode": "1", "date": "2022-06-13", "workbook": "18.05"},
         {"event": "insert", "unitCode": "2", "date": "2026-03-09", "workbook": "18.05"}],
        [{"event": "insert", "unitCode": "2", "date": "2026-03-09", "workbook": "25.09"},
         {"event": "insert", "unitCode": "3", "date": "2026-09-25", "workbook": "25.09"}],
    ):
        result = StrategyResult(observations=[obs("toy-src:a")], full_sweep=False, stats={}, cursor={},
                                sidecars={"register.jsonl": register_sidecar(rows)})
        register("toy-src", result, monkeypatch)
        health = run_source(descriptor(minCount=1), paths, context(tmp_path))

    lines = (paths.evidence_products / "toy-src" / "register.jsonl").read_text(encoding="utf-8").splitlines()
    assert lines == [
        '{"date":"2022-06-13","event":"delete","unitCode":"1","workbook":"18.05"}',
        '{"date":"2026-03-09","event":"insert","unitCode":"2","workbook":"18.05"}',
        '{"date":"2026-09-25","event":"insert","unitCode":"3","workbook":"25.09"}',
    ]
    assert (health.stats["sidecar_register_added"], health.stats["sidecar_register_total"]) == (1, 3)


def test_an_unreadable_union_sidecar_fails_the_source_before_anything_is_written(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    """REGRESSION (review, 2026-12-20). The existing union file was parsed only after
    `store.save` had rewritten observations.jsonl, so a file the store cannot read -- here one an
    editor saved with a UTF-8 BOM -- failed the source half-applied: new evidence, no sidecar, the
    old cursor. Every existing sidecar is now read and folded before anything is written."""
    paths = DataPaths(tmp_path)
    source_dir = paths.evidence_products / "toy-src"
    source_dir.mkdir(parents=True)
    bad = '\ufeff{"date":"2026-01-01","event":"delete","unitCode":"0","workbook":"old"}\n'
    (source_dir / "register.jsonl").write_text(bad, encoding="utf-8")
    result = StrategyResult(
        observations=[obs("toy-src:a")],
        full_sweep=False,
        stats={},
        cursor={"page": 2},
        sidecars={
            "inventory.yaml": Sidecar(rows=[{"fileName": "a.xlsx", "status": "parsed"}], mode="replace-yaml"),
            "register.jsonl": register_sidecar([{"event": "insert", "unitCode": "1", "date": "2026-07-01"}]),
        },
    )
    register("toy-src", result, monkeypatch)

    with pytest.raises(ValueError, match=r"register\.jsonl:1: not a JSON line"):
        run_source(descriptor(minCount=1), paths, context(tmp_path))

    assert (source_dir / "register.jsonl").read_text(encoding="utf-8") == bad
    assert sorted(p.name for p in source_dir.iterdir()) == ["register.jsonl"]  # nothing else, no temp file


# The order a run writes a source's files in: observations, the sidecars by name, the cursor.
_WRITE_ORDER = ["observations.jsonl", "inventory.yaml", "register.jsonl", "cursor.yaml"]


@pytest.mark.parametrize("refused", _WRITE_ORDER)
def test_a_source_writes_each_file_whole_through_a_temporary_beside_it(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, refused: str
) -> None:
    """Observations, the sidecars and the cursor are each written to a temporary file and moved
    into place, so a write that fails leaves that file whole -- the previous version, never a
    truncated one -- with no temporary beside it, and the run stops before the files after it.
    Each file's move is refused in turn, the moves before it let through (review, 2026-12-20: only
    the first move, the observations', was under test)."""
    import os

    import warhub_acquisition.yamlio as yamlio

    def result_of_run(run: int) -> StrategyResult:
        return StrategyResult(
            observations=[obs(f"toy-src:{key}") for key in "ab"[: run + 1]],
            full_sweep=False,
            stats={},
            cursor={"page": run},
            sidecars={
                "register.jsonl": register_sidecar(
                    [{"event": "insert", "unitCode": str(code), "date": "2026-07-01"} for code in range(run + 1)]),
                "inventory.yaml": Sidecar(rows=[{"fileName": f"run{run}.xlsx", "status": "parsed"}],
                                          mode="replace-yaml"),
            },
        )

    paths = DataPaths(tmp_path)
    source_dir = paths.evidence_products / "toy-src"
    register("toy-src", result_of_run(0), monkeypatch)
    run_source(descriptor(minCount=1), paths, context(tmp_path))
    before = {p.name: p.read_bytes() for p in source_dir.iterdir()}
    assert sorted(before) == sorted(_WRITE_ORDER)

    moved: list[str] = []
    replace = os.replace

    def refuse_one(src, dst):
        moved.append(Path(dst).name)
        if Path(dst).name == refused:
            raise PermissionError(13, "in use", str(dst))
        replace(src, dst)

    monkeypatch.setattr(yamlio.os, "replace", refuse_one)
    register("toy-src", result_of_run(1), monkeypatch)
    with pytest.raises(PermissionError):
        run_source(descriptor(minCount=1), paths, context(tmp_path))

    at = _WRITE_ORDER.index(refused)
    assert moved == _WRITE_ORDER[: at + 1]
    after = {p.name: p.read_bytes() for p in source_dir.iterdir()}
    assert sorted(after) == sorted(_WRITE_ORDER)  # no temporary left beside them
    assert after[refused] == before[refused]  # the refused file is whole, as it was
    assert [name for name in _WRITE_ORDER[:at] if after[name] == before[name]] == []  # the moves before it landed
    assert [name for name in _WRITE_ORDER[at + 1:] if after[name] != before[name]] == []  # nothing after it was written


def test_an_unwritable_sidecar_is_refused_before_any_evidence_is_written(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    result = StrategyResult(
        observations=[obs("toy-src:a")],
        full_sweep=False,
        stats={},
        cursor={},
        sidecars={"../escape.jsonl": register_sidecar([{"event": "insert", "unitCode": "1", "date": "d"}])},
    )
    register("toy-src", result, monkeypatch)
    paths = DataPaths(tmp_path)

    with pytest.raises(ValueError, match="plain file name"):
        run_source(descriptor(minCount=1), paths, context(tmp_path))

    assert not (paths.evidence_products / "toy-src" / "observations.jsonl").exists()
    assert not (paths.evidence_products / "toy-src" / "cursor.yaml").exists()
    assert not (paths.evidence_products / "escape.jsonl").exists()
