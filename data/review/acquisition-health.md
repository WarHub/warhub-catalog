# Acquisition health (combined)

_Run 2026-12-12 -- combined per-group reports, group order A1-G._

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
| mfr-warmachine | ok | False | 670 | 0 | barcodes_found=507, detail_fetch_errors=110, details_fetched=670, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=4, out_of_scope_vendor=0, products_seen=687, skipped_unknown_vendor=17, unmapped_hints=1229 |
| mfr-wyrd-store | ok | False | 629 | 0 | barcodes_found=533, detail_fetch_errors=0, details_fetched=629, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=4, out_of_scope_vendor=0, products_seen=647, skipped_unknown_vendor=18, unmapped_hints=1239 |

## Unmapped hints

- mfr-steamforged: 488
- mfr-warmachine: 1229
- mfr-wyrd-store: 1239

---

## Group B

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| mfr-corvus-belli | ok | True | 259 | 45 | fetched_pages=24, products_seen=259, reported_total=259, skipped_missing_identifier=0, skipped_missing_name=0, skipped_unknown_vendor=0, unmapped_hints=0 |
| mfr-gw-algolia | ok | True | 2911 | 280 | cross_slice_duplicates=198, fetched_pages=34, malformed_object_id=0, missing_game_system_facets=0, products_seen=2911, reported_nbhits=2911, skipped_missing_name=0, skipped_unknown_vendor=0, slices_over_pagination_cap=0, unmapped_hints=2486 |
| mfr-manticgames | ok | False | 2913 | 0 | detail_fetch_errors=266, details_fetched=2675, excluded_keys=1, excluded_retracted=0, fetched_pages=31, gtins_found=2, products_seen=2914, reported_total=2914, skipped_unknown_vendor=0, unmapped_hints=4460 |
| mfr-para-bellum | ok | True | 434 | 15 | detail_fetch_errors=0, details_fetched=0, fetched_pages=6, gtins_found=0, products_seen=434, reported_total=434, skipped_unknown_vendor=0, unmapped_hints=85 |

## Unmapped hints

- mfr-gw-algolia: 2486
- mfr-manticgames: 4460
- mfr-para-bellum: 85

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
| ret-gamenerdz | ok | False | 1988 | 0 | breadcrumbs_found=1988, ean_source_bcdata=1982, ean_source_jsonld=1, ean_source_microdata=0, eans_found=1983, extraction_failed=12, fetch_errors=7, fetched_sitemaps=34, pages_fetched=2500, sitemap_urls_filtered=5107, sitemap_urls_total=269056, skipped_unknown_manufacturer=493 |
| ret-radaddel | rate-limited |  |  |  | HTTP 429: failed to fetch /products.json (status=429) |

---

## Group E

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| arc-goblingaming | ok | False | 8 | 0 | cdx_pages_fetched=0, codes_found=0, eans_found=8, extraction_failed=490, fetch_errors=2, skipped_unknown_manufacturer=0, snapshots_fetched=500, urls_indexed=1435 |
| arc-gw-webstore | ok | False | 340 | 0 | cdx_pages_fetched=0, codes_found=340, eans_found=0, extraction_failed=143, fetch_errors=17, skipped_unknown_manufacturer=0, snapshots_fetched=500, urls_indexed=7572 |

---

## Group F

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| bdb-goupc | ok | False | 2 | 0 | corroborated=2, fetch_errors=20, mismatched_title=28, misses=0, queried=50, robots_crawl_delay_applied=10.0 |

---

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| bdb-upcitemdb | ok | False | 0 | 0 | corroborated=0, fetch_errors=50, mismatched_title=14, misses=16, queried=80 |

---


---

## Group G

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| mfr-gw-trade | CONTRACT VIOLATION |  |  |  | field=ean, rate=0.9982014388489209, required=1.0, source=mfr-gw-trade, type=field-fill-rate |
