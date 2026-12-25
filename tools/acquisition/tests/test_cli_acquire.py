"""CLI `acquire` verb: source selection, contract-failure isolation, health report, exit codes."""
from pathlib import Path

import httpx
import pytest

from warhub_acquisition.acquire import client as client_module
from warhub_acquisition.acquire import runner as runner_module
from warhub_acquisition.acquire.client import FetchError
from warhub_acquisition.acquire.health import load_health, save_health
from warhub_acquisition.acquire.robots import RobotsFetchError
from warhub_acquisition.acquire.runner import STRATEGIES, StrategyResult
from warhub_acquisition.cli import main
from warhub_acquisition.models.observation import Observation
from warhub_acquisition.resolve.resolver import DataPaths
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


def seed_taxonomy(paths: DataPaths) -> None:
    write_yaml(paths.taxonomy / "manufacturers.yaml", {"manufacturers": []})


def write_descriptor(paths: DataPaths, source_id: str, strategy: str, **kw: object) -> None:
    payload: dict[str, object] = {"id": source_id, "kind": "manufacturer", "strategy": strategy}
    payload.update(kw)
    write_yaml(paths.sources / f"{source_id}.yaml", payload)


def register(monkeypatch: pytest.MonkeyPatch, name: str, result: StrategyResult) -> None:
    monkeypatch.setitem(STRATEGIES, name, lambda desc, client, cursor, ctx: result)


def test_acquire_named_source_ok(tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys) -> None:
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-src", "toy")
    register(
        monkeypatch,
        "toy",
        StrategyResult(observations=[obs("toy-src:a")], full_sweep=True, stats={"fetched": 1, "new": 1}, cursor={}),
    )

    exit_code = main(["acquire", "--data", str(tmp_path), "--source", "toy-src", "--run-date", "2026-07-13"])
    out = capsys.readouterr().out

    assert exit_code == 0
    assert "toy-src: ok fetched=1 new=1" in out
    assert (paths.evidence_products / "toy-src" / "observations.jsonl").exists()
    health = (tmp_path / "review" / "acquisition-health.md").read_text(encoding="utf-8")
    assert "toy-src" in health
    assert "ok" in health


def test_acquire_loads_real_mapping_file_into_context_mappings(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys
) -> None:
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-src", "toy")
    write_yaml(
        paths.mappings / "toy-src.yaml",
        {"gameSystem": {"Bolt Action": "bolt-action"}, "faction": {}},
    )

    seen_mappings: dict = {}

    def capture(desc, client, cursor, ctx):
        seen_mappings.update(ctx.mappings)
        return StrategyResult(observations=[obs("toy-src:a")], full_sweep=True, stats={"fetched": 1}, cursor={})

    monkeypatch.setitem(STRATEGIES, "toy", capture)

    exit_code = main(["acquire", "--data", str(tmp_path), "--source", "toy-src", "--run-date", "2026-07-13"])

    assert exit_code == 0
    assert seen_mappings == {"toy-src": {"gameSystem": {"Bolt Action": "bolt-action"}, "faction": {}}}


