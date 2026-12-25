"""The categorize stage: what it decides, what it refuses to decide, and what it may not touch.

The tests that matter most here are the NEGATIVE ones. A stage that fills a field which already
has a fallback behind it can go wrong invisibly -- every product still has a category either way --
so the interesting assertions are that a stated category survives, that packaging is not invented,
that a rule naming an undeclared value fails loudly, and that a dry run writes nothing.
"""
import json
from pathlib import Path

import pytest
from pydantic import ValidationError
import yaml

from warhub_acquisition.categorize.decide import decide, flatten_hints
from warhub_acquisition.categorize.lexicon import Lexicon, LexiconEntry, load_lexicon
from warhub_acquisition.categorize.paints import load_paint_barcodes
from warhub_acquisition.categorize.rules import (
    CategoryClause,
    SourceRules,
    load_category_rules,
)
from warhub_acquisition.categorize.stage import categorize
from warhub_acquisition.models.observation import Observation
from warhub_acquisition.resolve.resolver import DataPaths, resolve_catalog
from warhub_acquisition.yamlio import read_yaml, write_yaml

REPO_ROOT = Path(__file__).resolve().parents[3]

VOCABULARY = {
    "categories": [
        {"slug": "miniatures", "label": "Miniatures"},
        {"slug": "paint", "label": "Paint"},
        {"slug": "paint-set", "label": "Paint set"},
        {"slug": "book", "label": "Book"},
        {"slug": "hobby-auxiliary", "label": "Hobby auxiliary"},
    ],
    "packaging": [
        {"slug": "single", "label": "Single"},
        {"slug": "set", "label": "Set"},
        {"slug": "digital", "label": "Digital"},
    ],
    "roles": [
        {"slug": "colour", "label": "Colour"},
        {"slug": "primer", "label": "Primer"},
        {"slug": "varnish", "label": "Varnish"},
        {"slug": "medium", "label": "Medium"},
        {"slug": "cleaner", "label": "Cleaner"},
        {"slug": "texture", "label": "Texture"},
        {"slug": "pigment", "label": "Pigment"},
        {"slug": "applicator", "label": "Applicator"},
        {"slug": "tool", "label": "Tool"},
        {"slug": "basing", "label": "Basing"},
        {"slug": "build", "label": "Build"},
    ],
}


def _line(payload: dict) -> str:
    return json.dumps(payload, sort_keys=True, separators=(",", ":")) + "\n"


def _observation(key: str, source: str, **kwargs) -> Observation:
    payload = {
        "key": key, "name": kwargs.pop("name", "Thing"), "manufacturer": "games-workshop",
        "firstSeen": "2026-07-01", "lastSeen": "2026-07-12", "extractor": "test@1",
    }
    payload.update(kwargs)
    return Observation.model_validate(payload)


# --- rule files -------------------------------------------------------------------------------


def test_a_clause_must_carry_exactly_one_signal() -> None:
    with pytest.raises(ValueError, match="exactly one"):
        CategoryClause(category="paint")
    with pytest.raises(ValueError, match="exactly one"):
        CategoryClause(category="paint", hintEquals={"productType": "Paints"}, nameMatches="paint")


def test_a_clause_that_decides_nothing_is_rejected() -> None:
    """A clause with a signal and no outcome matches rows and then does nothing to them -- which
    reads, in a table of 40 lines, exactly like a store that stopped using that value."""
    # Checked when the TABLE is built, not when the clause is: `noneOf` vetoes are the same type
    # and must decide nothing, so the two lists want opposite answers from one class.
    with pytest.raises(ValueError, match="decide at least one"):
        SourceRules.model_validate({
            "source": "ret-x", "reason": "measured",
            "clauses": [{"hintEquals": {"productType": "Paints"}}],
        })


def test_a_packaging_only_clause_is_allowed() -> None:
    """`Digital` on a store's shelf establishes the FORM and nothing about the contents; forcing
    such a clause to invent a category would be the guess this stage exists to remove."""
    clause = CategoryClause(packaging="digital", hintEquals={"productType": "Digital"})
    assert clause.category is None


def test_an_empty_table_is_rejected() -> None:
    with pytest.raises(ValueError, match="decides nothing"):
        SourceRules(source="ret-x", reason="because", clauses=[])


def test_the_filename_must_name_the_source(tmp_path: Path) -> None:
    """Two ways to say which source a table applies to is how one ends up applying to a source it
    does not name -- invisibly, because a table that matches nothing looks like a store with no
    taxonomy."""
    write_yaml(
        tmp_path / "ret-goblingaming.yaml",
        {"source": "ret-tistaminis", "reason": "typo", "clauses": [
            {"category": "paint", "hintEquals": {"productType": "Paints"}}]},
    )
    with pytest.raises(ValueError, match="the filename must match"):
        load_category_rules(tmp_path)


def test_a_missing_rules_directory_is_not_an_error(tmp_path: Path) -> None:
    assert load_category_rules(tmp_path / "nope") == {}


# --- the decision -----------------------------------------------------------------------------


def test_flatten_hints_addresses_a_nested_level() -> None:
    flat = flatten_hints({"hierarchy": {"lvl1": ["A > Unit Type"]}, "tags": ["x"], "productType": "P"})
    assert flat == {"hierarchy.lvl1": ["A > Unit Type"], "tags": ["x"], "productType": "P"}


def _rules(**by_source) -> dict:
    return {
        source: SourceRules(source=source, reason="test", clauses=[CategoryClause(**c) for c in clauses])
        for source, clauses in by_source.items()
    }


def test_the_higher_kind_decides_when_two_sources_both_match() -> None:
    members = [
        _observation("ret-a:1", "ret-a", hints={"productType": "Bits"}),
        _observation("mfr-b:1", "mfr-b", hints={"productType": "Paint Pot"}),
    ]
    rules = _rules(
        **{
            "ret-a": [{"category": "hobby-auxiliary", "hintEquals": {"productType": "Bits"}}],
            "mfr-b": [{"category": "paint", "hintEquals": {"productType": "Paint Pot"}}],
        }
    )
    decision, conflicts = decide(
        "e", members, {"ret-a": "retailer", "mfr-b": "manufacturer"}, rules, [], frozenset()
    )
    assert (decision.category, decision.basis) == ("paint", "mapped")
    assert decision.why == "mfr-b productType=Paint Pot"
    # Cross-kind disagreement is what the ladder is FOR and must not be reported, or the real
    # same-kind splits would be buried under thousands of these.
    assert conflicts == []


def test_two_sources_of_the_same_kind_disagreeing_is_reported() -> None:
    members = [
        _observation("ret-a:1", "ret-a", hints={"productType": "Bits"}),
        _observation("ret-b:1", "ret-b", hints={"productType": "Paints"}),
    ]
    rules = _rules(
        **{
            "ret-a": [{"category": "hobby-auxiliary", "hintEquals": {"productType": "Bits"}}],
            "ret-b": [{"category": "paint", "hintEquals": {"productType": "Paints"}}],
        }
    )
    decision, conflicts = decide(
        "e", members, {"ret-a": "retailer", "ret-b": "retailer"}, rules, [], frozenset()
    )
    assert decision is None  # a 1:1 tie decides nothing (it used to go to the alphabet)
    assert [c.kind for c in conflicts] == ["category-disagreement"]
    assert "ret-a=hobby-auxiliary" in conflicts[0].detail
    assert "ret-b=paint" in conflicts[0].detail
    assert conflicts[0].detail.endswith("a tie, left to the code and name rungs")


def test_a_paint_barcode_decides_a_product_no_table_reached() -> None:
    members = [_observation("ret-a:1", "ret-a", hints={"productType": "Unmapped"})]
    decision, conflicts = decide(
        "e", members, {"ret-a": "retailer"}, {}, ["5011921194506"], frozenset({"5011921194506"})
    )
    assert (decision.category, decision.basis) == ("paint", "paint-barcode")
    assert conflicts == []


def test_a_paint_barcode_never_overrules_a_stores_own_filing() -> None:
    """THE PRECEDENCE, and the reason it is that way round. Vallejo's Diorama Effects pastes are
    carried by the paint catalog and filed by Goblin Gaming as Basing Materials; the vocabulary's
    own boundary says a colourless texture paste is `hobby-auxiliary`, so the store is right and a
    cross-catalog inference must not overrule it. It is reported instead -- measured 2026-08-25 on
    the committed data, this fires on exactly 7 products, all of them that Vallejo range."""
    members = [_observation("ret-a:1", "ret-a", hints={"productType": "Basing Materials"})]
    rules = _rules(
        **{"ret-a": [{"category": "hobby-auxiliary", "hintEquals": {"productType": "Basing Materials"}}]}
    )
    decision, conflicts = decide(
        "e", members, {"ret-a": "retailer"}, rules, ["4"], frozenset({"4"})
    )
    assert decision.category == "hobby-auxiliary"
    assert [c.kind for c in conflicts] == ["paint-barcode-vs-taxonomy"]


def test_a_packaging_only_match_still_lets_the_barcode_decide_the_category() -> None:
    members = [_observation("ret-a:1", "ret-a", hints={"productType": "Digital"})]
    rules = _rules(**{"ret-a": [{"packaging": "digital", "hintEquals": {"productType": "Digital"}}]})
    decision, _ = decide("e", members, {"ret-a": "retailer"}, rules, ["9"], frozenset({"9"}))
    assert (decision.category, decision.packaging, decision.basis) == ("paint", "digital", "paint-barcode")


def test_nothing_matches_means_no_decision() -> None:
    members = [_observation("ret-a:1", "ret-a", hints={"productType": "Whatever"})]
    decision, conflicts = decide("e", members, {"ret-a": "retailer"}, {}, ["1"], frozenset({"2"}))
    assert decision is None and conflicts == []


# --- the role axis ----------------------------------------------------------------------------


