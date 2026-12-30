## Acquisition health

5 of 63 sources were not read by their latest run:

| source | status | run | why | recent runs |
|---|---|---|---|---|
| mfr-elriks | rate-limited | 2026-12-29 | failed to fetch /products.json?limit=250&page=6 (status=429); last read 2026-12-29, 0 days ago | ok 2, rate-limited 3 |
| mfr-gamersgrass | rate-limited | 2026-12-29 | failed to fetch https://gamersgrass.com/robots.txt (status=403); last read 2026-12-29, 0 days ago | ok 4, rate-limited 1 |
| mfr-ttcombat | rate-limited | 2026-12-29 | failed to fetch /products.json?limit=250&page=6 (status=429); last read 2026-12-29, 0 days ago | ok 3, rate-limited 3 |
| ret-goblingaming | blocked | 2026-12-29 | failed to fetch /products.json?limit=250&page=1 (status=403); last read 2026-08-25, 126 days ago | blocked 7, rate-limited 7 |
| ret-radaddel | rate-limited | 2026-12-29 | failed to fetch /products.json?limit=250&page=6 (status=429); last read 2026-12-29, 0 days ago | ok 4, rate-limited 10 |

| source | run | full sweep | observations | marked missed | recent runs | stats |
|---|---|---|---|---|---|---|
| arc-goblingaming | 2026-12-26 | False | 0 | 0 | ok 3 | cdx_pages_fetched=0, codes_found=0, eans_found=0, extraction_failed=0, fetch_errors=0, moved=0, skipped_unknown_manufacturer=0, snapshots_fetched=0, unread=0, urls_indexed=1435 |
| arc-gw-webstore | 2026-12-26 | False | 0 | 0 | ok 2, error 1 | cdx_pages_fetched=0, codes_found=0, eans_found=0, extraction_failed=0, fetch_errors=3, moved=0, skipped_unknown_manufacturer=0, snapshots_fetched=3, unread=3, urls_indexed=7106 |
| arc-secret-weapon | 2026-12-25 | False | 1203 | 0 | ok 1 | cdx_pages_fetched=9, codes_found=1051, eans_found=0, excluded_keys=1, excluded_retracted=0, extraction_failed=0, fetch_errors=0, moved=1, skipped_unknown_manufacturer=0, snapshots_fetched=1205, unread=1205, urls_indexed=1205 |
| arc-tistaminis | 2026-07-13 |  | 499 |  | ok 1 |  |
| arc-wargameportal | 2026-07-13 |  | 320 |  | ok 1 |  |
| bdb-1001hobbies | 2026-12-29 | True | 1103 | 0 | ok 1 | skipped_unknown_code=3315 |
| bdb-goupc | 2026-12-26 | False | 21 | 0 | ok 3 | corroborated=21, fetch_errors=20, mismatched_title=9, misses=0, queried=50, robots_crawl_delay_applied=10 |
| bdb-super-hobby | 2026-12-29 | False | 471 | 0 | ok 1 | details_fetched=538, skipped_other_maker=1, skipped_unknown_code=4684, without_barcode=66 |
| bdb-upcitemdb | 2026-12-26 | False | 41 | 0 | ok 3 | corroborated=41, fetch_errors=0, mismatched_title=10, misses=29, queried=80 |
| mfr-ak-interactive | 2026-08-09 |  | 1253 |  | ok 1 |  |
| mfr-ammo | 2026-12-29 | True | 2264 | 0 | ok 1 |  |
| mfr-andrea | 2026-12-24 | True | 106 | 0 | ok 1 | detail_fetch_errors=0, detail_not_found=0, detail_parse_misses=0, details_fetched=1, eans_found=0, fetched_listings=8, fetched_sitemaps=0, ml_parsed=61, prices_found=106, products_enumerated=106, sitemap_urls_filtered=330, sitemap_urls_total=330, skipped_non_product=224, skipped_unknown_vendor=0 |
| mfr-armypainter | 2026-07-23 |  | 794 |  | ok 1 |  |
| mfr-artizan | 2026-12-26 | True | 802 | 0 | ok 2 | fetched_pages=74, products_seen=802, skipped_shelves=0, skipped_unknown_vendor=0 |
| mfr-atomicmass | 2026-12-29 | True | 307 | 0 | ok 5 |  |
| mfr-cmon | 2026-07-13 |  | 320 |  | ok 1 |  |
| mfr-cmon-play | 2026-12-29 | True | 157 | 0 | ok 2 | barcodes_found=157, details_fetched=157, products_seen=157 |
| mfr-colour-forge | 2026-12-29 | True | 203 | 0 | ok 7 | excluded_keys=14, products_seen=217 |
| mfr-copplestone | 2026-12-26 | True | 356 | 0 | ok 2 | fetched_pages=31, products_seen=356, skipped_shelves=0, skipped_unknown_vendor=0 |
| mfr-corvus-belli | 2026-12-29 | True | 546 | 50 | ok 14 | products_seen=536, skipped_not_ours=17 |
| mfr-crusader | 2026-12-26 | True | 721 | 0 | ok 2 | excluded_keys=1, excluded_retracted=0, fetched_pages=139, products_seen=722, skipped_shelves=0, skipped_unknown_vendor=0 |
| mfr-dirty-down | 2026-12-27 | True | 23 | 0 | ok 1 | details_fetched=23, products_seen=23 |
| mfr-greenstuffworld | 2026-12-27 | True | 830 | 4 | ok 2 | details_fetched=14, products_seen=830 |
| mfr-gw-algolia | 2026-12-29 | True | 2910 | 297 | ok 14 | products_seen=2910, reported_nbhits=2911 |
| mfr-gw-trade | 2026-12-26 | False | 7557 | 0 | ok 3 | discontinued=3393, ean_check_digit_rebuilt=1800, ean_rebuilt_agrees=1795, ean_rebuilt_differs=0, emitted=131946, lineage_links=1174, lineage_placeholder_barcodes=0, lineage_records=92, lineage_records_ambiguous=5, lineage_records_malformed=1, lineage_records_with_barcode=92, lineage_unmatched=0, lineage_with_barcode=569, pack_rows=10270, pack_rows_other_suffix=10, pack_rows_without_unit=0, parse_errors=0, price_unit_rows=3380, register_bad_code=0, register_barcode_rejected=1377, register_case_gtin_rejected=12, register_events=10000, register_events_delete=3963, register_events_insert=4958, register_events_recode=996, register_events_recode_from=29, register_events_recode_to=54, register_future_dropped=0, register_half_rows_paired=4, register_half_rows_unpaired=83, register_identity_dropped=73803, register_no_code=0, register_rows=110645, register_undated=0, rows=160288, sheets_unrecognised=7, sidecar_inventory_rows=41, sidecar_register_added=0, sidecar_register_total=10000, skipped_bad_prefix=18024, skipped_dated_after_run=0, skipped_no_ean=4, skipped_no_kind=0, skipped_unreleased=3, snapshot_rows=160285, spreadsheets_deferred=0, spreadsheets_duplicate=1, spreadsheets_error=0, spreadsheets_seen=41, spreadsheets_unrecognised=4, withdrawn_relisted=121, workbooks=40 |
| mfr-gw-webstore-paints | 2026-12-26 | True | 479 | 2 | ok 2 | absent_details_kept=0, build_id_changed=0, build_id_discovery_failed=0, build_id_reprobes=0, colour_family_missing=7, detail_fetch_errors=0, detail_not_found=0, detail_parse_misses=0, details_fetched=120, duplicate_listings=0, enumeration_capped=0, facet_mismatches=0, fetched_pages=1, image_code_pairs=291, image_codes_differ_from_sku=53, image_missing=0, last_chance_to_buy=0, lines_missing=0, pim_key_disagreements=0, products_seen=479, refresh_given_up=0, refresh_misses=0, reported_nbhits=479, roster_malformed=0, skipped_no_product_code=0, skipped_unknown_vendor=0, stale_details=0, stale_details_withheld=0, tone_pro_names=150, volume_from_description=256, volume_from_features=119, volume_from_image=71, volume_missing=33, volume_sources_disagree=0 |
| mfr-humbrol | 2026-12-23 | True | 515 | 0 | ok 1 | detail_fetch_errors=0, detail_not_found=0, detail_parse_misses=0, details_fetched=515, eans_found=0, fetched_sitemaps=1, ml_parsed=377, prices_found=515, products_enumerated=515, sitemap_urls_filtered=516, sitemap_urls_total=516, skipped_non_product=0, skipped_unknown_vendor=0 |
| mfr-icm | 2026-12-29 | True | 191 | 0 | ok 1 | details_fetched=191 |
| mfr-italeri | 2026-12-29 | True | 293 | 0 | ok 6 | excluded_keys=1 |
| mfr-italeri-paints | 2026-12-24 | True | 101 | 0 | ok 1 | fetched_pages=1, products_seen=101, skipped_unknown_vendor=0 |
| mfr-manticgames | 2026-12-29 | True | 2914 | 4 | ok 14 | details_fetched=36, excluded_keys=1, gtins_found=3, pages_gone=4, products_seen=2915 |
| mfr-microart | 2026-12-29 | True | 1571 | 0 | ok 5 | excluded_keys=9 |
| mfr-mission-models | 2026-12-24 | True | 280 | 0 | ok 1 | barcodes_found=0, detail_fetch_errors=0, details_fetched=0, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=3, kept_paint_products=280, out_of_scope_vendor=48, products_seen=329, skipped_type=1, skipped_unknown_vendor=0 |
| mfr-monument | 2026-12-23 |  | 255 |  | ok 1 |  |
| mfr-mr-hobby | 2026-12-30 | True | 183 | 0 | ok 3 | details_fetched=21 |
| mfr-mr-hobby-europe | 2026-12-30 | True | 1090 | 0 | ok 1 | details_fetched=1090, products_seen=1090 |
| mfr-mr-paint | 2026-12-24 | True | 624 | 0 | ok 1 | fetched_pages=11, products_seen=624, skipped_unknown_vendor=0 |
| mfr-northstar | 2026-12-26 | True | 4110 | 0 | ok 2 | excluded_keys=2, excluded_retracted=0, fetched_pages=427, products_seen=4112, skipped_shelves=2, skipped_unknown_vendor=0 |
| mfr-osprey | 2026-12-25 | True | 202 | 0 | ok 1 | electronic_only=25, fetched_pages=472, gone=1, other_imprints=232, products_seen=202 |
| mfr-para-bellum | 2026-12-29 | True | 434 | 15 | ok 14 | products_seen=434 |
| mfr-pegaso | 2026-12-24 | True | 133 | 0 | ok 1 | categories_swept=2, fetched_pages=6, products_seen=133, skipped_unknown_vendor=0 |
| mfr-perry | 2026-12-25 | True | 3114 | 0 | ok 1 | detail_fetch_errors=0, details_fetched=0, details_throttled=0, excluded_keys=6, excluded_retracted=0, fetched_pages=33, gtins_found=0, pages_gone=0, products_seen=3120, reported_total=3120, skipped_unknown_vendor=0, unmapped_hints=6238 |
| mfr-reaper | 2026-12-23 |  | 571 |  | ok 1 |  |
| mfr-revell | 2026-12-24 | True | 306 | 0 | ok 1 | barcodes_found=0, detail_fetch_errors=0, details_fetched=0, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=7, kept_paint_products=306, out_of_scope_vendor=0, products_seen=1313, skipped_code=1007, skipped_type=0, skipped_unknown_vendor=0 |
| mfr-scale75 | 2026-12-23 |  | 556 |  | ok 1 |  |
| mfr-steamforged | 2026-12-29 | True | 245 | 353 | ok 10, rate-limited 4 | barcodes_found=127, detail_fetch_errors=1, details_fetched=247, excluded_keys=2, products_seen=586, skipped_unknown_vendor=339 |
| mfr-tamiya | 2026-12-23 |  | 663 |  | ok 1 |  |
| mfr-trans-atlantis | 2026-12-23 |  | 180 |  | ok 1 |  |
| mfr-turbodork | 2026-12-23 | True | 421 | 0 | ok 1 | barcodes_found=39, detail_fetch_errors=0, details_fetched=40, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=3, kept_paint_products=421, out_of_scope_vendor=8, products_seen=442, skipped_type=13, skipped_unknown_vendor=0 |
| mfr-vallejo | 2026-07-23 |  | 1194 |  | ok 1 |  |
| mfr-vallejo-shop | 2026-12-23 | True | 2317 | 0 | ok 1 | barcodes_found=0, collections_enumerated=31, detail_fetch_errors=0, details_fetched=0, enumeration_capped=0, enumeration_capped_by_400=0, fetched_pages=73, kept_paint_products=2317, out_of_scope_vendor=0, products_seen=2317, skipped_type=0, skipped_unknown_vendor=0 |
| mfr-warlord-store | 2026-12-29 | True | 5951 | 111 | ok 6, rate-limited 8 | barcodes_found=576, details_fetched=2000, products_seen=5966, skipped_unknown_vendor=15 |
| mfr-warmachine | 2026-12-29 | True | 665 | 43 | ok 10, rate-limited 4 | barcodes_found=502, detail_fetch_errors=110, details_fetched=665, products_seen=817, skipped_unknown_vendor=152 |
| mfr-wyrd-store | 2026-12-29 | True | 617 | 248 | ok 10, rate-limited 4 | barcodes_found=545, details_fetched=617, products_seen=617 |
| ret-asmodee | 2026-12-29 | True | 65 | 0 | ok 2 | barcodes_found=64, details_fetched=65, out_of_scope=2712, products_seen=2777 |
| ret-gamenerdz | 2026-12-29 | False | 878 | 0 | ok 14 | detail_fetch_errors=10, details_fetched=1000, extraction_failed=7, sitemap_urls_filtered=6407, skipped_unknown_manufacturer=105 |
| ret-sceneryworkshop | 2026-12-29 | True | 3209 | 4 | ok 7 | excluded_keys=1, products_seen=3715, skipped_unknown_vendor=505 |
| ret-tistaminis | 2026-12-29 | False | 5067 | 0 | ok 4, rate-limited 10 | barcodes_found=1389, details_fetched=1500, enumeration_capped=1, products_seen=25000, skipped_unknown_vendor=19933 |
