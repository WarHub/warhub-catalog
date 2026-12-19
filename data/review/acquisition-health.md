# Acquisition health (combined)

_Run 2026-12-19 -- combined per-group reports, group order A1-G._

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
| mfr-steamforged | ok | False | 245 | 0 | barcodes_found=13, detail_fetch_errors=225, details_fetched=247, enumeration_capped=0, enumeration_capped_by_400=0, excluded_keys=2, excluded_retracted=0, fetched_pages=4, out_of_scope_vendor=0, products_seen=586, skipped_unknown_vendor=339, unmapped_hints=488 |
| mfr-warmachine | ok | False | 663 | 0 | barcodes_found=6, detail_fetch_errors=655, details_fetched=663, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=5, out_of_scope_vendor=0, products_seen=815, skipped_unknown_vendor=152, unmapped_hints=1215 |
| mfr-wyrd-store | CONTRACT VIOLATION |  |  |  | actual=599, expected=600, source=mfr-wyrd-store, type=min-count |

## Unmapped hints

- mfr-steamforged: 488
- mfr-warmachine: 1215

---

## Group B

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| mfr-corvus-belli | ok | True | 254 | 50 | fetched_pages=23, products_seen=254, reported_total=254, skipped_missing_identifier=0, skipped_missing_name=0, skipped_unknown_vendor=0, unmapped_hints=0 |
| mfr-gw-algolia | ok | True | 2896 | 296 | cross_slice_duplicates=198, fetched_pages=34, malformed_object_id=0, missing_game_system_facets=0, products_seen=2896, reported_nbhits=2897, skipped_missing_name=0, skipped_unknown_vendor=0, slices_over_pagination_cap=0, unmapped_hints=2470 |
| mfr-manticgames | ok | False | 2914 | 0 | detail_fetch_errors=263, details_fetched=289, excluded_keys=1, excluded_retracted=0, fetched_pages=31, gtins_found=0, products_seen=2915, reported_total=2915, skipped_unknown_vendor=0, unmapped_hints=4452 |
| mfr-para-bellum | ok | True | 434 | 15 | detail_fetch_errors=0, details_fetched=0, fetched_pages=6, gtins_found=0, products_seen=434, reported_total=434, skipped_unknown_vendor=0, unmapped_hints=85 |

## Unmapped hints

- mfr-gw-algolia: 2470
- mfr-manticgames: 4452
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
| ret-gamenerdz | ok | False | 1772 | 0 | breadcrumbs_found=1772, ean_source_bcdata=1755, ean_source_jsonld=1, ean_source_microdata=0, eans_found=1756, extraction_failed=20, fetch_errors=7, fetched_sitemaps=34, pages_fetched=2500, sitemap_urls_filtered=5112, sitemap_urls_total=271303, skipped_unknown_manufacturer=701 |
| ret-radaddel | rate-limited |  |  |  | HTTP 429: failed to fetch /products.json (status=429) |

---

## Group E

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| arc-goblingaming | ok | False | 10 | 0 | cdx_pages_fetched=0, codes_found=0, eans_found=10, extraction_failed=452, fetch_errors=37, skipped_unknown_manufacturer=1, snapshots_fetched=500, urls_indexed=1435 |
| arc-gw-webstore | rate-limited |  |  |  | HTTP 429: failed to fetch /cdx/search/cdx (status=429) |

---

## Group F

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| bdb-goupc | ok | False | 3 | 0 | corroborated=3, fetch_errors=20, mismatched_title=27, misses=0, queried=50, robots_crawl_delay_applied=10.0 |

---

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| bdb-upcitemdb | ok | False | 0 | 0 | corroborated=0, fetch_errors=50, mismatched_title=13, misses=17, queried=80 |

---


---

## Group G

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| mfr-gw-trade | ok | False | 6677 | 0 | discontinued=2887, emitted=55089, lineage_links=1145, lineage_placeholder_barcodes=0, lineage_records=102, lineage_records_ambiguous=301, lineage_records_malformed=1, lineage_records_with_barcode=90, lineage_unmatched=0, lineage_with_barcode=540, parse_errors=0, rows=71348, skipped_bad_prefix=12541, skipped_no_ean=3, skipped_unreleased=13, snapshot_rows=71335, workbooks=27 |