def test_a_shelf_decides_the_role_and_an_archive_that_differs_is_reported() -> None:
    """The archive's role sits below a shelf for the reason `paint-barcode` sits below it: it is
    read across the two catalogs, and the product pipeline's own evidence stands. The disagreement
    is a review row, not a silent override either way."""
    members = [_observation("ret-a:1", "ret-a", hints={"productType": "Varnishes"})]
    rules = _rules(**{"ret-a": [
        {"category": "paint", "role": "varnish", "hintEquals": {"productType": "Varnishes"}}
    ]})
    decision, conflicts = decide(
        "e", members, {"ret-a": "retailer"}, rules, ["4"], frozenset({"4"}), paint_roles={"4": "medium"}
    )
    assert (decision.category, decision.role, decision.role_basis) == ("paint", "varnish", "mapped")
    assert [c.kind for c in conflicts] == ["role-disagreement"]
    assert "the paint archive says medium" in conflicts[0].detail


def test_the_archive_role_fills_where_no_shelf_spoke() -> None:
    members = [_observation("ret-a:1", "ret-a", hints={"productType": "Whatever"})]
    decision, conflicts = decide(
        "e", members, {"ret-a": "retailer"}, {}, ["4"], frozenset({"4"}), paint_roles={"4": "medium"}
    )
    assert (decision.category, decision.basis) == ("paint", "paint-barcode")
    assert (decision.role, decision.role_basis) == ("medium", "paint-archive")
    assert conflicts == []


def test_a_role_only_lexicon_entry_answers_its_own_axis_and_no_other() -> None:
    """Per-axis matching: the varnish entry answers the role and is skipped for the category,
    which the later brush entry answers. One entry per fact, never one entry swallowing both."""
    lexicon = Lexicon(reason="test", entries=[
        LexiconEntry(nameMatches=r"\bVARNISH\b", role="varnish", measured="test"),
        LexiconEntry(nameMatches=r"\bBRUSH\b", category="hobby-auxiliary", measured="test"),
    ])
    members = [_observation("ret-a:1", "ret-a", name="Matt Varnish Brush")]
    decision, _ = decide(
        "e", members, {"ret-a": "retailer"}, {}, [], frozenset(), name="Matt Varnish Brush",
        lexicon=lexicon,
    )
    assert (decision.category, decision.basis) == ("hobby-auxiliary", "lexicon")
    assert (decision.role, decision.role_basis) == ("varnish", "lexicon")


def test_a_lexicon_entry_must_decide_something() -> None:
    with pytest.raises(ValueError, match="must decide a category, a role, or both"):
        LexiconEntry(nameMatches="x", measured="m")


def test_a_role_alone_is_still_a_decision() -> None:
    """A role with no category is carried so the stage can write it on a record whose category a
    source STATED -- the stage, not this function, knows the record's category."""
    members = [_observation("ret-a:1", "ret-a", hints={"productType": "Whatever"})]
    decision, _ = decide(
        "e", members, {"ret-a": "retailer"}, {}, ["7"], frozenset(), paint_roles={"7": "primer"}
    )
    assert decision.category is None and (decision.role, decision.role_basis) == ("primer", "paint-archive")


# --- the stage --------------------------------------------------------------------------------


def _seed(tmp_path: Path) -> DataPaths:
    """One entity per outcome: an undecided row a rule reaches, an undecided row nothing reaches,
    a stated row a rule WOULD reach (and must not), and an undecided row only its barcode
    identifies."""
    paths = DataPaths(tmp_path)
    # A codePattern, so the fixture's entity ids are CODE-based like the real catalog's rather
    # than name slugs -- the stage looks records up by id, and a slug id would exercise a
    # different lookup than production uses.
    write_yaml(
        paths.taxonomy / "manufacturers.yaml",
        {"manufacturers": [
            {"slug": "games-workshop", "name": "Games Workshop", "codePattern": r"[A-Z]+\d+"}
        ]},
    )
    write_yaml(paths.taxonomy / "game-systems.yaml", {"gameSystems": []})
    write_yaml(paths.taxonomy / "factions.yaml", {"factions": []})
    write_yaml(paths.taxonomy / "categories.yaml", VOCABULARY)
    write_yaml(paths.sources / "ret-shop.yaml",
               {"id": "ret-shop", "kind": "retailer", "strategy": "shopify"})

    evidence = paths.evidence_products / "ret-shop" / "observations.jsonl"
    evidence.parent.mkdir(parents=True)
    evidence.write_text(
        _line({"key": "ret-shop:brush", "name": "Big Brush", "manufacturer": "games-workshop",
               "sku": "BRUSH1", "hints": {"productType": "Brushes"},
               "firstSeen": "2026-07-01", "lastSeen": "2026-07-12", "extractor": "shopify@1"})
        + _line({"key": "ret-shop:mystery", "name": "Mystery Thing", "manufacturer": "games-workshop",
                 "sku": "MYST1", "hints": {"productType": "Unlabelled"},
                 "firstSeen": "2026-07-01", "lastSeen": "2026-07-12", "extractor": "shopify@1"})
        + _line({"key": "ret-shop:tome", "name": "Some Codex", "manufacturer": "games-workshop",
                 "sku": "TOME1", "hints": {"productType": "Brushes", "category": "book"},
                 "firstSeen": "2026-07-01", "lastSeen": "2026-07-12", "extractor": "shopify@1"})
        + _line({"key": "ret-shop:pot", "name": "A Pot", "manufacturer": "games-workshop",
                 "sku": "POT1", "ean": "5011921194506", "hints": {"productType": "Unlabelled"},
                 "firstSeen": "2026-07-01", "lastSeen": "2026-07-12", "extractor": "shopify@1"}),
        encoding="utf-8", newline="\n",
    )

    brands = paths.paints / "brands"
    brands.mkdir(parents=True)
    write_yaml(brands / "citadel.yaml", {"paints": [{"name": "A Pot", "ean": "5011921194506"}]})

    write_yaml(
        paths.category_rules / "ret-shop.yaml",
        {
            "source": "ret-shop",
            "reason": "the shop's product_type is a format axis",
            "clauses": [{"category": "hobby-auxiliary", "packaging": "single",
                         "hintEquals": {"productType": "Brushes"}}],
        },
    )
    resolve_catalog(paths)
    return paths


def _catalog(paths: DataPaths) -> dict[str, dict]:
    return {
        record["id"]: record
        for path in sorted(paths.catalog_products.glob("*.yaml"))
        for record in (read_yaml(path) or {}).get("products") or []
    }


def test_an_army_is_written_where_the_shop_named_the_game_and_not_over_a_stated_one(tmp_path: Path) -> None:
    paths = _seed(tmp_path)
    write_yaml(paths.taxonomy / "game-systems.yaml", {"gameSystems": [{"slug": "necromunda", "label": "Necromunda"}]})
    write_yaml(paths.taxonomy / "factions.yaml", {"factions": [
        {"slug": "house-escher", "label": "House Escher"}, {"slug": "house-orlock", "label": "House Orlock"}]})
    evidence = paths.evidence_products / "ret-shop" / "observations.jsonl"
    evidence.write_text("".join(
        _line({"key": f"ret-shop:{code}", "name": f"Gang {code}", "manufacturer": "games-workshop", "sku": code,
               "hints": {"productType": "Gangs", "gameSystem": "necromunda", **stated},
               "firstSeen": "2026-07-01", "lastSeen": "2026-07-12", "extractor": "shopify@1"})
        for code, stated in (("GANG1", {}), ("GANG2", {"faction": "house-orlock"}))
    ), encoding="utf-8", newline="\n")
    write_yaml(paths.category_rules / "ret-shop.yaml", {"source": "ret-shop", "reason": "x", "clauses": [
        {"faction": "house-escher", "hintEquals": {"productType": "Gangs"}}]})
    resolve_catalog(paths)
    categorize(paths)
    catalog = _catalog(paths)
    assert catalog["games-workshop/GANG1"]["faction"] == "house-escher"
    assert catalog["games-workshop/GANG1"]["gameSystemsBasis"] == "stated"
    assert catalog["games-workshop/GANG2"]["faction"] == "house-orlock"


def test_the_stage_decides_the_undecided_and_leaves_claims_alone(tmp_path: Path) -> None:
    paths = _seed(tmp_path)
    before = _catalog(paths)
    assert before["games-workshop/TOME1"]["categoryBasis"] == "stated"

    outcome = categorize(paths)
    after = _catalog(paths)

    assert (outcome.considered, outcome.decided) == (3, 2)
    assert (after["games-workshop/BRUSH1"]["category"], after["games-workshop/BRUSH1"]["categoryBasis"]) == (
        "hobby-auxiliary", "mapped",
    )
    assert (after["games-workshop/POT1"]["category"], after["games-workshop/POT1"]["categoryBasis"]) == (
        "paint", "paint-barcode",
    )
    # A source's claim about ONE product outranks a table about a shelf -- even though this row's
    # productType matches the Brushes clause, which is why the fixture gives it that value.
    assert after["games-workshop/TOME1"]["category"] == "book"
    assert after["games-workshop/TOME1"]["categoryBasis"] == "stated"
    # Nothing reached it, so it stays honestly undecided rather than gaining a worse answer.
    assert after["games-workshop/MYST1"]["categoryBasis"] == "unknown"
    assert after["games-workshop/MYST1"].get("category") is None


def test_the_stage_changes_only_the_eight_fields_it_owns(tmp_path: Path) -> None:
    """The catalog files are rewritten wholesale, so the guard is that a rewrite is a no-op for
    every field this stage does not decide -- ids included.

    `gameSystemsBasis` is the fourth, and it is here rather than in `resolve` because it is a
    question ABOUT the category: whether a game system applies to this product at all. `resolve`
    cannot answer it, because at that point a paint pot has no category at all -- nothing had
    decided yet. Settling it upstream asked one pass
    too early and returned `unknown` for 4,189 products that are plainly hobby supplies.
    `settings` and `settingsBasis` are the fifth and sixth, for the same reason; `role` and
    `roleBasis` the seventh and eighth, for the same reason again -- whether a role applies is a
    question about the category.
    """
    paths = _seed(tmp_path)
    before = _catalog(paths)
    categorize(paths)
    after = _catalog(paths)

    assert set(before) == set(after)
    changed = {
        key
        for pid in before
        for key in set(before[pid]) | set(after[pid])
        if before[pid].get(key) != after[pid].get(key)
    }
    assert changed <= {
        "category", "categoryBasis", "packaging", "gameSystemsBasis", "settings", "settingsBasis",
        "role", "roleBasis",
    }


