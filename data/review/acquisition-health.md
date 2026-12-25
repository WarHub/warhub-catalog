## Acquisition health

6 of 55 sources were not read by their latest run:

| source | status | run | why | recent runs |
|---|---|---|---|---|
| mfr-steamforged | rate-limited | 2026-12-24 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-24, 0 days ago | ok 11, rate-limited 3 |
| mfr-warmachine | rate-limited | 2026-12-24 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-24, 0 days ago | ok 11, rate-limited 3 |
| mfr-wyrd-store | rate-limited | 2026-12-24 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-24, 0 days ago | ok 11, rate-limited 3 |
| ret-goblingaming | blocked | 2026-12-24 | HTTP 403: failed to fetch /products.json (status=403); last read 2026-08-25, 121 days ago | blocked 2, rate-limited 12 |
| ret-radaddel | rate-limited | 2026-12-24 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-21, 3 days ago | ok 2, rate-limited 12 |
| ret-tistaminis | rate-limited | 2026-12-24 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-21, 3 days ago | ok 1, rate-limited 13 |

| source | run | full sweep | observations | marked missed | recent runs | stats |
|---|---|---|---|---|---|---|
| arc-goblingaming | 2026-12-19 |  | 10 |  | ok 2 |  |
| arc-gw-webstore | 2026-12-12 |  | 340 |  | ok 1, error 1 |  |
| arc-secret-weapon | 2026-12-25 | False | 1203 | 0 | ok 1 | cdx_pages_fetched=9, codes_found=1051, eans_found=0, excluded_keys=1, excluded_retracted=0, extraction_failed=0, fetch_errors=0, moved=1, skipped_unknown_manufacturer=0, snapshots_fetched=1205, unread=1205, urls_indexed=1205 |
| arc-tistaminis | 2026-07-13 |  | 499 |  | ok 1 |  |
| arc-wargameportal | 2026-07-13 |  | 320 |  | ok 1 |  |
| bdb-goupc | 2026-12-19 |  | 3 |  | ok 2 |  |
| bdb-upcitemdb | 2026-12-19 |  | 0 |  | ok 2 |  |
| mfr-ak-interactive | 2026-08-09 |  | 1253 |  | ok 1 |  |
| mfr-andrea | 2026-12-24 | True | 106 | 0 | ok 1 | detail_fetch_errors=0, detail_not_found=0, detail_parse_misses=0, details_fetched=1, eans_found=0, fetched_listings=8, fetched_sitemaps=0, ml_parsed=61, prices_found=106, products_enumerated=106, sitemap_urls_filtered=330, sitemap_urls_total=330, skipped_non_product=224, skipped_unknown_vendor=0 |
| mfr-armypainter | 2026-07-23 |  | 794 |  | ok 1 |  |
| mfr-artizan | 2026-12-25 | True | 802 | 0 | ok 1 | fetched_pages=74, products_seen=802, skipped_shelves=0, skipped_unknown_vendor=0 |
| mfr-atomicmass | 2026-12-25 | True | 307 | 0 | ok 1 | fetched_pages=7, products_seen=307, skipped_no_code=0, skipped_unknown_vendor=0 |
| mfr-cmon | 2026-07-13 |  | 320 |  | ok 1 |  |
| mfr-colour-forge | 2026-12-24 | True | 203 | 0 | ok 2 | detail_fetch_errors=0, details_fetched=0, details_throttled=0, excluded_keys=14, excluded_retracted=0, fetched_pages=4, gtins_found=0, pages_gone=0, products_seen=217, reported_total=217, skipped_unknown_vendor=0, unmapped_hints=416 |
| mfr-copplestone | 2026-12-25 | True | 356 | 0 | ok 1 | fetched_pages=31, products_seen=356, skipped_shelves=0, skipped_unknown_vendor=0 |
| mfr-corvus-belli | 2026-12-24 | True | 254 | 50 | ok 14 | fetched_pages=23, products_seen=254, reported_total=254, skipped_missing_identifier=0, skipped_missing_name=0, skipped_unknown_vendor=0, unmapped_hints=0 |
| mfr-crusader | 2026-12-25 | True | 721 | 0 | ok 1 | excluded_keys=1, excluded_retracted=1, fetched_pages=139, products_seen=722, skipped_shelves=0, skipped_unknown_vendor=0 |
| mfr-elriks | 2026-12-25 | True | 982 | 0 | ok 1 | barcodes_found=189, barcodes_not_taken=792, detail_fetch_errors=0, details_fetched=281, details_throttled=0, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=10, out_of_scope_vendor=3011, products_seen=3993, skipped_unknown_vendor=0, unmapped_hints=1909 |
| mfr-gamersgrass | 2026-12-25 | True | 277 | 0 | ok 1 | detail_fetch_errors=0, details_fetched=0, details_throttled=0, excluded_keys=2, excluded_retracted=2, fetched_pages=4, gtins_found=0, pages_gone=0, products_seen=279, reported_total=279, skipped_unknown_vendor=0, unmapped_hints=558 |
| mfr-greenstuffworld | 2026-12-23 | True | 759 | 4 | ok 1 | detail_fetch_errors=0, detail_not_found=0, detail_parse_misses=0, details_fetched=92, eans_found=759, fetched_sitemaps=1, ml_parsed=518, prices_found=759, products_enumerated=759, sitemap_urls_filtered=759, sitemap_urls_total=3551, skipped_non_product=0, skipped_unknown_vendor=0 |
| mfr-gw-algolia | 2026-12-24 | True | 2900 | 297 | ok 14 | cross_slice_duplicates=198, fetched_pages=34, malformed_object_id=0, missing_game_system_facets=0, products_seen=2900, reported_nbhits=2901, skipped_missing_name=0, skipped_unknown_vendor=0, slices_over_pagination_cap=0, unmapped_hints=2476 |
| mfr-gw-trade | 2026-12-20 |  | 7552 |  | ok 2 |  |
| mfr-gw-webstore-paints | 2026-12-20 |  | 477 |  | ok 1 |  |
| mfr-humbrol | 2026-12-23 | True | 515 | 0 | ok 1 | detail_fetch_errors=0, detail_not_found=0, detail_parse_misses=0, details_fetched=515, eans_found=0, fetched_sitemaps=1, ml_parsed=377, prices_found=515, products_enumerated=515, sitemap_urls_filtered=516, sitemap_urls_total=516, skipped_non_product=0, skipped_unknown_vendor=0 |
| mfr-italeri | 2026-12-24 | True | 293 | 0 | ok 1 | excluded_keys=1, excluded_retracted=1, fetched_pages=22, products_seen=294, skipped_unknown_vendor=0 |
| mfr-italeri-paints | 2026-12-24 | True | 101 | 0 | ok 1 | fetched_pages=1, products_seen=101, skipped_unknown_vendor=0 |
| mfr-manticgames | 2026-12-24 | True | 2914 | 4 | ok 14 | detail_fetch_errors=2, details_fetched=38, details_throttled=0, excluded_keys=1, excluded_retracted=0, fetched_pages=31, gtins_found=2, pages_gone=3, products_seen=2915, reported_total=2915, skipped_unknown_vendor=0, unmapped_hints=4452 |
| mfr-microart | 2026-12-25 | True | 1571 | 0 | ok 1 | excluded_keys=9, excluded_retracted=0, fetched_pages=38, products_seen=1580, skipped_unknown_vendor=0 |
| mfr-mission-models | 2026-12-24 | True | 280 | 0 | ok 1 | barcodes_found=0, detail_fetch_errors=0, details_fetched=0, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=3, kept_paint_products=280, out_of_scope_vendor=48, products_seen=329, skipped_type=1, skipped_unknown_vendor=0 |
| mfr-monument | 2026-12-23 |  | 255 |  | ok 1 |  |
| mfr-mr-hobby | 2026-12-23 |  | 134 |  | ok 1 |  |
| mfr-mr-paint | 2026-12-24 | True | 624 | 0 | ok 1 | fetched_pages=11, products_seen=624, skipped_unknown_vendor=0 |
| mfr-northstar | 2026-12-25 | True | 4110 | 0 | ok 1 | excluded_keys=2, excluded_retracted=2, fetched_pages=427, products_seen=4112, skipped_shelves=2, skipped_unknown_vendor=0 |
| mfr-osprey | 2026-12-25 | True | 202 | 0 | ok 1 | electronic_only=25, fetched_pages=472, gone=1, other_imprints=232, products_seen=202 |
| mfr-para-bellum | 2026-12-24 | True | 434 | 15 | ok 14 | detail_fetch_errors=0, details_fetched=0, details_throttled=0, fetched_pages=6, gtins_found=0, pages_gone=0, products_seen=434, reported_total=434, skipped_unknown_vendor=0, unmapped_hints=85 |
| mfr-pegaso | 2026-12-24 | True | 133 | 0 | ok 1 | categories_swept=2, fetched_pages=6, products_seen=133, skipped_unknown_vendor=0 |
| mfr-perry | 2026-12-25 | True | 3114 | 0 | ok 1 | detail_fetch_errors=0, details_fetched=0, details_throttled=0, excluded_keys=6, excluded_retracted=0, fetched_pages=33, gtins_found=0, pages_gone=0, products_seen=3120, reported_total=3120, skipped_unknown_vendor=0, unmapped_hints=6238 |
| mfr-reaper | 2026-12-23 |  | 571 |  | ok 1 |  |
| mfr-revell | 2026-12-24 | True | 306 | 0 | ok 1 | barcodes_found=0, detail_fetch_errors=0, details_fetched=0, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=7, kept_paint_products=306, out_of_scope_vendor=0, products_seen=1313, skipped_code=1007, skipped_type=0, skipped_unknown_vendor=0 |
| mfr-scale75 | 2026-12-23 |  | 556 |  | ok 1 |  |
| mfr-tamiya | 2026-12-23 |  | 663 |  | ok 1 |  |
| mfr-trans-atlantis | 2026-12-23 |  | 180 |  | ok 1 |  |
| mfr-ttcombat | 2026-12-24 | True | 2318 | 0 | ok 1 | barcodes_found=0, detail_fetch_errors=0, details_fetched=0, details_throttled=0, enumeration_capped=0, enumeration_capped_by_400=0, excluded_keys=1, excluded_retracted=0, fetched_pages=9, out_of_scope_vendor=0, products_seen=2319, skipped_unknown_vendor=0, unmapped_hints=4594 |
| mfr-turbodork | 2026-12-23 | True | 421 | 0 | ok 1 | barcodes_found=39, detail_fetch_errors=0, details_fetched=40, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=3, kept_paint_products=421, out_of_scope_vendor=8, products_seen=442, skipped_type=13, skipped_unknown_vendor=0 |
| mfr-vallejo | 2026-07-23 |  | 1194 |  | ok 1 |  |
| mfr-vallejo-shop | 2026-12-23 | True | 2317 | 0 | ok 1 | barcodes_found=0, collections_enumerated=31, detail_fetch_errors=0, details_fetched=0, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=73, kept_paint_products=2317, out_of_scope_vendor=0, products_seen=2317, skipped_type=0, skipped_unknown_vendor=0 |
| mfr-warlord-store | 2026-12-24 | True | 5936 | 111 | ok 3, rate-limited 11 | barcodes_found=780, detail_fetch_errors=0, details_fetched=2000, details_throttled=0, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=25, out_of_scope_vendor=0, products_seen=5953, skipped_unknown_vendor=17, unmapped_hints=8561 |
| ret-gamenerdz | 2026-12-24 | False | 706 | 0 | ok 14 | breadcrumbs_found=706, ean_source_bcdata=704, ean_source_jsonld=0, ean_source_microdata=0, eans_found=704, extraction_failed=7, fetch_errors=7, fetched_sitemaps=34, pages_fetched=1000, sitemap_urls_filtered=5112, sitemap_urls_total=271450, skipped_unknown_manufacturer=280 |
| ret-sceneryworkshop | 2026-12-24 | True | 2994 | 0 | ok 2 | excluded_keys=1, excluded_retracted=0, fetched_pages=38, products_seen=3722, skipped_unknown_vendor=727 |
