## Acquisition health

9 of 55 sources were not read by their latest run:

| source | status | run | why | recent runs |
|---|---|---|---|---|
| mfr-elriks | rate-limited | 2026-12-26 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-25, 1 day ago | rate-limited 2 |
| mfr-steamforged | rate-limited | 2026-12-26 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-24, 2 days ago | ok 10, rate-limited 4 |
| mfr-ttcombat | rate-limited | 2026-12-26 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-24, 2 days ago | ok 1, rate-limited 2 |
| mfr-warlord-store | rate-limited | 2026-12-26 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-25, 1 day ago | ok 3, rate-limited 11 |
| mfr-warmachine | rate-limited | 2026-12-26 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-24, 2 days ago | ok 10, rate-limited 4 |
| mfr-wyrd-store | rate-limited | 2026-12-26 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-24, 2 days ago | ok 10, rate-limited 4 |
| ret-goblingaming | blocked | 2026-12-26 | HTTP 403: failed to fetch /products.json (status=403); last read 2026-08-25, 123 days ago | blocked 4, rate-limited 10 |
| ret-radaddel | rate-limited | 2026-12-26 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-21, 5 days ago | ok 2, rate-limited 12 |
| ret-tistaminis | rate-limited | 2026-12-26 | HTTP 429: failed to fetch /products.json (status=429); last read 2026-12-21, 5 days ago | ok 1, rate-limited 13 |