def test_the_role_axis_is_answered_only_for_hobby_supplies(tmp_path: Path) -> None:
    """Four records, four outcomes: a brush the shop's shelf gives a role (mapped), a pot the
    archive gives one (paint-archive), a book whose observation matches the same Brushes clause
    but whose stated category is not a hobby supply (no role, and no basis -- the axis does not
    apply), and an undecided record (likewise)."""
    paths = _seed(tmp_path)
    write_yaml(
        paths.paints / "brands" / "citadel.yaml",
        {"paints": [{"name": "A Pot", "ean": "5011921194506", "role": "medium"}]},
    )
    write_yaml(
        paths.category_rules / "ret-shop.yaml",
        {
            "source": "ret-shop",
            "reason": "the shop's product_type is a format axis",
            "clauses": [{"category": "hobby-auxiliary", "packaging": "single", "role": "applicator",
                         "hintEquals": {"productType": "Brushes"}}],
        },
    )
    outcome = categorize(paths)
    after = _catalog(paths)
    brush, pot, tome, mystery = (
        after[f"games-workshop/{code}"] for code in ("BRUSH1", "POT1", "TOME1", "MYST1")
    )
    assert (brush["role"], brush["roleBasis"]) == ("applicator", "mapped")
    assert (pot["role"], pot["roleBasis"]) == ("medium", "paint-archive")
    assert "role" not in tome and "roleBasis" not in tome
    assert "role" not in mystery and "roleBasis" not in mystery
    assert outcome.role_basis == {"mapped": 1, "paint-archive": 1, "none": 2}
    assert outcome.role_decided == 2
    # Idempotent: a second run writes nothing and counts the same catalog.
    again = categorize(paths)
    assert again.role_decided == 0 and again.role_basis == outcome.role_basis


def test_a_role_from_the_wrong_side_of_the_boundary_is_written_and_reported(tmp_path: Path) -> None:
    """A brush on a shelf a table maps to `paint` gets role applicator from a name clause: the role
    is still written -- the answer may be that the CATEGORY is wrong -- and the crossing is a
    `role-category-mismatch` review row rather than a silent publication."""
    paths = _seed(tmp_path)
    write_yaml(
        paths.category_rules / "ret-shop.yaml",
        {
            "source": "ret-shop",
            "reason": "test",
            "clauses": [{"category": "paint", "hintEquals": {"productType": "Brushes"}},
                        {"role": "applicator", "nameMatches": r"\bBRUSH\b"}],
        },
    )
    outcome = categorize(paths)
    after = _catalog(paths)
    brush = after["games-workshop/BRUSH1"]
    assert (brush["category"], brush["role"]) == ("paint", "applicator")
    rows = [c for c in outcome.conflicts if c.kind == "role-category-mismatch"]
    assert [c.entity for c in rows] == ["games-workshop/BRUSH1"]
    assert "paint with role applicator" in rows[0].detail


def test_a_legacy_box_is_a_set_for_the_role_axis(tmp_path: Path) -> None:
    """legacy-catalog still writes `packaging: box`, which categories.yaml maps to `set`; a role
    must not land on it any more than on a `set`."""
    paths = _seed(tmp_path)
    vocabulary = dict(VOCABULARY)
    vocabulary["packaging"] = [*VOCABULARY["packaging"],
                               {"slug": "box", "label": "Box (legacy)", "status": "legacy", "mapsTo": "set"}]
    write_yaml(paths.taxonomy / "categories.yaml", vocabulary)
    path = paths.catalog_products / "games-workshop.yaml"
    document = read_yaml(path)
    for record in document["products"]:
        if record["id"] == "games-workshop/BRUSH1":
            record["packaging"] = "box"
    write_yaml(path, document)
    write_yaml(
        paths.category_rules / "ret-shop.yaml",
        {"source": "ret-shop", "reason": "test",
         "clauses": [{"category": "hobby-auxiliary", "role": "applicator",
                      "hintEquals": {"productType": "Brushes"}}]},
    )
    categorize(paths)
    after = _catalog(paths)
    assert "role" not in after["games-workshop/BRUSH1"] and "roleBasis" not in after["games-workshop/BRUSH1"]


def test_an_archive_role_outside_the_vocabulary_fails_the_run(tmp_path: Path) -> None:
    """The archive's role reaches a product through the barcode with no source table in between,
    so the stage checks it against categories.yaml itself."""
    paths = _seed(tmp_path)
    write_yaml(
        paths.paints / "brands" / "citadel.yaml",
        {"paints": [{"name": "A Pot", "ean": "5011921194506", "role": "thinner"}]},
    )
    with pytest.raises(ValueError, match=r"paint archive: role 'thinner' is not declared"):
        categorize(paths)


def test_a_set_carries_no_role_and_an_override_keeps_its_own(tmp_path: Path) -> None:
    """A box of pots answers through its members; a maintainer's role is not recomputed, and
    neither is a source's own statement (`stated`, from a crossover stamp) -- whatever the
    category, because a table's inference about a shelf does not overrule a word about the
    product."""
    paths = _seed(tmp_path)
    path = paths.catalog_products / "games-workshop.yaml"
    document = read_yaml(path)
    for record in document["products"]:
        if record["id"] == "games-workshop/BRUSH1":
            record["packaging"] = "set"
        if record["id"] == "games-workshop/POT1":
            record["role"], record["roleBasis"] = "texture", "override"
        if record["id"] == "games-workshop/TOME1":
            record["role"], record["roleBasis"] = "cleaner", "stated"
    write_yaml(path, document)
    write_yaml(
        paths.paints / "brands" / "citadel.yaml",
        {"paints": [{"name": "A Pot", "ean": "5011921194506", "role": "medium"}]},
    )
    write_yaml(
        paths.category_rules / "ret-shop.yaml",
        {
            "source": "ret-shop",
            "reason": "the shop's product_type is a format axis",
            "clauses": [{"category": "hobby-auxiliary", "role": "applicator",
                         "hintEquals": {"productType": "Brushes"}},
                        # A shelf that calls the pot a varnish, against the archive's medium.
                        {"role": "varnish", "hintEquals": {"productType": "Unlabelled"}}],
        },
    )
    outcome = categorize(paths)
    after = _catalog(paths)
    assert after["games-workshop/BRUSH1"]["category"] == "hobby-auxiliary"
    assert "role" not in after["games-workshop/BRUSH1"]
    assert (after["games-workshop/POT1"]["role"], after["games-workshop/POT1"]["roleBasis"]) == (
        "texture", "override",
    )
    # The archive says medium and the override says texture: settled, so not a review row.
    assert not [c for c in outcome.conflicts if c.kind == "role-disagreement"]
    assert (after["games-workshop/TOME1"]["role"], after["games-workshop/TOME1"]["roleBasis"]) == (
        "cleaner", "stated",
    )


def test_packaging_is_filled_only_where_the_record_had_none(tmp_path: Path) -> None:
    """A clause infers packaging from a shelf label; a source states it about the product. The
    inference must never overwrite the statement."""
    paths = _seed(tmp_path)
    path = paths.catalog_products / "games-workshop.yaml"
    document = read_yaml(path)
    for record in document["products"]:
        if record["id"] == "games-workshop/BRUSH1":
            record["packaging"] = "set"
    write_yaml(path, document)

    categorize(paths)
    assert _catalog(paths)["games-workshop/BRUSH1"]["packaging"] == "set"


@pytest.mark.parametrize("before, after", [(None, "set"), ("single", "set"), ("box", "box")])
def test_a_paint_set_is_a_set(tmp_path: Path, before: str | None, after: str) -> None:
    """categories.yaml promises `packaging: set` beside `category: paint-set`. `box` is already a
    spelling of it."""
    paths = _seed(tmp_path)
    path = paths.catalog_products / "games-workshop.yaml"
    document = read_yaml(path)
    for record in document["products"]:
        if record["id"] == "games-workshop/BRUSH1":
            record.update(category="paint-set", categoryBasis="stated")
            record.pop("packaging", None)
            if before is not None:
                record["packaging"] = before
    write_yaml(path, document)

    categorize(paths)
    assert _catalog(paths)["games-workshop/BRUSH1"]["packaging"] == after


def test_the_stage_sizes_what_is_sold_by_measure(tmp_path: Path) -> None:
    """After the category, because that says whether a size in the title is the product's own."""
    paths = _seed(tmp_path)
    write_yaml(
        paths.paints / "brands" / "citadel.yaml",
        {"paints": [{"name": "A Pot", "ean": "5011921194506", "details": {"volumeMl": 12}}]},
    )
    ledger = paths.evidence_products / "ret-shop" / "observations.jsonl"
    text = ledger.read_text(encoding="utf-8")
    for name, sized in (("Big Brush", "Brush Soap (60g)"), ("Mystery Thing", "Messerschmitt Bf 109 g"),
                        ("A Pot", "A Pot 17ml")):
        text = text.replace(json.dumps(name), json.dumps(sized))
    ledger.write_text(text, encoding="utf-8", newline="\n")
    resolve_catalog(paths)

    outcome = categorize(paths)
    after = _catalog(paths)
    sizes = {i: (r.get("volumeMl"), r.get("weightG")) for i, r in after.items()}
    assert sizes["games-workshop/BRUSH1"] == (None, 60)
    assert sizes["games-workshop/POT1"] == (12, None)  # the paint's word, not the shop's title
    assert sizes["games-workshop/MYST1"] == (None, None)  # nothing says it is a supply
    assert dict(outcome.sized) == {"title": 1, "paint-archive": 1}
    assert not categorize(paths).sized


def test_a_dry_run_writes_nothing(tmp_path: Path) -> None:
    paths = _seed(tmp_path)
    before = {p: p.read_bytes() for p in sorted(paths.catalog_products.glob("*.yaml"))}

    outcome = categorize(paths, apply=False)

    assert outcome.decided == 2
    assert {p: p.read_bytes() for p in sorted(paths.catalog_products.glob("*.yaml"))} == before
    assert not paths.categorize_review.exists()


