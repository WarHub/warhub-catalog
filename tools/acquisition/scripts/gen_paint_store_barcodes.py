"""Generate data/paints/stores/<brand>.yaml — retailer barcode snapshots for a paint brand.

WHY a separate script. `gen_paint_harvest.py` is deterministic and reads only committed files;
it must stay that way. This is the on-demand NETWORK half, like `gen_paint_swatches.py` for a
chart source: run it by hand when a brand needs a barcode snapshot, review the diff, commit the
result. The harvest bridge then consumes the committed file offline.

WHY retailers at all. Some makers print a barcode on every bottle and publish none (Mr Hobby, Tamiya,
Scale75, Reaper), and some publish them on a shop that refuses this bot (AMMO, AK). The shops that
stock their paints state the barcode beside an article number that holds the maker's own code: an
exact join, no fuzzy matching.

ROLE. A retailer states barcodes and nothing else, the same rule the harvest bridges follow: a
snapshot may give a paint the catalog already has its barcode, or a second one, and it may propose
candidates for review. It never adds a paint. Codes are taken verbatim from the store; how a store's
article holds the maker's code is the harvest's business (`BARCODE_RULES`), not this script's, so
re-tuning the join never needs a re-fetch.

HOW a store is read depends on its `platform`: `shopify` is the store's own products.json, `pages` is
the shelves of any other shop and the product data (JSON-LD or microdata) of each page they link to.

WHY NOT an acquire source. These stores stock thousands of non-paint products (aztoyhobby.com:
8,913 products, 712 of them Mr Hobby). A `data/catalog/sources/ret-*.yaml` descriptor would
route every one of those observations into the PRODUCT resolver, which this paint-catalog work
neither owns nor can verify. The snapshot stays inside data/paints/, where the paint catalog
owns it end to end.

Config: data/paints/store-sources.yaml (per brand, ordered list of stores).
Output: data/paints/stores/<brand>.yaml -- {sku, ean, name, url, store} rows, sku-sorted, plus
the per-store provenance block (snapshot date, base url, scanned/matched counts).

    uv run --with pyyaml python tools/acquisition/scripts/gen_paint_store_barcodes.py [brand[/store]...]

`brand/store` reads that store alone and keeps what the committed file has from the brand's others.
"""
from __future__ import annotations

import datetime as dt
import html
import itertools
import json
import re
import sys
from pathlib import Path

import yaml

REPO = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(REPO / "tools/acquisition/src"))

from warhub_acquisition.acquire.client import FetchError, PoliteClient  # noqa: E402
from warhub_acquisition.acquire.robots import fetch_policy  # noqa: E402
from warhub_acquisition.yamlio import dump_yaml  # noqa: E402

CONFIG = REPO / "data/paints/store-sources.yaml"
OUT_DIR = REPO / "data/paints/stores"
BOT_UA = "warhub-catalog-bot/1.0 (+https://github.com/WarHub/warhub-catalog)"

# Shopify's /products.json caps at 250 per page and stops paginating past this; both limits are
# the platform's, not ours (see acquire/strategies/shopify.py, same constants).
PAGE_LIMIT = 250
MAX_PAGES = 40


def scan_shopify(client: PoliteClient, store: dict) -> tuple[list[dict], int]:
    """Bulk /products.json enumeration + per-handle /products/{handle}.js barcode fetch.

    Two passes because Shopify only exposes `barcode` on the .js detail: the listing pass is
    cheap and decides which handles are worth a detail request (vendor + product_type filters),
    so the expensive pass runs over paints only. A store whose paints sit in collections of their own
    names them (`collections`), and only those are listed. Where neither a type nor a collection tells
    the paints from the rest of a maker's goods, their titles do (`titleMatches`).
    """
    base = store["baseUrl"].rstrip("/")
    vendors = {v.casefold() for v in (store.get("vendors") or [])}
    types = store.get("includeTypes")
    title = re.compile(store.get("titleMatches") or "")
    paths = [f"/collections/{c}/products.json" for c in store.get("collections") or []] or ["/products.json"]
    listed: dict[str, dict] = {}
    scanned = 0
    for path in paths:
        for page in range(1, MAX_PAGES + 1):
            payload = client.get_json(path, params={"limit": PAGE_LIMIT, "page": page})
            products = (payload or {}).get("products") or []
            if not products:
                break
            scanned += len(products)
            for product in products:
                if vendors and (product.get("vendor") or "").casefold() not in vendors:
                    continue
                if types is not None and product.get("product_type") not in types:
                    continue
                if not title.search(product.get("title") or ""):
                    continue
                listed.setdefault(product.get("handle"), product)

    rows: list[dict] = []
    for handle, product in listed.items():
        detail = client.get_json(f"/products/{handle}.js") or {}
        for variant in detail.get("variants") or []:
            sku = str(variant.get("sku") or "").strip()
            ean = str(variant.get("barcode") or "").strip()
            if not sku or not ean:
                continue
            rows.append(
                {
                    "sku": sku,
                    "ean": ean,
                    "name": detail.get("title") or product.get("title"),
                    "url": f"{base}/products/{handle}",
                    "store": store["id"],
                }
            )
    return rows, scanned


