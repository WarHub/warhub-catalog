"""gen_paint_swatches.py `type: gw-tiles`, driven end to end over a synthetic world.

The world: a Warhammer Colour roster (12 Base relabels of Citadel releases, a new Base, a Tone Pro
pot, Contrast and Dry releases, a colourless medium, a set with no layout, a release with no image),
the Citadel archive holding the relabel partners' hexes, synthetic tiles drawn in GW's template, and
a fake client serving them. The script runs in-process (loaded by path under a unique module name,
like test_paint_repro.py) with every output path redirected into tmp_path, so nothing here can
touch the working tree.

Needs the `swatch` extra (Pillow draws and decodes the tiles); skips without it.
"""
import hashlib
import importlib.util
import io
import struct
import sys
import zlib
from pathlib import Path
from types import SimpleNamespace

import pytest
import yaml

pytest.importorskip("PIL")
from PIL import Image, ImageDraw  # noqa: E402

from warhub_acquisition.acquire.client import FetchError  # noqa: E402
from warhub_acquisition.swatch.colour import rgb_to_hex  # noqa: E402
from warhub_acquisition.swatch.gw_tile import MAX_TILE_PIXELS, NOMINAL_TILE, PROFILE_POSITIONS, GwTilesSpec  # noqa: E402

REPO_ROOT = Path(__file__).resolve().parents[3]
SCRIPT = REPO_ROOT / "tools/acquisition/scripts/gen_paint_swatches.py"
BRAND = "warhammer-colour"


def _load(name: str):
    if not SCRIPT.exists():
        pytest.skip("gen_paint_swatches.py not present (package tested outside the monorepo)")
    spec = importlib.util.spec_from_file_location(name, SCRIPT)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


# --- tiles ----------------------------------------------------------------------------------------


def _tile(*, fill=None, column=None, numeral=False):
    w, h = 920, 950
    im = Image.new("RGB", (w, h), (255, 255, 255))
    d = ImageDraw.Draw(im)
    x0, y0 = round(w * NOMINAL_TILE.x0), round(h * NOMINAL_TILE.y0)
    x1, y1 = round(w * NOMINAL_TILE.x1) - 1, round(h * NOMINAL_TILE.y1) - 1
    tw, th = x1 - x0 + 1, y1 - y0 + 1
    if fill is not None:
        d.rectangle((x0, y0, x1, y1), fill=fill)
    else:
        for x in range(x0, x1 + 1):
            d.line((x, y0, x, y1), fill=column((x - x0 + 0.5) / tw))
    d.rectangle((x0, y0, x1, y1), outline=(0, 0, 0))
    d.rounded_rectangle((x0 + round(tw * 0.80), y0 + round(th * 0.75), x0 + round(tw * 0.95), y0 + round(th * 0.96)),
                        radius=20, outline=(255, 255, 255), width=3)
    if numeral:
        d.rectangle((x0 + round(tw * 0.85), y0 + round(th * 0.80), x0 + round(tw * 0.90), y0 + round(th * 0.92)), fill=(255, 255, 255))
        d.rectangle((x0 + round(tw * 0.03), y0 + round(th * 0.92), x0 + round(tw * 0.13), y0 + round(th * 0.98)), fill=(255, 255, 255))
    return im


def _png(im) -> bytes:
    buf = io.BytesIO()
    im.save(buf, "PNG")
    return buf.getvalue()


def _jpeg(im) -> bytes:
    buf = io.BytesIO()
    im.save(buf, "JPEG", quality=95, subsampling=0)
    return buf.getvalue()


def _png_header(width: int, height: int) -> bytes:
    """A PNG that declares `width` x `height` but carries almost no pixel data: Pillow reads the
    size from the header alone, which is all a decompression bomb needs."""
    def chunk(kind: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)

    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(b"\x00" * 64)) + chunk(b"IEND", b""))


def _svg(hex_value: str, clip: str = "pot") -> bytes:
    """GW's Dry/Spray tile template: Dry paints through the `pot` clip path, Spray through `spray`."""
    return (
        '<svg viewBox="-1 0 52 62" xmlns="http://www.w3.org/2000/svg"><defs>'
        '<clipPath id="pot"><path d="M0 0H50V62H0z"/></clipPath><clipPath id="spray"><path d="M5 0H43V60H5z"/></clipPath>'
        f'</defs><g fill="" clip-path="url(#{clip})"><rect height="100%" width="100%" fill="{hex_value}"/></g>'
        '<g fill="#292929"><path d="M0 0h3v3H0z"/></g></svg>'
    ).encode()


def _lerp(a, b, t):
    return tuple(round(x + (y - x) * t) for x, y in zip(a, b))


def _contrast(dark, light):
    return lambda fx: dark if fx <= 0.38 else _lerp(dark, light, (fx - 0.38) / 0.62)


# --- the world ------------------------------------------------------------------------------------

BASE_REFS = [(40 + 15 * i, 80 + 10 * i, 170 - 10 * i) for i in range(12)]
# The committed config's groups (data/paints/swatch-sources.yaml): every flat set on Base + Layer.
FLAT_GROUPS = {s: ["Base", "Layer"] for s in ("Base", "Layer", "Air", "Technical", "Tone Pro")}
CONTRAST = [((150, 10, 12), (210, 130, 130)), ((20, 60, 140), (150, 190, 230)), ((30, 110, 40), (160, 210, 170))]


