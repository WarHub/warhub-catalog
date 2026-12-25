# tools/acquisition/tests/test_listings.py
"""What describes the listing and not the product comes off first (resolve/listings.py)."""
import pytest

from warhub_acquisition.models.observation import Observation
from warhub_acquisition.resolve.attributes import resolve_attributes
from warhub_acquisition.resolve.corroborate import EanResolution
from warhub_acquisition.resolve.listings import as_products, says_discontinued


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


@pytest.mark.parametrize(
    "written, read_as",
    [
        ("Green Stuff World\tBasing Sets - Avatar World", "Green Stuff World Basing Sets - Avatar World"),
        ("Field Grey\xa0 Base 2 (Grey Uniform). ", "Field Grey Base 2 (Grey Uniform)."),
        ("Noble Warriors vs. The\u202fCockatrix", "Noble Warriors vs. The Cockatrix"),
        ("Movement &amp; Range Tools Pack", "Movement & Range Tools Pack"),
        ("Neoprene Mat 48\x94x48\x94", "Neoprene Mat 48”x48”"),
        ("\ufeffThe Early\u200b Libyan cha\xadriot", "The Early Libyan chariot"),
        ("Siege of Coruscant\ufffc", "Siege of Coruscant"),
        ("Plastic Infantry ( box of 36 figures )", "Plastic Infantry (box of 36 figures)"),
        ("Galadriel™ & Celeborn – “Lothlórien”", "Galadriel™ & Celeborn – “Lothlórien”"),
    ],
)
def test_a_name_is_read_without_the_slips_of_its_store(written: str, read_as: str) -> None:
    assert read(row("mfr-maker:thing", name=written))["mfr-maker:thing"].name == read_as


def test_a_damaged_copy_is_the_product_without_its_price() -> None:
    dented = row("ret-shop:n5-ding-dent", name="Infinity: N5 (Hardcover) (DIng & Dent)", priceUsd=30.0,
                 availability="in_stock", sku="CVB287703-DING")
    copy = read(dented, kind="retailer")["ret-shop:n5-ding-dent"]
    assert (copy.name, copy.priceUsd, copy.availability) == ("Infinity: N5 (Hardcover)", None, None)
    assert copy.sku == "CVB287703-DING"  # taxonomy.normalize_code takes the shop's suffix off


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


@pytest.mark.parametrize(("title", "name"), [
    ("Orc Army – DISCONTINUED", "Orc Army"),
    ("Orc Army (Mantic Essentials) DISCONTINUED", "Orc Army (Mantic Essentials)"),
    ("DISCONTINUED Dreadball Card Deck", "Dreadball Card Deck"),
    ("Empire of Dust Army – DISCONTINED", "Empire of Dust Army"),
    ("Matt White Spray 500ml UK ONLY (DISCONTINUED)", "Matt White Spray 500ml"),
    ("Dreadball Accessories *DISCONTINUED*", "Dreadball Accessories"),
])
def test_discontinued_is_kept_beside_the_title(title: str, name: str) -> None:
    out = read(row("mfr-shop:a", name=title, hints={"tags": ["x"]}))["mfr-shop:a"]
    assert (out.name, says_discontinued(out), out.hints["tags"]) == (name, True, ["x"])


@pytest.mark.parametrize(("title", "name"), [
    ("Star Wars: Legion - Barc Speeder (PREORDER)", "Star Wars: Legion - Barc Speeder"),
    ("SERAPHON DICE - PRE-ORDER (WAVE 2)", "SERAPHON DICE"),
    ("SPIKE! ALMANAC 2024 Pre-Order", "SPIKE! ALMANAC 2024"),
    ("Spartan Killers JAN 2027  Pre-Order", "Spartan Killers"),
    ("All-In Bundle [Pre-Orders Ended 31st August]", "All-In Bundle"),
    ("Fireteam Phoenix [Special Issue – Sold Out for 2026]", "Fireteam Phoenix [Special Issue]"),
    ("[STORE ONLY] The Colour Forge Brush Pack", "The Colour Forge Brush Pack"),
    ("(FIRST RESTOCK) Battle March General's Companion", "Battle March General's Companion"),
    # Part of the name:
    ("Infinity: Glyph Warcor Pre-Order Exclusive Edition", "Infinity: Glyph Warcor Pre-Order Exclusive Edition"),
    ("Mars Pattern Warhound Titan Mega Bolter (Left Arm only)", "Mars Pattern Warhound Titan Mega Bolter (Left Arm only)"),
    ("Colonel Schaeffers Last Chancers", "Colonel Schaeffers Last Chancers"),
])
def test_a_note_on_how_it_sells_is_no_part_of_the_name(title: str, name: str) -> None:
    out = read(row("ret-shop:a", name=title), kind="retailer")["ret-shop:a"]
    assert (out.name, says_discontinued(out)) == (name, False)


@pytest.mark.parametrize(
    "title, sku, name",
    [
        ("Bolt Action Armies Of Italy New", None, "Bolt Action Armies Of Italy"),
        ("Bolt Action British Gurkhas New - WGB-BI-04", "WGB-BI-04", "Bolt Action British Gurkhas"),
        # Somebody's house is not the maker.
        ("Stark: Vorreiter von Haus Stark von CMON", None, "Stark: Vorreiter von Haus Stark"),
        ("Brave New World", None, "Brave New World"),
        # A name that is nothing else keeps it.
        ("New", None, "New"),
        ("The Army Painter: Speedpaint Marker", None, "Speedpaint Marker"),
        ("Speedpaint - The Army Painter: Marker", None, "Speedpaint - The Army Painter: Marker"),
    ],
)
def test_what_a_shop_adds_to_its_titles_is_no_part_of_the_name(title: str, sku: str | None, name: str) -> None:
    listing = row("ret-shop:a", name=title, sku=sku)
    (out,) = as_products({listing.key: listing}, "retailer", [r"\s+(?i:new)", r"\s+von CMON", "^The Army Painter: "])
    assert out.name == name
