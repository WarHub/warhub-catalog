# tools/acquisition/tests/test_paint_weight.py
"""What is sold by MASS: which paints and products say so, and the decoys that must stay out.

`volumeMl` was once the only net-contents field, and nothing could decline to fill it, so the two
Green Stuff World foam-primer tubs published `volumeMl: 17, container: dropper`, inherited from the
brand-wide row of VolumeTable.cs. The archive carries values forward, so a `weightG` field alone
would have changed nothing visible: the clearing rule (Models/NetContents.cs) is what lets a mass
replace an inherited volume, and this module guards the data half of it.

A mass is read out of a NAME by `categorize/sizes.py::mass_g`, whose five clauses are pinned here.
The obvious `\\d+\\s?g\\b` is wrong in both directions at once: it takes `Bf 109G Ace`, `2G Proxies`
and `SIGNATURE SET - JOSEDAVINCI 3G` for masses, and misses `250gr`, which has no word boundary
after the `g`. The fifth clause is GRAMMAGE: a gram figure on paper is how heavy the stock is
(Vallejo's `30 sheets of Moisture Paper (60gr) 225x145`), and the tell is the word `paper` or
`sheet`, not the format beside it.

TWO LEGITIMATE ARCHIVE STATES, the pattern test_paint_overrides_gsw_dips.py established and
test_paint_volume_gsw.py reuses. Only the C# paint tool writes data/paints/brands/*.yaml and the
commit adding this does not run it, so before that run the two tubs still say `volumeMl: 17,
container: dropper` and after it they say `weightG: 250` and nothing else. Both endpoints pass
here. The states in BETWEEN are what this rejects -- above all `weightG: 250` sitting beside a
surviving `volumeMl: 17`, which is precisely what shipping the field without the clearing rule
would have produced.
"""
import json
import re
from collections import Counter
from functools import cache
from pathlib import Path

import pytest
import yaml

from warhub_acquisition.categorize.sizes import MEASURED_CATEGORIES, mass_g
from warhub_acquisition.models.catalog import CanonicalProduct
from warhub_acquisition.resolve.attributes import _HINT_FIELDS
from warhub_acquisition.resolve.layout import iter_products

REPO_ROOT = Path(__file__).resolve().parents[3]
PAINT_BRANDS = REPO_ROOT / "data/paints/brands"
PRODUCTS = REPO_ROOT / "data/catalog/products"
OVERRIDES = REPO_ROOT / "data/paints/overrides.yaml"
EVIDENCE = REPO_ROOT / "data/evidence/products"
PAINT_SCHEMA = REPO_ROOT / "tools/WarHub.Catalog.Publish/schema/paint-catalog.json"
PRODUCT_SCHEMA = REPO_ROOT / "tools/WarHub.Catalog.Publish/schema/product-catalog.json"

SLUG = "green-stuff-world"

# The pre-change state of the two tubs, named rather than inlined: "still says the table default"
# is a legitimate state until the paint tool next runs, not a magic number.
TABLE_DEFAULT_ML = 17
TABLE_DEFAULT_CONTAINER = "dropper"

# The paints whose own name states a mass. Each needs a `weightG:` in overrides.yaml.
WEIGHT_SOLD_PAINTS = {
    "Foam Primer and Coat - Black 250gr|Primer": 250,
    "Foam Primer and Coat - Grey 250gr|Primer": 250,
}
# A mass the maker prints on the pot and not in the title: `Silver` pigment is sold by the 23 g, and
# its page gives no size, where the other four metal pigments are 30 ml jars.
WEIGHT_ON_THE_LABEL = {
    "Silver|Pure Metal Pigments": 23,
}


def _yaml(path):
    return yaml.safe_load(path.read_text(encoding="utf-8")) or {}


# Cached: the three corpora are 8,547 + 22,529 + 55,096 rows and every class below re-reads them.
# Uncached this module ran ~6 minutes on its own, which is how a guard stops being run.
@cache
def _paint_records():
    if not PAINT_BRANDS.is_dir():
        pytest.skip("data/paints/brands not present")
    out = []
    for path in sorted(PAINT_BRANDS.glob("*.yaml")):
        doc = _yaml(path)
        for record in doc.get("paints") or []:
            out.append((doc.get("brandSlug") or path.stem, record))
    return out


@cache
def _products():
    if not PRODUCTS.is_dir():
        pytest.skip("data/catalog/products not present")
    return list(iter_products(PRODUCTS))


@cache
def _observation_hints():
    """`source-id -> list of hint dicts`, read once for the whole module."""
    if not EVIDENCE.is_dir():
        pytest.skip("data/evidence/products not present")
    out = {}
    for path in sorted(EVIDENCE.glob("*/observations.jsonl")):
        out[path.parent.name] = [
            json.loads(line).get("hints") or {}
            for line in path.read_text(encoding="utf-8").splitlines() if line.strip()
        ]
    return out


