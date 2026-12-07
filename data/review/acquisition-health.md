# Acquisition health (combined)

_Run 2026-12-07 -- combined per-group reports, group order A1-G._

---

## Group A1

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| mfr-warlord-store | rate-limited |  |  |  | HTTP 429: failed to fetch /products.json (status=429) |

---

## Group A2

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| mfr-steamforged | ok | False | 245 | 0 | barcodes_found=127, detail_fetch_errors=1, details_fetched=247, enumeration_capped=0, enumeration_capped_by_400=0, excluded_keys=2, excluded_retracted=0, fetched_pages=4, out_of_scope_vendor=0, products_seen=586, skipped_unknown_vendor=339, unmapped_hints=488 |
| mfr-warmachine | ok | False | 664 | 0 | barcodes_found=501, detail_fetch_errors=110, details_fetched=664, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=4, out_of_scope_vendor=0, products_seen=681, skipped_unknown_vendor=17, unmapped_hints=1217 |
| mfr-wyrd-store | ok | False | 771 | 0 | barcodes_found=584, detail_fetch_errors=0, details_fetched=771, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=5, out_of_scope_vendor=0, products_seen=799, skipped_unknown_vendor=28, unmapped_hints=1523 |

## Unmapped hints

- mfr-steamforged: 488
- mfr-warmachine: 1217
- mfr-wyrd-store: 1523

---

## Group B

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| mfr-corvus-belli | ok | True | 260 | 44 | fetched_pages=24, products_seen=260, reported_total=260, skipped_missing_identifier=0, skipped_missing_name=0, skipped_unknown_vendor=0, unmapped_hints=0 |
| mfr-gw-algolia | ok | True | 2911 | 278 | cross_slice_duplicates=198, fetched_pages=34, malformed_object_id=0, missing_game_system_facets=0, products_seen=2911, reported_nbhits=2911, skipped_missing_name=0, skipped_unknown_vendor=0, slices_over_pagination_cap=0, unmapped_hints=2486 |
| mfr-manticgames | ok | False | 2911 | 0 | detail_fetch_errors=263, details_fetched=302, excluded_keys=1, excluded_retracted=0, fetched_pages=31, gtins_found=15, products_seen=2912, reported_total=2912, skipped_unknown_vendor=0, unmapped_hints=4458 |
| mfr-para-bellum | ok | True | 427 | 15 | detail_fetch_errors=0, details_fetched=0, fetched_pages=6, gtins_found=0, products_seen=427, reported_total=427, skipped_unknown_vendor=0, unmapped_hints=84 |

## Unmapped hints

- mfr-gw-algolia: 2486
- mfr-manticgames: 4458
- mfr-para-bellum: 84

---

## Group C

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| ret-goblingaming | rate-limited |  |  |  | HTTP 403: failed to fetch /products.json (status=403) |
| ret-tistaminis | rate-limited |  |  |  | HTTP 429: failed to fetch /products.json (status=429) |

---

## Group D

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| ret-gamenerdz | ok | False | 836 | 0 | breadcrumbs_found=836, ean_source_bcdata=828, ean_source_jsonld=0, ean_source_microdata=0, eans_found=828, extraction_failed=5, fetch_errors=7, fetched_sitemaps=34, pages_fetched=1000, sitemap_urls_filtered=5144, sitemap_urls_total=268911, skipped_unknown_manufacturer=152 |
| ret-radaddel | rate-limited |  |  |  | HTTP 429: failed to fetch /products.json (status=429) |