def test_a_rule_naming_an_undeclared_category_fails_the_run(tmp_path: Path) -> None:
    """Validated against the TABLE, not just its output: a clause naming an undeclared value that
    happens to match nothing today would sit undetected until the day the store adds that value."""
    paths = _seed(tmp_path)
    write_yaml(
        paths.category_rules / "ret-shop.yaml",
        {
            "source": "ret-shop", "reason": "typo",
            "clauses": [{"category": "miniature", "hintEquals": {"productType": "Never Seen"}}],
        },
    )
    with pytest.raises(ValueError, match="not declared"):
        categorize(paths)


def test_the_worklist_counts_only_products_that_are_still_undecided(tmp_path: Path) -> None:
    """What makes `unmapped` a worklist rather than a census. A raw value appearing on 900
    already-decided products is not work; one appearing on 900 undecided ones is the next table
    entry worth writing."""
    paths = _seed(tmp_path)
    categorize(paths)
    review = read_yaml(paths.categorize_review)

    assert review["summary"] == {
        "products": 4, "undecided": 1, "decidedThisRun": 2,
        "byBasis": {"mapped": 1, "paint-barcode": 1, "stated": 1, "unknown": 1},
        # the brush and the pot belong to nothing; the codex and the mystery are open questions
        "gameSystemsByBasis": {"not-applicable": 2, "unknown": 2},
        "settingsByBasis": {"not-applicable": 2, "unknown": 2},
            "rolesByBasis": {"none": 2, "unknown": 2},
    }
    values = {row["value"] for row in review["unmapped"]["ret-shop"]}
    assert values == {"productType=Unlabelled"}  # the decided rows' values are absent
    assert review["deadClauses"] == []


def test_identifiers_dates_and_retail_prices_never_rank_as_unmapped_taxonomy() -> None:
    """GW's trade sheets (2026-12-20) add a pack code, a case GTIN, a pack quantity, a release
    date, a rebuilt-check-digit mark and retail prices per currency (`rrp`, which `flatten_hints`
    turns into `rrp.AUD`): facts about a product, not shelves it was filed on. The trade sheets'
    own taxonomy -- system and shelf module -- stays visible."""
    from warhub_acquisition.categorize.stage import Outcome, _count_unmapped

    member = Observation(
        key="mfr-gw-trade:99189961266", name="TN: BLACKSTONE VOID 1 12ML ROW", manufacturer="games-workshop",
        firstSeen="2026-12-20", lastSeen="2026-12-20", extractor="gw-trade-sheets",
        hints={"packCode": "9918996126606", "caseGtin": "99189961266060", "packQuantity": 6,
               "releaseDate": "2026-10-24", "eanCheckDigit": "rebuilt", "rrp": {"AUD": 7.77, "NZD": 8.88},
               "tradeSystem": "Warhammer Colour", "tradeModule": "E:P210"},
    )
    outcome = Outcome()
    _count_unmapped(outcome, [member])

    assert set(outcome.unmapped["mfr-gw-trade"]) == {"tradeSystem=Warhammer Colour", "tradeModule=E:P210"}


def test_the_summary_survives_a_second_run(tmp_path: Path) -> None:
    """Running twice is a no-op the second time -- the first left nothing replaceable -- so a
    report phrased as "decided N this run" would read 0 for a perfectly healthy catalog. The
    catalog figures have to be the ones that mean something, or the section trains a reader to
    ignore it."""
    paths = _seed(tmp_path)
    categorize(paths)
    first = read_yaml(paths.categorize_review)["summary"]
    outcome = categorize(paths)
    second = read_yaml(paths.categorize_review)["summary"]

    assert outcome.decided == 0 and second["decidedThisRun"] == 0
    assert {k: v for k, v in first.items() if k != "decidedThisRun"} == {
        k: v for k, v in second.items() if k != "decidedThisRun"
    }


def test_a_dead_clause_is_reported(tmp_path: Path) -> None:
    """A clause matching NO observation is nearly always a typo -- `hintEquals` is exact and a
    store's value can differ by a case or a stray space ("Paint set" beside "Paint Set" at
    Warlord, both real). Nothing announces it: a table with a broken line and a store with no
    taxonomy produce identical output. Counted over ALL evidence, not over what this run decided,
    because otherwise every clause looks dead once the catalog is already categorized -- which is
    exactly when someone reads the file."""
    paths = _seed(tmp_path)
    write_yaml(
        paths.category_rules / "ret-shop.yaml",
        {
            "source": "ret-shop", "reason": "one live clause and one typo",
            "clauses": [
                {"category": "hobby-auxiliary", "hintEquals": {"productType": "Brushes"}},
                {"category": "paint", "hintEquals": {"productType": "brushes"}},
            ],
        },
    )
    categorize(paths)
    assert read_yaml(paths.categorize_review)["deadClauses"] == ["ret-shop productType=brushes"]


def test_a_table_for_a_paint_source_is_refused(tmp_path: Path) -> None:
    """DEAD BY CONSTRUCTION, and it took two committed tables to notice.
    `select_product_observations` admits a `catalog: paints` source's rows only where
    `crossoverToProducts` selects them, and every selected row arrives with a category already
    stamped -- so it is `stated` and this stage never reaches it. Tables for mfr-monument and
    mfr-turbodork were written and committed before the dead-clause report showed all fourteen of
    their clauses matching nothing."""
    paths = _seed(tmp_path)
    write_yaml(
        paths.sources / "mfr-pots.yaml",
        {"id": "mfr-pots", "kind": "manufacturer", "strategy": "shopify-paints", "catalog": "paints"},
    )
    write_yaml(
        paths.category_rules / "mfr-pots.yaml",
        {"source": "mfr-pots", "reason": "looks useful, cannot fire",
         "clauses": [{"category": "paint", "hintEquals": {"productType": "Paint"}}]},
    )
    with pytest.raises(ValueError, match="can never fire"):
        categorize(paths)


# --- the name lexicon -------------------------------------------------------------------------


def test_a_lexicon_pattern_that_does_not_compile_is_rejected() -> None:
    with pytest.raises(ValueError, match="does not compile"):
        LexiconEntry(nameMatches="(unclosed", category="book", measured="n/a")


def test_a_lexicon_entry_must_carry_its_measurement() -> None:
    """Required here, unlike a rule table's optional `note`. A lexicon entry is the weakest signal
    the stage acts on and the easiest to write carelessly, so the number that justified it belongs
    in the file rather than in a commit message nobody will find."""
    with pytest.raises(ValueError, match="measured"):
        LexiconEntry(nameMatches="x", category="book")


def test_lexicon_order_decides() -> None:
    """First match wins, so a narrow pattern goes first. This is the real case: `INDEX CARDS: DARK
    ANGELS` is a deck of reference cards, and the `INDEX` pattern would otherwise call 146 of them
    books -- categories.yaml puts reference cards in `game-accessory`, "played with, not read"."""
    lexicon = Lexicon(
        reason="test",
        entries=[
            LexiconEntry(nameMatches=r"\bINDEX CARDS\b", category="game-accessory", measured="n/a"),
            LexiconEntry(nameMatches=r"^\s*(CODEX|INDEX)\b", category="book", measured="n/a"),
        ],
    )
    assert lexicon.match("INDEX CARDS: DARK ANGELS (ENG)").category == "game-accessory"
    assert lexicon.match("INDEX: ADEPTA SORORITAS").category == "book"
    assert lexicon.match("Some Space Marines") is None


def test_the_lexicon_runs_only_when_nothing_stronger_did(tmp_path: Path) -> None:
    """LAST, and only on products still resting on a fallback. A store's filing and the paint
    catalog's barcode are statements about the product; a name pattern is an inference from how it
    is written, so it may not overrule either."""
    members = [_observation("ret-a:1", "ret-a", name="Big Brush 30ml", hints={"productType": "Bits"})]
    rules = _rules(**{"ret-a": [{"category": "hobby-auxiliary", "hintEquals": {"productType": "Bits"}}]})
    lexicon = Lexicon(
        reason="test",
        entries=[LexiconEntry(nameMatches=r"\b\d+\s?ML\b", category="paint", measured="n/a")],
    )
    kinds = {"ret-a": "retailer"}

    mapped, _ = decide("e", members, kinds, rules, [], frozenset(), "Big Brush 30ml", lexicon)
    assert (mapped.category, mapped.basis) == ("hobby-auxiliary", "mapped")

    by_barcode, _ = decide("e", members, kinds, {}, ["7"], frozenset({"7"}), "Big Brush 30ml", lexicon)
    assert (by_barcode.category, by_barcode.basis) == ("paint", "paint-barcode")

    by_name, _ = decide("e", members, kinds, {}, [], frozenset(), "Big Brush 30ml", lexicon)
    assert (by_name.category, by_name.basis) == ("paint", "lexicon")
    assert by_name.why == r"name matches /\b\d+\s?ML\b/"


def test_a_lexicon_entry_naming_an_undeclared_category_fails_the_run(tmp_path: Path) -> None:
    paths = _seed(tmp_path)
    write_yaml(
        paths.taxonomy / "category-lexicon.yaml",
        {"reason": "typo", "entries": [
            {"nameMatches": "Mystery", "category": "mystery-box", "measured": "n/a"}]},
    )
    with pytest.raises(ValueError, match="not declared"):
        categorize(paths)


def test_a_missing_lexicon_is_not_an_error(tmp_path: Path) -> None:
    paths = _seed(tmp_path)
    assert load_lexicon(paths.taxonomy) is None
    assert categorize(paths).decided == 2


# --- the committed tables ---------------------------------------------------------------------