def _release(key, name, set_name, *, url=None, code=None, partner=True, **extra):
    release = {"releaseKey": key, "lineage": key.split("/")[0], "name": name, "set": set_name, "status": "current"}
    if code:
        release["productCode"] = code
        release["skus"] = [{"code": code, "region": "ROW", "listed": True}]
    if url:
        release["imageUrl"] = url
    if partner:
        release["supersedes"] = [{"brandSlug": "citadel-colour", "releaseKey": key, "reason": "relabel"}]
    release.update(extra)
    return release


class World:
    """Paths, payloads and the script module for one test."""

    def __init__(self, tmp_path: Path, base_shift=(2, -1, 1)):
        self.tmp = tmp_path
        self.module = _load(f"gen_paint_swatches_gw_{tmp_path.name}")
        for name in ("brands", "swatches", "review", "rosters"):
            (tmp_path / name).mkdir()
        self.module.BRANDS_DIR = tmp_path / "brands"
        self.module.OUT_DIR = tmp_path / "swatches"
        self.module.REVIEW_DIR = tmp_path / "review"
        self.roster_path = tmp_path / "rosters" / f"{BRAND}.yaml"
        self.config = tmp_path / "swatch-sources.yaml"
        self.config.write_text(yaml.safe_dump({BRAND: {"rps": 0, "charts": [{
            "id": "gw-tiles", "type": "gw-tiles", "roster": str(self.roster_path),
            "layouts": {"Base": "flat", "Layer": "flat", "Air": "flat", "Tone Pro": "flat", "Technical": "flat",
                        "Contrast": "horizontal", "Shade": "vertical", "Dry": "svg", "Spray": "svg"},
            "calibrateWith": FLAT_GROUPS,
            "gate": {"median": 2.5, "p90": 5.0, "minN": 10},
        }]}}), encoding="utf-8", newline="\n")

        self.payloads: dict[str, bytes] = {}
        releases = []
        citadel = []
        for i, ref in enumerate(BASE_REFS):
            key = f"gw:21-{i + 1:02d}/base/12ml"
            url = f"https://tiles.test/base-{i + 1}.png"
            tile = _tile(fill=tuple(c + s for c, s in zip(ref, base_shift)))
            # one JPEG among them, to exercise the JPEG path as well as PNG
            self.payloads[url] = _jpeg(tile) if i == 0 else _png(tile)
            releases.append(_release(key, f"Base {i + 1}", "Base", url=url, code=f"9918995{i + 1:04d}"))
            citadel.append({"name": f"Base {i + 1}", "releaseKey": key, "details": {"set": "Base", "hex": rgb_to_hex(ref)}})
        self.payloads["https://tiles.test/base-new.png"] = _png(_tile(fill=(10, 200, 30)))
        releases.append(_release("gw:21-50/base/12ml", "New Base", "Base", url="https://tiles.test/base-new.png",
                                 code="99189950500", partner=False))
        self.payloads["https://tiles.test/tone-pro.jpg"] = _png(_tile(fill=(117, 17, 27), numeral=True))
        releases.append(_release("gw:20-01/tone-pro/12ml", "Carmine Blades 3", "Tone Pro", url="https://tiles.test/tone-pro.jpg",
                                 code="99189961278", partner=False, colourGroup="Carmine Blades", tone=3))
        for i, (dark, light) in enumerate(CONTRAST):
            key = f"gw:29-{i + 1:02d}/contrast/18ml"
            url = f"https://tiles.test/contrast-{i + 1}.png"
            self.payloads[url] = _png(_tile(column=_contrast(dark, light)))
            releases.append(_release(key, f"Contrast {i + 1}", "Contrast", url=url, code=f"9918996{i + 1:04d}"))
            citadel.append({"name": f"Contrast {i + 1}", "releaseKey": key,
                            "details": {"set": "Contrast", "hex": rgb_to_hex(tuple(max(0, c - 12) for c in dark))}})
        self.payloads["https://tiles.test/contrast-new.png"] = _png(_tile(column=_contrast((170, 46, 57), (213, 148, 154))))
        releases.append(_release("gw:29-67/contrast/18ml", "Baal Red", "Contrast", url="https://tiles.test/contrast-new.png",
                                 code="99189960259", partner=False))
        self.payloads["https://tiles.test/dry-1.svg"] = _svg("#FFF55A")
        releases.append(_release("gw:23-01/dry/12ml", "Hexos Palesun", "Dry", url="https://tiles.test/dry-1.svg", code="99189952001"))
        citadel.append({"name": "Hexos Palesun", "releaseKey": "gw:23-01/dry/12ml", "details": {"set": "Dry", "hex": "#FFF55A"}})
        self.payloads["https://tiles.test/dry-new.svg"] = _svg("#888888")
        releases.append(_release("gw:23-50/dry/12ml", "New Dry", "Dry", url="https://tiles.test/dry-new.svg", code="99100092350",
                                 partner=False))
        releases.append(_release("gw:27-90/technical/24ml", "Lahmian Medium", "Technical", url="https://tiles.test/medium.png",
                                 code="99100092790", partner=False, colourless=True))
        releases.append(_release("gw:30-01/texture/24ml", "Stirland Mud", "Texture", url="https://tiles.test/texture.png",
                                 code="99100093001", partner=False))
        releases.append(_release("gw:21-60/base/12ml", "Unlisted Base", "Base", code="99189950600", partner=False))
        self.releases = releases
        self.write_roster()
        self.citadel = citadel
        self.write_archive("citadel-colour", citadel)

    def write_roster(self) -> None:
        self.roster_path.write_text(yaml.safe_dump({"brand": "Warhammer Colour", "brandSlug": BRAND,
                                                    "releases": sorted(self.releases, key=lambda r: r["releaseKey"])}),
                                    encoding="utf-8", newline="\n")

    def write_archive(self, slug: str, paints: list[dict]) -> None:
        (self.tmp / "brands" / f"{slug}.yaml").write_text(
            yaml.safe_dump({"brand": slug, "brandSlug": slug, "paints": paints}), encoding="utf-8", newline="\n")

    def run(self, *extra: str, client=None) -> "FakeClient":
        client = client if client is not None else FakeClient(self.payloads)
        self.module.main([BRAND, "--config", str(self.config), *extra], client_factory=lambda cfg: client)
        return client

    @property
    def out(self) -> Path:
        return self.tmp / "swatches" / f"{BRAND}.yaml"

    def entries(self) -> dict:
        return yaml.safe_load(self.out.read_text(encoding="utf-8"))[BRAND]

    def report(self) -> dict:
        return yaml.safe_load((self.tmp / "review" / f"{BRAND}-gw-tiles-calibration.yaml").read_text(encoding="utf-8"))


