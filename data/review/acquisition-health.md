## Acquisition health

4 of 36 sources were not read by their latest run:

| source | status | run | why | recent runs |
|---|---|---|---|---|
| mfr-warlord-store | rate-limited | 2026-12-24 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-22, 2 days ago | ok 2, rate-limited 12 |
| ret-goblingaming | blocked | 2026-12-24 | HTTP 403: failed to fetch /products.json (status=403); last read 2026-08-25, 121 days ago | blocked 2, rate-limited 12 |
| ret-radaddel | rate-limited | 2026-12-24 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-21, 3 days ago | ok 2, rate-limited 12 |
| ret-tistaminis | rate-limited | 2026-12-24 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-21, 3 days ago | ok 1, rate-limited 13 |

| source | run | full sweep | observations | marked missed | recent runs | stats |
|---|---|---|---|---|---|---|
| arc-goblingaming | 2026-12-19 |  | 10 |  | ok 2 |  |
| arc-gw-webstore | 2026-12-12 |  | 340 |  | ok 1, error 1 |  |
| arc-tistaminis | 2026-07-13 |  | 499 |  | ok 1 |  |
| arc-wargameportal | 2026-07-13 |  | 320 |  | ok 1 |  |
| bdb-goupc | 2026-12-19 |  | 3 |  | ok 2 |  |
| bdb-upcitemdb | 2026-12-19 |  | 0 |  | ok 2 |  |
| mfr-ak-interactive | 2026-08-09 |  | 1253 |  | ok 1 |  |
| mfr-armypainter | 2026-07-23 |  | 794 |  | ok 1 |  |
| mfr-cmon | 2026-07-13 |  | 320 |  | ok 1 |  |
| mfr-colour-forge | 2026-12-23 |  | 203 |  | ok 1 |  |
| mfr-corvus-belli | 2026-12-24 | True | 254 | 50 | ok 14 | fetched_pages=23, products_seen=254, reported_total=254, skipped_missing_identifier=0, skipped_missing_name=0, skipped_unknown_vendor=0, unmapped_hints=0 |
| mfr-greenstuffworld | 2026-12-23 | True | 759 | 4 | ok 1 | detail_fetch_errors=0, detail_not_found=0, detail_parse_misses=0, details_fetched=92, eans_found=759, fetched_sitemaps=1, ml_parsed=518, prices_found=759, products_enumerated=759, sitemap_urls_filtered=759, sitemap_urls_total=3551, skipped_non_product=0, skipped_unknown_vendor=0 |
| mfr-gw-algolia | 2026-12-24 | True | 2900 | 297 | ok 14 | cross_slice_duplicates=198, fetched_pages=34, malformed_object_id=0, missing_game_system_facets=0, products_seen=2900, reported_nbhits=2901, skipped_missing_name=0, skipped_unknown_vendor=0, slices_over_pagination_cap=0, unmapped_hints=2475 |
| mfr-gw-trade | 2026-12-20 |  | 7552 |  | ok 2 |  |
| mfr-gw-webstore-paints | 2026-12-20 |  | 477 |  | ok 1 |  |
| mfr-humbrol | 2026-12-23 | True | 515 | 0 | ok 1 | detail_fetch_errors=0, detail_not_found=0, detail_parse_misses=0, details_fetched=515, eans_found=0, fetched_sitemaps=1, ml_parsed=377, prices_found=515, products_enumerated=515, sitemap_urls_filtered=516, sitemap_urls_total=516, skipped_non_product=0, skipped_unknown_vendor=0 |
| mfr-manticgames | 2026-12-24 | True | 2914 | 4 | ok 14 | detail_fetch_errors=2, details_fetched=38, details_throttled=0, excluded_keys=1, excluded_retracted=0, fetched_pages=31, gtins_found=2, pages_gone=3, products_seen=2915, reported_total=2915, skipped_unknown_vendor=0, unmapped_hints=4452 |
| mfr-monument | 2026-12-23 |  | 255 |  | ok 1 |  |
| mfr-mr-hobby | 2026-12-23 |  | 134 |  | ok 1 |  |
| mfr-para-bellum | 2026-12-24 | True | 434 | 15 | ok 14 | detail_fetch_errors=0, details_fetched=0, fetched_pages=6, gtins_found=0, products_seen=434, reported_total=434, skipped_unknown_vendor=0, unmapped_hints=85 |
| mfr-reaper | 2026-12-23 |  | 571 |  | ok 1 |  |
| mfr-scale75 | 2026-12-23 |  | 556 |  | ok 1 |  |
| mfr-steamforged | 2026-12-24 | False | 245 | 0 | ok 12, rate-limited 2 | barcodes_found=4, detail_fetch_errors=2, details_fetched=6, details_throttled=241, enumeration_capped=0, enumeration_capped_by_400=0, excluded_keys=2, excluded_retracted=0, fetched_pages=4, out_of_scope_vendor=0, products_seen=586, skipped_unknown_vendor=339, unmapped_hints=488 |
| mfr-tamiya | 2026-12-23 |  | 663 |  | ok 1 |  |
| mfr-trans-atlantis | 2026-12-23 |  | 180 |  | ok 1 |  |
| mfr-turbodork | 2026-12-23 | True | 421 | 0 | ok 1 | barcodes_found=39, detail_fetch_errors=0, details_fetched=40, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=3, kept_paint_products=421, out_of_scope_vendor=8, products_seen=442, skipped_type=13, skipped_unknown_vendor=0 |
| mfr-vallejo | 2026-07-23 |  | 1194 |  | ok 1 |  |
| mfr-vallejo-shop | 2026-12-23 | True | 2317 | 0 | ok 1 | barcodes_found=0, collections_enumerated=31, detail_fetch_errors=0, details_fetched=0, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=73, kept_paint_products=2317, out_of_scope_vendor=0, products_seen=2317, skipped_type=0, skipped_unknown_vendor=0 |
| mfr-warmachine | 2026-12-24 | False | 665 | 0 | ok 12, rate-limited 2 | barcodes_found=0, detail_fetch_errors=7, details_fetched=7, details_throttled=658, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=5, out_of_scope_vendor=0, products_seen=817, skipped_unknown_vendor=152, unmapped_hints=1219 |
| mfr-wyrd-store | 2026-12-24 | False | 617 | 0 | ok 12, rate-limited 2 | barcodes_found=5, detail_fetch_errors=1, details_fetched=6, details_throttled=611, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=4, out_of_scope_vendor=0, products_seen=617, skipped_unknown_vendor=0, unmapped_hints=1234 |
| ret-gamenerdz | 2026-12-24 | False | 791 | 0 | ok 14 | breadcrumbs_found=791, ean_source_bcdata=787, ean_source_jsonld=1, ean_source_microdata=0, eans_found=788, extraction_failed=6, fetch_errors=7, fetched_sitemaps=34, pages_fetched=1000, sitemap_urls_filtered=5112, sitemap_urls_total=271442, skipped_unknown_manufacturer=196 |
| ret-sceneryworkshop | 2026-12-23 | True | 2994 | 0 | ok 1 | excluded_keys=1, excluded_retracted=0, fetched_pages=38, products_seen=3724, skipped_unknown_vendor=729 |