def test_acquire_missing_mappings_directory_yields_empty_mappings(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-src", "toy")

    seen_mappings: dict = {"sentinel": "unset"}

    def capture(desc, client, cursor, ctx):
        seen_mappings.clear()
        seen_mappings.update(ctx.mappings)
        return StrategyResult(observations=[obs("toy-src:a")], full_sweep=True, stats={"fetched": 1}, cursor={})

    monkeypatch.setitem(STRATEGIES, "toy", capture)

    exit_code = main(["acquire", "--data", str(tmp_path), "--source", "toy-src", "--run-date", "2026-07-13"])

    assert exit_code == 0
    assert seen_mappings == {}


def test_acquire_contract_violation_exits_4_and_other_sources_still_run(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys
) -> None:
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-fail", "toy-fail", contract={"minCount": 100})
    write_descriptor(paths, "toy-ok", "toy-ok")
    register(
        monkeypatch,
        "toy-fail",
        StrategyResult(observations=[obs("toy-fail:a")], full_sweep=True, stats={"fetched": 1}, cursor={}),
    )
    register(
        monkeypatch,
        "toy-ok",
        StrategyResult(observations=[obs("toy-ok:a")], full_sweep=True, stats={"fetched": 1}, cursor={}),
    )

    exit_code = main(["acquire", "--data", str(tmp_path), "--run-date", "2026-07-13"])
    out = capsys.readouterr().out

    assert exit_code == 4
    assert "CONTRACT VIOLATION toy-fail" in out
    assert "toy-ok: ok fetched=1" in out
    assert not (paths.evidence_products / "toy-fail" / "observations.jsonl").exists()
    assert (paths.evidence_products / "toy-ok" / "observations.jsonl").exists()

    health = (tmp_path / "review" / "acquisition-health.md").read_text(encoding="utf-8")
    assert "toy-fail" in health
    assert "toy-ok" in health


def test_acquire_source_error_isolated_other_sources_still_run(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys
) -> None:
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-broken", "toy-broken")
    write_descriptor(paths, "toy-ok", "toy-ok")

    def raise_value_error(desc, client, cursor, ctx):
        raise ValueError("boom")

    monkeypatch.setitem(STRATEGIES, "toy-broken", raise_value_error)
    register(
        monkeypatch,
        "toy-ok",
        StrategyResult(observations=[obs("toy-ok:a")], full_sweep=True, stats={"fetched": 1}, cursor={}),
    )

    exit_code = main(["acquire", "--data", str(tmp_path), "--run-date", "2026-07-13"])
    out = capsys.readouterr().out

    assert exit_code == 4
    assert "SOURCE ERROR toy-broken: ValueError: boom" in out
    assert "toy-ok: ok fetched=1" in out
    assert not (paths.evidence_products / "toy-broken" / "observations.jsonl").exists()
    assert (paths.evidence_products / "toy-ok" / "observations.jsonl").exists()

    health = (tmp_path / "review" / "acquisition-health.md").read_text(encoding="utf-8")
    assert "toy-broken" in health
    assert "error" in health
    assert "toy-ok" in health
    assert "ok" in health


def test_acquire_fetch_error_isolated_and_exits_4(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys
) -> None:
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-broken", "toy-broken")
    write_descriptor(paths, "toy-ok", "toy-ok")

    def raise_fetch_error(desc, client, cursor, ctx):
        raise FetchError("https://example.test/list", 503)

    monkeypatch.setitem(STRATEGIES, "toy-broken", raise_fetch_error)
    register(
        monkeypatch,
        "toy-ok",
        StrategyResult(observations=[obs("toy-ok:a")], full_sweep=True, stats={"fetched": 1}, cursor={}),
    )

    exit_code = main(["acquire", "--data", str(tmp_path), "--run-date", "2026-07-13"])
    out = capsys.readouterr().out

    assert exit_code == 4
    assert "SOURCE ERROR toy-broken: FetchError" in out
    assert "toy-ok: ok fetched=1" in out
    assert not (paths.evidence_products / "toy-broken" / "observations.jsonl").exists()
    assert (paths.evidence_products / "toy-ok" / "observations.jsonl").exists()

    health = (tmp_path / "review" / "acquisition-health.md").read_text(encoding="utf-8")
    assert "toy-broken" in health
    assert "error" in health
    assert "toy-ok" in health


def test_acquire_rate_limited_source_exits_degraded_3_and_other_sources_run(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys
) -> None:
    """A source whose only failure is an upstream rate-limit (429, flagged rate_limited on the
    FetchError) must NOT fail the run: it's recorded `rate-limited` in the health report and the
    command exits 3 (DEGRADED), while every other source still runs and commits normally."""
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-throttled", "toy-throttled")
    write_descriptor(paths, "toy-ok", "toy-ok")

    def raise_rate_limit(desc, client, cursor, ctx):
        raise FetchError("https://example.test/products.json", 429)  # 429 -> rate_limited by default

    monkeypatch.setitem(STRATEGIES, "toy-throttled", raise_rate_limit)
    register(
        monkeypatch,
        "toy-ok",
        StrategyResult(observations=[obs("toy-ok:a")], full_sweep=True, stats={"fetched": 1}, cursor={}),
    )

    exit_code = main(["acquire", "--data", str(tmp_path), "--run-date", "2026-07-13"])
    out = capsys.readouterr().out

    assert exit_code == 3
    assert "RATE LIMITED toy-throttled" in out
    assert "toy-ok: ok fetched=1" in out
    assert not (paths.evidence_products / "toy-throttled" / "observations.jsonl").exists()
    assert (paths.evidence_products / "toy-ok" / "observations.jsonl").exists()

    health = (tmp_path / "review" / "acquisition-health.md").read_text(encoding="utf-8")
    assert "toy-throttled" in health
    assert "rate-limited" in health
    assert "toy-ok" in health


def test_acquire_cloudflare_403_flagged_rate_limited_exits_degraded_3(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys
) -> None:
    """A Cloudflare-style 403 that PoliteClient flagged rate_limited is treated exactly like a 429:
    DEGRADED (exit 3), status `rate-limited` in the report."""
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-cf", "toy-cf")

    def raise_cf_403(desc, client, cursor, ctx):
        raise FetchError("https://example.test/products.json", 403, rate_limited=True)

    monkeypatch.setitem(STRATEGIES, "toy-cf", raise_cf_403)

    exit_code = main(["acquire", "--data", str(tmp_path), "--source", "toy-cf", "--run-date", "2026-07-13"])
    out = capsys.readouterr().out

    assert exit_code == 3
    assert "RATE LIMITED toy-cf" in out
    health = (tmp_path / "review" / "acquisition-health.md").read_text(encoding="utf-8")
    assert "rate-limited" in health


@pytest.mark.parametrize(
    ("cause", "code", "said"),
    [
        (FetchError("https://example.test/robots.txt", 403, rate_limited=True), 3, "RATE LIMITED toy-cf: HTTP 403"),
        (FetchError("https://example.test/robots.txt", 429), 3, "RATE LIMITED toy-cf: HTTP 429"),
        (FetchError("https://example.test/robots.txt", 403, blocked=True), 3, "BLOCKED toy-cf"),
        (FetchError("https://example.test/robots.txt", 403), 4, "SOURCE ERROR toy-cf"),
        (FetchError("https://example.test/robots.txt", 500), 4, "SOURCE ERROR toy-cf"),
    ],
)
def test_a_refused_robots_txt_is_a_refusal_like_any_other(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys, cause: FetchError, code: int, said: str
) -> None:
    """Every run reads robots.txt first, so a shop whose edge refuses the runner refuses it there. Gamers
    Grass's did on 2026-12-25, and the run counted it as a fault, which stops the auto-merge."""
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-cf", "toy-cf")

    def refuse(desc, client, cursor, ctx):
        raise RobotsFetchError("https://example.test", cause)

    monkeypatch.setitem(STRATEGIES, "toy-cf", refuse)

    assert main(["acquire", "--data", str(tmp_path), "--source", "toy-cf", "--run-date", "2026-07-13"]) == code
    assert said in capsys.readouterr().out


def test_unread_source_says_when_it_was_last_read(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys
) -> None:
    """A source refused every night looks, one row at a time, like a source refused once. The row
    carries the newest `lastSeen` in the source's evidence, and a challenge page is not reported as
    a rate-limit that the next run may clear."""
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-walled", "toy-walled")
    write_descriptor(paths, "toy-new", "toy-new")
    register(
        monkeypatch,
        "toy-walled",
        StrategyResult(observations=[obs("toy-walled:a", lastSeen="2026-07-13")], full_sweep=True, stats={}, cursor={}),
    )
    assert main(["acquire", "--data", str(tmp_path), "--source", "toy-walled", "--run-date", "2026-07-13"]) == 0
    evidence = paths.evidence_products / "toy-walled" / "observations.jsonl"
    before = evidence.read_bytes()

    def challenge(desc, client, cursor, ctx):
        raise FetchError("https://example.test/products.json", 403, blocked=True)

    monkeypatch.setitem(STRATEGIES, "toy-walled", challenge)
    monkeypatch.setitem(STRATEGIES, "toy-new", challenge)
    capsys.readouterr()
    assert main(["acquire", "--data", str(tmp_path), "--run-date", "2026-11-10"]) == 3
    assert "BLOCKED toy-walled" in capsys.readouterr().out
    assert evidence.read_bytes() == before

    rows = {
        line.split("|")[1].strip(): line
        for line in (tmp_path / "review" / "acquisition-health.md").read_text(encoding="utf-8").splitlines()
        if line.startswith("| toy-")
    }
    assert "| blocked |" in rows["toy-walled"]
    assert "last read 2026-07-13, 120 days ago" in rows["toy-walled"]
    assert "never read" in rows["toy-new"]


def test_acquire_plain_403_not_flagged_is_genuine_error_exits_4(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys
) -> None:
    """A 403 the client did NOT flag rate_limited (no edge signature) is a genuine error -- the CLI
    must not blanket-treat every 403 as a throttle. Exit 4, status ERROR."""
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-403", "toy-403")

    def raise_plain_403(desc, client, cursor, ctx):
        raise FetchError("https://example.test/private", 403)  # rate_limited defaults False

    monkeypatch.setitem(STRATEGIES, "toy-403", raise_plain_403)

    exit_code = main(["acquire", "--data", str(tmp_path), "--source", "toy-403", "--run-date", "2026-07-13"])
    out = capsys.readouterr().out

    assert exit_code == 4
    assert "SOURCE ERROR toy-403: FetchError" in out
    health = (tmp_path / "review" / "acquisition-health.md").read_text(encoding="utf-8")
    assert "error" in health


def test_acquire_genuine_error_beats_rate_limit_and_exits_4(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys
) -> None:
    """A real failure always wins over a rate-limit: a run with BOTH a rate-limited source and a
    genuine error exits 4 (broken), never 3 (degraded) -- so a real fault is never masked by a
    coincident throttle. Both are still distinguishable in the health report."""
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-throttled", "toy-throttled")
    write_descriptor(paths, "toy-broken", "toy-broken")

    def raise_rate_limit(desc, client, cursor, ctx):
        raise FetchError("https://example.test/products.json", 429)

    def raise_value_error(desc, client, cursor, ctx):
        raise ValueError("boom")

    monkeypatch.setitem(STRATEGIES, "toy-throttled", raise_rate_limit)
    monkeypatch.setitem(STRATEGIES, "toy-broken", raise_value_error)

    exit_code = main(["acquire", "--data", str(tmp_path), "--run-date", "2026-07-13"])
    out = capsys.readouterr().out

    assert exit_code == 4
    assert "RATE LIMITED toy-throttled" in out
    assert "SOURCE ERROR toy-broken: ValueError: boom" in out

    health = (tmp_path / "review" / "acquisition-health.md").read_text(encoding="utf-8")
    assert "rate-limited" in health
    assert "error" in health


def test_acquire_robots_disallowed_isolated_and_exits_4(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys
) -> None:
    """End-to-end via `cli.main()` (the real production call path, `_run_acquire` -> `run_source`
    with no injected transport): `RobotsDisallowedError` is a plain `Exception` subclass raised
    from inside `run_source`, BEFORE the strategy runs -- it must hit the exact same per-source
    isolation as any other source-level failure (SOURCE ERROR printed, exit code 4, other sources
    unaffected, no evidence written for the blocked source). `cli.py`'s `except Exception` clause
    is exception-type-agnostic, so this is largely already proven by the ValueError/FetchError
    siblings above -- this test closes the loop for the robots preflight specifically, real
    descriptor `baseUrl` and all (the CLI has no transport-injection flag, so `PoliteClient` itself
    is monkeypatched to route through a `MockTransport` instead of real network)."""
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-robots-broken", "toy-robots-broken", baseUrl="https://example.test")
    write_descriptor(paths, "toy-ok", "toy-ok")

    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.path == "/robots.txt":
            return httpx.Response(200, text="User-agent: *\nDisallow: /\n")
        raise AssertionError(f"unexpected request: {request.url}")

    real_polite_client = runner_module.PoliteClient

    def fake_polite_client(base_url, **kwargs):
        kwargs["transport"] = httpx.MockTransport(handler)
        return real_polite_client(base_url, **kwargs)

    monkeypatch.setattr(runner_module, "PoliteClient", fake_polite_client)

    def never_called(desc, client, cursor, ctx):
        raise AssertionError("strategy must not run when robots.txt disallows the source")

    monkeypatch.setitem(STRATEGIES, "toy-robots-broken", never_called)
    register(
        monkeypatch,
        "toy-ok",
        StrategyResult(observations=[obs("toy-ok:a")], full_sweep=True, stats={"fetched": 1}, cursor={}),
    )

    exit_code = main(["acquire", "--data", str(tmp_path), "--run-date", "2026-07-13"])
    out = capsys.readouterr().out

    assert exit_code == 4
    assert "SOURCE ERROR toy-robots-broken: RobotsDisallowedError" in out
    assert "toy-ok: ok fetched=1" in out
    assert not (paths.evidence_products / "toy-robots-broken" / "observations.jsonl").exists()
    assert (paths.evidence_products / "toy-ok" / "observations.jsonl").exists()

    health = (tmp_path / "review" / "acquisition-health.md").read_text(encoding="utf-8")
    assert "toy-robots-broken" in health
    assert "error" in health
    assert "toy-ok" in health


def test_acquire_auto_select_skips_sources_without_registered_strategy(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys
) -> None:
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-ok", "toy-ok")
    write_descriptor(paths, "legacy-catalog", "none", kind="curated")
    register(
        monkeypatch,
        "toy-ok",
        StrategyResult(observations=[obs("toy-ok:a")], full_sweep=True, stats={"fetched": 1}, cursor={}),
    )

    exit_code = main(["acquire", "--data", str(tmp_path), "--run-date", "2026-07-13"])
    out = capsys.readouterr().out

    assert exit_code == 0
    assert "toy-ok: ok" in out
    assert "legacy-catalog" not in out
    assert not (paths.evidence_products / "legacy-catalog").exists()
    assert set(load_health(paths.source_health)) == {"toy-ok"}


def test_acquire_naming_unregistered_source_is_error(tmp_path: Path, capsys) -> None:
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "legacy-catalog", "none", kind="curated")

    exit_code = main(
        ["acquire", "--data", str(tmp_path), "--source", "legacy-catalog", "--run-date", "2026-07-13"]
    )
    err = capsys.readouterr().err

    assert exit_code == 1
    assert "legacy-catalog" in err


