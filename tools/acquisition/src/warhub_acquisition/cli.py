"""warhub-data CLI: resolve, report, acquire, categorize, classify."""
import argparse
import datetime
import os
import sys
import time
from dataclasses import replace
from pathlib import Path

from warhub_acquisition.classify.llm import DEFAULT_BUDGET, DEFAULT_MODEL
from warhub_acquisition.report import build_report, check_ean_guard, render_ean_guard_section
from warhub_acquisition.resolve.resolver import DataPaths, resolve_catalog
from warhub_acquisition.yamlio import read_yaml, write_text_atomic, write_yaml


# Exit codes for the `acquire` verb (documented in .github/workflows/catalog-acquire.yml's header
# and enforced by its "Run acquire" step):
#   0                  -- every selected source succeeded.
#   EXIT_DEGRADED (3)  -- the ONLY failures were upstream rate-limits (HTTP 429 / Cloudflare 403),
#                         anti-bot challenge pages, or --time-limit running out before a source's
#                         listing was read; successful sources committed, the others kept
#                         their evidence and cursors. The workflow treats this as
#                         success-with-annotation, not a red job -- a throttled night is a DEGRADED
#                         run, not a broken one.
#   EXIT_SOURCE_FAILURE (4) -- at least one GENUINE failure (contract violation, parse error,
#                         unexpected exception). Rate-limits present alongside a real failure do
#                         NOT downgrade this: a real fault always wins.
#   1                  -- usage/validation error (bad --run-date, unknown source, missing data dir).
EXIT_DEGRADED = 3
EXIT_SOURCE_FAILURE = 4


def _run_acquire(args: argparse.Namespace, paths: DataPaths) -> int:
    import warhub_acquisition.acquire.strategies  # noqa: F401  (import registers STRATEGIES entries)
    from warhub_acquisition.acquire.health import (
        DEGRADED,
        OK,
        build_health_report,
        load_health,
        record,
        save_health,
    )
    from warhub_acquisition.acquire.runner import STRATEGIES, AcquireContext, load_mappings
    from warhub_acquisition.models.descriptor import load_descriptors
    from warhub_acquisition.taxonomy import Taxonomy

    try:
        datetime.date.fromisoformat(args.run_date)
    except ValueError:
        print(f"error: --run-date must be YYYY-MM-DD, got {args.run_date!r}", file=sys.stderr)
        return 1

    descriptors = load_descriptors(paths.sources)

    if args.source:
        source_ids = sorted(set(args.source))
        unknown = [sid for sid in source_ids if sid not in descriptors]
        if unknown:
            print(f"error: unknown source(s): {', '.join(unknown)}", file=sys.stderr)
            return 1
        unregistered = [sid for sid in source_ids if descriptors[sid].strategy not in STRATEGIES]
        if unregistered:
            print(f"error: source(s) with no registered strategy: {', '.join(unregistered)}", file=sys.stderr)
            return 1
    else:
        source_ids = sorted(sid for sid, descriptor in descriptors.items() if descriptor.strategy in STRATEGIES)

    taxonomy = Taxonomy.load(paths.taxonomy)
    mappings = load_mappings(paths.mappings)
    context = AcquireContext(
        taxonomy=taxonomy,
        mappings=mappings,
        run_date=args.run_date,
        budget=args.budget,
        from_snapshot=getattr(args, "from_snapshot", False),
    )

    # What runs before a source's evidence is saved cannot be kept, so a run that will be cut off at a
    # fixed time has to stop by itself before it. The time left is shared out evenly among the
    # sources still to run, so a slow one cannot starve those after it, and what one leaves is theirs.
    ends_at = None if args.time_limit is None else time.monotonic() + args.time_limit * 60
    fresh: dict[str, dict] = {}
    try:
        for position, source_id in enumerate(source_ids):
            if ends_at is not None:
                left = max(ends_at - time.monotonic(), 0.0)
                context = replace(context, deadline=time.monotonic() + left / (len(source_ids) - position))
            outcome = _acquire_one(descriptors[source_id], paths, context)
            fresh[source_id] = outcome.entry(args.run_date)
    finally:
        # Written once the loop has run, even if a source raised something nobody expected: what the
        # sources before it did must not be lost.
        entries = record(
            {sid: entry for sid, entry in load_health(paths.source_health).items() if sid in descriptors}, fresh
        )
        save_health(paths.source_health, entries)
        write_text_atomic(paths.health_report, build_health_report(entries))

    # A genuine failure always wins over a source that merely could not be read; a run whose only
    # failures are of that kind is DEGRADED, so the workflow can treat it as success-with-annotation.
    statuses = {entry["status"] for entry in fresh.values()}
    if statuses - DEGRADED - {OK}:
        return EXIT_SOURCE_FAILURE
    if statuses & DEGRADED:
        return EXIT_DEGRADED
    return 0


