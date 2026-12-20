"""GW webstore paints: one-request Algolia roster, buildId discovery, budgeted _next/data detail,
sizes, Tone Pro, tile codes, refresh and liveness."""
import copy
import json
from pathlib import Path
from urllib.parse import parse_qs

import httpx
import pytest

from warhub_acquisition.acquire.client import PoliteClient
from warhub_acquisition.acquire.cursor import CursorStore
from warhub_acquisition.acquire.runner import (
    STRATEGIES,
    AcquireContext,
    SourceContractError,
    StrategyResult,
    _check_contract,
    run_source,
)
from warhub_acquisition.acquire.strategies.algolia import ALGOLIA_HEADERS, INDEX_NAME, MULTI_QUERY_URL
from warhub_acquisition.acquire.strategies.gw_webstore_paints import (
    DETAIL_MISS_CAP,
    REFRESH_MISS_CAP,
    ROSTER_FACETS,
    _discover_build_id,
    _image_codes,
    _listing_key,
    _pim_key,
    _tone_pro,
    _volume_from_description,
    _volume_from_features,
    _volume_from_image,
    gw_webstore_paints_strategy,
)
from warhub_acquisition.evidence.store import EvidenceStore
from warhub_acquisition.models.descriptor import SourceDescriptor, load_descriptors
from warhub_acquisition.resolve.resolver import DataPaths
from warhub_acquisition.taxonomy import Manufacturer, Taxonomy

FIXTURES = Path(__file__).parent / "fixtures" / "gw_webstore_paints"
REPO_DATA = Path(__file__).resolve().parents[3] / "data"

BASE = "https://www.warhammer.com"
# The buildId embedded in the captured 404 fixture; the strategy must discover it, never pin it.
BUILD_ID = "FkRJ2asXFO158O5rLtXr6"

# roster-multi.json is the answer to the strategy's one multi-query POST: twelve hits from the live
# roster of 2026-12-19, trimmed to the fields the strategy reads, and a census RECOMPUTED over those
# twelve (nbHits 12) so the fixture is one internally consistent paint population. One hit per
# branch worth pinning:
#   Base-Abaddon-Black-2019        description "12ml pot"; tile pair == pimKey; "_12ML_ALT" tile
#   Layer-Pink-Horror-2019         no description size; "-12ml-" hyphen tile
#   contrast-baal-red-18ml-2022    Contrast; tile pair == pimKey (the 2026 ROW/JUC relabel codes)
#   shade-kroak-green-18ml-2022    GW ships the name double-spaced; re-coded 99189953041 -> ...062
#   Air-Abaddon-Black-2019         tile pair 99189958220 is NOT the pimKey 99189958145
#   Dry-Dawnstone-2019             SVG tile with one (old) code; no size anywhere
#   Chaos-Black-Spray-UK-ROW-2020  SVG tile with one (old) code; 400ml only in the detail's features
#   Technical-Nihilakh-Oxide-2019  tile pair 99189956122 is NOT the pimKey 99189956061; status P
#   Technical-Lahmian-Medium-2019  colourless: no paintColourRange
#   Tone-Pro-Blackstone-Void-1     Tone Pro tone 1, Black; features say "in a 12ml pot"
#   Tone-Pro-Blackstone-Void-5     Tone Pro tone 5 of the same group, White
#   Tech-Pro-Blending-Medium       paintType [Technical, Tone Pro]; colourless; "18ml pot"
NIHILAKH = "99189956061"
SPRAY = "99209999090"
DAWNSTONE = "99189952063"
PINK_HORROR = "99189951365"
ABADDON = "99189950289"
KROAK = "99189953062"
BAAL_RED = "99189960259"
AIR_ABADDON = "99189958145"
LAHMIAN = "99189956103"
VOID_1 = "99189961266"
VOID_5 = "99189961270"
BLENDING = "99189956135"
ROSTER_SIZE = 12

# Detail payloads the mock serves; every other slug answers 404 (the strategy's give-up path).
CAPTURED_DETAILS = {
    # trimmed from the live payloads of 2026-12-19
    "contrast-baal-red-18ml-2022": "detail-contrast-baal-red-18ml-2022.json",
    "Tone-Pro-Blackstone-Void-1": "detail-Tone-Pro-Blackstone-Void-1.json",
    "Air-Abaddon-Black-2019": "detail-Air-Abaddon-Black-2019.json",
    # trimmed from the live payloads of 2026-08-01; same listing and product code on 2026-12-19
    "Base-Abaddon-Black-2019": "detail-Base-Abaddon-Black-2019.json",
    "Layer-Pink-Horror-2019": "detail-Layer-Pink-Horror-2019.json",
    "Dry-Dawnstone-2019": "detail-Dry-Dawnstone-2019.json",
    "Chaos-Black-Spray-UK-ROW-2020": "detail-Chaos-Black-Spray-UK-ROW-2020.json",
    "Technical-Nihilakh-Oxide-2019": "detail-Technical-Nihilakh-Oxide-2019.json",
}
# Kroak Green's record as GW served it on 2026-08-01, under its pre-re-code pimKey 99189953041.
# Served only where a test wants GW's product record to disagree with its search index.
KROAK_AUGUST_DETAIL = "detail-shade-kroak-green-18ml-2022.json"


def load_json(name: str) -> dict:
    return json.loads((FIXTURES / name).read_text(encoding="utf-8"))


def roster_payload() -> dict:
    return load_json("roster-multi.json")


def gw_taxonomy() -> Taxonomy:
    return Taxonomy(
        {
            "games-workshop": Manufacturer(
                slug="games-workshop",
                name="Games Workshop",
                codePattern=r"\d{11}",
                vendorNames=["Games Workshop", "Citadel"],
            )
        }
    )


def descriptor(**scope_overrides: object) -> SourceDescriptor:
    scope: dict[str, object] = {"manufacturer": "Games Workshop"}
    scope.update(scope_overrides)
    return SourceDescriptor(
        id="mfr-gw-webstore-paints",
        kind="manufacturer",
        strategy="gw-webstore-paints",
        baseUrl=BASE,
        scope=scope,
    )


def context(taxonomy: Taxonomy | None = None, budget: int | None = None) -> AcquireContext:
    return AcquireContext(
        taxonomy=taxonomy or gw_taxonomy(), mappings={}, run_date="2026-12-19", budget=budget
    )