def test_acquire_naming_unknown_source_is_error(tmp_path: Path, capsys) -> None:
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)

    exit_code = main(
        ["acquire", "--data", str(tmp_path), "--source", "does-not-exist", "--run-date", "2026-07-13"]
    )
    err = capsys.readouterr().err

    assert exit_code == 1
    assert "does-not-exist" in err


def test_acquire_invalid_run_date_format_exits_1(tmp_path: Path, capsys) -> None:
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)

    exit_code = main(["acquire", "--data", str(tmp_path), "--run-date", "13-07-2026"])
    err = capsys.readouterr().err

    assert exit_code == 1
    assert "run-date" in err


def test_acquire_missing_run_date_is_argparse_error(tmp_path: Path) -> None:
    with pytest.raises(SystemExit):
        main(["acquire", "--data", str(tmp_path)])


def test_acquire_missing_data_dir_exits_1(tmp_path: Path, capsys) -> None:
    missing = tmp_path / "nope"
    exit_code = main(["acquire", "--data", str(missing), "--run-date", "2026-07-13"])
    err = capsys.readouterr().err

    assert exit_code == 1
    assert "data directory not found" in err


def _fails(error: Exception):
    def strategy(desc, client, cursor, ctx):
        raise error

    return strategy


def test_the_health_file_keeps_the_sources_a_run_did_not_touch(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys
) -> None:
    """Every source's row used to be lost when one was run by hand."""
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    for source in ("toy-a", "toy-b", "toy-retired"):
        write_descriptor(paths, source, source)
        register(monkeypatch, source, StrategyResult([obs(f"{source}:x")], full_sweep=True, stats={"pages": 2}, cursor={}))
    assert main(["acquire", "--data", str(tmp_path), "--run-date", "2026-07-13"]) == 0

    (paths.sources / "toy-retired.yaml").unlink()
    monkeypatch.setitem(STRATEGIES, "toy-b", _fails(FetchError("https://example.test/list", 429)))
    assert main(["acquire", "--data", str(tmp_path), "--source", "toy-b", "--run-date", "2026-07-14"]) == 3

    health = load_health(paths.source_health)
    assert set(health) == {"toy-a", "toy-b"}
    assert health["toy-a"] == {
        "status": "ok", "lastRun": "2026-07-13", "lastRead": "2026-07-13",
        "observations": 1, "fullSweep": True, "markedMissed": 0, "stats": {"pages": 2},
        "history": [{"date": "2026-07-13", "status": "ok", "observations": 1}],
    }
    assert health["toy-b"] == {
        "status": "rate-limited", "lastRun": "2026-07-14", "lastRead": "2026-07-13",
        "detail": "HTTP 429: failed to fetch https://example.test/list (status=429)",
        "history": [
            {"date": "2026-07-14", "status": "rate-limited"},
            {"date": "2026-07-13", "status": "ok", "observations": 1},
        ],
    }
    report = paths.health_report.read_text(encoding="utf-8")
    assert "1 of 2 sources were not read" in report
    assert "| ok 1, rate-limited 1 |" in report


