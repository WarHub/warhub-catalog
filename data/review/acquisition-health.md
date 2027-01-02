## Acquisition health

7 of 63 sources were not read by their latest run:

| source | status | run | why | recent runs |
|---|---|---|---|---|
| mfr-elriks | rate-limited | 2027-01-02 | failed to fetch /products.json?limit=250&page=4 (status=429); last read 2027-01-01, 1 day ago | ok 5, rate-limited 4 |
| mfr-steamforged | rate-limited | 2027-01-02 | failed to fetch /products.json?limit=250&page=4 (status=429); last read 2027-01-01, 1 day ago | ok 9, rate-limited 5 |
| mfr-ttcombat | rate-limited | 2027-01-02 | failed to fetch /products.json?limit=250&page=4 (status=429); last read 2027-01-01, 1 day ago | ok 6, rate-limited 4 |
| mfr-warmachine | rate-limited | 2027-01-02 | failed to fetch /products.json?limit=250&page=4 (status=429); last read 2027-01-01, 1 day ago | ok 9, rate-limited 5 |
| mfr-wyrd-store | rate-limited | 2027-01-02 | failed to fetch /products.json?limit=250&page=4 (status=429); last read 2027-01-01, 1 day ago | ok 9, rate-limited 5 |
| ret-asmodee | rate-limited | 2027-01-02 | failed to fetch /products.json?limit=250&page=4 (status=429); last read 2027-01-01, 1 day ago | ok 5, rate-limited 1 |
| ret-goblingaming | blocked | 2027-01-02 | failed to fetch /products.json?limit=250&page=1 (status=403); last read 2026-08-25, 130 days ago | blocked 11, rate-limited 3 |