def transport(
    calls: list[str] | None = None,
    posts: list[httpx.Request] | None = None,
    roster: dict | None = None,
    details: dict[str, str] | None = None,
    detail_404: set[str] | None = None,
    detail_500: set[str] | None = None,
    build_id_broken: bool = False,
    drift_details: bool = False,
    probe_build_ids: list[str | None] | None = None,
) -> httpx.MockTransport:
    """Algolia multi-query POST -> the roster fixture; `_next/data` GET -> a captured detail.

    `roster` replaces the POST's answer; `details` adds or replaces served payloads;
    `detail_404`/`detail_500` force those statuses; `build_id_broken` serves a 404 body with no
    buildId in it (the shape-drift case); `drift_details` serves a product payload with no
    attributes for every slug (the parse-miss case). `probe_build_ids` simulates a deploy: the
    successive buildId probes answer these ids in turn (None: a body with no buildId; the last
    entry repeats), and a detail fetched with any id but BUILD_ID, the live one, 404s the way
    Next.js answers a retired build.
    """
    served = {**CAPTURED_DETAILS, **(details or {})}
    probes_answered: list[str | None] = []

    def probe_body() -> str:
        live = (FIXTURES / "build-id-404.html").read_text(encoding="utf-8")
        if probe_build_ids is None:
            return "<html><head></head><body>404</body></html>" if build_id_broken else live
        answer = probe_build_ids[min(len(probes_answered), len(probe_build_ids) - 1)]
        probes_answered.append(answer)
        if answer is None:
            return "<html><head></head><body>404</body></html>"
        return live.replace(BUILD_ID, answer)

    def handler(request: httpx.Request) -> httpx.Response:
        if calls is not None:
            calls.append(f"{request.method} {request.url}")
        if str(request.url) == MULTI_QUERY_URL:
            assert request.method == "POST"
            if posts is not None:
                posts.append(request)
            return httpx.Response(200, json=roster if roster is not None else roster_payload())
        path = request.url.path
        if path.startswith("/_next/data/"):
            _, _, _, build_id, _, _, leaf = path.split("/", 6)
            slug = leaf.removesuffix(".json")
            if slug == "_":
                # The deliberate bad-buildId probe: Next.js's own 404 page, which embeds the
                # live buildId. Any OTHER buildId here would mean the strategy pinned one.
                assert build_id == "0", f"probe must use the invalid sentinel, got {build_id!r}"
                return httpx.Response(404, text=probe_body())
            if probe_build_ids is not None and build_id != BUILD_ID:
                return httpx.Response(404, text="retired build")
            assert build_id == BUILD_ID, f"detail fetched with stale buildId {build_id!r}"
            if detail_404 is not None and slug in detail_404:
                return httpx.Response(404, text="not found")
            if detail_500 is not None and slug in detail_500:
                return httpx.Response(500, text="upstream error")
            if drift_details:
                return httpx.Response(200, json={"pageProps": {}})
            if slug not in served:
                return httpx.Response(404, text="not found")
            return httpx.Response(200, json=load_json(served[slug]))
        raise AssertionError(f"unexpected request: {request.method} {request.url}")

    return httpx.MockTransport(handler)


def run(
    budget: int | None = None,
    cursor: dict | None = None,
    calls: list[str] | None = None,
    taxonomy: Taxonomy | None = None,
    scope: dict | None = None,
    **transport_kwargs: object,
):
    client = PoliteClient(
        BASE, transport=transport(calls, **transport_kwargs), sleep=lambda s: None  # type: ignore[arg-type]
    )
    return gw_webstore_paints_strategy(
        descriptor(**(scope or {})), client, copy.deepcopy(cursor or {}), context(taxonomy, budget)
    )


def observation(result, pim_key: str):
    return next(o for o in result.observations if o.key == f"mfr-gw-webstore-paints:{pim_key}")


def detail_calls(calls: list[str]) -> list[str]:
    return [c for c in calls if "/_next/data/" in c and "/_next/data/0/" not in c]


def test_strategy_is_registered() -> None:
    assert STRATEGIES["gw-webstore-paints"] is gw_webstore_paints_strategy


# --- unit: the readers ------------------------------------------------------------------------


def test_pim_key_is_the_trailing_eleven_digit_segment() -> None:
    assert _pim_key("prod4210388-99189956061") == "99189956061"
    assert _pim_key("Paint-100030-99189961266") == "99189961266"  # the Tone Pro listings' shape
    # Guard the shape: a short/long trailing run is not a GW product code, and returning it
    # anyway would put a junk join key into evidence.
    assert _pim_key("prod4210388-9918995606") is None
    assert _pim_key("prod4210388") is None
    assert _pim_key(None) is None


def test_listing_key_is_the_sku_without_its_product_code() -> None:
    # Kroak Green kept `prod4960241` through its re-code from 99189953041 to 99189953062.
    assert _listing_key("prod4960241-99189953062", "99189953062") == "prod4960241"
    assert _listing_key("Paint-100030-99189961266", "99189961266") == "Paint-100030"
    assert _listing_key("-99189961266", "99189961266") is None
    assert _listing_key("prod4960241-99189953062", "99189953041") is None


def test_volume_from_image_reads_every_delimiter_form_gw_ships() -> None:
    base = "/app/resources/catalog/product/920x950/"
    assert _volume_from_image(f"{base}99189956122_x_TECHNICAL_NIHILAKH_OXIDE_12ML.jpg") == 12
    assert _volume_from_image(f"{base}99189950289_x_BASE_ABADDON_BLACK_12ML_ALT.jpg") == 12
    assert _volume_from_image(f"{base}99189951365_x_LAYER-12ml-Pink-Horror-v2.jpg") == 12
    assert _volume_from_image(f"{base}99189960262_x_CONTRAST_NIGHTHAUNT_GLOOM_18ML.jpg") == 18


def test_volume_from_image_ignores_the_directory_dimensions_and_sizeless_tiles() -> None:
    # "/920x950/" is the CDN render size and must never be read as a volume -- hence basename-only.
    assert _volume_from_image("/app/resources/catalog/product/920x950/dryDawnstone.svg") is None
    assert _volume_from_image("/app/resources/catalog/product/920x950/sprayChaosBlack.svg") is None
    # Contrast: Magmadroth Flame's live tile: "18MLa" is not a size statement GW makes.
    assert _volume_from_image("/x/99189960260_56189960260_CONTRAST_MAGMADROTH_FLAME_18MLa.jpg") is None
    assert _volume_from_image(None) is None


def test_volume_from_features_reads_the_spec_lines_and_the_tone_pro_phrasing() -> None:
    assert _volume_from_features([{"en-GB": "Pot size: 12ml"}]) == 12
    assert _volume_from_features([{"en-GB": "Can size: 400ml"}]) == 400
    # Tone Pro: Blackstone Void 1's features on 2026-12-19 state the size only in prose.
    assert _volume_from_features(
        [{"en-GB": "Warhammer paint designed for advanced performance in a 12ml pot"}]
    ) == 12
    assert _volume_from_features([{"en-GB": "Water-based formula"}]) is None
    assert _volume_from_features(None) is None


def test_volume_from_description_strips_markup_and_reads_only_the_supplied_in_phrase() -> None:
    assert _volume_from_description("Get the hue.</br></br>This paint is supplied in a 12ml pot.") == 12
    assert _volume_from_description("<p>This paint is supplied in an 18ml pot.</p>") == 18
    assert _volume_from_description("This medium is supplied in&nbsp;a&nbsp;24ml pot.") == 24
    # Not the English phrasing (Contrast: Mantis Warriors Green's description on 2026-12-19):
    # read nothing rather than guess at another language's grammar.
    assert _volume_from_description("Livrée en pot de 18 ml.") is None
    assert _volume_from_description("A 12ml pot of paint.") is None
    assert _volume_from_description(None) is None


def test_tone_pro_names_parse_into_group_and_tone() -> None:
    assert _tone_pro("Tone Pro: Blackstone Void 1") == ("Blackstone Void", 1)
    assert _tone_pro("Tone Pro: Ta'unar Ochre 5") == ("Ta'unar Ochre", 5)
    assert _tone_pro("Tone Pro: Magnus the Red 3") == ("Magnus the Red", 3)
    assert _tone_pro("Tech Pro: Blending Medium") is None
    assert _tone_pro("Tone Pro: Blackstone Void 6") is None  # GW's tones run 1-5
    assert _tone_pro("Tone Pro: Blackstone Void") is None