class FakeClient:
    def __init__(self, payloads: dict[str, bytes]):
        self.payloads = payloads
        self.calls: list[str] = []

    def get_response(self, url: str):
        self.calls.append(url)
        if url not in self.payloads:
            raise FetchError(url, 404)
        return SimpleNamespace(content=self.payloads[url])


@pytest.fixture
def world(tmp_path: Path) -> World:
    return World(tmp_path)


# --- tests ------------------------------------------------------------------------------------------


def test_first_run_measures_calibrates_and_fills_only_where_allowed(world: World) -> None:
    client = world.run()
    entries = world.entries()
    # Not fetched: the colourless medium, the set without a layout, the release without an image.
    assert "https://tiles.test/medium.png" not in client.calls
    assert "https://tiles.test/texture.png" not in client.calls
    assert len(client.calls) == len(set(client.calls)) == 12 + 1 + 1 + 4 + 2
    assert set(entries) == {f"release:{r['releaseKey']}" for r in world.releases
                            if r.get("imageUrl") and not r.get("colourless") and r["set"] != "Texture"}

    relabel = entries["release:gw:21-03/base/12ml"]
    assert "hex" not in relabel  # its Citadel partner holds a hex; the paint tool shares it
    assert relabel["sample"] == rgb_to_hex(tuple(c + s for c, s in zip(BASE_REFS[2], (2, -1, 1))))
    assert relabel["method"] == "gw-tile" and relabel["layout"] == "flat" and relabel["chart"] == "gw-tiles"
    assert relabel["code"] == "99189950003"
    assert relabel["imageUrl"] == "https://tiles.test/base-3.png"
    assert relabel["sourceSha256"] == hashlib.sha256(world.payloads["https://tiles.test/base-3.png"]).hexdigest()

    new_base = entries["release:gw:21-50/base/12ml"]
    assert new_base["hex"] == new_base["sample"] == "#0AC81E"  # Base calibrates (n=12) and passes
    tone_pro = entries["release:gw:20-01/tone-pro/12ml"]
    assert tone_pro["hex"] == tone_pro["sample"] == "#75111B"  # no references: gated on Base/Layer

    contrast = entries["release:gw:29-67/contrast/18ml"]
    assert "hex" not in contrast  # n=3 < 10
    assert contrast["layout"] == "horizontal"
    assert contrast["gradient"]["axis"] == "horizontal" and len(contrast["gradient"]["stops"]) == 5
    assert contrast["position"] in PROFILE_POSITIONS and contrast["sample"].startswith("#")

    dry = entries["release:gw:23-01/dry/12ml"]
    assert dry["method"] == "svg-fill" and dry["layout"] == "svg" and dry["sample"] == "#FFF55A" and "hex" not in dry
    assert "hex" not in entries["release:gw:23-50/dry/12ml"]  # exact, but Dry has n=1

    report = world.report()
    sets = report["sets"]
    assert sets["Base"]["passed"] is True and sets["Base"]["n"] == 12 and sets["Base"]["hexFilled"] == 1
    assert sets["Base"]["median"] <= 2.5
    assert sets["Tone Pro"]["calibratedOn"] == ["Base", "Layer"] and sets["Tone Pro"]["passed"] is True
    assert sets["Tone Pro"]["own"] == {"n": 0}  # it borrows the flat fit and has no reference of its own
    assert sets["Base"]["calibratedOn"] == ["Base", "Layer"] and sets["Base"]["own"]["n"] == 12
    assert "own" not in sets["Contrast"]  # calibrates on itself
    assert sets["Contrast"]["passed"] is False and sets["Contrast"]["reason"] == "n=3 < 10"
    assert sets["Contrast"]["position"] == contrast["position"]
    assert len(sets["Contrast"]["curve"]) == len(PROFILE_POSITIONS)
    assert sets["Dry"]["reason"] == "n=1 < 10" and sets["Dry"]["rows"][0]["dE00"] == 0.0
    assert report["colourless"] == 1 and report["unconfiguredSets"] == {"Texture": 1} and report["withoutImage"] == 1
    rows = sets["Base"]["rows"]
    assert [r.get("dE00", -1) for r in rows] == sorted((r.get("dE00", -1) for r in rows), reverse=True)  # worst first
    for set_name in ("base", "tone-pro", "contrast", "dry"):
        assert (world.tmp / "review" / f"{BRAND}-gw-tiles-{set_name}.jpg").exists()
    assert world.out.read_text(encoding="utf-8").startswith("# GENERATED")