def test_every_committed_rule_file_names_a_real_source_and_declared_values() -> None:
    """A table for a source that does not exist, or naming a category the vocabulary does not
    declare, decides nothing and says nothing about it -- so it is checked here rather than being
    discovered on the night a store starts emitting the value."""
    rules_dir = REPO_ROOT / "data/catalog/taxonomy/category-rules"
    if not rules_dir.exists():
        pytest.skip("no committed rule tables")
    sources_dir = REPO_ROOT / "data/catalog/sources"
    vocabulary = yaml.safe_load(
        (REPO_ROOT / "data/catalog/taxonomy/categories.yaml").read_text(encoding="utf-8")
    )
    categories = {entry["slug"] for entry in vocabulary["categories"]}
    packagings = {entry["slug"] for entry in vocabulary["packaging"]}

    lexicon_path = REPO_ROOT / "data/catalog/taxonomy/category-lexicon.yaml"
    if lexicon_path.exists():
        lexicon = load_lexicon(REPO_ROOT / "data/catalog/taxonomy")
        assert lexicon.entries, "the lexicon exists but holds no entry"
        for entry in lexicon.entries:
            assert entry.category in categories, (
                f"lexicon: category {entry.category!r} is not declared in categories.yaml"
            )

    tables = load_category_rules(rules_dir)
    assert tables, "the rules directory exists but holds no table"
    systems = {
        entry["slug"] for entry in yaml.safe_load(
            (REPO_ROOT / "data/catalog/taxonomy/game-systems.yaml").read_text(encoding="utf-8")
        )["gameSystems"]
    }
    factions = {
        entry["slug"] for entry in yaml.safe_load(
            (REPO_ROOT / "data/catalog/taxonomy/factions.yaml").read_text(encoding="utf-8")
        )["factions"]
    }
    settings_path = REPO_ROOT / "data/catalog/taxonomy/settings.yaml"
    settings = {
        entry["slug"] for entry in yaml.safe_load(settings_path.read_text(encoding="utf-8"))["settings"]
    } if settings_path.exists() else set()
    manufacturers = {
        entry["slug"] for entry in yaml.safe_load(
            (REPO_ROOT / "data/catalog/taxonomy/manufacturers.yaml").read_text(encoding="utf-8")
        )["manufacturers"]
    }
    for scope, table in tables.items():
        # A table is scoped to a FEED or to a MAKER, and each is held to its own register: a
        # source must have a descriptor, a manufacturer must be in the taxonomy. Either way a
        # table naming something that does not exist can never fire, and a dead table is
        # indistinguishable from a store that publishes no taxonomy.
        if table.manufacturer is not None:
            assert scope in manufacturers, f"{scope} is not a declared manufacturer"
        else:
            assert (sources_dir / f"{scope}.yaml").exists(), f"{scope} has no source descriptor"
        for clause in [*table.clauses, *table.noneOf]:
            assert clause.category is None or clause.category in categories, (
                f"{scope}: category {clause.category!r} is not declared in categories.yaml"
            )
            assert clause.packaging is None or clause.packaging in packagings, (
                f"{scope}: packaging {clause.packaging!r} is not declared in categories.yaml"
            )
            # A rule may not mint a game system or faction the taxonomy has never heard of --
            # the same guard the category vocabulary has always had, extended to the dimensions
            # a clause can now decide.
            unknown = [s for s in clause.gameSystems if s not in systems]
            assert not unknown, (
                f"{scope}: gameSystems {unknown!r} are not declared in game-systems.yaml"
            )
            unknown = [s for s in clause.settings if s not in settings]
            assert not unknown, (
                f"{scope}: settings {unknown!r} are not declared in settings.yaml"
            )
            assert clause.faction is None or clause.faction in factions, (
                f"{scope}: faction {clause.faction!r} is not declared in factions.yaml"
            )


# --- manufacturer tables: a maker's own product code as a signal ------------------------------

from warhub_acquisition.categorize.rules import SourceRules  # noqa: E402


def _table(**kwargs) -> dict:
    return {"reason": "measured", **kwargs}


def test_a_clause_must_decide_something_and_a_veto_must_decide_nothing() -> None:
    with pytest.raises(ValidationError, match="decide at least one"):
        SourceRules.model_validate(_table(
            manufacturer="m", clauses=[{"codeMatches": "^X", "note": "nothing"}]))
    with pytest.raises(ValidationError, match="must decide nothing"):
        SourceRules.model_validate(_table(
            manufacturer="m",
            clauses=[{"codeMatches": "^X", "gameSystems": ["g"]}],
            noneOf=[{"codeMatches": "^Y", "gameSystems": ["g"]}]))


def test_a_table_names_exactly_one_scope() -> None:
    with pytest.raises(ValidationError, match="exactly one of source/manufacturer"):
        SourceRules.model_validate(_table(clauses=[{"codeMatches": "^X", "gameSystems": ["g"]}]))
    with pytest.raises(ValidationError, match="exactly one of source/manufacturer"):
        SourceRules.model_validate(_table(
            source="s", manufacturer="m", clauses=[{"nameMatches": "x", "gameSystems": ["g"]}]))


def test_a_source_table_may_not_read_the_products_code() -> None:
    """A code belongs to the product; a source table only ever speaks for one store's own words."""
    with pytest.raises(ValidationError, match="does not own"):
        SourceRules.model_validate(_table(
            source="ret-x", clauses=[{"codeMatches": "^X", "gameSystems": ["g"]}]))


def test_code_clauses_match_the_product_code_not_the_name() -> None:
    from warhub_acquisition.resolve.crossover import clause_matches

    clause = {"codeMatches": r"^\d{4}02"}
    # GW digits 5-6 == 02 is Age of Sigmar.
    assert clause_matches("", {}, clause, "99120299039")
    assert not clause_matches("", {}, clause, "99120199039")
    # The name is not consulted, so a product merely *called* something cannot spoof a code rule.
    assert not clause_matches("99120299039", {}, clause, "")


def test_a_clause_answering_another_question_no_longer_swallows_the_category() -> None:
    """ONE SCAN PER AXIS. `mfr-b` files this product's GAME and says nothing about what it is;
    `ret-a` says what it is. Under the old single scan the higher-kind source matched first and
    the product came out with no category at all -- measured on the committed data, that was
    happening to 83 products, 80 of them ret-goblingaming rows blocked by mfr-manticgames."""
    members = [
        _observation("ret-a:1", "ret-a", hints={"productType": "Paints"}),
        _observation("mfr-b:1", "mfr-b", hints={"productType": "Kings of War"}),
    ]
    rules = _rules(
        **{
            "ret-a": [{"category": "paint", "hintEquals": {"productType": "Paints"}}],
            "mfr-b": [{"gameSystems": ["kings-of-war"], "hintEquals": {"productType": "Kings of War"}}],
        }
    )
    decision, _ = decide(
        "e", members, {"ret-a": "retailer", "mfr-b": "manufacturer"}, rules, [], frozenset()
    )
    assert (decision.category, decision.basis) == ("paint", "mapped")
    assert decision.gameSystems == ("kings-of-war",)


def test_a_packaging_only_clause_writes_its_packaging() -> None:
    """A table that settled only `packaging` used to write nothing at all, because the stage
    gated the write on the category. Five committed clauses did exactly that."""
    members = [_observation("ret-a:1", "ret-a", hints={"productType": "Digital"})]
    rules = _rules(**{"ret-a": [{"packaging": "digital", "hintEquals": {"productType": "Digital"}}]})
    decision, _ = decide("e", members, {"ret-a": "retailer"}, rules, [], frozenset())
    assert decision is not None
    assert (decision.category, decision.packaging) == (None, "digital")


def test_a_veto_silences_only_the_axes_it_names() -> None:
    """GW's Forge World veto is about the GAME -- the code names a production line that supplies
    six systems. It was also suppressing a `miniatures` answer that is 99.8% pure on the same
    products, because a veto used to stop the whole table."""
    rules = {
        "gw": SourceRules(
            manufacturer="gw",
            reason="test",
            noneOf=[CategoryClause(codeMatches=r"^\d{2}8[56]", blocks=["gameSystems"])],
            clauses=[
                CategoryClause(codeMatches=r"^\d{2}8[56]", category="miniatures"),
                CategoryClause(codeMatches=r"^\d{4}30", gameSystems=["horus-heresy"]),
            ],
        )
    }
    decision, _ = decide(
        "e", [], {}, rules, [], frozenset(), name="Astraeus", manufacturer="gw", code="99860112345",
    )
    assert (decision.category, decision.basis) == ("miniatures", "code")
    assert decision.gameSystems == ()


def test_a_veto_with_no_blocks_still_silences_everything() -> None:
    rules = {
        "gw": SourceRules(
            manufacturer="gw",
            reason="test",
            noneOf=[CategoryClause(codeMatches=r"^\d{2}8[56]")],
            clauses=[CategoryClause(codeMatches=r"^\d{2}8[56]", category="miniatures")],
        )
    }
    decision, _ = decide(
        "e", [], {}, rules, [], frozenset(), name="Astraeus", manufacturer="gw", code="99860112345",
    )
    assert decision is None


def test_a_veto_may_only_name_real_axes() -> None:
    with pytest.raises(ValidationError, match="not axes"):
        SourceRules.model_validate(_table(source="ret-x",
            clauses=[{"nameMatches": "x", "category": "paint"}],
            noneOf=[{"nameMatches": "y", "blocks": ["gameSystem"]}]))


def test_a_deciding_clause_may_not_block() -> None:
    with pytest.raises(ValidationError, match="for `noneOf` vetoes"):
        SourceRules.model_validate(_table(source="ret-x",
            clauses=[{"nameMatches": "x", "category": "paint", "blocks": ["faction"]}]))


# --- a rule may EXTEND a claim on a set-valued field, never contradict one ----------------------


def _record(**kw):
    from warhub_acquisition.models.catalog import CanonicalProduct
    base = dict(id="m/1", name="Forge Father Squad", manufacturer="m", status="current",
                firstSeen="2026-07-01")
    return CanonicalProduct(**{**base, **kw})


def _decision(*systems):
    from warhub_acquisition.categorize.decide import Decision
    return Decision(category=None, packaging=None, basis="", why="",
                    gameSystems=tuple(systems), game_systems_basis="mapped",
                    game_systems_why="mfr-m categories~firefight-forge-fathers")


def _outcome():
    from warhub_acquisition.categorize.stage import Outcome
    return Outcome()