def test_image_codes_need_a_row_juc_pair_of_the_same_code() -> None:
    base = "/app/resources/catalog/product/920x950/"
    assert _image_codes(f"{base}99189958220_56189958220_AIR_ABADDON_BLACK_24ML.jpg") == {
        "row": "99189958220",
        "juc": "56189958220",
    }
    # One code is never read as a code: Dry/Spray SVGs show old codes, Tone Pro its pimKey.
    assert _image_codes(f"{base}99189952031_dryDawnstone.svg") is None
    assert _image_codes(f"{base}99189961266_BlackstoneVoid1.jpg") is None
    assert _image_codes(f"{base}60249999620_Spray_White_Scar.svg") is None
    # Two codes that are not the same code are not a pair.
    assert _image_codes(f"{base}99189958220_56189958221_AIR_ABADDON_BLACK_24ML.jpg") is None
    assert _image_codes("/99189958220_56189958220_/dryDawnstone.svg") is None  # basename only
    assert _image_codes(None) is None


# --- the roster: one request ------------------------------------------------------------------


def test_roster_is_one_post_carrying_the_census_and_the_whole_roster() -> None:
    calls: list[str] = []
    posts: list[httpx.Request] = []
    run(budget=0, calls=calls, posts=posts)
    assert calls == [f"POST {MULTI_QUERY_URL}"]  # budget 0: no buildId probe, no detail
    (request,) = posts
    assert request.headers["x-algolia-application-id"] == ALGOLIA_HEADERS["x-algolia-application-id"]
    body = json.loads(request.content)
    census, roster = ({k: v[0] for k, v in parse_qs(r["params"], keep_blank_values=True).items()}
                      for r in body["requests"])
    assert [r["indexName"] for r in body["requests"]] == [INDEX_NAME, INDEX_NAME]
    for params in (census, roster):
        assert params["query"] == ""
        assert params["filters"] == "productType:paint"
        assert params["analytics"] == "false" and params["clickAnalytics"] == "false"
    assert census["hitsPerPage"] == "0"
    assert json.loads(census["facets"]) == list(ROSTER_FACETS)
    assert (roster["hitsPerPage"], roster["page"]) == ("1000", "0")


def test_every_roster_paint_becomes_an_observation_keyed_by_gw_product_code() -> None:
    result = roster_only()
    assert result.stats["fetched_pages"] == 1
    assert result.stats["products_seen"] == ROSTER_SIZE
    assert result.stats["reported_nbhits"] == ROSTER_SIZE  # GW's own count for the facet
    assert {o.sku for o in result.observations} == {
        NIHILAKH, SPRAY, DAWNSTONE, PINK_HORROR, ABADDON, KROAK,
        BAAL_RED, AIR_ABADDON, LAHMIAN, VOID_1, VOID_5, BLENDING,
    }
    assert all(o.key == f"mfr-gw-webstore-paints:{o.sku}" for o in result.observations)
    assert all(o.manufacturer == "games-workshop" for o in result.observations)
    assert all(o.hints["category"] == "paint" for o in result.observations)
    assert all(o.extractor == "gw-webstore-paints@1" for o in result.observations)
    assert all(o.imageUrl and o.imageUrl.startswith(f"{BASE}/app/") for o in result.observations)


def test_the_census_agrees_with_the_hits_and_a_disagreement_is_counted() -> None:
    assert roster_only().stats["facet_mismatches"] == 0

    roster = roster_payload()
    roster["results"][0]["facets"]["paintType"]["Tone Pro"] += 1
    roster["results"][0]["facets"]["isInStock"].pop("false")
    assert run(budget=0, roster=roster).stats["facet_mismatches"] == 2


def test_a_full_sweep_needs_only_the_roster_never_the_detail_queue() -> None:
    # The weekly shape: details rationed to nothing, every detail still pending, and the run is
    # nonetheless a full sweep -- so delisted paints decay and maxDropPct guards the count.
    result = roster_only()
    assert result.stats["details_fetched"] == 0
    assert len(result.cursor["pending_details"]) == ROSTER_SIZE
    assert result.full_sweep is True


def test_a_capped_roster_is_never_a_full_sweep() -> None:
    roster = roster_payload()
    roster["results"][1]["nbHits"] = 1500  # more paints than one page of 1000 can return
    result = run(budget=0, roster=roster)
    assert result.stats["enumeration_capped"] == 1
    assert len(result.observations) == ROSTER_SIZE  # what was returned is still observed
    assert result.full_sweep is False


def test_a_census_larger_than_the_roster_is_never_a_full_sweep() -> None:
    roster = roster_payload()
    roster["results"][0]["nbHits"] = ROSTER_SIZE + 1
    result = run(budget=0, roster=roster)
    assert result.stats["enumeration_capped"] == 0
    assert result.full_sweep is False


def test_a_hit_that_cannot_be_attributed_is_never_a_full_sweep() -> None:
    # The census still matches the hits returned, but one of them lost its product code. Counting
    # that run as complete would raise the missStreak of the paint the hit really is, and three
    # weeks of a parser fault would read as GW delisting it.
    roster = roster_payload()
    hit = next(h for h in roster["results"][1]["hits"] if h["slug"] == "Layer-Pink-Horror-2019")
    hit["sku"] = "prod4210346-PINKHORROR"
    result = run(budget=0, roster=roster)
    assert result.stats["reported_nbhits"] == result.stats["products_seen"] == ROSTER_SIZE
    assert result.stats["skipped_no_product_code"] == 1
    assert len(result.observations) == ROSTER_SIZE - 1
    assert result.full_sweep is False


def test_a_malformed_roster_answer_observes_nothing() -> None:
    roster = roster_payload()
    roster["results"] = roster["results"][:1]
    result = run(budget=0, roster=roster)
    assert result.stats["roster_malformed"] == 1
    assert result.observations == []
    assert result.full_sweep is False


def test_a_second_listing_of_one_product_code_is_counted_not_emitted_twice() -> None:
    roster = roster_payload()
    hits = roster["results"][1]["hits"]
    twin = copy.deepcopy(next(h for h in hits if h["slug"] == "Base-Abaddon-Black-2019"))
    twin.update(objectID="prod9999999-99189950289", sku="prod9999999-99189950289",
                slug="Base-Abaddon-Black-Twin")
    hits.append(twin)
    roster["results"][0]["nbHits"] = roster["results"][1]["nbHits"] = len(hits)
    result = run(budget=0, roster=roster)
    assert result.stats["duplicate_listings"] == 1
    assert len(result.observations) == ROSTER_SIZE
    # Hits are visited in objectID order, so the same listing wins on every run.
    assert observation(result, ABADDON).url == f"{BASE}/en-GB/shop/Base-Abaddon-Black-2019"


# --- what an observation says -----------------------------------------------------------------


def test_observation_carries_range_colour_price_image_and_url() -> None:
    nihilakh = observation(roster_only(), NIHILAKH)
    assert nihilakh.name == "Technical: Nihilakh Oxide"
    assert nihilakh.hints["line"] == "Technical"
    assert nihilakh.hints["lines"] == ["Technical"]
    assert nihilakh.hints["colourFamily"] == "Green"
    assert "colourRange" not in nihilakh.hints
    assert nihilakh.priceGbp == 2.85
    assert nihilakh.url == f"{BASE}/en-GB/shop/Technical-Nihilakh-Oxide-2019"
    assert nihilakh.imageUrl == (
        f"{BASE}/app/resources/catalog/product/920x950/"
        "99189956122_56189956122_TECHNICAL_NIHILAKH_OXIDE_12ML.jpg"
    )
    # Same reader as mfr-gw-algolia -- two sources over one index must not disagree on the word.
    assert nihilakh.availability == "in_stock"
    assert observation(roster_only(), AIR_ABADDON).availability == "out_of_stock"