def test_a_second_run_fetches_nothing_and_writes_the_same_bytes(world: World) -> None:
    world.run()
    first = world.out.read_bytes()
    report = (world.tmp / "review" / f"{BRAND}-gw-tiles-calibration.yaml").read_bytes()
    client = world.run()
    assert client.calls == []  # every committed entry already records the same imageUrl
    assert world.out.read_bytes() == first
    second = world.report()
    assert second["reused"] == 20 and second["fetched"] == 0
    # The calibration is recomputed from the committed stops and samples, so it is the same...
    before = yaml.safe_load(report)["sets"]
    for set_name in ("Base", "Contrast", "Dry", "Tone Pro"):
        for field in ("n", "median", "p90", "max", "position", "passed", "curve"):
            assert second["sets"][set_name].get(field) == before[set_name].get(field), (set_name, field)
    # ...and the one hex the first run filled is now carried, not filled again.
    new_base = next(r for r in second["sets"]["Base"]["rows"] if r["releaseKey"] == "gw:21-50/base/12ml")
    assert new_base["hex"].startswith("kept")
    assert (second["sets"]["Base"]["hexFilled"], second["sets"]["Base"]["hexKept"]) == (0, 1)
    # --refetch downloads again and still lands on the same bytes.
    client = world.run("--refetch")
    assert len(client.calls) == 20
    assert world.out.read_bytes() == first


def test_fills_are_sticky_and_never_calibrate_themselves(world: World) -> None:
    world.run()
    filled = world.entries()["release:gw:21-50/base/12ml"]["hex"]
    # The paint tool applies the fill: the Warhammer archive now holds it on the release's record.
    world.write_archive(BRAND, [{"name": "New Base", "releaseKey": "gw:21-50/base/12ml", "details": {"set": "Base", "hex": filled}}])
    world.run()
    assert world.entries()["release:gw:21-50/base/12ml"]["hex"] == filled
    base = world.report()["sets"]["Base"]
    assert base["n"] == 12 and base["hexKept"] == 1  # the own fill is not a 13th reference
    row = next(r for r in base["rows"] if r["releaseKey"] == "gw:21-50/base/12ml")
    assert "own fill" in row["referenceFrom"] and row["hex"].startswith("kept")
    # A genuine hex on the record (an override, say) IS a reference, and it outranks the old fill.
    world.write_archive(BRAND, [{"name": "New Base", "releaseKey": "gw:21-50/base/12ml", "details": {"set": "Base", "hex": "#0BC71F"}}])
    world.run()
    assert world.report()["sets"]["Base"]["n"] == 13
    assert "hex" not in world.entries()["release:gw:21-50/base/12ml"]


def _new_base(hex_value: str, basis: str | None = None) -> dict:
    details = {"set": "Base", "hex": hex_value}
    if basis:
        details["hexBasis"] = basis
    return {"name": "New Base", "releaseKey": "gw:21-50/base/12ml", "details": details}


@pytest.mark.parametrize("basis", ["gw-tile", "svg-fill"])
def test_a_hex_based_on_our_own_method_is_our_fill_whatever_its_value(world: World, basis: str) -> None:
    world.run()
    filled = world.entries()["release:gw:21-50/base/12ml"]["hex"]
    # The archive says the paint tool filled this hex from our entry; its value no longer matches the
    # entry's (the value comparison alone would take it for a genuine reference).
    world.write_archive(BRAND, [_new_base("#0BC71F", basis)])
    world.run()
    base = world.report()["sets"]["Base"]
    assert base["n"] == 12  # not a 13th reference
    assert world.entries()["release:gw:21-50/base/12ml"]["hex"] == filled  # and it does not block the sticky hex
    row = _row(world, "Base", "gw:21-50/base/12ml")
    assert row["referenceFrom"] == f"archive, hexBasis {basis} (own fill: not a reference)"
    assert row["hex"].startswith("kept")