def test_a_rule_adds_a_membership_the_source_could_not_state() -> None:
    """MANTIC SELLS ONE BOX INTO TWO GAMES. legacy-catalog had to pick one and picked `deadzone`;
    the store's own shelves say Deadzone AND Firefight. Adding the second contradicts nothing --
    the rule's set contains everything the catalog already claims."""
    from warhub_acquisition.categorize.stage import _apply_game_systems
    record = _record(gameSystems=["deadzone"], gameSystemsBasis="stated")
    outcome = _outcome()
    assert _apply_game_systems(record, _decision("deadzone", "firefight"), outcome, frozenset())
    assert record.gameSystems == ["deadzone", "firefight"]
    assert outcome.conflicts == []


def test_a_rule_that_would_drop_a_stated_system_is_reported_instead() -> None:
    from warhub_acquisition.categorize.stage import _apply_game_systems
    record = _record(gameSystems=["deadzone"], gameSystemsBasis="stated")
    outcome = _outcome()
    assert not _apply_game_systems(record, _decision("firefight"), outcome, frozenset())
    assert record.gameSystems == ["deadzone"]
    assert [c.kind for c in outcome.conflicts] == ["gameSystem-disagreement"]


def test_an_empty_list_is_filled_by_the_same_containment_test() -> None:
    from warhub_acquisition.categorize.stage import _apply_game_systems
    record = _record(gameSystemsBasis="unknown")
    outcome = _outcome()
    assert _apply_game_systems(record, _decision("firefight"), outcome, frozenset())
    assert (record.gameSystems, record.gameSystemsBasis) == (["firefight"], "mapped")


def test_a_maintainers_decision_is_never_extended() -> None:
    """The 78 Kill Team entries in overrides.yaml are a decision that those products are
    `kill-team` AND NOT `warhammer-40k`. Extending the set would quietly undo it."""
    from warhub_acquisition.categorize.stage import _apply_game_systems
    record = _record(gameSystems=["kill-team"], gameSystemsBasis="override")
    outcome = _outcome()
    assert not _apply_game_systems(
        record, _decision("kill-team", "warhammer-40k"), outcome, frozenset())
    assert record.gameSystems == ["kill-team"]
    # ...AND IT IS NOT REPORTED EITHER. An override is the record that someone weighed this exact
    # product, so a source contradicting it is the thing they decided against, not an open
    # question. GW's own store shelves those Kill Team boxes under `Warhammer 40,000 > Unit Type`
    # -- which is WHY the overrides exist -- and reporting that every night would be the review
    # file arguing with a decision instead of surfacing one.
    assert outcome.conflicts == []


def test_a_catch_all_is_replaced_rather_than_extended() -> None:
    from warhub_acquisition.categorize.stage import _apply_game_systems
    record = _record(gameSystems=["other-games"], gameSystemsBasis="stated")
    outcome = _outcome()
    assert _apply_game_systems(record, _decision("necromunda"), outcome, frozenset({"other-games"}))
    assert record.gameSystems == ["necromunda"]


def test_a_catch_all_beside_a_real_claim_is_not_replaced() -> None:
    """Refining `[other-games]` is informative; replacing `[warhammer-40k, other-games]` would drop
    a real claim to gain a guess."""
    from warhub_acquisition.categorize.stage import _apply_game_systems
    record = _record(gameSystems=["other-games", "warhammer-40k"], gameSystemsBasis="stated")
    outcome = _outcome()
    assert not _apply_game_systems(
        record, _decision("necromunda"), outcome, frozenset({"other-games"}))
    assert record.gameSystems == ["other-games", "warhammer-40k"]


def test_a_rule_that_merely_agrees_does_not_demote_the_basis() -> None:
    """AGREEMENT IS NOT AN EXTENSION. A table naming exactly what a source already stated must
    leave the record alone -- rewriting it would set `gameSystemsBasis: mapped` and lose the fact
    that a source said it. Measured when the test read `<=` instead of `<`: 4,242 products
    silently traded `stated` provenance for a rule that agreed with them."""
    from warhub_acquisition.categorize.stage import _apply_game_systems
    record = _record(gameSystems=["firefight"], gameSystemsBasis="stated")
    outcome = _outcome()
    assert not _apply_game_systems(record, _decision("firefight"), outcome, frozenset())
    assert (record.gameSystems, record.gameSystemsBasis) == (["firefight"], "stated")
    assert outcome.conflicts == []


# --- the settings axis and `generic` ------------------------------------------------------------


def _settings():
    from warhub_acquisition.taxonomy import Settings
    return Settings({"wwii": "Second World War", "w40k": "Warhammer 40,000"},
                    {"bolt-action": "wwii", "warhammer-40k": "w40k"})


def _setting_decision(*settings, generic=False):
    from warhub_acquisition.categorize.decide import Decision
    return Decision(category=None, packaging=None, basis="", why="",
                    settings=tuple(settings), settings_basis="code",
                    settings_why="games-workshop code~novel", generic=generic,
                    generic_why="ret-shop productType=Dice" if generic else None)


def test_a_settings_clause_places_a_product_no_game_clause_could() -> None:
    """A novel: the code names its universe and no game, and the record says both."""
    from warhub_acquisition.categorize.stage import _apply_settings
    from warhub_acquisition.resolve.attributes import complete_membership_bases
    record = _record(name="Horus Rising", category="book", gameSystemsBasis="unknown",
                     settingsBasis="unknown")
    outcome = _outcome()
    assert _apply_settings(record, _setting_decision("w40k"), outcome, _settings())
    assert (record.settings, record.settingsBasis) == (["w40k"], "code")
    settled = complete_membership_bases(record, {}, _settings())
    assert settled.gameSystemsBasis == "setting"


def test_a_settings_clause_agreeing_with_the_derived_setting_changes_nothing() -> None:
    from warhub_acquisition.categorize.stage import _apply_settings
    record = _record(gameSystems=["bolt-action"], gameSystemsBasis="stated",
                     settings=["wwii"], settingsBasis="derived")
    outcome = _outcome()
    assert not _apply_settings(record, _setting_decision("wwii"), outcome, _settings())
    assert outcome.conflicts == []


def test_a_settings_clause_contradicting_the_games_setting_is_reported() -> None:
    from warhub_acquisition.categorize.stage import _apply_settings
    record = _record(gameSystems=["bolt-action"], gameSystemsBasis="stated",
                     settings=["wwii"], settingsBasis="derived")
    outcome = _outcome()
    assert not _apply_settings(record, _setting_decision("w40k"), outcome, _settings())
    assert [c.kind for c in outcome.conflicts] == ["setting-disagreement"]
    assert record.settings == ["wwii"]


def test_generic_answers_both_axes_where_nothing_placed_the_product() -> None:
    from warhub_acquisition.categorize.stage import _apply_generic
    record = _record(name="D6 Dice - white (30)", category="game-accessory",
                     gameSystemsBasis="unknown", settingsBasis="unknown")
    outcome = _outcome()
    assert _apply_generic(record, _setting_decision(generic=True), outcome)
    assert (record.gameSystemsBasis, record.settingsBasis) == ("not-applicable", "not-applicable")


def test_generic_against_a_stated_game_is_ignored_not_an_erasure_and_not_a_conflict() -> None:
    """The weaker claim yields to the specific one, quietly: a product on a generic shelf that a
    source also places in a game is that game's product, and saying so every night is not a
    question for anyone."""
    from warhub_acquisition.categorize.stage import _apply_generic
    record = _record(gameSystems=["bolt-action"], gameSystemsBasis="stated")
    outcome = _outcome()
    assert not _apply_generic(record, _setting_decision(generic=True), outcome)
    assert record.gameSystems == ["bolt-action"]
    assert outcome.conflicts == []


def test_a_generic_clause_is_a_decision_and_a_veto_may_not_name_it_as_an_axis() -> None:
    from pydantic import ValidationError
    SourceRules.model_validate(_table(source="ret-x",
                                      clauses=[{"hintEquals": {"productType": "Dice"}, "generic": True}]))
    with pytest.raises(ValidationError, match="not axes"):
        SourceRules.model_validate(_table(
            source="ret-x",
            clauses=[{"hintEquals": {"productType": "Dice"}, "category": "game-accessory"}],
            noneOf=[{"hintEquals": {"productType": "Mat"}, "blocks": ["generic"]}]))


def test_decide_carries_settings_and_generic_from_a_source_table() -> None:
    from warhub_acquisition.categorize.decide import decide
    rules = {
        "ret-x": SourceRules.model_validate(_table(source="ret-x", clauses=[
            {"hintEquals": {"productType": "Novel"}, "settings": ["w40k"]},
            {"hintEquals": {"productType": "Dice"}, "generic": True},
        ])),
    }
    novel = [_observation("ret-x:1", "ret-x", hints={"productType": "Novel"})]
    decision, _ = decide("e", novel, {"ret-x": "retailer"}, rules, [], frozenset())
    assert (decision.settings, decision.settings_basis) == (("w40k",), "mapped")
    assert not decision.generic
    dice = [_observation("ret-x:2", "ret-x", hints={"productType": "Dice"})]
    decision, _ = decide("e", dice, {"ret-x": "retailer"}, rules, [], frozenset())
    assert decision.generic and decision.settings == ()


# --- membership: the whole claim ---------------------------------------------------------------


def test_the_winning_sources_own_stated_game_joins_its_shelf_claim() -> None:
    """Warlord's store types `productType: Bolt Action` (the stated hint) and tags the same Order
    Dice `gates-of-antares`. Both are one store's answer, so the claim is the union."""
    members = [
        _observation("mfr-w:dice", "mfr-w", manufacturer="warlord-games",
                     hints={"gameSystem": "bolt-action", "tags": ["gates-of-antares"]}),
    ]
    rules = _rules(**{"mfr-w": [{"gameSystems": ["gates-of-antares"],
                                 "hintContainsAny": {"tags": ["gates-of-antares"]}}]})
    decision, conflicts = decide(
        "e", members, {"mfr-w": "manufacturer"}, rules, [], frozenset(),
        name="Order Dice - Jet Black", manufacturer="warlord-games",
    )
    assert decision.gameSystems == ("bolt-action", "gates-of-antares")
    assert decision.game_systems_basis == "mapped"
    assert conflicts == []