def test_a_run_out_of_time_saves_what_it_read_and_leaves_the_rest(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys
) -> None:
    """A cancelled job loses the source's whole night, because evidence is written when a source ends.
    A run that stops by itself keeps it: the first source gets half the hour, and its queue ends when
    that is up. One whose listing was not read either is not at fault."""
    now = [1000.0]
    monkeypatch.setattr(client_module.time, "monotonic", lambda: now[0])
    monkeypatch.setattr("warhub_acquisition.cli.time.monotonic", lambda: now[0])
    paths = DataPaths(tmp_path)
    seed_taxonomy(paths)
    write_descriptor(paths, "toy-a", "toy-a")
    write_descriptor(paths, "toy-b", "toy-b")
    asked: list[str] = []

    def handler(request: httpx.Request) -> httpx.Response:
        asked.append(request.url.path)
        now[0] += 11 * 60
        return httpx.Response(200, json={})

    real_polite_client = runner_module.PoliteClient
    monkeypatch.setattr(
        runner_module, "PoliteClient",
        lambda base_url, **kw: real_polite_client(
            "https://example.test", **{**kw, "transport": httpx.MockTransport(handler), "sleep": lambda s: None}
        ),
    )

    def queue(desc, client, cursor, ctx):
        read = []
        for page in range(5):
            try:
                client.get_json(f"/{desc.id}/{page}")
            except FetchError as error:
                assert error.ends_queue
                continue
            read.append(obs(f"{desc.id}:{page}"))
        return StrategyResult(read, full_sweep=False, stats={}, cursor={})

    monkeypatch.setitem(STRATEGIES, "toy-a", queue)

    def listing(desc, client, cursor, ctx):
        while True:
            client.get_json("/toy-b/list")

    monkeypatch.setitem(STRATEGIES, "toy-b", listing)

    assert main(["acquire", "--data", str(tmp_path), "--run-date", "2026-07-13", "--time-limit", "60"]) == 3
    assert asked == ["/toy-a/0", "/toy-a/1", "/toy-a/2", "/toy-b/list", "/toy-b/list", "/toy-b/list"]
    assert "OUT OF TIME toy-b: no time left to fetch /toy-b/list; never read" in capsys.readouterr().out
    health = load_health(paths.source_health)
    assert (health["toy-a"]["status"], health["toy-a"]["observations"]) == ("ok", 3)
    assert health["toy-a"]["stats"] == {"requests_out_of_time": 2}
    assert health["toy-b"]["status"] == "out-of-time"
    assert not (paths.evidence_products / "toy-b").exists()


