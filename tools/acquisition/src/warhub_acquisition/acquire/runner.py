"""Contract-enforcing source runner: invoke a strategy, gate writes on its contract, persist."""
from dataclasses import dataclass, field, replace
from pathlib import Path
from typing import Callable

from warhub_acquisition.acquire.client import BROWSER_UA, UA, PoliteClient, RobotsDisallowedError
from warhub_acquisition.acquire.cursor import CursorStore
from warhub_acquisition.acquire.robots import RobotsPolicy, fetch_policy
from warhub_acquisition.evidence.store import EvidenceStore, Sidecar, validate_sidecar
from warhub_acquisition.models.descriptor import Contract, SourceDescriptor
from warhub_acquisition.models.observation import Observation
from warhub_acquisition.taxonomy import Taxonomy
from warhub_acquisition.yamlio import read_yaml


def load_mappings(directory: Path) -> dict[str, dict]:
    """Load `data/catalog/mappings/<source-id>.yaml` files into `{source_id: {...}}`.

    A source with no mapping file (fine for most retailers) is simply absent from the returned
    dict -- callers already do `context.mappings.get(descriptor.id, {})`, so a missing key and an
    empty file behave identically. A missing directory (e.g. a repo that hasn't created any
    mappings yet) returns `{}`, not an error.
    """
    if not directory.exists():
        return {}
    return {path.stem: (read_yaml(path) or {}) for path in sorted(directory.glob("*.yaml"))}


class SourceContractError(Exception):
    """A source's fetched data failed its declared contract. Carries machine-readable details."""

    def __init__(self, message: str, details: dict) -> None:
        self.details = details
        super().__init__(message)


@dataclass
class StrategyResult:
    observations: list[Observation]
    # Whether the source's whole listing was read this run, so that a product missing from it is one
    # the source no longer lists. A detail page still owed does not make a listing partial.
    full_sweep: bool
    stats: dict[str, int]
    cursor: dict
    # Keys the listing carries that the run made no observation of, such as a product whose vendor
    # the source no longer takes. They are listed, so they are not missed.
    listed: frozenset[str] = frozenset()
    # Archive captures that hold no product, as {key: capture timestamp}. A stored row made from that
    # very capture was a misreading by an earlier version, and goes.
    no_product: dict[str, str] = field(default_factory=dict)
    # Extra evidence files, by file name, that `run_source` writes into the source's evidence
    # directory once the contract has passed (evidence/store.py::Sidecar). `load_all` reads only
    # observations.jsonl, so a sidecar can never change what resolve or categorize see.
    sidecars: dict[str, Sidecar] = field(default_factory=dict)


@dataclass
class AcquireContext:
    taxonomy: Taxonomy
    mappings: dict[str, dict]
    run_date: str
    budget: int | None = None
    # Additive field (Task 4, barcode-db strategy): the resolved catalog directory
    # (`paths.catalog_products`), needed by INVERTED-flow strategies that read the current
    # catalog rather than a source's own listing. `None` unless `run_source` has populated it
    # (see below) -- callers constructing an AcquireContext directly (most existing strategy
    # tests) never need to set this.
    catalog_dir: Path | None = None
    # Additive (phase 6, gw-trade durability): where a strategy keeps its committed normalized
    # extract of a live source, and whether this run should REPLAY that extract instead of
    # fetching. Populated by `run_source` like `catalog_dir`; strategies that have no snapshot
    # simply ignore both.
    snapshot_dir: Path | None = None
    from_snapshot: bool = False
    # The `time.monotonic()` at which this source's share of the run's --time-limit ends. `run_source`
    # hands it to the client (client.py), so no strategy has to look at it.
    deadline: float | None = None


Strategy = Callable[[SourceDescriptor, PoliteClient, dict, AcquireContext], StrategyResult]

STRATEGIES: dict[str, Strategy] = {}


@dataclass
class SourceHealth:
    source_id: str
    full_sweep: bool
    contract_ok: bool
    observation_count: int
    stats: dict[str, int] = field(default_factory=dict)
    marked_missed: int = 0


