"""data/catalog/set-contents/*.yaml: the resolved boxed-set -> member-paint relation.

The generator joins each product's `contents` against the paint archive ONCE, here, so a
publisher only ever does an exact lookup. Two properties matter more than the counts:

- NO REF IS SILENTLY DROPPED. Every ref is either a member or an `unresolved:` entry with a
  reason. A file reporting 100% resolution by discarding its misses is the failure mode.
- NO QUANTITY IS INVENTED. `quantity` is absent when the source does not state one, and absent
  must never be read as 1 -- reapermini.com states no quantity anywhere (measured 2026-08-07:
  848 associatedProducts entries, no count field, 0 repeated skus), so writing 1 would assert
  800 facts nobody made.
"""
import subprocess
import sys
from pathlib import Path

import pytest
import yaml

from warhub_acquisition.resolve.layout import iter_products

REPO_ROOT = Path(__file__).resolve().parents[3]
SCRIPT = REPO_ROOT / "tools/acquisition/scripts/gen_set_contents.py"
RELATION_DIR = REPO_ROOT / "data/catalog/set-contents"
PRODUCTS_DIR = REPO_ROOT / "data/catalog/products"
BRANDS_DIR = REPO_ROOT / "data/paints/brands"


def _require():
    if not RELATION_DIR.exists():
        pytest.skip("data/catalog/set-contents/ not present")
    files = sorted(RELATION_DIR.glob("*.yaml"))
    if not files:
        pytest.skip("no relation files committed yet")
    return files


def _load(path: Path) -> dict:
    return yaml.safe_load(path.read_text(encoding="utf-8")) or {}


def test_every_ref_is_a_member_or_a_named_refusal() -> None:
    """The load-bearing invariant. `counts.refs` must equal members + unresolved, per brand AND
    against the product records the refs came from -- so a ref cannot vanish between the two."""
    for path in _require():
        for brand, block in _load(path).items():
            sets = block.get("sets") or {}
            members = sum(len(s.get("members") or []) for s in sets.values())
            unresolved = sum(len(s.get("unresolved") or []) for s in sets.values())
            counts = block.get("counts") or {}
            assert members + unresolved == counts.get("refs"), (
                f"{path.name}/{brand}: {members} members + {unresolved} unresolved != "
                f"{counts.get('refs')} refs -- a ref was dropped between the two"
            )
            assert counts.get("members") == members
            assert counts.get("unresolved") == unresolved
            assert counts.get("sets") == len(sets)


def test_the_relation_holds_exactly_what_the_products_state() -> None:
    """Cross-checked against the SOURCE of the refs, not just internal consistency: every product
    carrying `contents` must appear, with the very items it lists, repeats included."""
    declared = {
        product["id"]: sorted(item.get("code") or item["name"] for item in product["contents"])
        for product in iter_products(PRODUCTS_DIR) if product.get("contents")
    }
    seen = {
        set_id: sorted(entry["ref"] for entry in [*(entries.get("members") or []), *(entries.get("unresolved") or [])])
        for path in _require() for block in _load(path).values() for set_id, entries in (block.get("sets") or {}).items()
    }
    assert set(seen) == set(declared), (
        f"relation covers {len(seen)} sets, products declare {len(declared)}; "
        f"missing={sorted(set(declared) - set(seen))[:5]} extra={sorted(set(seen) - set(declared))[:5]}"
    )
    assert not {k: (seen[k], v) for k, v in declared.items() if seen[k] != v}


def test_no_member_invents_a_quantity() -> None:
    """`quantity` may be absent (source silent) or a positive int (source stated it). It may never
    be a defaulted 1, because a fabricated 1 is indistinguishable from a measured one."""
    for path in _require():
        for brand, block in _load(path).items():
            quantified = 0
            for set_id, entry in (block.get("sets") or {}).items():
                for member in entry.get("members") or []:
                    if "quantity" not in member:
                        continue
                    quantified += 1
                    assert isinstance(member["quantity"], int) and member["quantity"] > 0, (
                        f"{set_id} member {member.get('ref')}: quantity must be a positive int"
                    )
            assert (block.get("counts") or {}).get("quantified") == quantified, (
                f"{path.name}/{brand}: counts.quantified must state the real number, so a zero "
                f"is a measured zero rather than a silence"
            )