def test_a_listing_without_a_tile_is_observed_and_counted() -> None:
    assert roster_only().stats["image_missing"] == 0
    roster = roster_payload()
    hit = next(h for h in roster["results"][1]["hits"] if h["slug"] == "Base-Abaddon-Black-2019")
    hit["images"] = []
    result = run(budget=0, roster=roster)
    assert result.stats["image_missing"] == 1
    abaddon = observation(result, ABADDON)
    assert abaddon.imageUrl is None
    assert "imageCodes" not in abaddon.hints
    assert (abaddon.hints["volumeMl"], abaddon.hints["volumeSource"]) == (12, "description")


def test_the_descriptor_tolerates_a_few_tileless_listings_but_not_a_shape_change() -> None:
    # requiredFieldRates.imageUrl 0.98: on the 477 paints of 2026-12-19, nine listings without a
    # tile still pass, ten fail the run. A single GW listing with no image must not cost the week's
    # liveness, names and new paints; a CDN or index change that drops tiles wholesale must.
    if not REPO_DATA.exists():
        pytest.skip("no repo data directory found (package built/tested outside the monorepo)")
    committed = load_descriptors(DataPaths(REPO_DATA).sources)["mfr-gw-webstore-paints"]
    assert committed.contract.requiredFieldRates == {"name": 1.0, "sku": 1.0, "imageUrl": 0.98}
    template = observation(roster_only(), ABADDON)

    def population(without_tile: int) -> StrategyResult:
        observations = [
            template.model_copy(update={
                "key": f"mfr-gw-webstore-paints:{n:011d}",
                "imageUrl": None if n < without_tile else template.imageUrl,
            })
            for n in range(477)
        ]
        return StrategyResult(observations=observations, full_sweep=True, stats={}, cursor={})

    _check_contract(committed, population(9), {})
    with pytest.raises(SourceContractError, match="imageUrl"):
        _check_contract(committed, population(10), {})


def test_lines_are_on_every_row_and_line_keeps_gws_first_value() -> None:
    result = roster_only()
    assert all(o.hints["lines"] for o in result.observations)
    assert result.stats["lines_missing"] == 0
    blending = observation(result, BLENDING)
    assert blending.hints["line"] == "Technical"
    assert blending.hints["lines"] == ["Technical", "Tone Pro"]  # how Tech Pro joins Tone Pro
    assert observation(result, ABADDON).hints["lines"] == ["Base"]


def test_colour_family_is_absent_exactly_on_the_colourless_items() -> None:
    result = roster_only()
    missing = {o.sku for o in result.observations if "colourFamily" not in o.hints}
    assert missing == {LAHMIAN, BLENDING}
    assert result.stats["colour_family_missing"] == 2
    # Per pot, never per Tone Pro group: tone 1 and tone 5 of one group differ.
    assert observation(result, VOID_1).hints["colourFamily"] == "Black"
    assert observation(result, VOID_5).hints["colourFamily"] == "White"


def test_tone_pro_pots_carry_their_group_and_tone() -> None:
    result = roster_only()
    void_1, void_5 = observation(result, VOID_1), observation(result, VOID_5)
    assert (void_1.hints["toneGroup"], void_1.hints["tone"]) == ("Blackstone Void", 1)
    assert (void_5.hints["toneGroup"], void_5.hints["tone"]) == ("Blackstone Void", 5)
    assert void_1.hints["lines"] == ["Tone Pro"]
    assert "toneGroup" not in observation(result, BLENDING).hints  # a Tech Pro medium has no tone
    assert result.stats["tone_pro_names"] == 2


def test_image_codes_come_only_from_a_paired_tile_name() -> None:
    result = roster_only()
    # The tile's pair is the Warhammer Colour ROW/JUC code; on Air paints it is not the pimKey.
    air = observation(result, AIR_ABADDON)
    assert air.sku == AIR_ABADDON
    assert air.hints["imageCodes"] == {"row": "99189958220", "juc": "56189958220"}
    assert observation(result, BAAL_RED).hints["imageCodes"] == {
        "row": "99189960259",
        "juc": "56189960259",
    }
    for single_code_tile in (DAWNSTONE, SPRAY, VOID_1, BLENDING):
        assert "imageCodes" not in observation(result, single_code_tile).hints
    assert result.stats["image_code_pairs"] == 7
    assert result.stats["image_codes_differ_from_sku"] == 2  # Air: Abaddon Black, Nihilakh Oxide


def test_product_code_is_gws_pim_key_not_a_tile_code() -> None:
    # The Nihilakh Oxide tile is 99189956122_..., but GW's product code is 99189956061. Reading
    # the tile would produce a code GW's product record does not carry.
    nihilakh = observation(roster_only(), NIHILAKH)
    assert nihilakh.sku == "99189956061"
    assert nihilakh.hints["imageCodes"]["row"] == "99189956122"


def test_listing_key_is_emitted_for_every_listing() -> None:
    result = roster_only()
    assert observation(result, KROAK).hints["listingKey"] == "prod4960241"
    assert observation(result, VOID_1).hints["listingKey"] == "Paint-100030"
    assert all(o.hints.get("listingKey") for o in result.observations)


def test_double_spaced_gw_name_is_collapsed() -> None:
    # GW ships "Shade:  Kroak Green"; an uncollapsed name would match nothing else GW publishes.
    assert observation(roster_only(), KROAK).name == "Shade: Kroak Green"


def test_lifecycle_flags_are_emitted_verbatim() -> None:
    nihilakh = observation(with_details(), NIHILAKH)
    assert nihilakh.hints["lastChanceToBuy"] is False
    assert nihilakh.hints["availableWhileStocksLast"] is False
    assert nihilakh.hints["statusCode"] == "P"
    assert nihilakh.hints["launchDate"] == "2022-05-28"
    # Without a detail the flag still comes from the hit; the launch date does not exist there.
    roster_nihilakh = observation(roster_only(), NIHILAKH)
    assert roster_nihilakh.hints["lastChanceToBuy"] is False
    assert "launchDate" not in roster_nihilakh.hints


# --- sizes: features, then description, then tile; silence when GW is silent -------------------


def test_features_size_wins_and_is_recorded_as_such() -> None:
    result = with_details()
    for pim_key, volume in ((ABADDON, 12), (AIR_ABADDON, 24), (BAAL_RED, 18)):
        assert observation(result, pim_key).hints["volumeMl"] == volume
        assert observation(result, pim_key).hints["volumeSource"] == "features"


def test_tone_pro_features_state_the_pot_in_prose() -> None:
    void_1 = observation(with_details(), VOID_1)
    assert (void_1.hints["volumeMl"], void_1.hints["volumeSource"]) == (12, "features")
    assert void_1.hints["launchDate"] == "2026-10-24"


def test_description_size_speaks_when_no_detail_has() -> None:
    result = roster_only()
    for pim_key, volume in ((VOID_1, 12), (VOID_5, 12), (BLENDING, 18), (KROAK, 18), (LAHMIAN, 24)):
        assert observation(result, pim_key).hints["volumeMl"] == volume
        assert observation(result, pim_key).hints["volumeSource"] == "description"


def test_tile_name_supplies_the_size_when_features_and_description_are_silent() -> None:
    pink = observation(with_details(), PINK_HORROR)
    assert (pink.hints["volumeMl"], pink.hints["volumeSource"]) == (12, "image")
    baal = observation(roster_only(), BAAL_RED)  # empty description, detail not fetched
    assert (baal.hints["volumeMl"], baal.hints["volumeSource"]) == (18, "image")


def test_spray_can_size_comes_only_from_features() -> None:
    # The spray tile is an SVG with no size in its name and its description says nothing --
    # 400ml exists nowhere but features[].
    spray = observation(with_details(), SPRAY)
    assert (spray.hints["volumeMl"], spray.hints["volumeSource"]) == (400, "features")
    assert "volumeMl" not in observation(roster_only(), SPRAY).hints