def test_a_lower_ranked_shelf_claim_does_not_join_a_curated_statement() -> None:
    """The frozen import (curated) says Deadzone; the maker's own store shelves it under DreadBall.
    The maker's claim is assembled WITHOUT the curated value, so the stage reports rather than
    extends -- a manufacturer's shelf argues with a curated word, it does not overrule it."""
    members = [
        _observation("legacy:chovar", "legacy", manufacturer="mantic-games",
                     hints={"gameSystem": "deadzone"}),
        _observation("mfr-m:chovar", "mfr-m", manufacturer="mantic-games",
                     hints={"categories": ["dreadball"]}),
    ]
    rules = _rules(**{"mfr-m": [{"gameSystems": ["dreadball"],
                                 "hintContainsAny": {"categories": ["dreadball"]}}]})
    decision, _ = decide(
        "e", members, {"legacy": "curated", "mfr-m": "manufacturer"}, rules, [], frozenset(),
        name="Giant Chovar Psychozoan", manufacturer="mantic-games",
    )
    assert decision.gameSystems == ("dreadball",)


def test_the_products_own_name_joins_a_shelf_claim_at_manufacturer_rank() -> None:
    """GW's trade sheet files a Kill Team datacard pack under a 40k section; the product's own
    name says Kill Team. The name is the maker speaking, so the claim is both -- and a code-range
    clause in the same table stays a fill, consulted only when nothing else spoke."""
    members = [
        _observation("mfr-gw-trade:1", "mfr-gw-trade", hints={"tradeCategory": "40K - Generic"}),
    ]
    rules = _rules(**{"mfr-gw-trade": [{"gameSystems": ["warhammer-40k"],
                                        "hintEquals": {"tradeCategory": "40K - Generic"}}]})
    rules["games-workshop"] = SourceRules(
        manufacturer="games-workshop", reason="test",
        clauses=[
            CategoryClause(gameSystems=["kill-team"], nameMatches=r"\bK/T\b"),
            CategoryClause(gameSystems=["horus-heresy"], codeMatches=r"^1505"),
        ],
    )
    decision, _ = decide(
        "e", members, {"mfr-gw-trade": "manufacturer"}, rules, [], frozenset(),
        name="K/T DATACARDS: BROOD BROTHERS", manufacturer="games-workshop", code="15050117003",
    )
    assert decision.gameSystems == ("kill-team", "warhammer-40k")
    assert decision.game_systems_basis == "mapped"
    assert "games-workshop name~" in decision.game_systems_why

    # nothing shelved it: the name alone decides, and the code range is not reached
    alone, _ = decide(
        "e", members, {"mfr-gw-trade": "manufacturer"}, {"games-workshop": rules["games-workshop"]},
        [], frozenset(), name="K/T DATACARDS: BROOD BROTHERS", manufacturer="games-workshop",
        code="15050117003",
    )
    assert (alone.gameSystems, alone.game_systems_basis) == (("kill-team",), "code")

    # a generic verdict from the shelf outranks the code-range fill, and not the name: the shelf
    # says the product belongs to no game, a range says what the block probably is, and the name
    # is printed on the box
    generic_rules = _rules(**{"mfr-gw-trade": [{"generic": True,
                                                "hintEquals": {"tradeCategory": "40K - Generic"}}]})
    generic_rules["games-workshop"] = rules["games-workshop"]
    named, _ = decide(
        "e", members, {"mfr-gw-trade": "manufacturer"}, generic_rules, [], frozenset(),
        name="K/T DATACARDS: BROOD BROTHERS", manufacturer="games-workshop", code="15050117003",
    )
    assert named.generic and named.gameSystems == ("kill-team",)
    generic_rules["games-workshop"] = SourceRules(
        manufacturer="games-workshop", reason="test",
        clauses=[CategoryClause(gameSystems=["horus-heresy"], codeMatches=r"^1505")],
    )
    silent, _ = decide(
        "e", members, {"mfr-gw-trade": "manufacturer"}, generic_rules, [], frozenset(),
        name="DATACARDS: BROOD BROTHERS", manufacturer="games-workshop", code="15050117003",
    )
    assert silent.generic and silent.gameSystems == ()


@pytest.mark.parametrize(("name", "code", "games"), [
    # a code block GW shares between games: the name tells them apart
    ("Warhammer Quest: Darkwater (English)", "60010799029", ("warhammer-quest",)),
    ("Blackstone Fortress: Escalation (FRA)", "02220799015", ("blackstone-fortress",)),
    ("Age of Sigmar: Forbidden Power (FRA)", "04120701002", ("age-of-sigmar",)),
    ("Warhammer Underworlds: Embergard (ENG)", "60010799027", ("warhammer-underworlds",)),
    ("The Horus Heresy: Burning of Prospero", "60010101002", ("horus-heresy",)),
    ("Warcry: Crypt of Blood (English)", "60010299042", ("warcry",)),
    ("Age of Sigmar: Warcry Core Book (ENG)", "60040299080", ("warcry",)),
    # a daemon kit serves two games, a codex or a battletome one of them
    ("Bloodcrushers of Khorne", "99129915007", ("age-of-sigmar", "warhammer-40k")),
    ("Codex: Chaos Daemons (English)", "60030115003", ("warhammer-40k",)),
    ("Blades of Khorne: Bloodletters", "99129915073", ("age-of-sigmar",)),
    ("Warcry: Daemons of Khorne Cards", "99220201014", ("warcry",)),
    ("Dexcessa the Talon of Slaanesh", "99129915059", ()),
    # a name that holds another game's words
    ("Kill Team Codex: Shadowvaults (ENG)", "60030199046", ("kill-team",)),
    ("Old World Alliance Blood Bowl Team – The Middenheim Maulers", "99120999018", ("blood-bowl",)),
    ("Eldar Flesh - Dry Paint - 12ml", "", ()),
])
def test_the_games_the_makers_own_table_reads_in_a_name(
    name: str, code: str, games: tuple[str, ...],
) -> None:
    rules = load_category_rules(REPO_ROOT / "data/catalog/taxonomy/category-rules")
    decision, _ = decide(
        "e", [_observation("mfr-gw-trade:1", "mfr-gw-trade")], {"mfr-gw-trade": "manufacturer"},
        {"games-workshop": rules["games-workshop"]}, [], frozenset(),
        name=name, manufacturer="games-workshop", code=code,
    )
    assert (decision.gameSystems if decision else ()) == games


def test_a_sources_declared_fill_is_not_a_statement_and_a_catch_all_is_refined_not_united() -> None:
    """legacy-catalog's `bolt-action` is its fill bucket (SourceDescriptor.defaultHints), so it
    joins no union and outranks nothing; and GW's `other-games` is a catch-all, so a specific
    shelf refines it rather than sitting beside it."""
    members = [
        _observation("legacy:1", "legacy", manufacturer="warlord-games", hints={"gameSystem": "bolt-action"}),
        _observation("mfr-w:1", "mfr-w", manufacturer="warlord-games", hints={"tags": ["hail-caesar"]}),
    ]
    rules = _rules(**{"mfr-w": [{"gameSystems": ["hail-caesar"], "hintContainsAny": {"tags": ["hail-caesar"]}}]})
    kinds = {"legacy": "curated", "mfr-w": "manufacturer"}
    filled, _ = decide("e", members, kinds, rules, [], frozenset(), name="Oxen", manufacturer="warlord-games",
                       default_hints={"legacy": {"gameSystem": "bolt-action"}})
    assert filled.gameSystems == ("hail-caesar",)
    # without the declaration the curated word is a statement; it outranks the shelf, so no union
    claimed, _ = decide("e", members, kinds, rules, [], frozenset(), name="Oxen", manufacturer="warlord-games")
    assert claimed.gameSystems == ("hail-caesar",)

    members = [_observation("mfr-gw:1", "mfr-gw", hints={"gameSystem": "other-games", "lvl1": "Kill Team"})]
    rules = _rules(**{"mfr-gw": [{"gameSystems": ["kill-team"], "hintEquals": {"lvl1": "Kill Team"}}]})
    refined, _ = decide("e", members, {"mfr-gw": "manufacturer"}, rules, [], frozenset(),
                        name="Kill Team: X", manufacturer="games-workshop", catch_alls=frozenset({"other-games"}))
    assert refined.gameSystems == ("kill-team",)
    united, _ = decide("e", members, {"mfr-gw": "manufacturer"}, rules, [], frozenset(),
                       name="Kill Team: X", manufacturer="games-workshop")
    assert united.gameSystems == ("kill-team", "other-games")


def test_a_claim_replaces_a_classified_guess_and_a_code_range_alone_does_not() -> None:
    """`classified` means a classifier guessed where nothing spoke. A shelf or the product's own
    name is something speaking, so it replaces the guess (keeping the maker's code range); a code
    range alone only reports against it, because a range can be wrong across a decade."""
    from warhub_acquisition.categorize.stage import Outcome, _apply_game_systems
    from warhub_acquisition.models.catalog import CanonicalProduct

    def record(games, basis):
        return CanonicalProduct(
            id="mantic-games/MGKWRK302", name="Ratkin Clawshots", manufacturer="mantic-games",
            status="current", firstSeen="2026-07-01", gameSystems=games, gameSystemsBasis=basis,
        )

    members = [_observation("mfr-m:1", "mfr-m", manufacturer="mantic-games",
                            hints={"categories": ["firefight-plague"]})]
    rules = _rules(**{"mfr-m": [{"gameSystems": ["deadzone", "firefight"],
                                 "hintContainsAny": {"categories": ["firefight-plague"]}}]})
    rules["mantic-games"] = SourceRules(
        manufacturer="mantic-games", reason="test",
        clauses=[CategoryClause(gameSystems=["kings-of-war"], codeMatches=r"^MGKW")],
    )
    shelf, _ = decide("e", members, {"mfr-m": "manufacturer"}, rules, [], frozenset(),
                      name="Ratkin Clawshots", manufacturer="mantic-games", code="MGKWRK302")
    assert shelf.game_systems_claimed
    guessed = record(["kings-of-war"], "classified")
    assert _apply_game_systems(guessed, shelf, Outcome(), frozenset())
    assert (guessed.gameSystems, guessed.gameSystemsBasis) == (["deadzone", "firefight"], "mapped")
    # and the same decision against its own output finds nothing to do -- the stage is idempotent
    assert not _apply_game_systems(guessed, shelf, Outcome(), frozenset())

    # the same shelf against a STATED value of a higher kind still only reports
    stated = record(["kings-of-war"], "stated")
    outcome = Outcome()
    assert not _apply_game_systems(stated, shelf, outcome, frozenset())
    assert [c.kind for c in outcome.conflicts] == ["gameSystem-disagreement"]

    # a code range alone: a fill, not a claim -- the guess stands and the range is reported
    range_only, _ = decide("e", [], {}, {"mantic-games": rules["mantic-games"]}, [], frozenset(),
                           name="Ratkin Clawshots", manufacturer="mantic-games", code="MGKWRK302")
    assert not range_only.game_systems_claimed and range_only.gameSystems == ("kings-of-war",)
    guessed = record(["deadzone"], "classified")
    outcome = Outcome()
    assert not _apply_game_systems(guessed, range_only, outcome, frozenset())
    assert guessed.gameSystems == ["deadzone"]
    assert [c.kind for c in outcome.conflicts] == ["gameSystem-disagreement"]