def _check_contract(descriptor: SourceDescriptor, result: StrategyResult, cursor: dict) -> None:
    contract = descriptor.contract or Contract()
    actual = len(result.observations)

    # minCount is checked on EVERY run, full sweep or not: a store past Shopify's 25k-product cap
    # never has a full sweep, and a partial enumeration collapse there (the bulk listing itself
    # shrinking, e.g. from a broken store or a bad filter) would be silent. The assumption that makes this
    # safe: every current strategy's *enumeration* (the cheap bulk-listing pass) covers the full
    # product population on EVERY run, budgeted or not -- only per-item DETAIL fetches (barcodes,
    # gtins) are what the budget rations, and minCount is a floor on `len(result.observations)`
    # (one per enumerated+attributed product), not on detail-fetch completeness. sitemap_sd.py is
    # the one strategy that does NOT enumerate its full population every run (a sitemap page-fetch
    # budget rations the enumeration itself, not just per-item details) -- its minCount is 0 in
    # every descriptor, so this unconditional check stays a no-op for it by design.
    if actual < contract.minCount:
        raise SourceContractError(
            f"{descriptor.id}: fresh observation count {actual} below minCount {contract.minCount}",
            {"type": "min-count", "source": descriptor.id, "expected": contract.minCount, "actual": actual},
        )

    if result.full_sweep:
        last_good_count = cursor.get("last_good_count")
        if last_good_count:
            drop_pct = (last_good_count - actual) / last_good_count * 100
            if drop_pct > contract.maxDropPct:
                raise SourceContractError(
                    f"{descriptor.id}: observation count dropped {drop_pct:.1f}% "
                    f"(from {last_good_count} to {actual}), exceeds maxDropPct {contract.maxDropPct}",
                    {
                        "type": "drop",
                        "source": descriptor.id,
                        "last_good_count": last_good_count,
                        "actual": actual,
                        "drop_pct": drop_pct,
                        "max_drop_pct": contract.maxDropPct,
                    },
                )

    # Field fill rates apply to whatever was fetched this run, full sweep or not: a partial,
    # budgeted run is still expected to extract its fields correctly (structured-data drift
    # must be loud even when the run itself is intentionally incomplete).
    #
    # Records a strategy DERIVED (`hints["lineageDerived"]`: a retired code known only because its
    # successor's row names it) are left out: no page or row of their own was parsed, so a field one
    # lacks says nothing about extraction. Counting them failed every weekly mfr-gw-trade run once
    # GW's register gained retired codes with no old barcode, because that source requires 1.0.
    observed = [o for o in result.observations if not o.hints.get("lineageDerived")]
    if observed:
        for field_name, min_rate in sorted(contract.requiredFieldRates.items()):
            filled = sum(1 for observation in observed if getattr(observation, field_name, None))
            rate = filled / len(observed)
            if rate < min_rate:
                raise SourceContractError(
                    f"{descriptor.id}: field {field_name!r} fill rate {rate:.2f} below required {min_rate}",
                    {
                        "type": "field-fill-rate",
                        "source": descriptor.id,
                        "field": field_name,
                        "rate": rate,
                        "required": min_rate,
                    },
                )