def _acquire_one(descriptor, paths: DataPaths, context) -> "SourceOutcome":
    """Runs one source and says how it ended. A source that fails must not stop the ones after it, so
    nothing it raises gets out of here."""
    from warhub_acquisition.acquire.client import FetchError
    from warhub_acquisition.acquire.health import (
        BLOCKED,
        CONTRACT_VIOLATION,
        ERROR,
        OK,
        OUT_OF_TIME,
        RATE_LIMITED,
        SourceOutcome,
        describe_last_read,
    )
    from warhub_acquisition.acquire.robots import RobotsFetchError
    from warhub_acquisition.acquire.runner import SourceContractError, run_source
    from warhub_acquisition.evidence.store import EvidenceStore

    source_id = descriptor.id
    try:
        health = run_source(descriptor, paths, context)
    except SourceContractError as exc:
        status, detail = CONTRACT_VIOLATION, ", ".join(f"{k}={v}" for k, v in sorted(exc.details.items()))
        print(f"CONTRACT VIOLATION {source_id}: {exc.details}")
    except Exception as exc:
        # An upstream refusal (a 429, or a 403 the client recognised as the site's edge) and a run that
        # ran out of time are not faults in the code or the data: the source made no progress, its
        # cursor is intact, and a later run carries on from it. So it is when the first page refused is
        # robots.txt.
        refusal = exc.cause if isinstance(exc, RobotsFetchError) else exc
        if isinstance(refusal, FetchError) and (refusal.rate_limited or refusal.out_of_time):
            status = OUT_OF_TIME if refusal.out_of_time else BLOCKED if refusal.blocked else RATE_LIMITED
            detail = str(exc) if refusal.status is None else f"HTTP {refusal.status}: {exc}"
        else:
            status, detail = ERROR, f"{type(exc).__name__}: {exc}"
    else:
        stats = " ".join(f"{k}={v}" for k, v in sorted(health.stats.items()))
        print(f"{source_id}: ok {stats}".rstrip())
        return SourceOutcome(
            OK, last_read=context.run_date, observations=health.observation_count,
            full_sweep=health.full_sweep, marked_missed=health.marked_missed, stats=health.stats,
        )

    last_read = max((o.lastSeen for o in EvidenceStore(paths.evidence_products).load(source_id).values()), default=None)
    if status == ERROR:
        print(f"SOURCE ERROR {source_id}: {detail}")
    elif status != CONTRACT_VIOLATION:
        said = {RATE_LIMITED: "RATE LIMITED", BLOCKED: "BLOCKED", OUT_OF_TIME: "OUT OF TIME"}[status]
        print(f"{said} {source_id}: {detail}; {describe_last_read(last_read, context.run_date)}")
    return SourceOutcome(status, detail=detail, last_read=last_read)