def _key(record):
    return f"{record['name']}|{(record.get('details') or {}).get('set') or ''}"


@cache
def _weight_overrides():
    """`{Name}|{Set}` -> weightG, the hand assertions in the green-stuff-world section."""
    if not OVERRIDES.exists():
        pytest.skip("data/paints/overrides.yaml not present")
    section = _yaml(OVERRIDES).get(SLUG) or {}
    return {k: v["weightG"] for k, v in section.items() if isinstance(v, dict) and "weightG" in v}


@cache
def _harvested_weights():
    """`(brand slug, productCode) -> weightG`, what the makers' own shops state."""
    out = {}
    for path in sorted((REPO_ROOT / "data/paints/harvest").glob("*.yaml")):
        for brand, section in _yaml(path).items():
            rows = [*((section or {}).get("enrich") or {}).values(),
                    *((section or {}).get("additions") or [])]
            out |= {(brand, row.get("productCode") or row.get("sku")): row["weightG"]
                    for row in rows if "weightG" in row}
    return out


class TestTheRuleItself:
    """Pinned against the named traps, so nobody replaces it with the regex that looks obvious."""

    @pytest.mark.parametrize("name, expected", [
        ("Foam Primer and Coat - Black 250gr", 250),
        ("WH COLOUR PLASTIC GLUE (15g) (NEU)", 15),
        ("Colour Forge Basing Sand – Fine Grit – 400g", 400),
        # every real trap in the corpus, measured 2026-08-06
        ("Jagdgeschwader 52 (JG 52) Bf109G Squadron", None),
        ("Messerschmitt Bf 109G Ace: Erich Hartmann", None),
        ("Messerschmitt Bf 109G squadron", None),
        ("Infinity: Aleph Posthumans, 2G Proxies", None),
        ("SIGNATURE SET – JOSEDAVINCI 3G", None),
        ("Ral 6007 Grün", None),
        ("Colour Forge Basing Sand – Fine Grit – 275ml", None),
        # grammage: the real case, from the 2026-09-22..29 nightlies, then two constructed
        # neighbours that fix the clause's shape (the corpus holds no second instance of either)
        ("30 sheets of Moisture Paper (60gr) 225x145 - Wet Palette", None),
        ("Wet Palette Paper Refills 60gr", None),  # no size: the paper is the tell, not the 225x145
        ("Wallpaper Paste 125g", 125),  # still a mass: a whole word, and `Wallpaper` is not paper
    ])
    def test_the_five_clauses_hold(self, name, expected):
        assert mass_g(name) == expected

    def test_the_obvious_regex_is_wrong_in_both_directions(self):
        """Why the rule is not one line. It over-matches AND under-matches simultaneously.

        Under-matching is the half that would be invisible: `250gr` has no word boundary after the
        `g`, so the naive pattern silently misses both records this whole change exists for while
        confidently reporting eight aircraft and three signature sets.
        """
        naive = re.compile(r"\d+\s?g\b", re.IGNORECASE)
        assert naive.search("Foam Primer and Coat - Black 250gr") is None
        assert naive.search("Messerschmitt Bf 109G squadron") is not None


class TestThePopulationIsWhatTheChangeWasSizedFor:
    """Two paints name a mass, and not one weight-sold RANGE."""

    def test_the_paint_archive_holds_exactly_the_two_known_records(self):
        found = {_key(r): mass_g(r["name"]) for _brand, r in _paint_records() if mass_g(r["name"])}
        assert found == WEIGHT_SOLD_PAINTS, (
            "the weight-sold paint population moved. A NEW row here is not a failure of this "
            "repo, it is a record that needs a `weightG:` assertion in data/paints/overrides.yaml "
            "and the same volume-clearing treatment as the two tubs"
        )

    def test_a_supply_whose_name_states_a_mass_publishes_it(self):
        """A model's designation is safe by its category: only a paint or a supply is weighed."""
        silent = {p["id"]: p["name"] for p in _products()
                  if p.get("category") in MEASURED_CATEGORIES
                  and mass_g(p["name"]) and p.get("weightG") != mass_g(p["name"])}
        assert not silent, f"products that name a mass and do not publish it: {silent}"

    def test_nothing_but_a_paint_or_a_supply_is_weighed(self):
        weighed = {p["id"]: p.get("category") for p in _products()
                   if p.get("weightG") is not None and p.get("category") not in MEASURED_CATEGORIES}
        assert not weighed, f"products with a mass that are not sold by it: {weighed}"

    def test_no_set_is_weight_sold_as_a_whole(self):
        """Why no VolumeTable row carries a WeightG and none should be added speculatively.

        A per-(brand, set) constant is only honest when the whole set shares it. Both weight-sold
        paints sit in Green Stuff World `Primer`, which also holds nine millilitre bottles -- so a
        `Primer` weight row would stamp grams onto them, the mirror image of the bug being fixed.
        """
        by_set = {}
        for _brand, record in _paint_records():
            set_name = (record.get("details") or {}).get("set") or ""
            by_set.setdefault(set_name, []).append(record["name"])
        for key in WEIGHT_SOLD_PAINTS:
            set_name = key.rsplit("|", 1)[1]
            members = by_set[set_name]
            by_mass = [n for n in members if mass_g(n)]
            assert len(by_mass) < len(members), (
                f"set {set_name!r} is now entirely weight-sold ({len(members)} members) -- a "
                "VolumeTable row with a WeightG is now the right home for it, and these per-record "
                "overrides should be retired in its favour"
            )