def test_paint_with_no_stated_size_anywhere_gets_no_volume() -> None:
    # Every Dry paint really is a 12ml pot, but GW does not say so here and this source will not
    # invent it -- the evidence pipeline records assertions, not knowledge.
    dawnstone = observation(with_details(), DAWNSTONE)
    assert "volumeMl" not in dawnstone.hints
    assert "volumeSource" not in dawnstone.hints


def test_volume_source_counts_are_reported() -> None:
    stats = with_details().stats
    assert stats["volume_from_features"] == 6     # Abaddon, Air Abaddon, Baal Red, spray, Nihilakh, Void 1
    assert stats["volume_from_description"] == 4  # Kroak, Lahmian, Void 5, Blending (no capture)
    assert stats["volume_from_image"] == 1        # Pink Horror
    assert stats["volume_missing"] == 1           # Dawnstone (Dry)
    assert stats["volume_sources_disagree"] == 0  # every statement agrees with the others on its row
    stats = roster_only().stats
    assert (stats["volume_from_features"], stats["volume_from_description"]) == (0, 7)
    assert (stats["volume_from_image"], stats["volume_missing"]) == (3, 2)
    assert stats["volume_sources_disagree"] == 0
    # Every observation lands in exactly one of the five.
    volume_stats = ("features", "description", "image")
    for result in (with_details(), roster_only()):
        counted = sum(result.stats[f"volume_from_{s}"] for s in volume_stats)
        counted += result.stats["volume_missing"] + result.stats["volume_sources_disagree"]
        assert counted == ROSTER_SIZE


def resized_abaddon_roster() -> dict:
    """Base: Abaddon Black's description restated as a 24ml pot; its tile still says 12ML."""
    roster = roster_payload()
    hit = next(h for h in roster["results"][1]["hits"] if h["slug"] == "Base-Abaddon-Black-2019")
    hit["description"] = hit["description"].replace("supplied in a 12ml pot", "supplied in a 24ml pot")
    return roster


def test_disagreeing_size_statements_emit_no_volume_and_list_every_claim() -> None:
    result = run(budget=0, roster=resized_abaddon_roster())
    abaddon = observation(result, ABADDON)
    # Precedence names a source when the statements agree; it never picks a winner when they do
    # not. The conflict is recorded instead.
    assert "volumeMl" not in abaddon.hints and "volumeSource" not in abaddon.hints
    assert abaddon.hints["volumeClaims"] == {"description": 24, "image": 12}
    assert result.stats["volume_sources_disagree"] == 1
    assert result.stats["volume_from_description"] == roster_only().stats["volume_from_description"] - 1


def test_a_spec_line_that_disagrees_is_listed_with_the_rest() -> None:
    result = run(roster=resized_abaddon_roster())  # the detail's features say "Pot size: 12ml"
    claims = observation(result, ABADDON).hints["volumeClaims"]
    assert claims == {"features": 12, "description": 24, "image": 12}
    assert result.stats["volume_sources_disagree"] == 1


def test_agreeing_statements_name_the_first_source_that_spoke() -> None:
    abaddon = observation(with_details(), ABADDON)  # features 12, description 12, tile 12
    assert (abaddon.hints["volumeMl"], abaddon.hints["volumeSource"]) == (12, "features")
    assert "volumeClaims" not in abaddon.hints


# --- details: buildId, budget, cursor ----------------------------------------------------------


def test_build_id_is_discovered_from_the_404_body_of_an_invalid_build_id() -> None:
    client = PoliteClient(BASE, transport=transport(), sleep=lambda s: None)
    assert _discover_build_id(client, BASE) == BUILD_ID


def test_build_id_probe_is_one_request_and_details_use_what_it_returned() -> None:
    calls: list[str] = []
    result = run(budget=2, calls=calls)  # the first two slugs in queue order, both captured
    probes = [c for c in calls if "/_next/data/0/" in c]
    assert len(probes) == 1, probes
    # The transport asserts every detail carries BUILD_ID, so reaching here proves the discovered
    # id was threaded through rather than a pinned constant.
    assert len(detail_calls(calls)) == 2
    assert all(f"/_next/data/{BUILD_ID}/" in c for c in detail_calls(calls))
    assert result.stats["build_id_reprobes"] == 0  # no 404, nothing to re-check


def test_the_first_404_of_a_run_rechecks_the_build_id_once_and_an_unchanged_id_is_not_retried() -> None:
    # The four fixture slugs with no captured detail all 404. Only the first asks for the buildId
    # again; it has not moved, so the 404 stands and nothing is fetched twice.
    calls: list[str] = []
    result = run(calls=calls)
    assert len([c for c in calls if "/_next/data/0/" in c]) == 2  # up front, then at the first 404
    assert (result.stats["build_id_reprobes"], result.stats["build_id_changed"]) == (1, 0)
    assert len(detail_calls(calls)) == ROSTER_SIZE
    assert result.stats["detail_not_found"] == 4


def test_a_deploy_between_the_probe_and_the_fetches_is_caught_by_the_first_404() -> None:
    # GW deploys after the run's probe: the id it returned is retired and every detail fetched
    # with it 404s. Before the re-check, that gave up on every slug in the queue.
    calls: list[str] = []
    result = run(calls=calls, probe_build_ids=["RetiredBuild0", BUILD_ID])
    assert (result.stats["build_id_reprobes"], result.stats["build_id_changed"]) == (1, 1)
    assert result.cursor["buildId"] == BUILD_ID
    fetched = detail_calls(calls)
    assert "/_next/data/RetiredBuild0/" in fetched[0]
    assert fetched[1] == fetched[0].replace("RetiredBuild0", BUILD_ID)  # the one retry
    assert all(f"/_next/data/{BUILD_ID}/" in c for c in fetched[1:])
    details = result.cursor["details"]
    parsed = {slug for slug, record in details.items() if "detailMisses" not in record}
    assert parsed == set(CAPTURED_DETAILS)
    assert result.stats["detail_not_found"] == 4  # only the slugs GW really has no record for


def test_a_failed_recheck_stops_fetching_and_leaves_the_queue_as_it_was() -> None:
    # The re-check cannot read a buildId, so a deploy and a dead route look the same: nothing is
    # given up, and every slug waits for the next run.
    result = run(probe_build_ids=["RetiredBuild0", None])
    assert result.stats["build_id_discovery_failed"] == 1
    assert result.stats["details_fetched"] == 1
    assert result.stats["detail_not_found"] == 0
    assert result.cursor["details"] == {}
    assert len(result.cursor["pending_details"]) == ROSTER_SIZE
    assert len(result.observations) == ROSTER_SIZE
    assert result.full_sweep is True


def test_unreadable_build_id_degrades_to_roster_only_instead_of_failing() -> None:
    result = run(build_id_broken=True)
    assert result.stats["build_id_discovery_failed"] == 1
    assert result.stats["details_fetched"] == 0
    # Every paint is still observed, and the description and tile sizes still land.
    assert len(result.observations) == ROSTER_SIZE
    assert observation(result, NIHILAKH).hints["volumeSource"] == "description"
    # The detail work is not lost -- it stays queued for the next run -- and liveness does not
    # depend on it.
    assert len(result.cursor["pending_details"]) == ROSTER_SIZE
    assert result.full_sweep is True


def test_budget_rations_detail_fetches_but_never_the_roster() -> None:
    calls: list[str] = []
    result = run(budget=2, calls=calls)
    assert result.stats["details_fetched"] == 2
    # New slugs go in sorted order, so a budget reaches the same ones on every run.
    assert [c.rsplit("/", 1)[-1] for c in detail_calls(calls)] == [
        "Air-Abaddon-Black-2019.json",
        "Base-Abaddon-Black-2019.json",
    ]
    assert len(result.observations) == ROSTER_SIZE  # full population regardless of budget
    assert len(result.cursor["pending_details"]) == ROSTER_SIZE - 2
    assert result.full_sweep is True