@pytest.mark.parametrize("basis", ["chart", "override"])
def test_a_chart_or_override_hex_is_a_reference_even_at_our_value(world: World, basis: str) -> None:
    world.run()
    filled = world.entries()["release:gw:21-50/base/12ml"]["hex"]
    # The same value as our fill, but a chart or an override set it: a reference (the value
    # comparison alone would take it for our own fill and keep emitting ours over it).
    world.write_archive(BRAND, [_new_base(filled, basis)])
    world.run()
    assert world.report()["sets"]["Base"]["n"] == 13
    assert "hex" not in world.entries()["release:gw:21-50/base/12ml"]
    row = _row(world, "Base", "gw:21-50/base/12ml")
    assert row["referenceFrom"] == f"archive, hexBasis {basis}"
    assert row["hex"] == "not filled: reference hex present (archive)"


def test_an_own_fill_whose_entry_lost_its_hex_is_not_laundered_into_a_reference(world: World) -> None:
    world.run()
    filled = world.entries()["release:gw:21-50/base/12ml"]["hex"]
    committed = yaml.safe_load(world.out.read_text(encoding="utf-8"))
    del committed[BRAND]["release:gw:21-50/base/12ml"]["hex"]  # pruned by hand
    world.out.write_text(yaml.safe_dump(committed), encoding="utf-8", newline="\n")
    world.write_archive(BRAND, [_new_base(filled, "gw-tile")])
    world.run()
    assert world.report()["sets"]["Base"]["n"] == 12
    assert "hex" not in world.entries()["release:gw:21-50/base/12ml"]
    assert _row(world, "Base", "gw:21-50/base/12ml")["hex"] == "not filled: the archive already holds our earlier fill (archive)"
    # Without hexBasis only the value comparison is left, and with no entry carrying the fill it
    # cannot see the hex as ours: this is the fallback's limit, and why the archive records a basis.
    world.write_archive(BRAND, [_new_base(filled)])
    world.run()
    assert world.report()["sets"]["Base"]["n"] == 13


def test_a_partners_genuine_colour_outranks_our_fill_on_the_own_record(world: World) -> None:
    world.citadel[4]["details"].pop("hex")
    world.write_archive("citadel-colour", world.citadel)
    world.run()
    filled = world.entries()["release:gw:21-05/base/12ml"]["hex"]
    assert world.report()["sets"]["Base"]["n"] == 11
    # The paint tool applies the fill to the Warhammer record; later the Citadel partner gains a
    # colour of its own. The own record (ours) is found first, but the partner's colour decides.
    world.write_archive(BRAND, [{"name": "Base 5", "releaseKey": "gw:21-05/base/12ml",
                                 "details": {"set": "Base", "hex": filled, "hexBasis": "gw-tile"}}])
    world.citadel[4]["details"]["hex"] = "#123456"
    world.write_archive("citadel-colour", world.citadel)
    world.run()
    assert "hex" not in world.entries()["release:gw:21-05/base/12ml"]
    row = _row(world, "Base", "gw:21-05/base/12ml")
    assert row["referenceFrom"] == "relabel:citadel-colour" and row["reference"] == "#123456"
    assert row["hex"] == "not filled: reference hex present (relabel:citadel-colour)"
    assert world.report()["sets"]["Base"]["n"] == 12  # the partner's colour is a reference


def test_an_unknown_hex_basis_stops_the_run(world: World) -> None:
    world.write_archive(BRAND, [_new_base("#0BC71F", "estimated")])
    with pytest.raises(SystemExit, match="hexBasis 'estimated'"):
        world.run()


def test_a_relabel_partners_own_colour_is_never_overwritten(world: World) -> None:
    # A Citadel record without a hex: its Warhammer relabel is filled from its own tile...
    world.citadel[4]["details"].pop("hex")
    world.write_archive("citadel-colour", world.citadel)
    world.run()
    assert world.entries()["release:gw:21-05/base/12ml"]["hex"] == world.entries()["release:gw:21-05/base/12ml"]["sample"]
    # ...and when the partner later gains a colour of its own, the fill gives way to it.
    world.citadel[4]["details"]["hex"] = "#123456"
    world.write_archive("citadel-colour", world.citadel)
    world.run()
    entry = world.entries()["release:gw:21-05/base/12ml"]
    assert "hex" not in entry
    row = next(r for r in world.report()["sets"]["Base"]["rows"] if r["releaseKey"] == "gw:21-05/base/12ml")
    assert row["referenceFrom"] == "relabel:citadel-colour" and row["hex"].startswith("not filled: reference hex present")


def test_ratchet_follows_the_roster_and_refetches_a_changed_image(world: World) -> None:
    world.run()
    world.releases = [r for r in world.releases if r["releaseKey"] != "gw:21-12/base/12ml"]
    changed = next(r for r in world.releases if r["releaseKey"] == "gw:21-11/base/12ml")
    changed["imageUrl"] = "https://tiles.test/base-11-v2.png"
    world.payloads[changed["imageUrl"]] = _png(_tile(fill=(201, 181, 61)))
    world.write_roster()
    client = world.run()
    assert client.calls == ["https://tiles.test/base-11-v2.png"]
    entries = world.entries()
    assert "release:gw:21-12/base/12ml" not in entries  # its release left the roster
    assert entries["release:gw:21-11/base/12ml"]["sample"] == "#C9B53D"
    assert entries["release:gw:21-11/base/12ml"]["imageUrl"] == "https://tiles.test/base-11-v2.png"