class TestEveryAssertionIsDerivedFromTheRecordsOwnName:
    """The values are re-derived here on every run, so they are single-authored but not unchecked.

    This is weaker evidence than the 15 millilitre assertions beside them in overrides.yaml, which
    join each record's own `ean` to `hints.ml` in the manufacturer's observations, and it is worth
    being explicit about why: there is no gram sibling to join against. `_ML_RE`
    (sitemap_sd_paints.py) is the only size parser in the Green Stuff World strategy and it looks
    for `ml` alone, so both tubs carry `hints: {category, categorySlug, reference}` and no size at
    all. The NAME is the same second signal that agreed with the evidence 79/79 on the millilitre
    half; the manufacturer wrote it, and `250gr` is not ambiguous.
    """

    def test_each_assertion_names_exactly_one_committed_record(self):
        """`OverrideApplier.Apply` looks the key up ordinally: a typo is a silent no-op."""
        keys = [_key(r) for _brand, r in _paint_records()]
        missing = {k: keys.count(k) for k in _weight_overrides() if keys.count(k) != 1}
        assert not missing, f"weight-assertion keys naming other than one record: {missing}"

    def test_each_asserted_mass_is_the_one_that_records_own_name_states(self):
        by_key = {_key(r): r for _brand, r in _paint_records()}
        wrong = []
        for key, asserted in _weight_overrides().items():
            record = by_key.get(key)
            if record is None:
                continue  # reported by the test above
            stated = WEIGHT_ON_THE_LABEL.get(key) or mass_g(record["name"])
            if stated != asserted:
                wrong.append((key, f"asserts {asserted} g", f"name states {stated}"))
        assert not wrong, f"weight assertions the record's own name does not support: {wrong}"

    def test_the_assertions_are_neither_short_nor_long_of_the_population(self):
        """Both directions, because under- and over-reach fail differently and both silently."""
        assert set(_weight_overrides()) == set(WEIGHT_SOLD_PAINTS) | set(WEIGHT_ON_THE_LABEL), (
            "a record whose name states a mass with no `weightG:` keeps publishing an inherited "
            "millilitre figure forever, and a `weightG:` on a record whose name states no mass is "
            "an invented net content"
        )

    def test_no_weight_assertion_moves_a_barcode(self):
        """Same claim the volume block makes: correcting contents must not become re-barcoding."""
        section = _yaml(OVERRIDES).get(SLUG) or {}
        offenders = {k: sorted(v) for k, v in section.items()
                     if "weightG" in v and ("ean" in v or "additionalEans" in v)}
        assert not offenders, f"weight assertions also asserting a barcode: {offenders}"


class TestTheArchiveIsInOneOfTheTwoLegitimateStates:
    """Before the paint tool runs, and after it. Nothing in between."""

    def test_each_weight_sold_record_either_still_says_17ml_or_says_only_its_mass(self):
        by_key = {_key(r): r for _brand, r in _paint_records()}
        for key, mass in WEIGHT_SOLD_PAINTS.items():
            details = (by_key[key].get("details") or {})
            before = (details.get("volumeMl"), details.get("container"), details.get("weightG"))
            assert before in (
                (TABLE_DEFAULT_ML, TABLE_DEFAULT_CONTAINER, None),  # tool not yet re-run
                (None, None, mass),                                  # tool re-run
            ), (
                f"{key} is in neither legitimate state: {before}. The state worth naming is "
                f"`weightG: {mass}` sitting BESIDE a surviving `volumeMl: {TABLE_DEFAULT_ML}` -- "
                "that is what adding the field without the NetContents clearing rule produces, "
                "and it is a record claiming to be two sizes at once"
            )

    def test_every_other_weight_is_the_one_the_makers_shop_states(self):
        """A mass comes from an override or from a harvest file, never from a default."""
        stated = _harvested_weights()
        strays = {(brand, _key(r)): details["weightG"] for brand, r in _paint_records()
                  if (details := r.get("details") or {}).get("weightG") is not None
                  and _key(r) not in WEIGHT_SOLD_PAINTS
                  and WEIGHT_ON_THE_LABEL.get(_key(r)) != details["weightG"]
                  and stated.get((brand, r.get("productCode"))) != details["weightG"]}
        assert not strays, f"records carrying a mass no source states: {strays}"

    def test_a_record_with_a_weight_states_no_volume(self):
        both = [_key(r) for _brand, r in _paint_records()
                if (details := r.get("details") or {}).get("weightG") is not None
                and details.get("volumeMl") is not None]
        assert not both, f"records claiming to be two sizes at once: {both}"

    def test_the_canonical_product_model_accepts_a_mass(self):
        """extra='forbid', so this fails loudly if the field is ever dropped from the model."""
        product = CanonicalProduct.model_validate(
            {"id": "x/1", "name": "n", "manufacturer": "x", "status": "current",
             "firstSeen": "2026-08-06", "weightG": 15})
        assert product.weightG == 15
        assert product.volumeMl is None  # siblings, not alternatives