def test_merge_health_folds_a_nights_groups_into_one_file(tmp_path: Path, capsys) -> None:
    """Each group's copy also holds main's rows for the sources it did not run, and the unmerged pull
    request's holds the nights since main last moved."""
    paths = DataPaths(tmp_path)
    for source in ("a", "b", "weekly"):
        write_descriptor(paths, source, "toy")

    def entry(status: str, *days: str) -> dict:
        read = [day for day in days if status == "ok"]
        return {"status": status, "lastRun": days[0], "lastRead": read[0] if read else None,
                "history": [{"date": day, "status": status} for day in days]}

    main_copy = {"a": entry("ok", "2026-07-10"), "b": entry("ok", "2026-07-10"),
                 "weekly": entry("ok", "2026-07-04"), "retired": entry("ok", "2026-07-01")}
    save_health(paths.source_health, main_copy)
    branch = {**main_copy, "b": entry("blocked", "2026-07-11"), "weekly": entry("ok", "2026-07-11")}
    save_health(tmp_path / "branch.yaml", branch)
    save_health(tmp_path / "health-A.yaml", {**main_copy, "a": entry("ok", "2026-07-12")})
    save_health(tmp_path / "health-B.yaml", {**main_copy, "b": entry("blocked", "2026-07-12")})

    assert main(["merge-health", "--data", str(tmp_path), "--branch", str(tmp_path / "branch.yaml"),
                 str(tmp_path / "health-A.yaml"), str(tmp_path / "health-B.yaml")]) == 0
    health = load_health(paths.source_health)
    assert set(health) == {"a", "b", "weekly"}
    assert [run["date"] for run in health["a"]["history"]] == ["2026-07-12", "2026-07-10"]
    assert (health["b"]["status"], health["b"]["lastRead"]) == ("blocked", "2026-07-10")
    assert [(run["date"], run["status"]) for run in health["b"]["history"]] == [
        ("2026-07-12", "blocked"), ("2026-07-11", "blocked"), ("2026-07-10", "ok")]
    assert health["weekly"]["lastRun"] == "2026-07-11"
    assert "| b | blocked | 2026-07-12 | last read 2026-07-10, 2 days ago | ok 1, blocked 2 |" in (
        paths.health_report.read_text(encoding="utf-8"))