def test_a_release_turned_colourless_loses_its_entry(world: World) -> None:
    world.run()
    assert world.entries()["release:gw:21-50/base/12ml"]["hex"]
    next(r for r in world.releases if r["releaseKey"] == "gw:21-50/base/12ml")["colourless"] = True
    world.write_roster()
    world.run()
    assert "release:gw:21-50/base/12ml" not in world.entries()  # a medium's stale colour is not carried
    assert world.report()["colourless"] == 2


def test_a_failed_or_refused_fetch_keeps_the_committed_measurement(world: World) -> None:
    world.run()
    before = world.entries()
    for key, url, payload in (("gw:21-01/base/12ml", "https://tiles.test/gone.png", None),
                              ("gw:21-02/base/12ml", "https://tiles.test/error-page.png", b"<!DOCTYPE html><html>500</html>")):
        release = next(r for r in world.releases if r["releaseKey"] == key)
        release["imageUrl"] = url
        if payload is not None:
            world.payloads[url] = payload
    world.write_roster()
    world.run()
    after = world.entries()
    assert after["release:gw:21-01/base/12ml"] == before["release:gw:21-01/base/12ml"]
    assert after["release:gw:21-02/base/12ml"] == before["release:gw:21-02/base/12ml"]
    unusable = "\n".join(world.report()["unusable"])
    assert "gw:21-01/base/12ml: tile unavailable" in unusable
    assert "gw:21-02/base/12ml: tile refused -- unrecognised content" in unusable


