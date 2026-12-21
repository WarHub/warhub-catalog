# tools/acquisition/tests/test_paint_repro.py
"""The paint harvest generator, whose OUTPUT is committed, checked against its committed INPUTS.

WHAT BREAKS WITHOUT THIS: data/paints/harvest/*.yaml is read by the C# tool as fact -- `--harvest`
fills blank ean/imageUrl/price on paint records. Nothing downstream re-derives it, so a file that
has drifted from the evidence it claims to project publishes a barcode, a photo or a price that no
committed source states any more, and it does it silently: PyYAML round-trips its own output, the
C# does an exact lookup, and paint-catalog-update.yml regenerates the files at the top of the run
without ever comparing them to what was committed. The drift is only visible as a surprise diff on
a PR nobody expected to touch data/paints.

The offline, deterministic generators of committed paint data -- they read only committed
evidence -- are gated by reproduction: data/catalog/set-contents has had this test since the
relation itself landed in c272aa2
(test_set_contents.py::test_the_committed_relation_is_reproducible_from_committed_inputs), and this
is the harvest's. (gen_paint_store_barcodes.py -> data/paints/stores and gen_paint_swatches.py ->
data/paints/swatches fetch through PoliteClient -- by hand, except the GW tiles, which
paint-catalog-update.yml refreshes weekly -- so they cannot be gated this way and are not. The
Citadel barcode bridge this module also gated until 2026-12-20 is retired: the GW brands are
built from their rosters.)

The harvest files were byte-identical to a regeneration when this landed (2026-08-11), so the test
landed green -- it exists to keep it that way.

IN-PROCESS, NOT SUBPROCESS, and that is not a style preference. The script takes its output path
from a module constant with no CLI override, so the subprocess shape test_set_contents.py uses
would write into the WORKING TREE -- a failing reproducibility gate would leave the tree dirty,
which is the opposite of what a gate should do (and on a generator whose additions are ratcheted
from its own prior output, a half-run tree is not trivially recoverable with `git checkout`).
Loading the script by path and redirecting the output constant writes only into tmp_path, and is
faster besides: no interpreter start, no re-import of the package.

Imported by path with a UNIQUE module name, like every other loader in this suite: the scripts are
not part of the installed package (they run standalone under `uv run --with pyyaml`), and
test_paint_harvest_gate.py, test_paint_harvest_price.py and friends each hold their own instance
of gen_paint_harvest.py with its own monkeypatched constants.
"""
import importlib.util
import shutil
import sys
from pathlib import Path

import pytest

REPO_ROOT = Path(__file__).resolve().parents[3]
HARVEST_SCRIPT = REPO_ROOT / "tools/acquisition/scripts/gen_paint_harvest.py"
HARVEST_DIR = REPO_ROOT / "data/paints/harvest"


def _load(script: Path, module_name: str):
    """Same skip guard as _require_repo_data() in test_repo_data.py and _load() in
    test_paint_harvest_gate.py: this package can be built and tested outside the monorepo (sdist),
    where neither the scripts nor data/ exist. Skip cleanly rather than fail."""
    if not script.exists():
        pytest.skip(f"{script.name} not present (package tested outside the monorepo)")
    spec = importlib.util.spec_from_file_location(module_name, script)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


def test_the_committed_harvest_is_reproducible_from_committed_evidence(tmp_path: Path) -> None:
    """The nine harvest files must still be what the committed evidence projects onto the catalog.

    They are a JOIN of two things that move independently: manufacturer observations under
    data/evidence/products/mfr-* (mostly one-off snapshot harvests run by hand; mfr-warmachine is
    harvested nightly by catalog-acquire) and data/paints/brands/*.yaml (written by
    paint-catalog-update, weekly). Either side can move without the harvest being regenerated, and then the file asserts
    an enrichment neither side supports -- a barcode or a price filed under a `{Name}|{Set}`
    identity that has since been renamed, retracted or re-coded.

    THE OUTPUT DIRECTORY IS SEEDED WITH THE COMMITTED FILES, NOT LEFT EMPTY, because
    `previous_addition_codes` reads OUT_DIR: an addition is a paint that exists NOWHERE but this
    file, so once the C# absorbs one, the bridge code-matches it and would emit it as enrich-only,
    and the next merge would drop it entirely. The ratchet re-emits prior additions to stop that.
    A real run therefore reads the committed file before overwriting it, and this reproduces that
    exactly. Measured 2026-08-11, a run against an EMPTY output directory instead changes 8 of the
    9 files and drops 883 of the 1,094 addition codes (ak-interactive 242, vallejo 220,
    green-stuff-world 168, scale75 59, reaper 56, army-painter 72, turbo-dork 40,
    monument-pro-acryl 26) -- so an unseeded comparison would fail on the ratchet rather than on
    drift, and prove nothing.

    Measured 2026-08-11: all 9 files byte-identical, 13 s for the regeneration.
    """
    if not HARVEST_DIR.exists():
        pytest.skip("data/paints/harvest/ not present")
    committed = sorted(HARVEST_DIR.glob("*.yaml"))
    if not committed:
        pytest.skip("no harvest files committed yet")

    harvest = _load(HARVEST_SCRIPT, "gen_paint_harvest_repro")
    fresh = tmp_path / "harvest"
    shutil.copytree(HARVEST_DIR, fresh)
    # Assigned rather than monkeypatched: this module object belongs to this test alone (unique
    # sys.modules name), so there is nothing to leak into.
    harvest.OUT_DIR = fresh
    harvest.main()

    # One-directional on purpose: the seeded copies mean a brand can only ever be ADDED here, and
    # that is the whole detectable case -- a brand whose evidence went away keeps its file, because
    # main() leaves an existing file untouched rather than deleting a harvest nothing can rebuild.
    extra = sorted({p.name for p in fresh.glob("*.yaml")} - {p.name for p in committed})
    assert not extra, (
        f"the generator emits brand files the tree does not carry: {extra} -- a paint source was "
        "acquired and nobody regenerated the harvest"
    )
    stale = [p.name for p in committed if p.read_bytes() != (fresh / p.name).read_bytes()]
    assert not stale, (
        f"committed harvest files are not reproducible from committed evidence: {stale}. "
        "Regenerate with `uv run --with pyyaml python tools/acquisition/scripts/gen_paint_harvest.py`."
    )