| source | run | full sweep | observations | marked missed | recent runs | stats |
|---|---|---|---|---|---|---|
| arc-goblingaming | 2027-01-02 | False | 0 | 0 | ok 4 | urls_indexed=1435 |
| arc-gw-webstore | 2027-01-02 | False | 0 | 0 | ok 3, error 1 | detail_fetch_errors=3, details_fetched=3, unread=3, urls_indexed=7106 |
| arc-secret-weapon | 2026-12-25 | False | 1203 | 0 | ok 1 | cdx_pages_fetched=9, codes_found=1051, eans_found=0, excluded_keys=1, excluded_retracted=0, extraction_failed=0, fetch_errors=0, moved=1, skipped_unknown_manufacturer=0, snapshots_fetched=1205, unread=1205, urls_indexed=1205 |
| arc-tistaminis | 2026-07-13 |  | 499 |  | ok 1 |  |
| arc-wargameportal | 2026-07-13 |  | 320 |  | ok 1 |  |
| bdb-1001hobbies | 2026-12-29 | True | 1103 | 0 | ok 1 | skipped_unknown_code=3315 |
| bdb-goupc | 2027-01-02 | False | 21 | 0 | ok 4 | detail_fetch_errors=1, details_fetched=31, details_throttled=19, mismatched_title=9, robots_crawl_delay_applied=10 |
| bdb-super-hobby | 2026-12-29 | False | 471 | 0 | ok 1 | details_fetched=538, skipped_other_maker=1, skipped_unknown_code=4684, without_barcode=66 |
| bdb-upcitemdb | 2027-01-02 | False | 9 | 0 | ok 4 | details_fetched=80, mismatched_title=10, misses=61 |
| mfr-ak-interactive | 2026-08-09 |  | 1253 |  | ok 1 |  |
| mfr-ammo | 2027-01-02 | True | 2276 | 9 | ok 5 |  |
| mfr-andrea | 2026-12-24 | True | 106 | 0 | ok 1 | detail_fetch_errors=0, detail_not_found=0, detail_parse_misses=0, details_fetched=1, eans_found=0, fetched_listings=8, fetched_sitemaps=0, ml_parsed=61, prices_found=106, products_enumerated=106, sitemap_urls_filtered=330, sitemap_urls_total=330, skipped_non_product=224, skipped_unknown_vendor=0 |
| mfr-armypainter | 2026-07-23 |  | 794 |  | ok 1 |  |
| mfr-artizan | 2027-01-02 | True | 801 | 1 | ok 3 |  |
| mfr-atomicmass | 2027-01-02 | True | 307 | 0 | ok 9 |  |
| mfr-cmon | 2026-07-13 |  | 320 |  | ok 1 |  |
| mfr-cmon-play | 2027-01-02 | True | 157 | 0 | ok 6 | barcodes_found=13, detail_fetch_errors=1, details_fetched=14, details_throttled=143, products_seen=157 |
| mfr-colour-forge | 2027-01-02 | True | 203 | 0 | ok 11 | excluded_keys=14, products_seen=217 |
| mfr-copplestone | 2027-01-02 | True | 354 | 2 | ok 3 |  |
| mfr-corvus-belli | 2027-01-02 | True | 544 | 52 | ok 14 | products_seen=534, skipped_not_ours=17 |
| mfr-crusader | 2027-01-02 | True | 721 | 0 | ok 3 | excluded_keys=1 |
| mfr-dirty-down | 2026-12-27 | True | 23 | 0 | ok 1 | details_fetched=23, products_seen=23 |
| mfr-gamersgrass | 2027-01-02 | True | 277 | 0 | ok 8, rate-limited 1 | excluded_keys=2, products_seen=279 |
| mfr-greenstuffworld | 2026-12-27 | True | 830 | 4 | ok 2 | details_fetched=14, products_seen=830 |
| mfr-gw-algolia | 2027-01-02 | True | 2910 | 298 | ok 14 | products_seen=2910, reported_nbhits=2911 |
| mfr-gw-trade | 2027-01-02 | False | 7557 | 0 | ok 4 | archived=3485, files_duplicate=1, files_parsed=38, files_unrecognised=4, rows=162308 |
| mfr-gw-webstore-paints | 2027-01-02 | True | 482 | 5 | ok 3 | details_fetched=120 |
| mfr-humbrol | 2026-12-23 | True | 515 | 0 | ok 1 | detail_fetch_errors=0, detail_not_found=0, detail_parse_misses=0, details_fetched=515, eans_found=0, fetched_sitemaps=1, ml_parsed=377, prices_found=515, products_enumerated=515, sitemap_urls_filtered=516, sitemap_urls_total=516, skipped_non_product=0, skipped_unknown_vendor=0 |
| mfr-icm | 2026-12-29 | True | 191 | 0 | ok 1 | details_fetched=191 |
| mfr-italeri | 2027-01-02 | True | 293 | 0 | ok 10 | excluded_keys=1 |
| mfr-italeri-paints | 2026-12-24 | True | 101 | 0 | ok 1 | fetched_pages=1, products_seen=101, skipped_unknown_vendor=0 |
| mfr-manticgames | 2027-01-02 | True | 2914 | 4 | ok 14 | details_fetched=31, excluded_keys=1, gtins_found=1, pages_gone=4, products_seen=2915 |
| mfr-microart | 2027-01-02 | True | 1571 | 0 | ok 9 | excluded_keys=9 |
| mfr-mission-models | 2026-12-24 | True | 280 | 0 | ok 1 | barcodes_found=0, detail_fetch_errors=0, details_fetched=0, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=3, kept_paint_products=280, out_of_scope_vendor=48, products_seen=329, skipped_type=1, skipped_unknown_vendor=0 |
| mfr-monument | 2026-12-23 |  | 255 |  | ok 1 |  |
| mfr-mr-hobby | 2026-12-30 | True | 183 | 0 | ok 3 | details_fetched=21 |
| mfr-mr-hobby-europe | 2026-12-30 | True | 1090 | 0 | ok 1 | details_fetched=1090, products_seen=1090 |
| mfr-mr-paint | 2026-12-24 | True | 624 | 0 | ok 1 | fetched_pages=11, products_seen=624, skipped_unknown_vendor=0 |
| mfr-northstar | 2027-01-02 | True | 4100 | 12 | ok 3 | excluded_keys=2, skipped_shelves=2 |
| mfr-osprey | 2026-12-25 | True | 202 | 0 | ok 1 | electronic_only=25, fetched_pages=472, gone=1, other_imprints=232, products_seen=202 |
| mfr-para-bellum | 2027-01-02 | True | 434 | 15 | ok 14 | products_seen=434 |
| mfr-pegaso | 2026-12-24 | True | 133 | 0 | ok 1 | categories_swept=2, fetched_pages=6, products_seen=133, skipped_unknown_vendor=0 |
| mfr-perry | 2026-12-25 | True | 3114 | 0 | ok 1 | detail_fetch_errors=0, details_fetched=0, details_throttled=0, excluded_keys=6, excluded_retracted=0, fetched_pages=33, gtins_found=0, pages_gone=0, products_seen=3120, reported_total=3120, skipped_unknown_vendor=0, unmapped_hints=6238 |
| mfr-reaper | 2026-12-23 |  | 571 |  | ok 1 |  |
| mfr-revell | 2026-12-24 | True | 306 | 0 | ok 1 | barcodes_found=0, detail_fetch_errors=0, details_fetched=0, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=7, kept_paint_products=306, out_of_scope_vendor=0, products_seen=1313, skipped_code=1007, skipped_type=0, skipped_unknown_vendor=0 |
| mfr-scale75 | 2026-12-23 |  | 556 |  | ok 1 |  |
| mfr-tamiya | 2026-12-23 |  | 663 |  | ok 1 |  |
| mfr-trans-atlantis | 2026-12-23 |  | 180 |  | ok 1 |  |
| mfr-turbodork | 2026-12-23 | True | 421 | 0 | ok 1 | barcodes_found=39, detail_fetch_errors=0, details_fetched=40, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=3, kept_paint_products=421, out_of_scope_vendor=8, products_seen=442, skipped_type=13, skipped_unknown_vendor=0 |
| mfr-vallejo | 2026-07-23 |  | 1194 |  | ok 1 |  |
| mfr-vallejo-shop | 2026-12-23 | True | 2317 | 0 | ok 1 | barcodes_found=0, collections_enumerated=31, detail_fetch_errors=0, details_fetched=0, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=73, kept_paint_products=2317, out_of_scope_vendor=0, products_seen=2317, skipped_type=0, skipped_unknown_vendor=0 |
| mfr-warlord-store | 2027-01-02 | True | 5926 | 160 | ok 10, rate-limited 4 | barcodes_found=659, details_fetched=2000, products_seen=5941, skipped_unknown_vendor=15 |
| ret-gamenerdz | 2027-01-02 | False | 2064 | 0 | ok 14 | detail_fetch_errors=10, details_fetched=2500, extraction_failed=15, sitemap_urls_filtered=6361, skipped_unknown_manufacturer=411 |
| ret-radaddel | 2027-01-02 | True | 9627 | 4466 | ok 8, rate-limited 6 | barcodes_found=2394, details_fetched=2500, products_seen=13038, skipped_unknown_vendor=3411 |
| ret-sceneryworkshop | 2027-01-02 | True | 3209 | 4 | ok 11 | excluded_keys=1, products_seen=3712, skipped_unknown_vendor=502 |
| ret-tistaminis | 2027-01-02 | False | 4826 | 0 | ok 8, rate-limited 6 | barcodes_found=1168, details_fetched=1500, enumeration_capped=1, products_seen=25000, skipped_unknown_vendor=20174 |