_GONE = {301, 302, 303, 307, 308, 404, 410}


def _stated_product(page: str) -> dict:
    """`{sku, ean, name}` as a product's page states them for search engines: a schema.org Product in
    JSON-LD, or the same facts as microdata."""
    for block in re.findall(r'<script[^>]*application/ld\+json[^>]*>(.*?)</script>', page, re.S):
        try:
            data = json.loads(block, strict=False)
        except ValueError:
            continue
        for node in data if isinstance(data, list) else data.get("@graph") or [data]:
            if isinstance(node, dict) and node.get("@type") == "Product":
                ean = next((node[k] for k in ("gtin13", "gtin", "gtin12", "gtin8") if node.get(k)), None)
                if ean:
                    return {"sku": str(node.get("mpn") or node.get("sku") or ""), "ean": str(ean), "name": node.get("name")}
    facts = dict(re.findall(r'itemprop="(sku|gtin13)" content="([^"]*)"', page))
    heading = re.search(r"<h1[^>]*>(.*?)</h1>", page, re.S)
    name = " ".join(re.sub(r"<[^>]+>", " ", heading[1]).split()) if heading else None
    return {"sku": facts.get("sku", ""), "ean": facts.get("gtin13", ""), "name": name}


def scan_pages(client: PoliteClient, store: dict) -> tuple[list[dict], int]:
    """A shop without an API: its `listings` (a shelf, a maker's page, or a sitemap) link to its products,
    and each product's own page states the shop's article and the barcode.

    `productLink` finds a product's address in a listing, where a plain link is not enough to go by, and
    `urlMatches` tells the wanted products from the others; where only their titles do (a maker's page
    with its kits on it), `titleMatches` drops the rest once read. `nextPage` is how the shop spells the
    further pages of one, `{n}` being the number; a listing ends at a page that links to nothing new, that
    is not there, or that sends the reader elsewhere.
    """
    base = store["baseUrl"].rstrip("/")
    link = re.compile(store.get("productLink") or r'(?:href="|<loc>)([^"<]+)')
    wanted, title = re.compile(store.get("urlMatches") or ""), re.compile(store.get("titleMatches") or "")
    listed: dict[str, None] = {}
    seen: set[str] = set()
    for listing in store["listings"]:
        for page in itertools.count(1):
            if page > 1 and not store.get("nextPage"):
                break
            try:
                text = client.get_text(listing + (store["nextPage"].format(n=page) if page > 1 else ""))
            except FetchError as error:
                if page > 1 and error.status in _GONE:
                    break
                raise
            links = [html.unescape(path).removeprefix(base) for path in link.findall(text)]
            if seen.issuperset(links):
                break
            seen.update(links)
            listed.update(dict.fromkeys(x for x in links if wanted.search(x)))

    rows: list[dict] = []
    for path in listed:
        try:
            stated = _stated_product(client.get_text(path))
        except FetchError as error:
            if error.status in _GONE:  # a listing still links to a product the shop has dropped
                continue
            raise
        name = html.unescape(stated["name"] or "")
        if stated["sku"] and stated["ean"] and title.search(name):
            rows.append({**stated, "name": name, "url": f"{base}{path}", "store": store["id"]})
    return rows, len(listed)


SCANNERS = {"shopify": scan_shopify, "pages": scan_pages}


def committed(slug: str) -> tuple[dict[str, dict], list[dict]]:
    """What the brand's file holds: each store's block and the rows of all."""
    path = OUT_DIR / f"{slug}.yaml"
    data = (yaml.safe_load(path.read_text(encoding="utf-8")) or {}).get(slug, {}) if path.exists() else {}
    return data.get("stores") or {}, data.get("items") or []