def test_two_sources_of_one_kind_outvote_a_third() -> None:
    """Three retailers, two of them filing `paint-set` and one `paint`: the two decide, and the
    split is still reported. Alphabetical order used to decide it."""
    members = [
        _observation("ret-a:1", "ret-a", hints={"productType": "Paints"}),
        _observation("ret-b:1", "ret-b", hints={"productType": "Paint Sets"}),
        _observation("ret-c:1", "ret-c", hints={"productType": "Sets"}),
    ]
    rules = _rules(
        **{
            "ret-a": [{"category": "paint", "hintEquals": {"productType": "Paints"}}],
            "ret-b": [{"category": "paint-set", "hintEquals": {"productType": "Paint Sets"}}],
            "ret-c": [{"category": "paint-set", "hintEquals": {"productType": "Sets"}}],
        }
    )
    decision, conflicts = decide(
        "e", members, {"ret-a": "retailer", "ret-b": "retailer", "ret-c": "retailer"}, rules, [], frozenset()
    )
    assert (decision.category, decision.why) == ("paint-set", "ret-b productType=Paint Sets")
    assert [c.kind for c in conflicts] == ["category-disagreement"]
    # a higher kind still outranks any vote below it
    decision, _ = decide(
        "e", members, {"ret-a": "manufacturer", "ret-b": "retailer", "ret-c": "retailer"}, rules, [], frozenset()
    )
    assert decision.category == "paint"


def test_a_same_kind_tie_decides_nothing_and_falls_through() -> None:
    """Two retailers 1:1: the category is not the one whose id sorts first; it comes from the next
    rung (the maker's code range here) and the split is reported as a tie."""
    members = [
        _observation("ret-a:1", "ret-a", hints={"productType": "Paints"}),
        _observation("ret-b:1", "ret-b", hints={"productType": "Tools"}),
    ]
    rules = _rules(**{
        "ret-a": [{"category": "paint", "hintEquals": {"productType": "Paints"}}],
        "ret-b": [{"category": "hobby-auxiliary", "hintEquals": {"productType": "Tools"}}],
    })
    rules["games-workshop"] = SourceRules(
        manufacturer="games-workshop", reason="test",
        clauses=[CategoryClause(category="hobby-auxiliary", codeMatches=r"^9923")],
    )
    kinds = {"ret-a": "retailer", "ret-b": "retailer"}
    decision, conflicts = decide("e", members, kinds, rules, [], frozenset(),
                                 name="Citadel Tools: Knife", manufacturer="games-workshop", code="99239999117")
    assert (decision.category, decision.basis) == ("hobby-auxiliary", "code")
    assert [c.kind for c in conflicts] == ["category-disagreement"]
    assert conflicts[0].detail.endswith("a tie, left to the code and name rungs")
    # nothing below: undecided rather than a coin flip
    none, _ = decide("e", members, kinds, rules, [], frozenset(), name="Citadel Tools: Knife")
    assert none is None or none.category is None
    # a majority still decides, and the report says who
    members.append(_observation("ret-c:1", "ret-c", hints={"productType": "Tools"}))
    rules["ret-c"] = _rules(**{"ret-c": [{"category": "hobby-auxiliary", "hintEquals": {"productType": "Tools"}}]})["ret-c"]
    decision, conflicts = decide("e", members, {**kinds, "ret-c": "retailer"}, rules, [], frozenset(), name="Knife")
    assert (decision.category, decision.why) == ("hobby-auxiliary", "ret-b productType=Tools")
    assert conflicts[0].detail.endswith("decided hobby-auxiliary")


def test_a_classified_guess_in_a_vetoed_segment_is_cleared_so_the_setting_can_place_it() -> None:
    """Black Library's segment is vetoed for the game axis; a classifier's 40k guess there is
    cleared and the settings clause places the novel in its universe."""
    from warhub_acquisition.categorize.stage import Outcome, _apply_game_systems, _apply_settings
    from warhub_acquisition.models.catalog import CanonicalProduct
    from warhub_acquisition.taxonomy import Settings

    rules = {"games-workshop": SourceRules(
        manufacturer="games-workshop", reason="test",
        noneOf=[CategoryClause(codeMatches=r"^\d{4}\d{2}81", blocks=["gameSystems"])],
        clauses=[CategoryClause(settings=["old-world"], codeMatches=r"^\d{4}0981")],
    )}
    from warhub_acquisition.categorize.decide import game_axis_vetoed

    decision, _ = decide("e", [], {}, rules, [], frozenset(), name="Gotrek", manufacturer="games-workshop",
                         code="60040981001")
    assert decision.settings == ("old-world",)
    assert game_axis_vetoed(rules, "games-workshop", "Gotrek", "60040981001")
    assert not game_axis_vetoed(rules, "games-workshop", "Gotrek", "99120100001")
    record = CanonicalProduct(id="games-workshop/60040981001", name="Gotrek", manufacturer="games-workshop",
                              status="current", firstSeen="2026-07-01", gameSystems=["warhammer-40k"],
                              gameSystemsBasis="classified")
    assert _apply_game_systems(record, decision, Outcome(), frozenset(), vetoed_guess=True)
    assert record.gameSystems == [] and record.gameSystemsBasis == "unknown"
    assert _apply_settings(record, decision, Outcome(), Settings({"old-world": "The Old World"}, {}))
    assert record.settings == ["old-world"]
    # a stated game in the same segment is left alone
    stated = record.model_copy(update={"gameSystems": ["warhammer-40k"], "gameSystemsBasis": "stated"})
    assert not _apply_game_systems(stated, decision, Outcome(), frozenset(), vetoed_guess=True)
    assert stated.gameSystems == ["warhammer-40k"]


def test_a_catch_all_only_game_list_does_not_block_a_settings_clause() -> None:
    from warhub_acquisition.categorize.stage import Outcome, _apply_settings
    from warhub_acquisition.models.catalog import CanonicalProduct
    from warhub_acquisition.resolve.attributes import complete_membership_bases
    from warhub_acquisition.taxonomy import Settings

    settings = Settings({"warhammer-40k": "Warhammer 40,000"}, {}, frozenset(), frozenset({"other-games"}))
    record = CanonicalProduct(id="games-workshop/60020699002", name="Imperial Knights: Renegade",
                              manufacturer="games-workshop", status="current", firstSeen="2026-07-01",
                              gameSystems=["other-games"], gameSystemsBasis="stated")
    rules = {"games-workshop": SourceRules(manufacturer="games-workshop", reason="test",
                                           clauses=[CategoryClause(settings=["warhammer-40k"], codeMatches=r"^\d{4}06")])}
    decision, _ = decide("e", [], {}, rules, [], frozenset(), name="Renegade", manufacturer="games-workshop",
                         code="60020699002")
    assert _apply_settings(record, decision, Outcome(), settings, frozenset({"other-games"}))
    assert record.settings == ["warhammer-40k"]
    completed = complete_membership_bases(record, {}, settings)
    assert completed.settings == ["warhammer-40k"] and completed.gameSystemsBasis == "stated"
    # with a real game beside the catch-all, the games derive the setting as before
    placed = record.model_copy(update={"gameSystems": ["kill-team", "other-games"]})
    derived = complete_membership_bases(placed, {}, Settings({"warhammer-40k": "W"}, {"kill-team": "warhammer-40k"}, frozenset(), frozenset({"other-games"})))
    assert (derived.settings, derived.settingsBasis) == (["warhammer-40k"], "derived")


def test_an_override_is_never_refined_away_and_a_lexicon_decision_keeps_its_verdicts() -> None:
    from warhub_acquisition.categorize.stage import Outcome, _apply_game_systems
    from warhub_acquisition.models.catalog import CanonicalProduct
    from warhub_acquisition.categorize.decide import Decision

    record = CanonicalProduct(id="games-workshop/x", name="X", manufacturer="games-workshop", status="current",
                              firstSeen="2026-07-01", gameSystems=["other-games"], gameSystemsBasis="override")
    proposal = Decision(category=None, packaging=None, basis="", why="", gameSystems=("necromunda",),
                        game_systems_basis="mapped", game_systems_claimed=True)
    assert not _apply_game_systems(record, proposal, Outcome(), frozenset({"other-games"}))
    assert record.gameSystems == ["other-games"]

    members = [_observation("mfr-m:1", "mfr-m", hints={"categories": ["dice"]})]
    rules = _rules(**{"mfr-m": [{"generic": True, "hintContainsAny": {"categories": ["dice"]}}]})
    lex = Lexicon(reason="test", entries=[LexiconEntry(nameMatches=r"\bDICE\b", category="game-accessory", measured="test")])
    decision, _ = decide("e", members, {"mfr-m": "manufacturer"}, rules, [], frozenset(), name="Bolt Action Dice", lexicon=lex)
    assert (decision.category, decision.basis, decision.generic) == ("game-accessory", "lexicon", True)