def test_a_parsed_detail_records_the_listing_it_was_fetched_for() -> None:
    recorded = with_details().cursor["details"]["contrast-baal-red-18ml-2022"]
    assert recorded == {
        "volumeMl": 18,
        "launchDate": "2022-07-16",
        "lastChanceToBuy": False,
        "pimKey": BAAL_RED,
        "listing": {
            "pimKey": BAAL_RED,
            "imageFile": "99189960259_56189960259_CONTRAST_BAAL_RED_18ML.jpg",
            "version": 46043,
        },
    }


def test_unchanged_listings_are_never_refetched() -> None:
    first = with_details()
    assert not first.cursor["pending_details"]

    calls: list[str] = []
    second = run(cursor=first.cursor, calls=calls)
    assert second.stats["details_fetched"] == 0
    assert second.stats["stale_details"] == 0
    assert calls == [f"POST {MULTI_QUERY_URL}"]  # no detail re-fetch, no buildId probe either
    # and the cached enrichment still reaches the observations
    assert observation(second, SPRAY).hints["volumeMl"] == 400
    assert observation(second, NIHILAKH).hints["launchDate"] == "2022-05-28"
    assert second.cursor["details"] == first.cursor["details"]


def test_the_cursor_survives_its_yaml_round_trip_without_triggering_a_refresh(tmp_path: Path) -> None:
    # The runner persists the cursor as YAML. A product code read back as an int, or a version
    # read back as a string, would make every listing look changed on the next run.
    store = CursorStore(tmp_path)
    store.save("mfr-gw-webstore-paints", with_details().cursor)
    reloaded = store.load("mfr-gw-webstore-paints")
    assert reloaded["details"] == with_details().cursor["details"]
    assert run(cursor=reloaded).stats["details_fetched"] == 0


def test_miss_bookkeeping_survives_the_cursor_yaml_round_trip(tmp_path: Path) -> None:
    # The listing a refresh failed for, read back with another type, would look like a new listing
    # every run: the count would restart at 1 and the cap would never be reached.
    store = CursorStore(tmp_path)
    store.save("mfr-gw-webstore-paints", run(cursor=retiled_air_cursor(), detail_404={AIR}).cursor)
    reloaded = store.load("mfr-gw-webstore-paints")
    assert reloaded["details"][AIR]["refreshMisses"] == 1
    assert run(cursor=reloaded, detail_404={AIR}).cursor["details"][AIR]["refreshMisses"] == 2
    # ...and the four give-ups still recognise their listings: only Air's refresh is queued.
    landed = run(cursor=reloaded)
    assert (landed.stats["stale_details"], landed.stats["details_fetched"]) == (1, 1)


def test_a_recoded_listing_is_refetched_once_and_then_agrees() -> None:
    # Baal Red's listing showed its pre-relabel code when the detail was fetched.
    cursor = copy.deepcopy(with_details().cursor)
    cursor["details"]["contrast-baal-red-18ml-2022"]["listing"]["pimKey"] = "99189960058"

    calls: list[str] = []
    second = run(cursor=cursor, calls=calls)
    assert second.stats["stale_details"] == 1
    assert [c.rsplit("/", 1)[-1] for c in detail_calls(calls)] == ["contrast-baal-red-18ml-2022.json"]
    assert second.stats["pim_key_disagreements"] == 0
    assert second.cursor["details"]["contrast-baal-red-18ml-2022"]["listing"]["pimKey"] == BAAL_RED

    third = run(cursor=second.cursor)
    assert third.stats["details_fetched"] == 0


def test_a_changed_tile_is_refetched() -> None:
    cursor = copy.deepcopy(with_details().cursor)
    cursor["details"]["Air-Abaddon-Black-2019"]["listing"]["imageFile"] = "99189958145_airAbaddonBlack.jpg"
    calls: list[str] = []
    result = run(cursor=cursor, calls=calls)
    assert result.stats["stale_details"] == 1
    assert [c.rsplit("/", 1)[-1] for c in detail_calls(calls)] == ["Air-Abaddon-Black-2019.json"]


def test_stale_slugs_queue_after_new_ones_under_the_same_budget() -> None:
    cursor = copy.deepcopy(with_details().cursor)
    cursor["details"]["Air-Abaddon-Black-2019"]["listing"]["imageFile"] = "old.jpg"
    del cursor["details"]["Layer-Pink-Horror-2019"]  # a slug new to the cursor
    calls: list[str] = []
    result = run(budget=1, cursor=cursor, calls=calls)
    assert [c.rsplit("/", 1)[-1] for c in detail_calls(calls)] == ["Layer-Pink-Horror-2019.json"]
    assert result.stats["stale_details"] == 1


SPRAY_SLUG = "Chaos-Black-Spray-UK-ROW-2020"


def roster_without_the_spray(census: int) -> dict:
    """The roster with the spray missing from the returned page; `census` is GW's count."""
    roster = roster_payload()
    roster["results"][1]["hits"] = [h for h in roster["results"][1]["hits"] if h["slug"] != SPRAY_SLUG]
    roster["results"][1]["nbHits"] = ROSTER_SIZE - 1
    roster["results"][0]["nbHits"] = census
    return roster


def test_a_partial_roster_keeps_the_cached_details_of_slugs_it_did_not_show() -> None:
    # GW's census says 12, the page returned 11: the run knows it is incomplete, so the absence of
    # the spray says nothing, and its 400ml -- stated only in features[] -- must survive it.
    first = with_details()
    short = run(budget=0, cursor=first.cursor, roster=roster_without_the_spray(census=ROSTER_SIZE))
    assert short.full_sweep is False
    assert short.cursor["details"][SPRAY_SLUG] == first.cursor["details"][SPRAY_SLUG]
    assert short.stats["absent_details_kept"] == 1
    back = run(budget=0, cursor=short.cursor)
    spray = observation(back, SPRAY)
    assert (spray.hints["volumeMl"], spray.hints["volumeSource"]) == (400, "features")
    assert back.stats["details_fetched"] == 0


def test_a_partial_roster_keeps_the_pending_entries_of_slugs_it_did_not_show() -> None:
    pending = roster_only().cursor["pending_details"]
    short = run(budget=0, cursor=roster_only().cursor, roster=roster_without_the_spray(census=ROSTER_SIZE))
    assert short.cursor["pending_details"] == pending


def test_a_full_sweep_prunes_the_slugs_gw_no_longer_lists() -> None:
    # Census and page agree on 11: GW delisted the spray. Its evidence decays through missStreak;
    # its cached detail and pending entry go.
    delisted = roster_without_the_spray(census=ROSTER_SIZE - 1)
    swept = run(budget=0, cursor=with_details().cursor, roster=delisted)
    assert swept.full_sweep is True
    assert SPRAY_SLUG not in swept.cursor["details"]
    assert swept.stats["absent_details_kept"] == 0
    pending = run(budget=0, cursor=roster_only().cursor, roster=delisted)
    assert SPRAY_SLUG not in pending.cursor["pending_details"]


def test_a_run_that_observes_nothing_keeps_every_cached_detail() -> None:
    first = with_details()
    malformed = roster_payload()
    malformed["results"] = malformed["results"][:1]
    result = run(budget=0, cursor=first.cursor, roster=malformed)
    assert result.cursor["details"] == first.cursor["details"]
    assert result.stats["absent_details_kept"] == ROSTER_SIZE