def _run_merge_health(args: argparse.Namespace, paths: DataPaths) -> int:
    from warhub_acquisition.acquire.health import build_health_report, load_health, merge, save_health
    from warhub_acquisition.models.descriptor import load_descriptors

    known = load_descriptors(paths.sources)
    entries = merge(
        load_health(paths.source_health),
        load_health(args.branch) if args.branch else {},
        [load_health(path) for path in args.group],
    )
    entries = {sid: entry for sid, entry in entries.items() if sid in known}
    save_health(paths.source_health, entries)
    write_text_atomic(paths.health_report, build_health_report(entries))
    print(f"{len(args.group)} group(s) merged; {len(entries)} sources on file")
    return 0


def _run_classify_llm(args: argparse.Namespace, paths: DataPaths) -> int:
    api_key = os.environ.get("ANTHROPIC_API_KEY")
    if not api_key:
        print(
            "error: ANTHROPIC_API_KEY environment variable is required for `classify --llm`",
            file=sys.stderr,
        )
        return 1

    if not args.run_date:
        print("error: --run-date is required for `classify --llm`", file=sys.stderr)
        return 1
    try:
        datetime.date.fromisoformat(args.run_date)
    except ValueError:
        print(f"error: --run-date must be YYYY-MM-DD, got {args.run_date!r}", file=sys.stderr)
        return 1

    queue_path = paths.root / "review" / "classification-queue.yaml"
    if not queue_path.exists():
        print(
            f"error: queue file not found: {queue_path}; run `warhub-data classify --emit-queue` first",
            file=sys.stderr,
        )
        return 1

    import anthropic

    from warhub_acquisition.classify.llm import run_llm_classification

    client = anthropic.Anthropic(api_key=api_key)
    summary = run_llm_classification(
        paths, run_date=args.run_date, client=client, budget=args.budget, model=args.model
    )
    print(summary.render())
    return 0


def _run_classify_propose_joins(args: argparse.Namespace, paths: DataPaths) -> int:
    api_key = os.environ.get("ANTHROPIC_API_KEY")
    if not api_key:
        print(
            "error: ANTHROPIC_API_KEY environment variable is required for `classify --propose-joins`",
            file=sys.stderr,
        )
        return 1

    if not args.run_date:
        print("error: --run-date is required for `classify --propose-joins`", file=sys.stderr)
        return 1
    try:
        datetime.date.fromisoformat(args.run_date)
    except ValueError:
        print(f"error: --run-date must be YYYY-MM-DD, got {args.run_date!r}", file=sys.stderr)
        return 1

    import anthropic

    from warhub_acquisition.classify.joins import run_join_proposals

    client = anthropic.Anthropic(api_key=api_key)
    summary = run_join_proposals(
        paths, run_date=args.run_date, client=client, budget=args.budget, model=args.model
    )
    print(summary.render())
    return 0


