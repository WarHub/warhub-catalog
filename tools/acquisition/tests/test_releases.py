# tools/acquisition/tests/test_releases.py
"""Which codes are releases of one product, by the maker's own store (resolve/releases.py)."""
import json
from pathlib import Path

from warhub_acquisition.models.observation import Observation
from warhub_acquisition.resolve.join import JoinResult, Matches, join_observations
from warhub_acquisition.resolve.resolver import DataPaths, resolve_catalog
from warhub_acquisition.taxonomy import Manufacturer, Taxonomy
from warhub_acquisition.yamlio import write_yaml

GW = "games-workshop"
A, B, C = "99100000001", "99100000002", "99100000003"
EAN = {A: "5011921062164", B: "5011921179398", C: "5011921255955"}
TAXONOMY = Taxonomy(
    {GW: Manufacturer(slug=GW, name="Games Workshop", codePattern=r"\d{11}", barcodesRise="5011921[0-8]")}
)
KINDS = {"mfr-store": "manufacturer", "mfr-trade": "manufacturer", "ret-shop": "retailer"}


def row(key: str, first: str = "2026-07-13", last: str = "2026-12-21", **kw: object) -> Observation:
    return Observation(
        **{"key": key, "name": "Dryads", "manufacturer": GW, "firstSeen": first, "lastSeen": last,
           "extractor": "test@1", **kw}
    )


def page(code: str, first: str, last: str, store_id: str = "prod1", **kw: object) -> Observation:
    return row(f"mfr-store:{store_id}-{code}", first, last, sku=code, **kw)


def trade(code: str) -> Observation:
    return row(f"mfr-trade:{code}", sku=code, ean=EAN[code])


def join(*rows: Observation, matches: Matches | None = None) -> JoinResult:
    return join_observations(
        list(rows), TAXONOMY, KINDS, matches or Matches(), id_outlives_code={"mfr-store": True}
    )


def links(result: JoinResult) -> dict[str, str]:
    return {a.split("/")[1]: b.split("/")[1] for a, b in result.supersessions.items()}


def test_two_codes_behind_one_page_id_are_two_releases() -> None:
    result = join(page(A, "2026-07-13", "2026-10-04"), page(B, "2026-10-12", "2026-12-21"))
    assert links(result) == {A: B}
    assert set(result.entities) == {f"{GW}/{A}", f"{GW}/{B}"}


def test_the_barcodes_say_which_is_older_when_the_store_relists_the_old_box() -> None:
    # What the store listed last is the older box: it had stock left.
    result = join(
        page(B, "2026-07-13", "2026-10-04"), page(A, "2026-10-12", "2026-12-21"), trade(A), trade(B)
    )
    assert links(result) == {A: B}


def test_a_code_without_a_barcode_goes_where_the_store_first_listed_it() -> None:
    result = join(
        page(A, "2026-07-13", "2026-08-01"), page(C, "2026-12-01", "2026-12-21"),
        page(B, "2026-09-01", "2026-10-01"), trade(A), trade(C),
    )
    assert links(result) == {A: B, B: C}


def test_an_order_the_evidence_does_not_give_is_reported_and_not_guessed() -> None:
    # B has no barcode, and the store listed it between two boxes whose barcodes run the other way.
    result = join(
        page(C, "2026-07-13", "2026-08-01"), page(B, "2026-09-01", "2026-10-01"),
        page(A, "2026-12-01", "2026-12-21"), trade(A), trade(C),
    )
    assert links(result) == {}
    assert result.ambiguous == [
        {
            "type": "unordered-releases",
            "page": "mfr-store:prod1",
            "codes": [A, B, C],
            "keys": [f"mfr-store:prod1-{A}", f"mfr-store:prod1-{B}", f"mfr-store:prod1-{C}"],
        }
    ]


def test_codes_on_sale_side_by_side_are_variants() -> None:
    result = join(page(A, "2026-07-13", "2026-12-21"), page(B, "2026-07-13", "2026-12-21"))
    assert links(result) == {} and result.ambiguous == []


def test_a_barcode_outside_the_rising_part_of_the_block_orders_nothing() -> None:
    late_low = row(f"mfr-trade:{B}", sku=B, ean="5011921999170")
    result = join(
        page(B, "2026-07-13", "2026-08-01"), page(A, "2026-09-01", "2026-12-21"), trade(A), late_low
    )
    assert links(result) == {B: A}  # by the day the store first listed each, not by the numbers


def test_a_declared_link_wins_and_no_circle_is_closed() -> None:
    declared = Matches(supersessions={f"{GW}/{B}": f"{GW}/{A}"})
    result = join(page(A, "2026-07-13", "2026-10-04"), page(B, "2026-10-12", "2026-12-21"), matches=declared)
    assert links(result) == {B: A}


def test_a_source_that_does_not_declare_it_links_nothing() -> None:
    rows = [page(A, "2026-07-13", "2026-10-04"), page(B, "2026-10-12", "2026-12-21")]
    assert join_observations(rows, TAXONOMY, KINDS, Matches()).supersessions == {}


def test_a_shop_row_last_seen_before_the_newer_release_belongs_to_the_older_one() -> None:
    releases = [page(A, "2026-07-13", "2026-10-04"), page(B, "2026-10-12", "2026-12-21")]
    gone = join(*releases, row("ret-shop:dryads", "2026-07-20", "2026-08-01"))
    assert "ret-shop:dryads" in {m.key for m in gone.entities[f"{GW}/{A}"]}
    # Still listed when both were out, it could be either.
    listed = join(*releases, row("ret-shop:dryads", "2026-07-20", "2026-12-21"))
    assert [c["type"] for c in listed.ambiguous] == ["ambiguous-join"]


def test_a_stated_release_is_published_like_a_declared_one(tmp_path: Path) -> None:
    paths = DataPaths(tmp_path)
    write_yaml(
        paths.taxonomy / "manufacturers.yaml",
        {"manufacturers": [{"slug": GW, "name": "Games Workshop", "codePattern": r"\d{11}"}]},
    )
    write_yaml(
        paths.sources / "mfr-store.yaml",
        {"id": "mfr-store", "kind": "manufacturer", "strategy": "algolia", "idOutlivesCode": True},
    )
    ledger = paths.evidence_products / "mfr-store" / "observations.jsonl"
    ledger.parent.mkdir(parents=True)
    ledger.write_text(
        "".join(
            json.dumps(
                {"key": f"mfr-store:prod1-{code}", "name": "Dryads", "manufacturer": GW, "sku": code,
                 "hints": {"gameSystem": "age-of-sigmar"}, "firstSeen": first, "lastSeen": last,
                 "extractor": "algolia@1"},
                sort_keys=True, separators=(",", ":"),
            ) + "\n"
            for code, first, last in ((A, "2026-07-13", "2026-10-04"), (B, "2026-10-12", "2026-12-21"))
        ),
        encoding="utf-8", newline="\n",
    )
    retired, current = resolve_catalog(paths)[GW]
    assert (retired.id, retired.supersededBy) == (f"{GW}/{A}", f"{GW}/{B}")
    assert (current.id, current.supersedes) == (f"{GW}/{B}", [f"{GW}/{A}"])