class TestTheGrossShippingWeightStaysOut:
    """The trap that would have been far worse than the bug: 1,843 records instead of 2.

    `hints.grams` is Shopify's `variant.grams`, the weight of the parcel. It is already load-bearing
    with that meaning -- gen_paint_harvest.py uses TAP_SINGLE_MAX_GRAMS = 130 as a singles-vs-sets
    discriminator -- and wiring it to `weightG` would have every 22 ml Pro Acryl bottle claiming to
    contain 28 g and every Scale75 accessory claiming 1 g.
    """

    def _grams(self):
        return {source: [h["grams"] for h in hints if "grams" in h]
                for source, hints in _observation_hints().items()
                if any("grams" in h for h in hints)}

    def test_grams_is_not_a_net_contents_hint(self):
        assert "weightG" in _HINT_FIELDS, (
            "the product resolver no longer carries weightG, so a source emitting the hint would "
            "be silently dropped"
        )
        assert "grams" not in _HINT_FIELDS, (
            "`grams` is Shopify gross shipping weight on 1,843 observations. In _HINT_FIELDS it "
            "would land in CanonicalProduct.weightG and fabricate net contents on all of them"
        )

    def test_the_grams_values_are_visibly_not_net_contents(self):
        """The demonstration, not the assertion of a rule -- so the reason survives the reasoner.

        One source's range spanning three orders of magnitude over a catalogue of 18-22 ml bottles
        is only explicable as parcel weight: measured 2026-08-06, mfr-scale75 runs 1 g (`ALUMINIUM`)
        to 2450 g (`DR FLOWS PAINT CASE`) and mfr-turbodork 28 g to 34,019 g (a full display rack).
        """
        grams = self._grams()
        assert grams, "no source carries a grams hint any more; this guard is now vacuous"
        # Mission Models sells nothing that heavy: its one-ounce bottle (30 ml) weighs 57 g packed.
        assert Counter(grams.pop("mfr-mission-models", [57])).most_common(1)[0][0] == 57
        for source, values in grams.items():
            assert max(values) > 1000, (
                f"{source}'s grams hint no longer looks like a shipping weight (max "
                f"{max(values)}) -- re-read the extractor before assuming it is still gross"
            )

    def test_no_source_emits_a_weight_hint_today(self):
        """So every mass comes from a name or from the paint catalog, and nothing flows behind them.

        When a strategy does start emitting `weightG` this fails, and that is the moment to check
        it is a stated NET content off a label and not a `grams` field renamed.
        """
        emitting = {source for source, hints in _observation_hints().items()
                    if any("weightG" in h for h in hints)}
        assert not emitting, f"sources now emitting a weightG hint -- verify it is net: {emitting}"


class TestBothPublishedSchemasCarryTheField:
    """A field that reaches the archive but not the published documents is not support."""

    @pytest.mark.parametrize("schema_path, definition, minimum", [
        (PAINT_SCHEMA, "paint", None),
        (PRODUCT_SCHEMA, "product", 1),
    ])
    def test_weightG_is_published_beside_volumeMl(self, schema_path, definition, minimum):
        if not schema_path.exists():
            pytest.skip(f"{schema_path.name} not present")
        properties = json.loads(schema_path.read_text(encoding="utf-8"))["$defs"][definition]["properties"]
        assert "volumeMl" in properties, "volumeMl vanished; weightG is defined relative to it"
        assert properties["weightG"]["type"] == "integer"
        # Each side keeps its OWN convention rather than being unified in this change: the product
        # schema constrains volumeMl with `minimum: 1` and the paint schema does not.
        assert properties["weightG"].get("minimum") == properties["volumeMl"].get("minimum") == minimum
