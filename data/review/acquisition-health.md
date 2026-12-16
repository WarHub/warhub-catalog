# Acquisition health (combined)

_Run 2026-12-16 -- combined per-group reports, group order A1-G._

---

## Group A1

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| mfr-warlord-store | ok | False | 5927 | 0 | barcodes_found=1260, detail_fetch_errors=0, details_fetched=2000, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=25, out_of_scope_vendor=0, products_seen=5944, skipped_unknown_vendor=17, unmapped_hints=8546 |

## Unmapped hints

- mfr-warlord-store: 8546

---

## Group A2

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| mfr-steamforged | ok | False | 245 | 0 | barcodes_found=127, detail_fetch_errors=1, details_fetched=247, enumeration_capped=0, enumeration_capped_by_400=0, excluded_keys=2, excluded_retracted=0, fetched_pages=4, out_of_scope_vendor=0, products_seen=586, skipped_unknown_vendor=339, unmapped_hints=488 |
| mfr-warmachine | ok | False | 663 | 0 | barcodes_found=500, detail_fetch_errors=110, details_fetched=663, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=5, out_of_scope_vendor=0, products_seen=815, skipped_unknown_vendor=152, unmapped_hints=1215 |
| mfr-wyrd-store | ok | False | 610 | 0 | barcodes_found=531, detail_fetch_errors=0, details_fetched=610, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=4, out_of_scope_vendor=0, products_seen=628, skipped_unknown_vendor=18, unmapped_hints=1220 |

## Unmapped hints

- mfr-steamforged: 488
- mfr-warmachine: 1215
- mfr-wyrd-store: 1220

---

## Group B

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| mfr-corvus-belli | ok | True | 255 | 49 | fetched_pages=23, products_seen=255, reported_total=255, skipped_missing_identifier=0, skipped_missing_name=0, skipped_unknown_vendor=0, unmapped_hints=0 |
| mfr-gw-algolia | ok | True | 2899 | 293 | cross_slice_duplicates=198, fetched_pages=34, malformed_object_id=0, missing_game_system_facets=0, products_seen=2899, reported_nbhits=2899, skipped_missing_name=0, skipped_unknown_vendor=0, slices_over_pagination_cap=0, unmapped_hints=2474 |
| mfr-manticgames | ok | False | 2914 | 0 | detail_fetch_errors=264, details_fetched=289, excluded_keys=1, excluded_retracted=0, fetched_pages=31, gtins_found=0, products_seen=2915, reported_total=2915, skipped_unknown_vendor=0, unmapped_hints=4452 |
| mfr-para-bellum | ok | True | 434 | 15 | detail_fetch_errors=0, details_fetched=0, fetched_pages=6, gtins_found=0, products_seen=434, reported_total=434, skipped_unknown_vendor=0, unmapped_hints=85 |

## Unmapped hints

- mfr-gw-algolia: 2474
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
| ret-gamenerdz | ok | False | 706 | 0 | breadcrumbs_found=706, ean_source_bcdata=704, ean_source_jsonld=0, ean_source_microdata=0, eans_found=704, extraction_failed=7, fetch_errors=7, fetched_sitemaps=34, pages_fetched=1000, sitemap_urls_filtered=5111, sitemap_urls_total=269994, skipped_unknown_manufacturer=280 |
| ret-radaddel | ok | False | 8925 | 0 | barcodes_found=930, detail_fetch_errors=0, details_fetched=1000, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=53, out_of_scope_vendor=0, products_seen=12905, skipped_unknown_vendor=3980, unmapped_hints=8925 |

## Unmapped hints

- ret-radaddel: 8925