def main() -> None:
    asked = [tuple(arg.partition("/")[::2]) for arg in sys.argv[1:]]
    config = yaml.safe_load(CONFIG.read_text(encoding="utf-8")) or {}
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    today = dt.date.today().isoformat()

    for slug, brand_cfg in config.items():
        only = {store for brand, store in asked if brand == slug}
        if asked and not only:
            continue
        held_meta, held_rows = committed(slug) if "" not in only else ({}, [])
        stores_meta: dict[str, dict] = {}
        # The first store to state a barcode for an article is its source. A second store may state
        # another one: the maker gives an article a new barcode now and then, and both stay on sale.
        seen: dict[tuple[str, str], dict] = {}
        for store in brand_cfg.get("stores") or []:
            if only and "" not in only and store["id"] not in only:
                if store["id"] in held_meta:
                    stores_meta[store["id"]] = held_meta[store["id"]]
                    seen.update(((r["sku"], r["ean"]), r) for r in held_rows if r["store"] == store["id"])
                continue
            # Two clients on purpose, same as acquire.runner: the first is a bare probe used
            # ONLY to fetch robots.txt (checking robots against the robots.txt fetch would be
            # nonsensical); every real request goes through the second, which enforces the
            # policy per-request. A host we cannot read robots for raises -- never assume.
            probe = PoliteClient(
                store["baseUrl"], rps=float(store.get("rps", 0.5)), user_agent=BOT_UA, timeout=60.0
            )
            policy = fetch_policy(probe, store["baseUrl"])
            rps = float(store.get("rps", 0.5))
            delay = policy.crawl_delay(BOT_UA)
            if delay:  # a declared Crawl-delay always wins over the configured rate
                rps = min(rps, 1.0 / delay)
            client = PoliteClient(
                store["baseUrl"], rps=rps, user_agent=BOT_UA, timeout=60.0, robots=policy
            )
            rows, scanned = SCANNERS[store.get("platform", "shopify")](client, store)
            added = 0
            for row in rows:
                if (row["sku"], row["ean"]) not in seen:
                    seen[row["sku"], row["ean"]] = row
                    added += 1
            stores_meta[store["id"]] = {
                "baseUrl": store["baseUrl"],
                "snapshot": today,
                "scanned": scanned,
                "withBarcode": len(rows),
                "contributed": added,
            }
            print(f"{slug}/{store['id']}: scanned={scanned} withBarcode={len(rows)} new={added}")

        if not seen:
            print(f"{slug}: no rows, nothing to emit")
            continue
        data = {
            slug: {
                "stores": stores_meta,
                "items": [seen[key] for key in sorted(seen)],
            }
        }
        content = (
            "# GENERATED by tools/acquisition/scripts/gen_paint_store_barcodes.py -- do not hand-edit.\n"
            "# Retailer barcode snapshot: manufacturer item code (store sku) -> JAN/EAN, for a brand\n"
            "# whose own site publishes none. METADATA-ONLY: fills blank eans, never mints a paint.\n"
            "# Consumed offline by gen_paint_harvest.py; re-run this script to refresh.\n"
            # dump_yaml (not yaml.safe_dump) because `sku` and `ean` are what gen_paint_harvest.py
            # joins on, and safe_dump protects them only by accident: it quotes a JAN like
            # '4973028111545' because YAML 1.1 reads it as an int, but a store sku that is
            # number-shaped with a leading zero goes out BARE unless it happens to be valid octal,
            # and a YAML 1.2 reader then strips the pad. `snapshot` is the other one -- an ISO date
            # is a YAML 1.1 timestamp, so safe_dump does quote it today, but that is the resolver
            # agreeing by luck rather than the writer meaning it. dump_yaml force-quotes anything
            # number-shaped by rule.
            #
            # sort_keys was already False here and dump_yaml is too, so ordering is untouched: the
            # committed file changes only where _Dumper indents `items:` sequence entries under
            # their key. Measured 2026-08-11: 3,155 lines re-indented, 0 values requoted,
            # parse-equal under yaml.safe_load.
            + dump_yaml(data)
        )
        (OUT_DIR / f"{slug}.yaml").write_bytes(content.encode("utf-8"))
        print(f"{slug}: {len(seen)} coded barcodes -> data/paints/stores/{slug}.yaml")


if __name__ == "__main__":
    main()