def test_a_recoded_listing_the_budget_did_not_reach_keeps_its_cache_but_is_not_emitted() -> None:
    cursor = copy.deepcopy(with_details().cursor)
    cached = cursor["details"]["contrast-baal-red-18ml-2022"]
    cached["listing"]["pimKey"] = "99189960058"
    result = run(budget=0, cursor=cursor)
    assert result.stats["stale_details"] == 1
    assert result.stats["stale_details_withheld"] == 1
    baal = observation(result, BAAL_RED)
    # Fetched for another product code, so its spec line and launch date wait for the refresh;
    # the hit's own tile still states the size.
    assert "launchDate" not in baal.hints
    assert baal.hints["volumeSource"] == "image"
    assert result.cursor["details"]["contrast-baal-red-18ml-2022"] == cached  # nothing lost


def test_a_record_cached_before_listings_were_recorded_is_compared_by_its_own_code() -> None:
    # The cursor shape of 2026-08-01: parsed fields only. Baal Red's record names its old code.
    legacy = {
        "contrast-baal-red-18ml-2022": {"launchDate": "2022-07-16", "lastChanceToBuy": False,
                                        "pimKey": "99189960058", "volumeMl": 18},
        "Technical-Nihilakh-Oxide-2019": {"launchDate": "2022-05-28", "lastChanceToBuy": False,
                                          "pimKey": NIHILAKH, "volumeMl": 12},
    }
    cursor = copy.deepcopy(with_details().cursor)
    cursor["details"].update(legacy)
    calls: list[str] = []
    result = run(cursor=cursor, calls=calls)
    assert [c.rsplit("/", 1)[-1] for c in detail_calls(calls)] == ["contrast-baal-red-18ml-2022.json"]
    assert result.stats["pim_key_disagreements"] == 0
    assert result.cursor["details"]["Technical-Nihilakh-Oxide-2019"] == legacy["Technical-Nihilakh-Oxide-2019"]


def test_version_changes_refetch_only_when_the_descriptor_asks() -> None:
    cursor = copy.deepcopy(with_details().cursor)
    cursor["details"]["Tone-Pro-Blackstone-Void-1"]["listing"]["version"] = 1

    assert run(cursor=cursor).stats["details_fetched"] == 0  # default: detailRefresh code
    calls: list[str] = []
    result = run(cursor=cursor, calls=calls, scope={"detailRefresh": "version"})
    assert result.stats["stale_details"] == 1
    assert [c.rsplit("/", 1)[-1] for c in detail_calls(calls)] == ["Tone-Pro-Blackstone-Void-1.json"]
    assert result.cursor["details"]["Tone-Pro-Blackstone-Void-1"]["listing"]["version"] == 5621


def test_an_unknown_detail_refresh_mode_is_refused() -> None:
    with pytest.raises(ValueError, match="detailRefresh"):
        run(budget=0, scope={"detailRefresh": "always"})


AIR = "Air-Abaddon-Black-2019"
AIR_TILE = "99189958220_56189958220_AIR_ABADDON_BLACK_24ML.jpg"


def retiled_air_cursor() -> dict:
    """The cursor after every captured detail was parsed, with Air: Abaddon Black's record
    fetched for an older tile -- so this run's roster makes it stale and queues its refresh."""
    cursor = copy.deepcopy(with_details().cursor)
    cursor["details"][AIR]["listing"]["imageFile"] = "99189958145_airAbaddonBlack.jpg"
    return cursor


@pytest.mark.parametrize(
    "failure",
    [{"detail_404": {AIR}}, {"detail_500": {AIR}}, {"drift_details": True}],
    ids=["not-found", "server-error", "parse-miss"],
)
def test_a_failed_refresh_keeps_the_cached_detail_and_counts_the_miss(failure: dict) -> None:
    cursor = retiled_air_cursor()
    cached = cursor["details"][AIR]
    result = run(cursor=cursor, **failure)
    assert result.stats["details_fetched"] == 1
    assert result.stats["refresh_misses"] == 1
    # GW's launch date and the spec-line size exist nowhere but this record: it is kept whole,
    # with the miss counted against the tile the refresh was tried for.
    assert result.cursor["details"][AIR] == {
        **cached,
        "refreshMisses": 1,
        "refreshListing": {"pimKey": AIR_ABADDON, "imageFile": AIR_TILE, "version": 14424},
    }
    air = observation(result, AIR_ABADDON)
    assert air.hints["launchDate"] == "2019-06-15"
    assert (air.hints["volumeMl"], air.hints["volumeSource"]) == (24, "features")


def test_a_throttled_refresh_changes_nothing_and_is_tried_again() -> None:
    cursor = retiled_air_cursor()

    def throttled(request: httpx.Request) -> httpx.Response:
        if request.url.path.endswith(f"/{AIR}.json"):
            return httpx.Response(429, text="slow down")
        return transport().handle_request(request)

    client = PoliteClient(BASE, transport=httpx.MockTransport(throttled), sleep=lambda s: None)
    result = gw_webstore_paints_strategy(descriptor(), client, copy.deepcopy(cursor), context())
    assert result.stats["detail_fetch_errors"] == 1
    assert result.stats["refresh_misses"] == 0
    assert result.cursor["details"][AIR] == cursor["details"][AIR]
    assert run(cursor=result.cursor).stats["stale_details"] == 1  # still queued


def test_failed_refreshes_stop_at_the_cap_and_the_record_stays_in_evidence() -> None:
    cursor = retiled_air_cursor()
    for expected in range(1, REFRESH_MISS_CAP + 1):
        cursor = run(cursor=cursor, detail_404={AIR}).cursor
        assert cursor["details"][AIR]["refreshMisses"] == expected

    calls: list[str] = []
    capped = run(cursor=cursor, detail_404={AIR}, calls=calls)
    assert detail_calls(calls) == []  # no more 420 KB fetches for a dead route
    assert (capped.stats["stale_details"], capped.stats["refresh_given_up"]) == (0, 1)
    assert observation(capped, AIR_ABADDON).hints["launchDate"] == "2019-06-15"

    # Another change of the listing is another reason to look: the count starts again, and a
    # refresh that lands replaces the record and its miss bookkeeping.
    roster = roster_payload()
    hit = next(h for h in roster["results"][1]["hits"] if h["slug"] == AIR)
    hit["images"] = [f"/app/resources/catalog/product/920x950/{AIR_TILE.replace('.jpg', '_v3.jpg')}"]
    calls = []
    refreshed = run(cursor=capped.cursor, roster=roster, calls=calls)
    assert [c.rsplit("/", 1)[-1] for c in detail_calls(calls)] == [f"{AIR}.json"]
    recorded = refreshed.cursor["details"][AIR]
    assert "refreshMisses" not in recorded and "refreshListing" not in recorded
    assert recorded["listing"]["imageFile"] == AIR_TILE.replace(".jpg", "_v3.jpg")


