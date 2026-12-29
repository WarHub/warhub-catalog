# Who reads the published files

Found on 2026-12-23 by searching public code on GitHub (`gh search code "warhub.github.io/warhub-catalog"`
and `gh search code "warhub-catalog"`), and from what people wrote in issues. Read this before
changing a published field, an id or `schemaVersion`.

| reader | reads | relies on |
|---|---|---|
| [mlitwiniuk/painthoarder](https://github.com/mlitwiniuk/painthoarder), a paint collection app | `manifest.json` and 19 `paints/by-brand/*.json`, daily | `schemaVersion` equal to `1.1`; each file's `sha256`, `bytes` and `records`; `id` as the paint's permanent identity; `category`, `role`, `colourless`, `name`, `range`, `hex`, `productCode`, `status`, `volumeMl` |
| [PaintForge/paint-forge](https://github.com/PaintForge/paint-forge), a paint site | `manifest.json` and every `paints/by-brand/*.json` | `brand` + `name` + `type` as the paint's identity; `hex`, `ean`, `additionalEans`; `status` equal to `discontinued` |
| [Strecker-IT/armamentarium-box-data](https://github.com/Strecker-IT/armamentarium-box-data), box contents for an army list builder | `products.json` | `productCode` and `ean` of Games Workshop products; `gameSystems` by label; `category` equal to `miniatures`; `status`; `name` |
| a personal inventory of miniatures and paints ([issue 252](https://github.com/WarHub/warhub-catalog/issues/252)) | products and paints | not stated; it noticed the missing 2022 Contrast and Shade paints |

A barcode is 13 digits in both catalogs, a 12-digit UPC-A behind a zero, or the 8 digits of an EAN-8 on a
small package (Tamiya's jars, Revell's). A scanner that reports 12 digits needs the zero added before the
lookup. A paint's `calculatedEans` names those of its barcodes that nobody states. They stand in `ean` or `additionalEans`
as before, so a reader that does not know the field sees no change.

A product's `status`, `gameSystems`, `category` and name are worked out from what the sources say, and get corrected.
Only the maker's `productCode` and the barcodes stay. A reader that picks products by the label of a game needs those of
the older games too: a box from before Age of Sigmar is `Warhammer Fantasy Battle`.

A paint's `type` and `finish` are derived and get corrected. PaintForge imports a retyped paint as a
new one beside the old, so land a change of types in one release rather than over several.
