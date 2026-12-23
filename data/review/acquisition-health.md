# Acquisition health (combined)

_Run 2026-12-23 -- combined per-group reports, group order A1-H._

---

## Group A1

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| mfr-warlord-store | rate-limited |  |  |  | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-21, 2 days ago |

---

## Group A2

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| mfr-steamforged | ok | False | 245 | 0 | barcodes_found=127, detail_fetch_errors=1, details_fetched=247, details_throttled=0, enumeration_capped=0, enumeration_capped_by_400=0, excluded_keys=2, excluded_retracted=0, fetched_pages=4, out_of_scope_vendor=0, products_seen=586, skipped_unknown_vendor=339, unmapped_hints=488 |
| mfr-warmachine | ok | False | 665 | 0 | barcodes_found=133, detail_fetch_errors=111, details_fetched=251, details_throttled=414, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=5, out_of_scope_vendor=0, products_seen=817, skipped_unknown_vendor=152, unmapped_hints=1219 |
| mfr-wyrd-store | ok | False | 617 | 0 | barcodes_found=299, detail_fetch_errors=1, details_fetched=327, details_throttled=290, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=4, out_of_scope_vendor=0, products_seen=617, skipped_unknown_vendor=0, unmapped_hints=1234 |

## Unmapped hints

- mfr-steamforged: 488
- mfr-warmachine: 1219
- mfr-wyrd-store: 1234

---

## Group B

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| mfr-corvus-belli | ok | True | 254 | 50 | fetched_pages=23, products_seen=254, reported_total=254, skipped_missing_identifier=0, skipped_missing_name=0, skipped_unknown_vendor=0, unmapped_hints=0 |
| mfr-gw-algolia | ok | True | 2896 | 297 | cross_slice_duplicates=198, fetched_pages=34, malformed_object_id=0, missing_game_system_facets=0, products_seen=2896, reported_nbhits=2897, skipped_missing_name=0, skipped_unknown_vendor=0, slices_over_pagination_cap=0, unmapped_hints=2471 |
| mfr-manticgames | ok | False | 2914 | 0 | detail_fetch_errors=265, details_fetched=2672, excluded_keys=1, excluded_retracted=0, fetched_pages=31, gtins_found=0, products_seen=2915, reported_total=2915, skipped_unknown_vendor=0, unmapped_hints=4452 |
| mfr-para-bellum | ok | True | 434 | 15 | detail_fetch_errors=0, details_fetched=0, fetched_pages=6, gtins_found=0, products_seen=434, reported_total=434, skipped_unknown_vendor=0, unmapped_hints=85 |

## Unmapped hints

- mfr-gw-algolia: 2471
- mfr-manticgames: 4452
- mfr-para-bellum: 85

---

## Group C

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| ret-goblingaming | blocked |  |  |  | HTTP 403: failed to fetch /products.json (status=403); last read 2026-08-25, 120 days ago |
| ret-tistaminis | rate-limited |  |  |  | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-21, 2 days ago |

---

## Group D1

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| ret-radaddel | rate-limited |  |  |  | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-21, 2 days ago |

---

## Group D2

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| ret-gamenerdz | ok | False | 964 | 0 | breadcrumbs_found=964, ean_source_bcdata=950, ean_source_jsonld=0, ean_source_microdata=0, eans_found=950, extraction_failed=3, fetch_errors=7, fetched_sitemaps=34, pages_fetched=1000, sitemap_urls_filtered=5113, sitemap_urls_total=271421, skipped_unknown_manufacturer=26 |
