"""Live smoke test: one real, budgeted acquire run against mfr-gw-webstore-paints.

Opt-in only (`@pytest.mark.live`, excluded by default via pyproject's `addopts = "-m 'not
live'"`). Run explicitly with `uv run pytest -m live -q tests/test_live_smoke_gw_webstore_paints.py`.
Makes real HTTP requests at the descriptor's own politeness (rps 0.5): ONE Algolia multi-query
POST for the whole roster, one buildId probe and `budget=2` detail fetches, all against a tmp data
dir so nothing here touches the repo's real evidence/cursor state.

What this is really guarding, and why it is worth a live test at all: what no fixture can catch
drifting. (1) GW's Next.js `buildId` ROTATES, and the only way to read it is the 404 page a
deliberately-invalid buildId returns -- if GW ever starts serving a buildId-less 404, every detail
fetch silently stops. (2) `_next/data` is reachable by plain httpx while every HTML route on the
same host is bot-walled; if that ever flips, this fails loudly here rather than degrading in
production. (3) The GW conventions the paint roster is built on: the `Tone Pro: <group> <tone>`
names, the description's "supplied in a 12ml pot" sentence and the ROW/JUC code pairs in tile
names. Each is GW's habit, not a contract, and a change shows up here first.
"""
from pathlib import Path

import pytest

from warhub_acquisition.acquire.runner import AcquireContext, load_mappings, run_source
from warhub_acquisition.evidence.store import EvidenceStore
from warhub_acquisition.models.descriptor import load_descriptors
from warhub_acquisition.resolve.resolver import DataPaths
from warhub_acquisition.taxonomy import Taxonomy

REPO_DATA = Path(__file__).resolve().parents[3] / "data"
SOURCE_ID = "mfr-gw-webstore-paints"


@pytest.mark.live
def test_live_gw_webstore_paints_budgeted_acquire_yields_coded_paints(tmp_path: Path) -> None:
    if not REPO_DATA.exists():
        pytest.skip("no repo data directory found (package built/tested outside the monorepo)")

    import warhub_acquisition.acquire.strategies  # noqa: F401  (registers the strategy)

    repo_paths = DataPaths(REPO_DATA)
    descriptor = load_descriptors(repo_paths.sources)[SOURCE_ID]
    context = AcquireContext(
        taxonomy=Taxonomy.load(repo_paths.taxonomy),
        mappings=load_mappings(repo_paths.mappings),
        run_date="2026-12-19",
        budget=2,
    )

    tmp_paths = DataPaths(tmp_path)  # real network, but evidence/cursor land in a tmp dir
    health = run_source(descriptor, tmp_paths, context)

    # The roster is never budgeted: a budgeted run still enumerates the full paint population,
    # and that alone makes it a full sweep -- GW's census counted what the roster returned.
    assert health.observation_count >= descriptor.contract.minCount
    assert health.full_sweep is True
    assert health.stats["facet_mismatches"] == 0

    observations = list(EvidenceStore(tmp_paths.evidence_products).load(SOURCE_ID).values())

    # Every paint carries GW's own 11-digit product code: the roster's join to the trade sheets.
    assert all(o.sku and o.sku.isdigit() and len(o.sku) == 11 for o in observations)
    assert all(o.hints.get("category") == "paint" for o in observations)
    assert all(o.hints.get("listingKey") for o in observations)
    # A tile on all but a handful: the descriptor's imageUrl rate (0.98; 477 of 477 on 2026-12-19).
    assert len([o for o in observations if o.imageUrl]) >= 0.98 * len(observations)

    # Ranges come from GW's own paintType facet, listed on every row. Base/Layer/Contrast are its
    # largest and have existed for the whole life of the line; Tone Pro is its newest (2026-10-24).
    assert all(o.hints.get("lines") for o in observations)
    lines = {line for o in observations for line in o.hints["lines"]}
    assert {"Base", "Layer", "Contrast", "Tone Pro"} <= lines

    # Sizes: the description and the tile name speak for most paints, the spec block for a few.
    # Measured 442/477 (92.7%) with no detail on 2026-12-19, so 80% catches a real collapse (a
    # description rewrite, a CDN naming change) without tripping on GW retiring a few paints.
    with_volume = [o for o in observations if o.hints.get("volumeMl")]
    assert len(with_volume) >= 0.8 * len(observations)

    # Tone Pro: every pot names its group and tone, and every one is a 12ml pot (150/150 on
    # 2026-12-19, as GW announced the range).
    tone_pro = [o for o in observations if o.name.startswith("Tone Pro:")]
    assert tone_pro
    assert all(o.hints.get("toneGroup") and o.hints.get("tone") in range(1, 6) for o in tone_pro)
    assert all(o.hints.get("volumeMl") == 12 for o in tone_pro)

    # Tile code pairs: 289/477 (60.6%) on 2026-12-19. Colour families: 470/477, absent only on the
    # colourless media and varnishes.
    assert len([o for o in observations if o.hints.get("imageCodes")]) >= 0.5 * len(observations)
    assert len([o for o in observations if o.hints.get("colourFamily")]) >= 0.9 * len(observations)

    # The buildId probe worked and the budgeted detail fetches landed: `launchDate` exists ONLY on
    # the _next/data record, so its presence proves the rotating buildId was discovered live.
    assert [o for o in observations if o.hints.get("launchDate")]