| source | run | full sweep | observations | marked missed | recent runs | stats |
|---|---|---|---|---|---|---|
| arc-goblingaming | 2026-12-26 | False | 0 | 0 | ok 3 | cdx_pages_fetched=0, codes_found=0, eans_found=0, extraction_failed=0, fetch_errors=0, moved=0, skipped_unknown_manufacturer=0, snapshots_fetched=0, unread=0, urls_indexed=1435 |
| arc-gw-webstore | 2026-12-26 | False | 0 | 0 | ok 2, error 1 | cdx_pages_fetched=0, codes_found=0, eans_found=0, extraction_failed=0, fetch_errors=3, moved=0, skipped_unknown_manufacturer=0, snapshots_fetched=3, unread=3, urls_indexed=7106 |
| arc-secret-weapon | 2026-12-25 | False | 1203 | 0 | ok 1 | cdx_pages_fetched=9, codes_found=1051, eans_found=0, excluded_keys=1, excluded_retracted=0, extraction_failed=0, fetch_errors=0, moved=1, skipped_unknown_manufacturer=0, snapshots_fetched=1205, unread=1205, urls_indexed=1205 |
| arc-tistaminis | 2026-07-13 |  | 499 |  | ok 1 |  |
| arc-wargameportal | 2026-07-13 |  | 320 |  | ok 1 |  |
| bdb-goupc | 2026-12-26 | False | 21 | 0 | ok 3 | corroborated=21, fetch_errors=20, mismatched_title=9, misses=0, queried=50, robots_crawl_delay_applied=10.0 |
| bdb-upcitemdb | 2026-12-26 | False | 41 | 0 | ok 3 | corroborated=41, fetch_errors=0, mismatched_title=10, misses=29, queried=80 |
| mfr-ak-interactive | 2026-08-09 |  | 1253 |  | ok 1 |  |
| mfr-andrea | 2026-12-24 | True | 106 | 0 | ok 1 | detail_fetch_errors=0, detail_not_found=0, detail_parse_misses=0, details_fetched=1, eans_found=0, fetched_listings=8, fetched_sitemaps=0, ml_parsed=61, prices_found=106, products_enumerated=106, sitemap_urls_filtered=330, sitemap_urls_total=330, skipped_non_product=224, skipped_unknown_vendor=0 |
| mfr-armypainter | 2026-07-23 |  | 794 |  | ok 1 |  |
| mfr-artizan | 2026-12-26 | True | 802 | 0 | ok 2 | fetched_pages=74, products_seen=802, skipped_shelves=0, skipped_unknown_vendor=0 |
| mfr-atomicmass | 2026-12-26 | True | 307 | 0 | ok 2 | fetched_pages=7, products_seen=307, skipped_no_code=0, skipped_unknown_vendor=0 |
| mfr-cmon | 2026-07-13 |  | 320 |  | ok 1 |  |
| mfr-colour-forge | 2026-12-26 | True | 203 | 0 | ok 4 | detail_fetch_errors=0, details_fetched=0, details_throttled=0, excluded_keys=14, excluded_retracted=0, fetched_pages=4, gtins_found=0, pages_gone=0, products_seen=217, reported_total=217, skipped_unknown_vendor=0, unmapped_hints=416 |
| mfr-copplestone | 2026-12-26 | True | 356 | 0 | ok 2 | fetched_pages=31, products_seen=356, skipped_shelves=0, skipped_unknown_vendor=0 |
| mfr-corvus-belli | 2026-12-26 | True | 546 | 50 | ok 14 | fetched_pages=54, products_seen=536, skipped_missing_name=0, skipped_not_ours=17, skipped_unknown_vendor=0 |
| mfr-crusader | 2026-12-26 | True | 721 | 0 | ok 2 | excluded_keys=1, excluded_retracted=0, fetched_pages=139, products_seen=722, skipped_shelves=0, skipped_unknown_vendor=0 |
| mfr-gamersgrass | 2026-12-26 | True | 277 | 0 | ok 2 | detail_fetch_errors=0, details_fetched=0, details_throttled=0, excluded_keys=2, excluded_retracted=0, fetched_pages=4, gtins_found=0, pages_gone=0, products_seen=279, reported_total=279, skipped_unknown_vendor=0, unmapped_hints=558 |
| mfr-greenstuffworld | 2026-12-23 | True | 759 | 4 | ok 1 | detail_fetch_errors=0, detail_not_found=0, detail_parse_misses=0, details_fetched=92, eans_found=759, fetched_sitemaps=1, ml_parsed=518, prices_found=759, products_enumerated=759, sitemap_urls_filtered=759, sitemap_urls_total=3551, skipped_non_product=0, skipped_unknown_vendor=0 |
| mfr-gw-algolia | 2026-12-26 | True | 2908 | 297 | ok 14 | cross_slice_duplicates=198, fetched_pages=34, malformed_object_id=0, missing_game_system_facets=0, products_seen=2908, reported_nbhits=2909, skipped_missing_name=0, skipped_unknown_vendor=0, slices_over_pagination_cap=0, unmapped_hints=0 |
| mfr-gw-trade | 2026-12-26 | False | 7557 | 0 | ok 3 | discontinued=3393, ean_check_digit_rebuilt=1800, ean_rebuilt_agrees=1795, ean_rebuilt_differs=0, emitted=131946, lineage_links=1174, lineage_placeholder_barcodes=0, lineage_records=92, lineage_records_ambiguous=5, lineage_records_malformed=1, lineage_records_with_barcode=92, lineage_unmatched=0, lineage_with_barcode=569, pack_rows=10270, pack_rows_other_suffix=10, pack_rows_without_unit=0, parse_errors=0, price_unit_rows=3380, register_bad_code=0, register_barcode_rejected=1377, register_case_gtin_rejected=12, register_events=10000, register_events_delete=3963, register_events_insert=4958, register_events_recode=996, register_events_recode_from=29, register_events_recode_to=54, register_future_dropped=0, register_half_rows_paired=4, register_half_rows_unpaired=83, register_identity_dropped=73803, register_no_code=0, register_rows=110645, register_undated=0, rows=160288, sheets_unrecognised=7, sidecar_inventory_rows=41, sidecar_register_added=0, sidecar_register_total=10000, skipped_bad_prefix=18024, skipped_dated_after_run=0, skipped_no_ean=4, skipped_no_kind=0, skipped_unreleased=3, snapshot_rows=160285, spreadsheets_deferred=0, spreadsheets_duplicate=1, spreadsheets_error=0, spreadsheets_seen=41, spreadsheets_unrecognised=4, withdrawn_relisted=121, workbooks=40 |
| mfr-gw-webstore-paints | 2026-12-26 | True | 479 | 2 | ok 2 | absent_details_kept=0, build_id_changed=0, build_id_discovery_failed=0, build_id_reprobes=0, colour_family_missing=7, detail_fetch_errors=0, detail_not_found=0, detail_parse_misses=0, details_fetched=120, duplicate_listings=0, enumeration_capped=0, facet_mismatches=0, fetched_pages=1, image_code_pairs=291, image_codes_differ_from_sku=53, image_missing=0, last_chance_to_buy=0, lines_missing=0, pim_key_disagreements=0, products_seen=479, refresh_given_up=0, refresh_misses=0, reported_nbhits=479, roster_malformed=0, skipped_no_product_code=0, skipped_unknown_vendor=0, stale_details=0, stale_details_withheld=0, tone_pro_names=150, volume_from_description=256, volume_from_features=119, volume_from_image=71, volume_missing=33, volume_sources_disagree=0 |
| mfr-humbrol | 2026-12-23 | True | 515 | 0 | ok 1 | detail_fetch_errors=0, detail_not_found=0, detail_parse_misses=0, details_fetched=515, eans_found=0, fetched_sitemaps=1, ml_parsed=377, prices_found=515, products_enumerated=515, sitemap_urls_filtered=516, sitemap_urls_total=516, skipped_non_product=0, skipped_unknown_vendor=0 |
| mfr-italeri | 2026-12-26 | True | 293 | 0 | ok 3 | excluded_keys=1, excluded_retracted=0, fetched_pages=22, products_seen=294, skipped_unknown_vendor=0 |
| mfr-italeri-paints | 2026-12-24 | True | 101 | 0 | ok 1 | fetched_pages=1, products_seen=101, skipped_unknown_vendor=0 |
| mfr-manticgames | 2026-12-26 | True | 2914 | 4 | ok 14 | detail_fetch_errors=2, details_fetched=33, details_throttled=0, excluded_keys=1, excluded_retracted=0, fetched_pages=31, gtins_found=3, pages_gone=3, products_seen=2915, reported_total=2915, skipped_unknown_vendor=0, unmapped_hints=4452 |
| mfr-microart | 2026-12-26 | True | 1571 | 0 | ok 2 | excluded_keys=9, excluded_retracted=0, fetched_pages=38, products_seen=1580, skipped_unknown_vendor=0 |
| mfr-mission-models | 2026-12-24 | True | 280 | 0 | ok 1 | barcodes_found=0, detail_fetch_errors=0, details_fetched=0, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=3, kept_paint_products=280, out_of_scope_vendor=48, products_seen=329, skipped_type=1, skipped_unknown_vendor=0 |
| mfr-monument | 2026-12-23 |  | 255 |  | ok 1 |  |
| mfr-mr-hobby | 2026-12-23 |  | 134 |  | ok 1 |  |
| mfr-mr-paint | 2026-12-24 | True | 624 | 0 | ok 1 | fetched_pages=11, products_seen=624, skipped_unknown_vendor=0 |
| mfr-northstar | 2026-12-26 | True | 4110 | 0 | ok 2 | excluded_keys=2, excluded_retracted=0, fetched_pages=427, products_seen=4112, skipped_shelves=2, skipped_unknown_vendor=0 |
| mfr-osprey | 2026-12-25 | True | 202 | 0 | ok 1 | electronic_only=25, fetched_pages=472, gone=1, other_imprints=232, products_seen=202 |
| mfr-para-bellum | 2026-12-26 | True | 434 | 15 | ok 14 | detail_fetch_errors=0, details_fetched=0, details_throttled=0, fetched_pages=6, gtins_found=0, pages_gone=0, products_seen=434, reported_total=434, skipped_unknown_vendor=0, unmapped_hints=85 |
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
| ret-gamenerdz | 2026-12-26 | False | 933 | 0 | ok 14 | breadcrumbs_found=933, ean_source_bcdata=923, ean_source_jsonld=0, ean_source_microdata=0, eans_found=923, extraction_failed=15, fetch_errors=1052, fetched_sitemaps=34, pages_fetched=2500, requests_out_of_time=1042, sitemap_urls_filtered=6407, sitemap_urls_total=271446, skipped_unknown_manufacturer=500 |
| ret-sceneryworkshop | 2026-12-26 | True | 3031 | 1 | ok 4 | excluded_keys=1, excluded_retracted=0, fetched_pages=38, products_seen=3718, skipped_unknown_vendor=686 |
