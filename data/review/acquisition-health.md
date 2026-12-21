# Acquisition health (combined)

_Run 2026-12-21 -- combined per-group reports, group order A1-H._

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
| mfr-steamforged | rate-limited |  |  |  | HTTP 429: failed to fetch /products.json (status=429) |
| mfr-warmachine | rate-limited |  |  |  | HTTP 429: failed to fetch /products.json (status=429) |
| mfr-wyrd-store | rate-limited |  |  |  | HTTP 429: failed to fetch /products.json (status=429) |

---

## Group B

## Acquisition health

| source | status | full sweep | observations | marked missed | stats |
|---|---|---|---|---|---|
| mfr-corvus-belli | ok | True | 254 | 50 | fetched_pages=23, products_seen=254, reported_total=254, skipped_missing_identifier=0, skipped_missing_name=0, skipped_unknown_vendor=0, unmapped_hints=0 |
| mfr-gw-algolia | ok | True | 2896 | 296 | cross_slice_duplicates=198, fetched_pages=34, malformed_object_id=0, missing_game_system_facets=0, products_seen=2896, reported_nbhits=2897, skipped_missing_name=0, skipped_unknown_vendor=0, slices_over_pagination_cap=0, unmapped_hints=2472 |
| mfr-manticgames | ok | False | 2914 | 0 | detail_fetch_errors=265, details_fetched=289, excluded_keys=1, excluded_retracted=0, fetched_pages=31, gtins_found=0, products_seen=2915, reported_total=2915, skipped_unknown_vendor=0, unmapped_hints=4452 |
| mfr-para-bellum | ok | True | 434 | 15 | detail_fetch_errors=0, details_fetched=0, fetched_pages=6, gtins_found=0, products_seen=434, reported_total=434, skipped_unknown_vendor=0, unmapped_hints=85 |

## Unmapped hints

- mfr-gw-algolia: 2472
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
| ret-gamenerdz | ok | False | 483 | 0 | breadcrumbs_found=483, ean_source_bcdata=483, ean_source_jsonld=0, ean_source_microdata=0, eans_found=483, extraction_failed=13, fetch_errors=7, fetched_sitemaps=34, pages_fetched=1000, sitemap_urls_filtered=5112, sitemap_urls_total=271284, skipped_unknown_manufacturer=497 |
| ret-radaddel | rate-limited |  |  |  | HTTP 429: failed to fetch /products.json (status=429) |