def test_a_failed_refresh_never_erases_evidence_through_run_source(tmp_path: Path) -> None:
    # End to end, as the reviewer reproduced it on 2026-12-20: before this, run 2 wrote
    # {"detailMisses": 3} over the parsed record and the evidence lost its launch date for good.
    def serving_robots(**kwargs: object) -> httpx.MockTransport:
        inner = transport(**kwargs)

        def handler(request: httpx.Request) -> httpx.Response:
            if request.url.path == "/robots.txt":
                return httpx.Response(200, text="User-agent: *\nAllow: /\n")
            return inner.handle_request(request)

        return httpx.MockTransport(handler)

    def evidence() -> dict:
        record = EvidenceStore(paths.evidence_products).load("mfr-gw-webstore-paints")
        hints = record[f"mfr-gw-webstore-paints:{AIR_ABADDON}"].hints
        return {key: hints.get(key) for key in ("launchDate", "volumeMl", "volumeSource")}

    paths = DataPaths(tmp_path)
    run_source(descriptor(), paths, context(), transport=serving_robots(), sleep=lambda s: None)
    expected = {"launchDate": "2019-06-15", "volumeMl": 24, "volumeSource": "features"}
    assert evidence() == expected

    roster = roster_payload()
    hit = next(h for h in roster["results"][1]["hits"] if h["slug"] == AIR)
    hit["images"] = [f"/app/resources/catalog/product/920x950/{AIR_TILE.replace('.jpg', '_v2.jpg')}"]
    health = run_source(
        descriptor(), paths, context(budget=5),
        transport=serving_robots(roster=roster, detail_404={AIR}), sleep=lambda s: None,
    )
    assert (health.stats["stale_details"], health.stats["refresh_misses"]) == (1, 1)
    assert evidence() == expected
    cursor = CursorStore(paths.evidence_products).load("mfr-gw-webstore-paints")
    assert cursor["details"][AIR]["refreshMisses"] == 1


DAWNSTONE_LISTING = {"pimKey": DAWNSTONE, "imageFile": "99189952031_dryDawnstone.svg", "version": 15492}


def test_detail_404_gives_up_immediately_and_is_not_queued_again_while_the_listing_stands() -> None:
    result = run(detail_404={"Dry-Dawnstone-2019"})
    # The give-up records the listing it failed for, so a later change of that listing can be seen.
    assert result.cursor["details"]["Dry-Dawnstone-2019"] == {
        "detailMisses": DETAIL_MISS_CAP,
        "listing": DAWNSTONE_LISTING,
    }
    # The four listings with no captured detail answer 404 too.
    assert result.stats["detail_not_found"] == 5
    assert not result.cursor["pending_details"]
    assert len(result.observations) == ROSTER_SIZE  # still observed from the roster
    assert run(cursor=result.cursor).stats["details_fetched"] == 0


def test_a_given_up_slug_is_queued_again_when_its_listing_changes() -> None:
    given_up = run(detail_404={"Dry-Dawnstone-2019"}).cursor
    roster = roster_payload()
    hit = next(h for h in roster["results"][1]["hits"] if h["slug"] == "Dry-Dawnstone-2019")
    hit["images"] = ["/app/resources/catalog/product/920x950/99189952063_dryDawnstone_v2.jpg"]
    calls: list[str] = []
    result = run(cursor=given_up, roster=roster, calls=calls)
    # A new tile is exactly when a missing detail may have appeared: fetched again, and found.
    assert [c.rsplit("/", 1)[-1] for c in detail_calls(calls)] == ["Dry-Dawnstone-2019.json"]
    assert result.stats["stale_details"] == 1
    recorded = result.cursor["details"]["Dry-Dawnstone-2019"]
    assert "detailMisses" not in recorded
    assert recorded["listing"]["imageFile"] == "99189952063_dryDawnstone_v2.jpg"


def test_a_given_up_slug_that_fails_again_records_the_new_listing() -> None:
    given_up = run(detail_404={"Dry-Dawnstone-2019"}).cursor
    roster = roster_payload()
    hit = next(h for h in roster["results"][1]["hits"] if h["slug"] == "Dry-Dawnstone-2019")
    hit["images"] = ["/app/resources/catalog/product/920x950/99189952063_dryDawnstone_v2.jpg"]
    again = run(cursor=given_up, roster=roster, detail_404={"Dry-Dawnstone-2019"})
    assert again.cursor["details"]["Dry-Dawnstone-2019"] == {
        "detailMisses": DETAIL_MISS_CAP,
        "listing": {**DAWNSTONE_LISTING, "imageFile": "99189952063_dryDawnstone_v2.jpg"},
    }
    assert run(cursor=again.cursor, roster=roster).stats["details_fetched"] == 0


def test_a_transient_detail_error_keeps_the_slug_queued() -> None:
    result = run(detail_500={"Dry-Dawnstone-2019"})
    assert result.stats["detail_fetch_errors"] == 1
    assert "Dry-Dawnstone-2019" not in result.cursor["details"]
    assert result.cursor["pending_details"] == ["Dry-Dawnstone-2019"]
    retry = run(cursor=result.cursor)
    assert retry.stats["details_fetched"] == 1
    assert "Dry-Dawnstone-2019" in retry.cursor["details"]


def test_parse_misses_retry_up_to_the_cap_then_stop() -> None:
    result = run(drift_details=True)
    assert result.stats["detail_parse_misses"] == ROSTER_SIZE
    assert all(d["detailMisses"] == 1 and d["listing"] for d in result.cursor["details"].values())

    for expected in (2, 3):
        result = run(cursor=result.cursor, drift_details=True)
        assert all(d["detailMisses"] == expected for d in result.cursor["details"].values())

    # At the cap the slugs are no longer re-queued.
    capped = run(cursor=result.cursor, drift_details=True)
    assert capped.stats["details_fetched"] == 0
    assert capped.full_sweep is True
    assert len(capped.observations) == ROSTER_SIZE


def test_parse_misses_count_again_from_one_when_the_listing_changes() -> None:
    result = run(drift_details=True)
    result = run(cursor=result.cursor, drift_details=True)
    roster = roster_payload()
    hit = next(h for h in roster["results"][1]["hits"] if h["slug"] == "Dry-Dawnstone-2019")
    hit["images"] = ["/app/resources/catalog/product/920x950/99189952063_dryDawnstone_v2.jpg"]
    result = run(cursor=result.cursor, roster=roster, drift_details=True)
    misses = {slug: d["detailMisses"] for slug, d in result.cursor["details"].items()}
    assert misses.pop("Dry-Dawnstone-2019") == 1  # the markup it failed on belonged to another tile
    assert set(misses.values()) == {3}


def test_index_and_product_record_agree_on_the_product_code() -> None:
    # The source rests on GW's two systems reporting the same 11-digit code; every captured
    # record agrees with the roster.
    assert with_details().stats["pim_key_disagreements"] == 0


def test_a_product_record_that_disagrees_is_counted_not_resolved_and_not_refetched() -> None:
    kroak = {"shade-kroak-green-18ml-2022": KROAK_AUGUST_DETAIL}  # still says 99189953041
    first = run(details=kroak)
    assert first.stats["pim_key_disagreements"] == 1
    assert observation(first, KROAK).sku == KROAK  # the roster's code is what is emitted
    # Recorded against the listing it was fetched for, so it is not re-fetched every run, and
    # the disagreement stays visible in health.
    second = run(cursor=first.cursor, details=kroak)
    assert second.stats["details_fetched"] == 0
    assert second.stats["pim_key_disagreements"] == 1


def test_unknown_vendor_observes_nothing_rather_than_emitting_unattributed_evidence() -> None:
    result = run(taxonomy=Taxonomy({}))
    assert result.observations == []
    assert result.stats["skipped_unknown_vendor"] == ROSTER_SIZE
    assert result.stats["details_fetched"] == 0
    assert result.full_sweep is False


_CACHE: dict[str, object] = {}


def roster_only():
    """One budget-0 run (the roster alone, no `_next/data` request), shared by the assertion-only
    tests above: the mock transport is deterministic, so re-running it per test only costs time."""
    if "roster" not in _CACHE:
        _CACHE["roster"] = run(budget=0)
    return _CACHE["roster"]


def with_details():
    """One unbudgeted run: every captured detail parsed, every other slug given up as a 404."""
    if "details" not in _CACHE:
        _CACHE["details"] = run()
    return _CACHE["details"]