def run_source(
    descriptor: SourceDescriptor,
    paths,
    context: AcquireContext,
    transport=None,
    sleep=None,
) -> SourceHealth:
    politeness = descriptor.politeness or {}
    configured_rps = politeness.get("rps", 0.5)
    timeout_seconds = float(politeness.get("timeoutSeconds", 30.0))
    # `sleep` is an optional pacing-injection seam (mirrors `transport`) -- `None` means "use
    # PoliteClient's own default (real time.sleep)"; tests inject a list-appending callable to
    # observe pacing decisions (e.g. a robots.txt Crawl-delay override) without a real wall-clock
    # wait. Threaded into every PoliteClient this function constructs -- both the robots.txt probe
    # client below and the strategy's real client.
    client_kwargs: dict[str, object] = {"timeout": timeout_seconds, "transport": transport}
    if sleep is not None:
        client_kwargs["sleep"] = sleep

    # `politeness.uaProfile: browser` swaps ONLY the identification string (see BROWSER_UA in
    # client.py) for origins whose WAF hard-403s any non-browser UA on public catalog endpoints
    # (live-verified per descriptor, documented inline there). Robots matching below deliberately
    # keeps using the canonical bot UA token: a robots.txt group written against generic browser
    # strings doesn't exist in practice, and evaluating OUR rules under the identity we'd rather
    # present would let the profile weaken robots compliance -- the bot token is the honest,
    # stricter match.
    if politeness.get("uaProfile") == "browser":
        client_kwargs["user_agent"] = BROWSER_UA
        client_kwargs["robots_user_agent"] = UA

    # --- Robots.txt preflight (acquire/robots.py) -- BEFORE the strategy runs, never after. ---
    # Skipped entirely when there's no baseUrl to check (curated/no-strategy sources never reach
    # here via cli.py, but direct callers -- e.g. this module's own tests -- may still construct a
    # baseUrl-less descriptor) or when the descriptor explicitly opts out via
    # `politeness.ignoreRobots: true` (see robots.py's module docstring + the two real committed
    # cases in mfr-gw-algolia.yaml / mfr-corvus-belli.yaml: baseUrl there is a marketing site, not
    # the actual Algolia/AppSync API host the strategy fetches from, so checking baseUrl's
    # robots.txt would be checking the wrong thing entirely). `policy` stays `None` in both skip
    # cases, so the strategy's client below is built with `robots=None` (no per-request checking)
    # -- exactly matching the intent of `ignoreRobots`/no-baseUrl.
    ignore_robots = bool(politeness.get("ignoreRobots", False))
    robots_stats: dict[str, float] = {}
    policy: RobotsPolicy | None = None
    effective_rps = configured_rps
    if descriptor.baseUrl is not None and not ignore_robots:
        # A bare, policy-less probe client -- fetching robots.txt itself must never be blocked by
        # the very policy it's about to produce. This is throwaway: it's used ONLY for this one
        # `fetch_policy` call, never passed to the strategy (fix wave 1, per-request robots
        # checking -- see client.py's `PoliteClient.__init__`).
        probe_client = PoliteClient(descriptor.baseUrl, rps=configured_rps, **client_kwargs)
        policy = fetch_policy(probe_client, descriptor.baseUrl)
        disallow = policy.disallowed_by(descriptor.baseUrl, UA)
        if disallow is not None:
            token, rule = disallow
            rule_detail = f" ({rule})" if rule else ""
            raise RobotsDisallowedError(
                f"{descriptor.id}: robots.txt at {descriptor.baseUrl} disallows "
                f"user-agent {token!r}{rule_detail}",
                {
                    "type": "robots-disallowed",
                    "source": descriptor.id,
                    "url": descriptor.baseUrl,
                    "userAgent": token,
                    "rule": rule,
                },
            )

        robots_delay = policy.crawl_delay(UA)
        if robots_delay is not None:
            configured_interval = 1.0 / configured_rps if configured_rps > 0 else 0.0
            if robots_delay > configured_interval:
                # robots.txt asks for slower pacing than the descriptor configured for itself --
                # honor the slower one (a descriptor's politeness.rps is a ceiling we impose on
                # ourselves, never a floor we're entitled to regardless of what the site asks for).
                robots_stats["robots_crawl_delay_applied"] = robots_delay
                effective_rps = 1.0 / robots_delay

    # The strategy's REAL client, constructed once, AFTER the robots.txt probe above (never
    # before -- so the probe fetch is always the one and only policy-less request) and WITH the
    # policy attached (`robots=policy`, `None` when skipped above): this is the structural
    # guarantee the base-URL preflight alone can't give -- `PoliteClient._request` now checks
    # EVERY request this client makes, not just `descriptor.baseUrl`, against the exact same
    # `RobotsPolicy` the preflight already fetched (no second robots.txt fetch).
    client = PoliteClient(
        descriptor.baseUrl, rps=effective_rps, robots=policy, deadline=context.deadline, **client_kwargs
    )

    cursor_store = CursorStore(paths.evidence_products)
    cursor = cursor_store.load(descriptor.id)

    # `paths.catalog_products` is always available (it's a property, not a filesystem check) --
    # every strategy call gets a context carrying it, not just barcode-db's. `replace` (never
    # mutating the caller's context in place) so a single AcquireContext instance reused across
    # every source in a run (cli.py builds one) is never surprised by another source's call.
    strategy_context = replace(
        context, catalog_dir=paths.catalog_products, snapshot_dir=paths.snapshots / descriptor.id
    )

    strategy = STRATEGIES[descriptor.strategy]
    result = strategy(descriptor, client, cursor, strategy_context)
    if robots_stats:
        result.stats.update(robots_stats)
    if client.unsent:
        result.stats["requests_out_of_time"] = client.unsent

    # Declared exclusions are applied BEFORE the contract, so every downstream number -- minCount,
    # requiredFieldRates, last_good_count -- measures the population this source actually keeps
    # rather than one inflated by rows we are about to throw away.
    excluded_keys = {f"{descriptor.id}:{suffix}" for suffix in descriptor.excludeKeys}
    if excluded_keys:
        kept = [obs for obs in result.observations if obs.key not in excluded_keys]
        result.stats["excluded_keys"] = len(result.observations) - len(kept)
        result.observations = kept

    # All contract checks run BEFORE any evidence or cursor write: a failed source must never
    # delete or decay existing evidence, it can only fail to refresh it. That includes the
    # sidecars, which are validated here and written only beside a successful `store.save`.
    _check_contract(descriptor, result, cursor)
    for name, sidecar in result.sidecars.items():
        validate_sidecar(name, sidecar)

    store = EvidenceStore(paths.evidence_products)
    # Every sidecar is folded with the file already on disk BEFORE anything is written: an
    # existing file the store cannot read (a UTF-8 BOM, a conflict marker) must fail the source
    # here, not after observations.jsonl has been rewritten and the rest left half-applied.
    prepared = {name: store.prepare_sidecar(descriptor.id, name, result.sidecars[name])
                for name in sorted(result.sidecars)}
    # An exclusion RETRACTS as well as prevents. Filtering the fresh list alone would leave a
    # previously-harvested copy sitting in observations.jsonl forever -- `save` rewrites whatever
    # `load` holds, and `mark_missed` only ever increments missStreak, so nothing else in this
    # pipeline can remove a record once written. Retracting here keeps the descriptor the single
    # source of truth: declare the key and the next run cleans up after itself, with no
    # accompanying hand-edit of the evidence file to remember or get wrong.
    if excluded_keys:
        result.stats["excluded_retracted"] = store.drop(descriptor.id, excluded_keys)

    if result.no_product:
        stored = store.load(descriptor.id)
        misread = {
            key
            for key, capture in result.no_product.items()
            if key in stored and stored[key].hints.get("archiveTimestamp") == capture
        }
        result.stats["misread_retracted"] = store.drop(descriptor.id, misread)

    seen_keys: set[str] = set()
    for observation in result.observations:
        fresh = observation.model_copy(update={"firstSeen": context.run_date, "lastSeen": context.run_date})
        store.upsert(descriptor.id, fresh)
        seen_keys.add(fresh.key)

    marked_missed = 0
    if result.full_sweep:
        marked_missed = store.mark_missed(descriptor.id, seen_keys | result.listed)

    # Observations, then sidecars, then the cursor: each file is replaced whole (`write_text_atomic`).
    store.save(descriptor.id)
    for name in sorted(prepared):
        written = store.commit_sidecar(prepared[name])
        stem = name.rsplit(".", 1)[0]
        for counter, value in written.items():
            result.stats[f"sidecar_{stem}_{counter}"] = value

    new_cursor = dict(result.cursor)
    new_cursor["last_run_date"] = context.run_date
    new_cursor["last_good_count"] = len(result.observations) if result.full_sweep else cursor.get("last_good_count")
    cursor_store.save(descriptor.id, new_cursor)

    return SourceHealth(
        source_id=descriptor.id,
        full_sweep=result.full_sweep,
        contract_ok=True,
        observation_count=len(result.observations),
        stats=result.stats,
        marked_missed=marked_missed,
    )
