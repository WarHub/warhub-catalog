# tools/acquisition/tests/test_listings.py
"""What describes the listing and not the product comes off first (resolve/listings.py)."""
from warhub_acquisition.models.observation import Observation
from warhub_acquisition.resolve.attributes import resolve_attributes
from warhub_acquisition.resolve.corroborate import EanResolution
from warhub_acquisition.resolve.listings import as_products


def row(key: str, **kw: object) -> Observation:
    return Observation(
        **{"key": key, "name": "Miss Tique", "manufacturer": "wyrd-games", "firstSeen": "2026-11-25",
           "lastSeen": "2026-12-14", "extractor": "test@1", **kw}
    )


def read(*rows: Observation, kind: str = "manufacturer") -> dict[str, Observation]:
    return {o.key: o for o in as_products({r.key: r for r in rows}, kind)}


COPY = "mfr-wyrd:miss-tique-sca_clone_freegift"


def test_a_gift_copy_says_what_its_original_says_now() -> None:
    # The copy kept the number the original had on the day it was made.
    out = read(
        row("mfr-wyrd:miss-tique", sku="WYR21530", ean="812152034051", priceUsd=25.0, url="https://w/miss-tique"),
        row(COPY, name="» Miss Tique (100% off)", sku="WYR21529", ean="813856019818", priceUsd=0.0,
            availability="in_stock", url="https://w/copy", imageUrl="https://w/banner.png"),
    )
    copy = out[COPY]
    assert (copy.name, copy.sku, copy.ean) == ("Miss Tique", "WYR21530", "812152034051")
    assert (copy.priceUsd, copy.availability, copy.url, copy.imageUrl) == (None, None, None, None)
    assert (copy.firstSeen, copy.lastSeen) == ("2026-11-25", "2026-12-14")
    assert out["mfr-wyrd:miss-tique"].priceUsd == 25.0


def test_a_gift_copy_without_its_original_loses_the_promotion_and_keeps_the_rest() -> None:
    out = read(row(COPY, name="» Mr. Graves (Promotional Gift) (100% off)", sku="WYR21562a", priceUsd=0.0,
                   url="https://w/copy"))
    assert out[COPY].name == "Mr. Graves (Promotional Gift)"  # the maker's own title for it
    assert (out[COPY].sku, out[COPY].priceUsd, out[COPY].url) == ("WYR21562a", None, "https://w/copy")


def test_a_shops_zero_is_a_price_only_on_something_it_has() -> None:
    gone = row("ret-shop:wash", priceEur=0.0, priceGbp=3.0, availability="out_of_stock")
    free = row("ret-shop:sampler", priceGbp=0.0, availability="in_stock")
    out = read(gone, free, kind="retailer")
    assert (out["ret-shop:wash"].priceEur, out["ret-shop:wash"].priceGbp) == (None, 3.0)
    assert out["ret-shop:sampler"].priceGbp == 0.0


def test_a_makers_free_download_stays_free() -> None:
    pdf = row("mfr-maker:rules-pdf", priceGbp=0.0, availability="out_of_stock")
    assert read(pdf)["mfr-maker:rules-pdf"] == pdf


def test_a_shops_note_about_the_language_is_in_the_makers_words() -> None:
    book = row("ret-shop:book", name="White Dwarf 530 (Nov-26) (englisch)")
    assert read(book, kind="retailer")["ret-shop:book"].name == "White Dwarf 530 (Nov-26) (English)"
    assert read(book)["ret-shop:book"].name == book.name


def test_a_product_is_never_named_after_a_gift_copy_while_it_has_a_listing() -> None:
    # The copy's key sorts first, and it was made from a second listing of the same code.
    copy = row("mfr-wyrd:m4e-tique-gift-sca_clone_freegift", name="Miss Tique (Promotional Gift)")
    listing = row("mfr-wyrd:miss-tique", name="Limited Edition - Miss Tique")
    product = resolve_attributes(
        "wyrd-games/WYR21530", [copy, listing], {"mfr-wyrd": "manufacturer"}, EanResolution(None, None, []), "WYR21530"
    )
    assert product.name == "Limited Edition - Miss Tique"