def test_every_member_names_exactly_one_committed_paint() -> None:
    """A member is a claim that a specific pot is in a specific box. `{Name}|{Set}` is not unique,
    which is why a member carries `productCode` too -- the pair must name exactly one record."""
    archives: dict[str, list[dict]] = {
        p.stem: (_load(p).get("paints") or []) for p in sorted(BRANDS_DIR.glob("*.yaml"))
    }
    offenders = []
    for path in _require():
        for block in _load(path).values():
            for set_id, entry in (block.get("sets") or {}).items():
                for member in entry.get("members") or []:
                    # The MEMBER's brand, not the set's. The set-level `brand` lists every archive
                    # that was SEARCHED (comma-joined once a manufacturer can draw from several,
                    # e.g. warlord-games -> "army-painter, ak-interactive"), so looking a record up
                    # under it finds nothing. Only the member says where it was FOUND, which is
                    # the whole reason that field exists -- and this test failing on the joined
                    # string is what proved it.
                    records = archives.get(member.get("brand")) or []
                    name, _, set_name = str(member["paint"]).partition("|")
                    hits = [
                        r for r in records
                        if r.get("name") == name
                        and (r.get("details") or {}).get("set") == set_name
                        and str(r.get("productCode") or "") == str(member.get("productCode") or "")
                    ]
                    if len(hits) != 1:
                        offenders.append((set_id, member.get("ref"), member["paint"], len(hits)))
    assert not offenders, f"members naming zero or several paints: {offenders[:8]}"


def test_the_committed_relation_is_reproducible_from_committed_inputs() -> None:
    """The file depends on outputs of BOTH pipelines (data/catalog/products from catalog-acquire,
    data/paints/brands from paint-catalog-update), which run on different cadences. A stale file
    must fail CI rather than publish a membership neither side supports."""
    if not SCRIPT.exists():
        pytest.skip("gen_set_contents.py not present")
    before = {p: p.read_bytes() for p in _require()}
    subprocess.run([sys.executable, str(SCRIPT)], check=True, capture_output=True, cwd=REPO_ROOT)
    stale = [p.name for p, data in before.items() if p.read_bytes() != data]
    assert not stale, (
        f"committed relation files are not reproducible from committed inputs: {stale}. "
        "Regenerate with `uv run --with pyyaml python tools/acquisition/scripts/gen_set_contents.py`."
    )


def test_a_member_records_the_brand_it_resolved_in() -> None:
    """One box can legitimately mix brands -- measured 2026-08-07, 40 product rows carry an Army
    Painter code under a different manufacturer (mantic-games 17, warlord-games 23), plus a
    Warlord-sold AK box and a Mantic-sold Vallejo one.

    So `brand` on a MEMBER is what was FOUND and is safe to join on; `brand` on the SET is only
    what was SEARCHED. An earlier draft mapped one manufacturer to one brand and could not say
    this at all.
    """
    for path in _require():
        for block in _load(path).values():
            for set_id, entry in (block.get("sets") or {}).items():
                searched = {b.strip() for b in str(entry.get("brand") or "").split(",")}
                assert searched, f"{set_id}: no brand recorded on the set"
                for member in entry.get("members") or []:
                    assert member.get("brand"), (
                        f"{set_id} member {member.get('ref')}: no brand -- a member must say which "
                        f"archive it resolved in, or a consumer cannot join it"
                    )
                    assert member["brand"] in searched, (
                        f"{set_id} member {member.get('ref')}: resolved in {member['brand']!r} "
                        f"which is not among the searched brands {sorted(searched)}"
                    )


