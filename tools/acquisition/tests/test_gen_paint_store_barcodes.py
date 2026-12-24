"""scripts/gen_paint_store_barcodes.py: which of a shop's products are asked for their barcode."""
import importlib.util
import sys
from pathlib import Path

import pytest

SCRIPT = Path(__file__).resolve().parents[3] / "tools/acquisition/scripts/gen_paint_store_barcodes.py"


def test_only_a_brands_paints_are_asked_for_a_barcode(monkeypatch: pytest.MonkeyPatch) -> None:
    if not SCRIPT.exists():
        pytest.skip("gen_paint_store_barcodes.py not present (package tested outside the monorepo)")
    spec = importlib.util.spec_from_file_location("gen_paint_store_barcodes", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    monkeypatch.setitem(sys.modules, spec.name, module)
    spec.loader.exec_module(module)

    listed = [
        {"handle": "black", "title": "Matt Black Spray - 500ml", "vendor": "Colour Forge"},
        {"handle": "magnets", "title": "Magnets 5x1mm", "vendor": "Colour Forge"},
        {"handle": "other", "title": "Grey Primer 500ml", "vendor": "Somebody Else"},
    ]
    asked = []

    class Shop:
        def get_json(self, path: str, params: dict | None = None) -> dict:
            asked.append(path)
            if path.endswith("/products.json"):
                return {"products": listed if params["page"] == 1 else []}
            return {"title": "Matt Black Spray - 500ml", "variants": [{"sku": "46056", "barcode": "5060843100508"}]}

    rows, scanned = module.scan_shopify(Shop(), {
        "id": "shop", "baseUrl": "https://shop.example", "collections": ["forge"], "vendors": ["Colour Forge"],
        "titleMatches": r"(?i)500\s?ml"})
    assert scanned == 3 and asked == ["/collections/forge/products.json"] * 2 + ["/products/black.js"]
    assert rows == [{"sku": "46056", "ean": "5060843100508", "name": "Matt Black Spray - 500ml",
                     "url": "https://shop.example/products/black", "store": "shop"}]
