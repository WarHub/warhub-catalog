# warhub-catalog

A catalog of what the makers of miniatures and paints sell, for other programs to use. It has two halves:

- products: boxes, books, supplies and paints as a shop sells them, with codes, barcodes, games and armies
- paints: every pot and bottle with its colour, and the paints of other brands that look most like it

It keeps what is no longer sold, so an old box still scans, and its record says what replaced it. The data
comes from the makers' own sites, from shops and from web archives. It is read again every night and published
as JSON.

This repository holds all of it: the program, the data it works on, and the workflows that run it.
[docs/OBJECTIVES.md](docs/OBJECTIVES.md) says what the catalog promises. Read it before you change what the
catalog contains.

## Use the data

The newest release lies at `https://warhub.github.io/warhub-catalog/<path>`. Every release also stays
unchanged as a [GitHub release](https://github.com/WarHub/warhub-catalog/releases), to pin to.

Fetch `manifest.json` first. It names the version and lists every other file with its size and `sha256`.

| file | holds |
|---|---|
| `products.json` | every product |
| `products/index.json`, `products/by-system/<game>.json` | the games, and the products of each |
| `paints.json` | every paint, with those that look like it |
| `paints/index.json`, `paints/by-brand/<brand>.json` | the brands, and the paints of each |
| `barcodes.json` | each barcode, and the products and paints that carry it |
| `set-contents.json` | each boxed set of paints, and the paints in it |
| `catalog.sqlite` | the same records as tables (`products`, `paints`, `brands`, `barcodes`, `meta`) |
| `schema/*.json` | a JSON Schema for each kind of document |

The schemas describe every field. They lie in [src/Publish/schema](src/Publish/schema), and nothing is
published that does not pass them. A few things are worth knowing before you start:

- The two halves overlap on purpose. A pot of paint is a product and a paint. They share the barcode, and
  each names the other (`paintIds`, `productIds`).
- A barcode has 13 digits, or 8 on very small packs. A UPC-A of 12 digits is written with a zero in front.
- A barcode that a paint has under `calculatedEans` too was made from the maker's number, and nobody states it. Most are
  right and some are not, so do not take one as confirmed.
- A field that is absent means that nobody stated it. A paint without `hex` has a colour that we do not know,
  unless it is `colourless`, like a varnish.
- `status` says whether something is still made, and a product's `statusBasis` who tells it: its maker, a shop, or
  only an old page. A product or paint with `supersededBy` was replaced by that one. Both stay, each with its own
  code and barcode.
- A product's dates are what somebody stated or what we saw: `releaseDate` and `withdrawnDate` are the maker's own
  words, `firstListed` and `lastListed` the first and last day on which someone is known to have sold it.
- A price is the maker's own, for a product and for a paint, and `priceDate` is the first day on which we know that the
  maker asked it. What a shop asks for another maker's goods is not published.
- A brand has the `website` of its maker, and says what it is for: `hobbies` for models and miniatures, `madeFor` for all else.
  Its `rank` says how much people paint with it, 1 being the most, from `data/paints/brand-order.yaml`.
- A paint's `url` is the maker's page, and `shopUrl` a shop that sells it, found by the barcode. A maker that has no page
  for each paint has one for the range, which several paints then share.
- Another language or another market is a product of its own, with a code and a barcode. `variantOf` leads to the one
  in English, and `language` says which it is.
- `productCode` is always the maker's own. Where only a shop's number is known, it is the `sku`.
- `models`, `materials` and `scale` are there only where the maker says so in its shop.
- To go from a box of paints to its colours: barcode, `barcodes.json`, product id, `set-contents.json`,
  `paintId`, `paints.json`. Look at `contentSkusFrom` before you take the list for the whole box.
- `hex` alone does not show a metal, a wash or a paint that shifts its colour. `effects`, `opacity` and `gradient`
  do: [how to show a paint](data/paints/README.md#how-to-show-a-paint).
- `equivalents` compare colours by CIEDE2000: the smaller `deltaE`, the closer. Only paints of one kind are
  compared, such as metallics with metallics. `type` and `finish` are worked out from range and name and get
  corrected, so do not use them to recognise a paint.

### What stays the same from release to release

- A barcode, once published, keeps leading to a record.
- A paint `id` never changes and is never given to another paint. If one is gone, look for it in the
  `formerIds` of the others: that record is the same paint.
- A maker's `productCode` stays with its product. A product `id` is made from the code, and changes when a
  product that was filed under its name gets its code. So store the code or the barcode, not the `id`.

`schemaVersion` changes only when a reader has to change too: a field goes, or gets another name, type or
meaning. New files, fields and values do not change it, so ignore what you do not know. The version of a
release is its day, such as `2026.7.4`; a second one that day is `2026.7.4.2`. Its git tag is `v2026.7.4`.

[docs/consumers.md](docs/consumers.md) lists the projects that read these files and what each relies on. If
yours is missing, open an issue.

## How the data comes about

One program, `warhub`, does everything. Each step reads files and writes files. All but the release are
committed, so every change can be seen in a diff.

```
shops, makers' sites, archives
    |  warhub acquire
data/evidence/                              what each source says, unchanged
    |  warhub products
data/catalog/products/                      the products
data/paints/rosters/                        Games Workshop's paints, one row per release
    |  warhub paints
data/paints/brands/                         the paints
    |  warhub publish
dist/                                       the release
```

People decide what no source settles. Their decisions are files of their own, and win over every source. No
command writes to them. [docs/adjudication.md](docs/adjudication.md) lists them.

`acquire` reads one source at a time, slowly, and minds its `robots.txt`. A row that a site no longer shows
stays and counts how often it was missed. If a reading brings much less than the source's `contract` asks for,
the site has changed or broken, and nothing of it is stored.

`products` finds the rows that are one product: those of one maker with the same code or the same barcode.
Then it chooses each field from the most trusted row that states it: a person, then the maker, then shops,
then archives. What a product is, and which game and army it is for, comes from the shops' shelves, the
maker's codes and at last the name. A product's `basis` says which, and who tells its status. How many models a
box holds, of what and in which scale is read from the maker's own shelves and text, and left open where they
are not clear. A price is the maker's own and has its date; what a shop asks for another maker's product is left
in the evidence. Where rows contradict each other and nothing decides, it guesses nothing and writes the case to
`data/review/`.

`paints` starts from the paint archive in `data/paints/brands/` and adds what is new. It never drops a paint.
[data/paints/README.md](data/paints/README.md) says where names, colours, sizes and barcodes come from.

`publish` joins both halves by barcode, finds the paints of each boxed set and the paints that look alike, and
writes the JSON files and the database. What follows from the committed files alone is made here and never
stored.

### What runs by itself

| workflow | when | what it does |
|---|---|---|
| [catalog-acquire.yml](.github/workflows/catalog-acquire.yml) | every night; on Saturday also the slow sources | `acquire`, then `products`, into one pull request that merges itself when all went well |
| [paint-catalog-update.yml](.github/workflows/paint-catalog-update.yml) | Sundays | new colours, then `paints`, into a pull request that a person merges |
| [catalog-publish.yml](.github/workflows/catalog-publish.yml) | when data reaches `main` | tests, `check`, `publish`, a GitHub release and the Pages site |
| [ci.yml](.github/workflows/ci.yml) | every pull request | build and tests, and `check` on the data |

[data/review/acquisition-health.md](data/review/acquisition-health.md) shows how the last reading of each
source went. Some shops refuse GitHub's addresses on some nights; their old rows stay, and the next run asks
again.

To try a change of the first three, start the workflow by hand from your branch, or on `main` with `dry-run`.
Such a trial does everything but push and release: it uploads what it would have changed as an artifact.

## Where things are

| folder | holds |
|---|---|
| `src/`, `tests/` | the program and its tests; [AGENTS.md](AGENTS.md) says what each project does |
| `data/evidence/` | what each source said when it was last read. In `observations.jsonl` the first line says when that was and how many rows the last full reading brought, and each other line is one item; a row that was not in the last reading has a `lastSeen` of its own |
| `data/snapshots/` | an extract of Games Workshop's trade files, because their old versions vanish from the web |
| `data/catalog/sources/` | the sources: address, reader, pace, schedule |
| `data/catalog/taxonomy/`, `mappings/` | makers, games, armies, languages and categories, and what the shops call them |
| `data/catalog/*.yaml` | what people decided about products |
| `data/catalog/products/` | the products, a file per maker, or several for a big one. What follows from another file is left out: the settings of a product's game are in `taxonomy/`, the shop's text is in the evidence |
| `data/paints/` | the paint half, with a [README](data/paints/README.md) of its own |
| `data/review/` | what the commands could not decide, for people to look at |
| `data/state/` | how the last runs went |
| `docs/research/` | dated notes on how sites and files looked when somebody studied them |

[AGENTS.md](AGENTS.md) has the full table of who writes which data file.

## Build, test and run

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). All commands run from the root
of the repository.

```bash
dotnet build
dotnet test
```

The tests use neither the network nor `data/`. Run the program like this:

```bash
dotnet run --project src/Cli -- --help
dotnet run --project src/Cli -- check
```

Below, `warhub` stands for `dotnet run --project src/Cli --`. Every command explains its options with
`--help`. They end with 0 when all is done, 1 when something failed and was not written, 2 when a person has to
look at the result, and 3 when a site refused or time ran out and the rest was saved.

To make everything from the committed evidence, without the network:

```bash
warhub products
warhub paints
warhub products
warhub check
warhub publish
```

`products` stands there twice because each half reads the other's files: a paint gets the barcode of its
product, and a product gets the size of its paint. The release lies in `dist/`.

## Change something

Every change is a pull request with the changed input and the files that the commands made of it.

### Correct a fact

[docs/adjudication.md](docs/adjudication.md) leads from what is wrong to the file that mends it. Never edit a
generated file: the next run writes it again.

### Add a shop

1. Look whether a reader fits it. The table in
   [src/Acquire/Run/Readers.cs](src/Acquire/Run/Readers.cs) lists them by shop system. A shop made with
   Shopify, WooCommerce, PrestaShop or Lightspeed needs no new code.
2. Write `data/catalog/sources/<id>.yaml`, and take a source with the same `strategy` as the model. The id
   starts with `mfr-` for a maker's own shop, `ret-` for another shop and `arc-` for an archive.
   [src/Core/Records/Source.cs](src/Core/Records/Source.cs) explains the fields. The fields of `scope` are
   those of the reader, and stand in its `Options`. Read the site's `robots.txt` and choose `politeness`
   accordingly.
3. If the maker is new, add it to `data/catalog/taxonomy/manufacturers.yaml`, with the names under which shops
   list it. A shop's rows for a maker who is not there are skipped and counted.
4. Read it once, and keep the answers, so that you can try again without asking the shop:

   ```bash
   warhub acquire --source <id> --budget 20 --record <folder>
   warhub acquire --source <id> --budget 20 --replay <folder>
   ```

   Many shops refuse .NET on Windows. Read them from Linux or WSL.
5. Look at `data/evidence/products/<id>/observations.jsonl`. Then set the `contract`: the number of rows below
   which a reading is wrong.
6. If the shop has shelves for games or kinds of products, say what they mean in
   `data/catalog/taxonomy/category-rules/<id>.yaml`. `data/catalog/mappings/<id>.yaml` is for a product type of a
   Shopify shop or a shelf of a WooCommerce shop that is a game or an army, and for any tag or shelf that is a
   material or a scale, word for word.
7. `warhub measure --axis category` says how often your rules agree with what others state, and how many
   products they would fill. Then run `warhub products` and `warhub check`, and read the diff.
8. Set `schedule.group` to one of the groups in
   [catalog-acquire.yml](.github/workflows/catalog-acquire.yml). A group is a job with an address of its own,
   and each has time for a few shops. Without a group, the source is read only when somebody asks for it.

### Add a reader

A reader is a static class in `src/Acquire/Shops`, or in `src/Acquire/PaintSites` for a source of paints. It
has a record `Options` for its settings, `Read`, which walks through the site, and a function that turns what
the site says of one thing into a row. [OpenCartPaints.cs](src/Acquire/PaintSites/OpenCartPaints.cs) is a
short one, for a site whose list says all. [MrHobby.cs](src/Acquire/PaintSites/MrHobby.cs) opens each
product's page as well. Add the new one to the table in `Readers.cs`, and test it in `tests/Acquire.Tests`
with a small page made up for it.

### Add a paint brand

1. Write `data/paints/makers/<brand>.yaml`: the name, the maker, and what the paints of each range are and
   come in. [src/Core/Records/PaintMaker.cs](src/Core/Records/PaintMaker.cs) explains the keys. Give the brand
   a place in `data/paints/brand-order.yaml`.
2. Say where its paints come from:
   - `arcturus:` names a list of
     [Arcturus5404/miniature-paints](https://github.com/Arcturus5404/miniature-paints). For a list that is not
     yet in `data/paints/arcturus/`, run `warhub paints` once with `--arcturus <a clone of it>`. If it calls
     a range otherwise than the maker, `arcturusSets:` says so.
   - A colour list that the maker prints: read it into `data/paints/lists/<brand>.yaml`. Its `source` is
     the name under which a paint says that it is from this list.
   - The maker's shop: add it as a source with `catalog: paints`. `shop:` under `harvest:` in the maker's file names
     it, with a pattern for its titles. Where a pattern is not enough, a small method in
     `src/Paints/Harvest/Makers` reads the rows. It is named in the table of
     [PaintHarvest.cs](src/Paints/Harvest/PaintHarvest.cs), and has a test case in
     `tests/Paints.Tests/Harvest/Makers/<brand>.yaml`.
3. Run `warhub paints` and look at `data/paints/harvest/<brand>.yaml`. It lists under `candidates` what it
   could not place, and why. A brand of which the list says it all has no such file.

If the maker states no barcodes, `data/paints/store-sources.yaml` names shops that do, the most trusted
first, and `warhub stores <brand>` reads them. If the barcodes are made of the maker's codes, write `barcodeBlock` into
the maker's file, with `barcodeLetters` where the letters of a code are digits in the barcode, and under `barcodeCodes` the
codes of the ranges in which a source confirms it. The barcodes that nobody states are published as `calculatedEans`.

### Add a colour chart

Add it to `data/paints/swatch-sources.yaml`, which explains the kinds of charts at its top. Run `warhub
swatches <brand>`, and look at the contact sheet in `data/review/swatches/`: it shows each colour beside the
name it was read for. Then run `warhub paints`. A chart only fills colours that nobody stated.

When a maker takes a PDF chart from its site, keep a copy in `data/paints/charts/`, and name it as `copy` in the
chart's entry.

### When a check fails

A pull request needs two checks.

`CI gate` builds the code and runs the tests. Warnings are errors.

`Data CI gate` runs `warhub check --base HEAD^1`, which is the branch that the pull request goes into. Run it
yourself with `warhub check --base origin/main`; it writes nothing. It prints one line for each fault, with
the file and mostly the line:

- "Run `warhub products`" or "Run `warhub paints`" at the end: a generated file does not fit its inputs. You
  changed an input, or `main` did: then take in `main` first. Run the command and commit what it writes.
- A barcode under "Lost barcodes of products" or "Lost barcodes of paints": it was published, and no record
  has it any more. [docs/adjudication.md](docs/adjudication.md) says what to do, by the reason.
- Any other `error:` names the file to correct and says what is wrong in it.
- A `notice:` stops nothing. It is something to look at, or something that the next automatic run writes.

## Sources and licences

The program and the data are under the [MIT licence](LICENSE). The lists of
[Arcturus5404/miniature-paints](https://github.com/Arcturus5404/miniature-paints), from which many paint
brands began, are MIT too, and so is the older product catalog that the evidence began with
([its licence](data/evidence/products/legacy-catalog/LICENSE), and [that of the paints](data/paints/LICENSE)).