def test_every_set_records_where_its_refs_came_from() -> None:
    """`from` distinguishes a contents ARRAY the source published ("stated", exhaustive by
    construction) from codes read out of its PROSE ("description", a lower bound). Measured live
    2026-08-07 over AK's 256 boxed-set pages, 47 state a colour count in words and enumerate
    nothing and 6 print a second, explicitly NOT-INCLUDED bulleted list in the identical shape --
    so the weaker claim is materially weaker, and a relation that flattened the two would launder
    that away. It must be present on every set, not defaulted at read time.

    `sku` is the third and strongest kind, added 2026-08-13: the source states the membership in
    the product's own CODE rather than in any text -- a Steamforged P3 case pack is `SFP3-N143`
    and its contents are `SFP3-N143-S`, the single of the same colour. Exhaustive like `stated`
    and structured like it, but not an array the source published, so it says which it is."""
    for path in _require():
        for brand, block in _load(path).items():
            for set_id, entry in (block.get("sets") or {}).items():
                assert entry.get("from") in ("stated", "description", "sku"), (
                    f"{path.name}/{brand}/{set_id}: `from` must say whether these refs came from a "
                    f"contents array, a sku convention, or the description, got "
                    f"{entry.get('from')!r}"
                )


# --- one item at a time -------------------------------------------------------------------------


@pytest.fixture
def gsw(tmp_path: Path):
    """A shelf where one name is an acrylic colour, an airbrush paint and a pigment."""
    paints = [
        ("Nuclear White", "Acrylic Colors", "1840"), ("Nuclear White", "Airbrush Paints", "6426"),
        ("Rust", "Pigments", "1766"), ("Rust", "Ground Textures", "9001"),
        ("Golden Hive", "Colorshift", "1555"),
    ]
    (tmp_path / "gsw.yaml").write_text(yaml.safe_dump({"brand": "GSW", "paints": [
        {"name": name, "productCode": code, "details": {"set": range_}} for name, range_, code in paints
    ]}), encoding="utf-8")
    generator = _generator()
    catalogs = [generator.Catalog("gsw", tmp_path)]
    ranges = [{"nameMatches": r"\bAirbrush\b", "order": ["Airbrush Paints"]}, {"order": ["Acrylic Colors"]}]

    def resolve(name: str, contents: list[dict], set_refs: dict | None = None) -> dict:
        product = {"id": "gsw/1", "name": name, "contents": contents, "contentsFrom": "description"}
        return generator.resolve_manufacturer("gsw", [product], catalogs, set_refs, ranges)["sets"]["gsw/1"]

    return resolve