def _run_classify(args: argparse.Namespace, paths: DataPaths) -> int:
    from warhub_acquisition.classify.queue import build_queue

    try:
        if args.emit_queue:
            queue = build_queue(paths)
            queue_path = paths.root / "review" / "classification-queue.yaml"
            write_yaml(queue_path, {"queue": queue})
            print(f"wrote {len(queue)} queue items to {queue_path}")
            # What a wave over this queue would actually cost, reported at the last free moment
            # before anyone starts the driver. Queue length is not the price -- the price is the
            # part the cache cannot answer, and the two have silently diverged before.
            from warhub_acquisition.classify.llm import describe_cache_coverage

            print(describe_cache_coverage(paths, queue))
            return 0

        if args.llm:
            return _run_classify_llm(args, paths)

        if args.propose_joins:
            return _run_classify_propose_joins(args, paths)

        if args.propose_supersessions:
            # No LLM and no run date: the lineage is the manufacturer's own assertion, so there
            # is nothing to adjudicate -- only to classify as safe/unsafe to declare.
            from warhub_acquisition.classify.supersessions import run_supersession_proposals

            summary = run_supersession_proposals(paths)
            buckets = ", ".join(f"{bucket} {count}" for bucket, count in sorted(summary.buckets.items()))
            print(
                f"classified {summary.edges} asserted lineage edge"
                f"{'s' if summary.edges != 1 else ''} to "
                f"{paths.root / 'review' / 'supersession-proposals.yaml'}"
                + (f" ({buckets})" if buckets else "")
            )
            return 0

        raise AssertionError("unreachable: classify requires one mode flag")
    except ValueError as exc:
        print(f"error: {exc}", file=sys.stderr)
        return 1


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="warhub-data")
    subparsers = parser.add_subparsers(dest="command", required=True)

    resolve_sub = subparsers.add_parser("resolve")
    resolve_sub.add_argument("--data", type=Path, default=Path("data"))

    report_sub = subparsers.add_parser("report")
    report_sub.add_argument("--data", type=Path, default=Path("data"))
    report_sub.add_argument(
        "--ean-guard",
        action="store_true",
        help=(
            "Regression gate over BOTH catalogs: every confirmed/additional product barcode and "
            "every paint barcode HEAD attests must still be somewhere in the working tree. A "
            "barcode that vanished exits 5; one that merely moved is reported and passes."
        ),
    )

    categorize_sub = subparsers.add_parser(
        "categorize",
        description=(
            "Decide `category` for products the resolver could only guess, from the taxonomy "
            "their own sources publish (data/catalog/taxonomy/category-rules/<source>.yaml) and "
            "from the paint catalog's barcodes. Runs AFTER `resolve` and rewrites the records it "
            "improves; it never touches a category a source stated or an override set. Writes "
            "data/review/categorize.yaml, whose `unmapped` section ranks the raw store values "
            "that would decide the most still-undecided products -- that ranking is the worklist "
            "for extending the tables."
        ),
    )
    categorize_sub.add_argument("--data", type=Path, default=Path("data"))
    categorize_sub.add_argument(
        "--dry-run",
        action="store_true",
        help="Compute and report, write nothing -- measure a rule table before committing it.",
    )

    acquire = subparsers.add_parser("acquire")
    acquire.add_argument("--data", type=Path, default=Path("data"))
    acquire.add_argument("--source", action="append", default=None)
    acquire.add_argument("--budget", type=int, default=None)
    acquire.add_argument("--run-date", required=True)
    # Re-parse a source's committed normalized extract instead of fetching it (today: gw-trade).
    # No network, no politeness delay -- the point is that lineage stays re-derivable when the
    # live source rotates its files or goes away.
    acquire.add_argument("--from-snapshot", action="store_true")
    acquire.add_argument(
        "--time-limit", type=float, default=None, metavar="MINUTES",
        help="stop asking for pages after this long, and save what was read; the rest waits for the next run",
    )

    merge_health = subparsers.add_parser(
        "merge-health",
        description="Folds the health files of runs that each acquired some of the sources into "
        "data/state/source-health.yaml, and redraws data/review/acquisition-health.md.",
    )
    merge_health.add_argument("--data", type=Path, default=Path("data"))
    merge_health.add_argument("--branch", type=Path, default=None, help="the unmerged pull request's copy")
    merge_health.add_argument("group", type=Path, nargs="*", help="each run's copy of the file")

    classify = subparsers.add_parser(
        "classify",
        description=(
            "Classification pipeline for published products with a null gameSystem (optional -- "
            "these publish as-is, but a decision here gives one a gameSystem/faction). "
            "--emit-queue writes data/review/classification-queue.yaml for a classifier "
            "(human or LLM) to work through; decisions land in "
            "data/catalog/classifications/products.yaml, which `resolve` reads directly -- there "
            "is no longer an --apply step, and no copy of a machine guess in overrides.yaml. "
            "--llm sends the emitted queue to an Anthropic model for "
            "gameSystem/faction decisions. --propose-joins deterministically finds suspected "
            "duplicate-entity pairs (shared EAN / normalized name / legacy-code-to-sku match), "
            "sends each to an Anthropic model for a same-product verdict, and writes "
            "data/review/join-proposals.yaml for human/controller review -- it NEVER edits "
            "matches.yaml itself. Neither --emit-queue/--apply/--llm nor --propose-joins re-runs "
            "`resolve` itself -- run `warhub-data resolve` afterwards for classified gameSystem/"
            "faction decisions or promoted joins to actually appear on the published catalog."
        ),
    )
    classify.add_argument("--data", type=Path, default=Path("data"))
    classify_mode = classify.add_mutually_exclusive_group(required=True)
    classify_mode.add_argument("--emit-queue", action="store_true")
    classify_mode.add_argument("--llm", action="store_true")
    classify_mode.add_argument("--propose-joins", action="store_true")
    classify_mode.add_argument("--propose-supersessions", action="store_true")
    classify.add_argument("--budget", type=int, default=DEFAULT_BUDGET)
    classify.add_argument("--model", default=DEFAULT_MODEL)
    classify.add_argument("--run-date", default=None)

    args = parser.parse_args(argv)
    paths = DataPaths(args.data)
    if not paths.root.is_dir():
        print(f"error: data directory not found: {paths.root}", file=sys.stderr)
        return 1

    if args.command == "resolve":
        catalog = resolve_catalog(paths)
        total = sum(len(records) for records in catalog.values())
        conflicts = read_yaml(paths.conflicts)["conflicts"]
        # `rehomed` is reported but never gates the exit code: those rows are placements the
        # resolver already made, not review material, and a run whose only findings are those is a
        # clean run. See DataPaths.rehomed.
        rehomed = (read_yaml(paths.rehomed) or {}).get("rehomed") or []
        rehomed_note = f"; {len(rehomed)} re-homed" if rehomed else ""
        print(
            f"resolved {total} products across {len(catalog)} manufacturers; "
            f"{len(conflicts)} conflicts{rehomed_note}"
        )
        return 2 if conflicts else 0

    if args.command == "categorize":
        from warhub_acquisition.categorize.stage import REPLACEABLE, categorize

        outcome = categorize(paths, apply=not args.dry_run)
        detail = ", ".join(f"{basis}={count}" for basis, count in sorted(outcome.by_basis.items()))
        total = sum(outcome.catalog_basis.values())
        undecided = sum(outcome.catalog_basis[basis] for basis in REPLACEABLE)
        share = f"{100 * undecided / total:.1f}%" if total else "n/a"
        roles = ", ".join(f"{basis}={count}" for basis, count in sorted(outcome.by_role_basis.items()))
        print(
            f"{'would decide' if args.dry_run else 'decided'} {outcome.decided} of "
            f"{outcome.considered} replaceable ({detail or 'none'}); "
            f"catalog: {undecided} of {total} ({share}) still rest on no evidence; "
            f"roles: {outcome.role_decided} written ({roles or 'none'}), "
            f"{outcome.role_basis.get('unknown', 0)} open; "
            f"{len(outcome.conflicts)} conflicts"
        )
        # Conflicts are REVIEW MATERIAL, not a failure -- exactly as `resolve` treats its own
        # (exit 2). A disagreement between two stores about what a product is says something true
        # about the stores; failing the nightly over it would stop the catalog for a fact.
        return 2 if outcome.conflicts else 0

    if args.command == "acquire":
        return _run_acquire(args, paths)

    if args.command == "merge-health":
        return _run_merge_health(args, paths)

    if args.command == "classify":
        return _run_classify(args, paths)

    report_text = build_report(paths)
    exit_code = 0
    if args.ean_guard:
        findings = check_ean_guard(paths)
        if any(findings.values()):
            report_text += render_ean_guard_section(findings)
        # Only a genuinely LOST barcode fails the run -- a confirmed product barcode, or ANY paint
        # barcode (paints carry no eanConfidence, so all of them are gated). A tracked repackaging
        # (old barcode retained in additionalEans), a paint barcode that merely moved role/brand,
        # a dropped provisional barcode and a dropped product code are all reported but pass.
        if findings["lost"] or findings["paint_lost"]:
            exit_code = 5
    print(report_text, end="")
    return exit_code


if __name__ == "__main__":
    raise SystemExit(main())