@pytest.mark.parametrize(
    ("payload", "expected"),
    [
        # Past Pillow's error threshold (179 M px): DecompressionBombError, which is not an OSError.
        (_png_header(20000, 20000), "unreadable png (DecompressionBombError: "),
        # Between Pillow's warning (89.5 M px) and error thresholds: the warning is promoted.
        (_png_header(9500, 9500), "unreadable png (DecompressionBombWarning: "),
        # Below Pillow's thresholds but one pixel row past ours: refused from the header, undecoded.
        (_png_header(7360, MAX_TILE_PIXELS // 7360 + 1), "png too large for a tile (7360x7601 > 55936000 pixels)"),
        # A normal-sized header whose pixel data is cut off: the decoder's own OSError.
        (_png_header(1840, 1900), "unreadable png (OSError: "),
    ],
    ids=["bomb-error", "bomb-warning", "over-the-cap", "truncated"],
)
def test_an_undecodable_raster_is_a_refusal_not_a_crash(world: World, payload: bytes, expected: str) -> None:
    spec = GwTilesSpec(chart_id="gw-tiles", roster="r.yaml", layouts={"Base": "flat"})
    result = world.module._measure_payload(payload, "flat", spec)
    assert isinstance(result, str) and result.startswith(expected), result


def test_a_decompression_bomb_among_the_tiles_does_not_stop_the_run(world: World) -> None:
    world.run()
    before = world.entries()
    bomb = next(r for r in world.releases if r["releaseKey"] == "gw:21-02/base/12ml")
    bomb["imageUrl"] = "https://tiles.test/base-2-v2.png"
    world.payloads[bomb["imageUrl"]] = _png_header(20000, 20000)
    good = next(r for r in world.releases if r["releaseKey"] == "gw:21-11/base/12ml")
    good["imageUrl"] = "https://tiles.test/base-11-v2.png"
    world.payloads[good["imageUrl"]] = _png(_tile(fill=(201, 181, 61)))
    world.write_roster()
    world.run()  # aborted with DecompressionBombError before 2026-12-20, writing nothing
    after = world.entries()
    assert after["release:gw:21-02/base/12ml"] == before["release:gw:21-02/base/12ml"]  # committed measurement kept
    assert after["release:gw:21-11/base/12ml"]["sample"] == "#C9B53D"  # the good tile of the same run is written
    assert after["release:gw:21-11/base/12ml"]["imageUrl"] == "https://tiles.test/base-11-v2.png"
    unusable = "\n".join(world.report()["unusable"])
    assert "gw:21-02/base/12ml: tile refused -- unreadable png (DecompressionBombError: " in unusable


def _add_svg_references(world: World) -> None:
    """Five more Dry relabels (six with Hexos Palesun) and five Spray relabels, each tile's fill
    exactly its partner's archive hex, plus a new Spray without one: neither range alone reaches
    minN 10, together they hold 11 references."""
    for i in range(2, 7):
        key, url, fill = f"gw:23-{i:02d}/dry/12ml", f"https://tiles.test/dry-{i}.svg", f"#{40 * i:02X}{200 - 20 * i:02X}50"
        world.payloads[url] = _svg(fill)
        world.releases.append(_release(key, f"Dry {i}", "Dry", url=url, code=f"991899520{i:02d}"))
        world.citadel.append({"name": f"Dry {i}", "releaseKey": key, "details": {"set": "Dry", "hex": fill}})
    for i in range(1, 6):
        key, url, fill = f"gw:62-{i:02d}/spray/400ml", f"https://tiles.test/spray-{i}.svg", f"#{30 * i:02X}20{250 - 30 * i:02X}"
        world.payloads[url] = _svg(fill, clip="spray")
        world.releases.append(_release(key, f"Spray {i}", "Spray", url=url, code=f"991899991{i:02d}"))
        world.citadel.append({"name": f"Spray {i}", "releaseKey": key, "details": {"set": "Spray", "hex": fill}})
    world.payloads["https://tiles.test/spray-new.svg"] = _svg("#3A5F0B", clip="spray")
    world.releases.append(_release("gw:62-50/spray/400ml", "New Spray", "Spray", url="https://tiles.test/spray-new.svg",
                                   code="99189999150", partner=False))
    world.write_roster()
    world.write_archive("citadel-colour", world.citadel)


def test_dry_and_spray_calibrate_as_one_svg_group(world: World) -> None:
    _add_svg_references(world)
    world.run()
    sets = world.report()["sets"]
    for set_name, own in (("Dry", 6), ("Spray", 5)):
        block = sets[set_name]
        assert block["calibratedOn"] == ["Dry", "Spray"] and block["n"] == 11 and block["passed"] is True, set_name
        assert block["own"] == {"n": own, "median": 0.0, "p90": 0.0, "max": 0.0}
    entries = world.entries()
    assert entries["release:gw:23-50/dry/12ml"]["hex"] == "#888888"  # n=6 alone would refuse it
    assert entries["release:gw:62-50/spray/400ml"]["hex"] == "#3A5F0B"  # n=5 alone would refuse it
    assert "hex" not in entries["release:gw:62-01/spray/400ml"]  # its partner holds the colour


def _set_layouts(world: World, calibrate_with: dict, **layouts: str) -> None:
    config = yaml.safe_load(world.config.read_text(encoding="utf-8"))
    chart = config[BRAND]["charts"][0]
    chart["layouts"].update(layouts)
    chart["calibrateWith"] = calibrate_with
    world.config.write_text(yaml.safe_dump(config), encoding="utf-8", newline="\n")


def _row(world: World, set_name: str, release_key: str) -> dict:
    return next(r for r in world.report()["sets"][set_name]["rows"] if r["releaseKey"] == release_key)


def test_a_measurement_under_another_layout_neither_calibrates_nor_fills(tmp_path: Path) -> None:
    world = World(tmp_path, base_shift=(30, -25, 20))  # Base fails its gate: New Base carries no sticky hex
    world.run()
    _set_layouts(world, {}, Base="horizontal")  # GW redraws Base as a gradient; no fetch reaches it
    world.module.main([BRAND, "--config", str(world.config), "--offline"])
    assert "hex" not in world.entries()["release:gw:21-50/base/12ml"]
    assert world.entries()["release:gw:21-50/base/12ml"]["layout"] == "flat"  # the measurement is still recorded
    assert _row(world, "Base", "gw:21-50/base/12ml")["hex"] == "not filled: measured as flat, set layout is horizontal"
    base = world.report()["sets"]["Base"]
    assert base["n"] == 0 and "position" not in base  # twelve flat samples calibrate no horizontal position
    assert "gw:21-50/base/12ml: not fetched (--offline) https://tiles.test/base-new.png" in world.report()["unusable"]


def test_a_raster_sample_is_never_filled_under_the_svg_group(world: World) -> None:
    # A release whose tile was a raster while its set was configured flat, then the set became svg
    # and the tile could not be fetched again: the svg group passes, but it vouches for svg fills,
    # not for this sample. (Before 2026-12-20 the guard compared only gradient vs not, and filled it.)
    _add_svg_references(world)
    world.payloads["https://tiles.test/dry-raster.png"] = _png(_tile(fill=(120, 90, 40)))
    world.releases.append(_release("gw:23-60/dry/12ml", "Raster Dry", "Dry", url="https://tiles.test/dry-raster.png",
                                   code="99189952060", partner=False))
    world.write_roster()
    _set_layouts(world, FLAT_GROUPS, Dry="flat")
    world.run()
    assert world.entries()["release:gw:23-60/dry/12ml"]["layout"] == "flat"
    _set_layouts(world, FLAT_GROUPS, Dry="svg")
    world.module.main([BRAND, "--config", str(world.config), "--offline"])
    dry = world.report()["sets"]["Dry"]
    assert dry["calibratedOn"] == ["Dry", "Spray"] and dry["n"] == 11 and dry["passed"] is True
    assert world.entries()["release:gw:23-50/dry/12ml"]["hex"] == "#888888"  # an svg fill of the same set is filled
    assert "hex" not in world.entries()["release:gw:23-60/dry/12ml"]
    assert _row(world, "Dry", "gw:23-60/dry/12ml")["hex"] == "not filled: measured as flat, set layout is svg"


def test_stops_from_the_other_gradient_axis_give_no_sample(world: World) -> None:
    module = world.module
    stops = (module.GradientStop(0.02, "#200000"), module.GradientStop(0.98, "#E0C0C0"))
    tile = module._Tile(key="release:k", release_key="k", set_name="Shade", name="n", layout="vertical", code="c",
                        image_url="u", sha256=None, method="gw-tile", measured="horizontal", raw=None, stops=stops,
                        fetched=False)
    fit = module.PositionFit(position=0.5, stats=module.Stats(12, 1.0, 2.0, 3.0))
    assert not module._fits_layout(tile)
    assert module._sample(tile, fit) == (None, None)
    tile.measured = "vertical"
    assert module._fits_layout(tile)
    assert module._sample(tile, fit) == ("#806060", 0.5)


def test_the_committed_config_groups_the_gw_sets_this_way() -> None:
    specs = _load("gen_paint_swatches_gw_committed_config").load_specs()
    for slug in ("citadel-colour", "warhammer-colour"):
        (spec,) = [c for c in specs[slug][1] if isinstance(c, GwTilesSpec)]
        for set_name in ("Base", "Layer", "Air", "Technical", "Tone Pro"):
            assert spec.calibration_sets(set_name) == ("Base", "Layer"), (slug, set_name)
        for set_name in ("Dry", "Spray"):
            assert spec.calibration_sets(set_name) == ("Dry", "Spray"), (slug, set_name)
        assert spec.calibration_sets("Contrast") == ("Contrast",) and spec.calibration_sets("Shade") == ("Shade",)


def test_a_failing_gate_withholds_every_new_hex(tmp_path: Path) -> None:
    world = World(tmp_path, base_shift=(30, -25, 20))  # the tiles no longer agree with the archive
    world.run()
    entries = world.entries()
    assert "hex" not in entries["release:gw:21-50/base/12ml"]
    assert "hex" not in entries["release:gw:20-01/tone-pro/12ml"]
    assert entries["release:gw:21-50/base/12ml"]["sample"] == "#0AC81E"  # still measured and recorded
    base = world.report()["sets"]["Base"]
    assert base["passed"] is False and base["reason"].startswith("median")
    assert world.report()["sets"]["Tone Pro"]["reason"] == base["reason"]


def test_offline_reprojects_committed_measurements_without_a_client(world: World) -> None:
    world.run()
    before = world.out.read_bytes()
    world.releases.append(_release("gw:21-70/base/12ml", "Newer Base", "Base", url="https://tiles.test/newer.png",
                                   code="99189950700", partner=False))
    world.write_roster()

    def no_client(cfg):
        raise AssertionError("--offline must not build a client")

    world.module.main([BRAND, "--config", str(world.config), "--offline"], client_factory=no_client)
    assert world.out.read_bytes() == before
    assert "gw:21-70/base/12ml: not fetched (--offline) https://tiles.test/newer.png" in world.report()["unusable"]


def _thumb_pixel(sheet: Path, row: int) -> tuple[int, int, int]:
    """The colour near the top of a contact-sheet row's tile thumbnail (tile_sheet's geometry: rows
    64 px high from y=6, the thumbnail 52 px wide from x=6), clear of its label."""
    with Image.open(sheet) as image:
        return image.convert("RGB").getpixel((6 + 26, 6 + 64 * row + 10))


def _near(a, b, tolerance: int = 12) -> bool:
    return all(abs(x - y) <= tolerance for x, y in zip(a, b))


def test_the_contact_sheet_shows_a_fetched_svg_tile_by_its_fill(world: World) -> None:
    world.run()
    sheet = world.tmp / "review" / f"{BRAND}-gw-tiles-dry.jpg"
    # Both Dry tiles were fetched on this run (rows: Hexos Palesun dE00 0.00, then New Dry without a
    # reference). Before 2026-12-20 both read "cached", like tiles carried from the committed file.
    assert _near(_thumb_pixel(sheet, 0), (0xFF, 0xF5, 0x5A))
    assert _near(_thumb_pixel(sheet, 1), (0x88, 0x88, 0x88))
    next(r for r in world.releases if r["releaseKey"] == "gw:23-50/dry/12ml")["imageUrl"] = "https://tiles.test/dry-new-v2.svg"
    world.payloads["https://tiles.test/dry-new-v2.svg"] = _svg("#777777")
    world.write_roster()
    assert world.run().calls == ["https://tiles.test/dry-new-v2.svg"]
    assert _near(_thumb_pixel(sheet, 0), (255, 255, 255))  # Hexos Palesun is carried: "cached" on white
    assert _near(_thumb_pixel(sheet, 1), (0x77, 0x77, 0x77))


def test_a_missing_roster_leaves_the_committed_file_alone(world: World) -> None:
    world.run()
    before = world.out.read_bytes()
    world.roster_path.unlink()
    client = world.run()
    assert client.calls == [] and world.out.read_bytes() == before


def test_an_invalid_gw_tiles_chart_stops_the_run(world: World) -> None:
    config = yaml.safe_load(world.config.read_text(encoding="utf-8"))
    config[BRAND]["charts"][0]["layouts"]["Base"] = "diagonal"
    world.config.write_text(yaml.safe_dump(config), encoding="utf-8")
    with pytest.raises(SystemExit, match="unknown layout"):
        world.run()