def _generator():
    import importlib.util

    spec = importlib.util.spec_from_file_location("gen_set_contents", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def test_a_bare_name_is_looked_up_in_the_range_the_box_holds(gsw) -> None:
    item = {"name": "NUCLEAR WHITE", "quantity": 1}
    assert gsw("Paint Set - Skulls", [item])["members"] == [{
        "ref": "NUCLEAR WHITE", "brand": "gsw", "paint": "Nuclear White|Acrylic Colors", "productCode": "1840",
        "resolvedBy": "statedName", "statedName": "NUCLEAR WHITE", "quantity": 1,
    }]
    assert gsw("Airbrush Set - Skulls", [item])["members"][0]["productCode"] == "6426"


def test_a_name_one_paint_has_needs_no_range(gsw) -> None:
    assert gsw("Paint Set", [{"name": "Golden Hive"}])["members"][0]["paint"] == "Golden Hive|Colorshift"


def test_a_finish_a_list_prints_after_a_name_is_no_part_of_it(gsw) -> None:
    member = gsw("Paint Set", [{"name": "Golden Hive (metallic)"}])["members"][0]
    assert (member["paint"], member["statedName"]) == ("Golden Hive|Colorshift", "Golden Hive (metallic)")


def test_a_name_no_listed_range_settles_is_refused(gsw) -> None:
    entry = gsw("Paint Set", [{"name": "Rust"}, {"name": "Nuclear Whit"}])
    assert "members" not in entry
    assert [u["ref"] for u in entry["unresolved"]] == ["Rust", "Nuclear Whit"]
    assert "is called 'Nuclear Whit'" in entry["unresolved"][1]["reason"]
    assert "2 paints" in entry["unresolved"][0]["reason"]


def test_a_misprinted_name_is_corrected_for_its_own_box_only(gsw) -> None:
    items = [{"name": "Nuclear Whit", "quantity": 1}]
    member = gsw("Paint Set", items, {"gsw/1": {"Nuclear Whit": "1840"}})["members"][0]
    assert (member["ref"], member["productCode"], member["resolvedBy"]) == ("Nuclear Whit", "1840", "correction")
    assert "members" not in gsw("Paint Set", items, {"gsw/2": {"Nuclear Whit": "1840"}})


def test_a_correction_may_name_a_paint_its_maker_gives_no_code(gsw) -> None:
    member = gsw("Paint Set", [{"name": "Hive"}], {"gsw/1": {"Hive": "Golden Hive"}})["members"][0]
    assert (member["ref"], member["paint"], member["resolvedBy"]) == ("Hive", "Golden Hive|Colorshift", "correction")


def test_a_code_printed_twice_is_settled_by_the_name_beside_it(gsw) -> None:
    """AK17522 prints AK17068 for both "OLD GOLD" and "COLD STEEL"."""
    entry = gsw("Paint Set", [{"code": "1840", "name": "Nuclear White"}, {"code": "1840", "name": "Golden Hive"}])
    assert [m["productCode"] for m in entry["members"]] == ["1840", "1555"]
    assert "resolvedBy" not in entry["members"][0] and entry["members"][1]["resolvedBy"] == "statedName"
    # The same name again is a repeat, not a second paint.
    entry = gsw("Paint Set", [{"code": "1555", "name": "Golden Hive"}, {"code": "1555", "name": "Golden Hive"}])
    assert "already in this set" in entry["unresolved"][0]["reason"]


def test_an_article_number_names_one_of_the_paints_that_share_a_colour_number(tmp_path) -> None:
    (tmp_path / "humbrol.yaml").write_text(
        "paints:\n"
        "- {name: Silver, productCode: '11', skus: [{code: AB0011}], details: {set: Pot}}\n"
        "- {name: Silver, productCode: '11', skus: [{code: DB0011}], details: {set: Dropper}}\n",
        encoding="utf-8",
    )
    generator = _generator()
    catalog = generator.Catalog("humbrol", tmp_path)
    assert len(generator.paints_for_ref([catalog], "11")) == 2
    assert [paint["details"]["set"] for _, paint in generator.paints_for_ref([catalog], "DB0011")] == ["Dropper"]


def test_a_code_two_paints_carry_names_the_one_that_replaced_the_other(tmp_path) -> None:
    (tmp_path / "reaper.yaml").write_text(
        "paints:\n"
        "- {name: Scholar Flesh, id: reaper/scholar-flesh, productCode: '9444', supersededBy: reaper/tawny-flesh, details: {set: Bones}}\n"
        "- {name: Tawny Flesh, id: reaper/tawny-flesh, productCode: '9444', details: {set: Bones}}\n"
        # Replaced by a paint with a code of its own: the box holds the old one.
        "- {name: Old Bone, id: reaper/old-bone, productCode: '9000', supersededBy: reaper/new-bone, details: {set: Bones}}\n"
        "- {name: New Bone, id: reaper/new-bone, productCode: '9001', details: {set: Bones}}\n",
        encoding="utf-8",
    )
    generator = _generator()
    catalog = generator.Catalog("reaper", tmp_path)
    assert [p["name"] for ref in ("09444", "9000") for _, p in generator.paints_for_ref([catalog], ref)] == ["Tawny Flesh", "Old Bone"]


def test_every_range_named_for_a_bare_name_exists() -> None:
    rules = _load(REPO_ROOT / "data/catalog/set-refs.yaml").get("ranges") or {}
    brands = _generator().MANUFACTURER_BRANDS
    for manufacturer, entries in rules.items():
        sets = {
            (paint.get("details") or {}).get("set")
            for brand in brands[manufacturer] for paint in _load(BRANDS_DIR / f"{brand}.yaml")["paints"]
        }
        assert not {name for rule in entries for name in rule["order"]} - sets, manufacturer
