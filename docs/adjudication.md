# Correcting a fact

Find what is wrong among the headings below. Each names the file that mends it, and what must be true before
you may write the entry. How an entry is written stands at the top of that file, or over the part of it.

Not everything needs mending. When sources disagree and no evidence says who is right, the case stays in
`data/review/conflicts.yaml`. That is the catalog admitting what it does not know, and no entry exists to
silence it.

## How to go about it

1. Look at what the sources say. Search `data/evidence/products/*/observations.jsonl` for the code, the
   barcode or the name. Each line but the first is a row. A decision calls it by its key, the source and the
   row's `id`: `mfr-ttcombat:100-inner-sleeves`. A product is called by its id, `<maker>/<code>`.
2. Say in advance what the entry will change: which records, barcodes and remarks.
3. Write the entry, and the evidence for it in a comment beside it. An entry without evidence is worth
   nothing to the next person.
4. Run the commands from the root of the repository. For a product `warhub products`, for a paint `warhub
   paints`, for a paint of Games Workshop both in this order. Then `warhub check`. `warhub` stands for
   `dotnet run --project src/Cli --`.
5. Read `git diff data`. Exactly what you said must have changed. An entry that changes nothing is misspelt,
   or no longer needed: `check` names most of those as a `notice`.

Commit the entry together with the files that the commands wrote.

## Products: one or two?

All of these are parts of [data/catalog/matches.yaml](../data/catalog/matches.yaml).

### One product has two records

`joins`: the key of a row, and the id of the product it belongs to.

It is for an archived page, a listing without a code, or a second page for the same article. Merging the two
must lose no code and no barcode; if it would, read the next heading. For an `ambiguous-join`, find the barcode
of the listing itself.

A page without a code joins the product of its name by itself, when its maker has only one of that name. Where it
is another box, `joins` keeps it apart: give the key of the page and the id it has without the join.

### An old box and its new edition do not know each other

`supersessions`: the id of the old one, and the id of the new one. Both stay, each with its own code and
barcode, and each names the other.

Both must hold the same. Another material, other models or the rules of another edition make it a different
product, with no link at all. Compare the number of models first: a box can double and keep its name.

The later one has the later barcode; Games Workshop's own register has some pairs the wrong way round. When a
maker's shop showed both codes on one page, the link comes by itself (`idOutlivesCode` in the source's file),
and an `unordered-releases` remark asks only which came first. For a box that only the archived webstore of
Games Workshop shows, one of these says it, together with the same name: the number of the page is the one that
the shop of today uses, the picture is named after the old code, or the description is the same.

What Games Workshop's own register says of two products links them without an entry. They stand under `taken` in
`data/review/supersession-proposals.yaml`, and the rows that link nothing after them, each with the reason. An entry
here comes first: where the register has a pair the wrong way round, write the right one, and where the two do not hold
the same, the id of the old one into `rejectSupersessions`. Those under `other-edition` are one box in two languages: no
entry, see the next heading.

### A box in another language is not linked to the English one

`variantOf` comes from the code or the name. Which first digits of a code are which language stands under `editions` of
the maker in [data/catalog/taxonomy/manufacturers.yaml](../data/catalog/taxonomy/manufacturers.yaml), and the words for
a language in [data/catalog/taxonomy/languages.yaml](../data/catalog/taxonomy/languages.yaml).

### One box has two codes of its maker and one barcode

`codeAliases`: the other id, and the id it is published under. The other code appears in `additionalCodes`.

If the other code has a barcode of its own, it is an old edition: see above.

### A bundle took the barcode of what is in it

`bundles`: the id of the bundle, and the id of the product in it. It is for a maker's web offer, such as a
book with a special figure, whose page quotes the barcode of the book. The barcode stays with the book, and
the bundle gets `bundleOf`.

The maker must sell both under codes of their own.

### A shop's row has the code of another product

`reassignCodes`: the key, and the right code. The row's barcode must be right. If the barcode is the wrong
part, see below.

### A maker gave one number to two products

`rejectCodes`: the keys. The rows count as having no code, and each is published under its name. The two must
be different products (a kit that builds either of two things is one), and nothing may say whose number it is.

### A product stands under the wrong maker

`reassignManufacturer`: the key, and the maker. It shows as `cross-manufacturer-ean` or `ean-shared`.

The maker of the thing itself must say so, or the first digits of its barcode. When a whole shop files goods
by shelf, set `manufacturerIsShelf` in the file of the source instead.

### The id of a product has changed

`aliases`: the old id, and the new one. It moves nothing. It only lets the entries of this repository that
still name the old id find the product.

## Barcodes

### A row has the barcode of another product

`rejectEans` in `matches.yaml`: the key, and the barcodes to disbelieve. All else that the row says stands. It
also keeps a shop's barcode off a paint of Games Workshop.

The maker of the product must give it another barcode, or the number must belong to somebody else by its first
digits. That two sources disagree is not enough.

If the evidence on `main` does not hold the row yet, because only the bot's branch has it, or holds it under
the right code, write the entry under `rejectEansByCode`: the source, the id that the shop files it under, and
the barcodes. The maker's own rows must then show both halves: that code has another barcode, and that barcode
belongs to another code.

If the barcode was published and no other record holds it, `check` now calls it lost. See two headings below.

### The wrong one of two barcodes comes first

`preferEans` in `matches.yaml`: the id, and the barcode. A source must state it for this product. The others
stay in `additionalEans`. The reason must be about the number, not about who states it.

### `check` says that a published barcode is gone

Ask first whether it was right.

- It was right, and a source has changed or dropped it. `git log -S <barcode> --oneline -- data/catalog/products
  data/paints/brands` must show that it was published. Write it into
  [data/catalog/retained-eans.yaml](../data/catalog/retained-eans.yaml), under the product that had it. It goes
  back into `additionalEans`.
- It was never this product's: it belongs to another product that you can name, or a reseller made it up.
  Disbelieve it with `rejectEans`, and write it into
  [data/catalog/withdrawn-eans.yaml](../data/catalog/withdrawn-eans.yaml), under the id that the last release
  had. That file removes nothing. It tells `check` that the removal was meant, and once that is on `main` the entry is
  done: delete it. A barcode of which nobody can say what it is stays published.
- A paint had it: give it to the paint or product that has it now, with `ean` or `additionalEans` in
  [data/paints/overrides.yaml](../data/paints/overrides.yaml).

## What a product is

### One field of one product is wrong

`products` in [data/catalog/overrides.yaml](../data/catalog/overrides.yaml): the id, and the fields. `null`
says that the product has no such value. Such an entry wins over every source for good, so write one only when
the source cannot be mended.

### A whole shelf has the wrong category, game or army

Mend the table instead of the products:

- what a shop's shelf or type means: `data/catalog/taxonomy/category-rules/<source>.yaml` for categories and
  roles, `data/catalog/mappings/<source>.yaml` for games, armies, materials and scales
- what a maker's codes and names mean: `data/catalog/taxonomy/category-rules/<maker>.yaml`. Where a code means one
  game until a day and another after it, `goneBy` and `soldThrough` say so
- the armies of Games Workshop:
  [data/catalog/taxonomy/armies/games-workshop.yaml](../data/catalog/taxonomy/armies/games-workshop.yaml)

`data/review/categorize.yaml` lists the shelves that would settle the most products that have no category
yet, and the products on which two tables disagree. `warhub measure --axis category` says how often each rule
agrees with what others state.

### A name carries words of the shop

`titleAdds` in the file of the source, `data/catalog/sources/<id>.yaml`: a pattern of what the shop adds. What it
abbreviates is written out by `nameRewrite`: a pattern, and the words for it.

### A maker's shop gives the wrong range, or none

`range` in the file of the source: the hint that has the shop's shelves, which of them are no ranges (`not`), and the
names of those that are called otherwise.

### A release date is the day the shop was built

`noLaunchDays` in the file of the source: the days on which its software put a date on everything at once. The pages of
such a day then have no release date.

### A product counts as sold, or as gone, and is not

`basis.status` says who tells it. Mend that one: the link to the new edition, the source that lost a shelf, or a row on
the wrong product. Only when a person knows better than all sources, write `status` in `overrides.yaml`.

### A record is no product at all

If the shop lists something that is not for sale, such as a test article, write the site's id under
`excludeKeys` in the file of the source. If a record is invalid for another reason, write its id under
`retract` in `overrides.yaml`. That it looks superfluous is no reason
([OBJECTIVES](OBJECTIVES.md), 1). Give its barcodes to another record first.

### A product is missing

If a shop lists it, the shop's name for the maker is probably unknown. The health report counts such rows as
`skipped_unknown_vendor`. Add the name to `vendorNames` in
[data/catalog/taxonomy/manufacturers.yaml](../data/catalog/taxonomy/manufacturers.yaml), and have the source
read again. If no shop lists it, a new source has to: see [the README](../README.md#add-a-shop).

## Boxed sets of paints

### No source lists what is in the box, or its list is wrong

Read the box or the maker's page, and write the paints into
[data/catalog/set-contents.yaml](../data/catalog/set-contents.yaml), under the id of the set.

The next three are parts of [data/catalog/set-refs.yaml](../data/catalog/set-refs.yaml). They mend what stands
under `unresolved` in the published `set-contents.json`. To see it after a change, run `warhub publish` and read
`dist/set-contents.json`.

### The maker misprinted a code or name in the list of the box

`setRefs`: the id of the box, what it prints, and what it means. The right code must name exactly one paint.

### A name stands for several paints

`ranges`: the maker, and the order in which its ranges are searched. Where one paint had several pots, `potsMl`
says of which ranges the box has pots and how large they are. A rule may hold only for boxes of a certain name or
code. The maker's own pages must say what its boxes hold. Where they do not, leave the name unresolved.

### A box prints the range beside the name, or not at all

`printed`: the maker, and the forms in which its boxes print a paint. A form may hold only for boxes of a
certain name, and it says which range is meant and how our name is made of the printed one.

## Paints

All of these are in [data/paints/overrides.yaml](../data/paints/overrides.yaml), unless another file is named.
[data/paints/README.md](../data/paints/README.md) explains the records.

### One field of a paint is wrong

Under the brand, the name and range as the source has them, and the fields. The paint keeps its id, also when
its name, range or code changes. If a whole range has the wrong size, container, type or finish, mend
`data/paints/makers/<brand>.yaml`.

### A paint has the wrong effect, or lacks one

In `data/paints/makers/<brand>.yaml`: `effects` on the range when it holds for all of its paints and no name says
it. For one paint, a line under `names` with all of its effects, or `effects: []` when it only sounds so, as Vallejo's
Chameleon Orange does. The same two places take `opacity`, where the maker states it.

### A source calls an old paint by a new name

In the diff, a paint appears that is an old one under another name. Before that is merged, write under
`aliases` the new spelling and the old one, each as range, name, code and colour. They then stay one paint,
with its id and history. Once that is on `main`, the brand's file has the new name and the entry is done: delete it.

A name that is corrected in a maker's list (`data/paints/lists/`) needs the same. Until then the paint of that code keeps
the name it has, and the brand's file in `data/paints/harvest/` says so under `candidates`.

If the list of miniature-paints calls a whole range otherwise, write its name and ours under `arcturusSets` in
`data/paints/makers/<brand>.yaml`. A set of the list that is no range of the maker and only repeats paints of the other
sets goes under `arcturusRepeats` there. The body of the pull request says which new paints have the name or code of
a published one. That alone does not make them the same: two ranges may each have a Blood Red.

### The list puts paints into a range that has ended

Give the range `isClosed: true` in `data/paints/makers/<brand>.yaml`. The list then adds nothing to it. We must
have the whole range, by the maker's own word. If the maker sells the paints under another range, its shop
names them.

### A paint is published twice

`retract`: the range, name, code and colour of the copy that goes, as they stand in the brand file. The other
must hold its barcode, in `additionalEans` if need be. Then write the lost id under `formerIds`, with the id
of the paint that stays: other projects have stored it.

First make sure that they are one paint. A maker who starts an old range again sells new paints under old
names, and those stay apart.

### A paint has the wrong colour from a chart

Give the paint a `hex`. Mending the chart's entry in `data/paints/swatch-sources.yaml` helps only the paints
that have no colour yet, because a chart never changes one that is there. The contact sheet in
`data/review/swatches/` shows what was read for which paint.

A size in the name does not make another paint: `Black 60 ml` without a colour takes that of `Black` in the same range. Give the
colour to one of them.

Where the published colour is a mistake, write that colour as `wrongHex`. The paint then takes the one that its chart or its
list has now, or none where nobody shows it. Its other sizes follow, but for those of which a source or an entry says a
colour: where that is the same mistake, each needs its own `wrongHex`.

### A paint is missing

`data/paints/harvest/<brand>.yaml`, if there is one, lists under `candidates` what was seen and not taken, with the reason. A
paint that no source of ours lists goes into `data/paints/lists/<brand>.yaml`, under a range with the page that states it as
`url`. `statedBy` says who does, where it is not the maker, and `soldSeparately: false` that it comes in a box only. Where the
maker has since given the number to a new paint, write `numbersReused: true`.

## Paints of Games Workshop

`citadel-colour` and `warhammer-colour` are made from `data/paints/rosters/`, one row per release. The rosters
are made from evidence and never edited. An entry in `data/paints/overrides.yaml` may name such a paint by any
name it has had. It cannot change the name, range or code.

### An old paint of Citadel Colour is missing

A withdrawn paint comes into the roster from the archived pages and paint guides of Games Workshop's former
shop (`arc-gw-webstore`, `arc-gw-webstore-guides`). What Games Workshop states elsewhere, such as in the name
of a picture or on an order form, goes into `data/paints/lists/citadel-colour.yaml`: the code, the name, the
range, and the size if it says one. Run `warhub products` and then `warhub paints`.

### A release "is no published paint, but … could be it"

`warhub paints` stops, because it would publish one pot twice.

`adopt`: the name and range of the published paint, or its id when two share them, and the key of the release.
Games Workshop must give the release a code or barcode that others state for that paint. If they are two
paints, the evidence is wrong: correct that.

### A paint's release is gone from the roster

`warhub paints` stops here too. A release gets another key when its size becomes known, or when it moves to
another range or brand. If the evidence shows which release the paint is now, name it in `adopt`; the paint
keeps its id, and its record keeps the release, so delete the entry once that is on `main`. If the release has become part of another one, write `release:<old key>` under `retract`. Every
barcode it had must be on another paint.

### An entry names no paint, or two entries name one

The first is a notice, the second a fault. The paint has been renamed, moved or removed since. Correct the name
in the entry, or delete it; of two entries for one paint, keep one.

### A paint has the wrong status

The status comes from Games Workshop's files and shop, by the rules in
[data/paints/README.md](../data/paints/README.md#status). If a page or an announcement of Games Workshop says
otherwise, `isDiscontinued: true` or `false` decides it. What somebody guesses about its plans does not
qualify.

A paint that no release covers, such as one of a very old range, is `suspected-discontinued`. That is right,
unless dated reports say that the range was withdrawn; then `isDiscontinued: true` settles it.

### A varnish or medium lost its colour, or a paint is `colourless`

A varnish, a medium and a cleaner have no colour, whatever a source shows for one. `warhub paints` says so once for
each, before it is published that way. If it leaves the colour that the source shows, give it the `role` colour.
`colourless: true` is for what leaves no colour and has another role, such as a clear primer. The maker's own
description must say what it is.

### A paint has no barcode, no picture or no page, and a shop shows one

Write the page into `data/paints/pages/<brand>.yaml`, under the shop: the id of the paint without its brand, and of
`url`, `ean`, `otherEans` and `imageUrl` what the page states. Open the page first: the name and the number on it must be
those of the paint, and the size too where the paint is sold in two. A barcode that another paint has stops the command.
Its `imageUrl` counts before that of the sources, so a picture that no longer loads is replaced in the same way.
For a whole shop, write a reader instead ([store-sources.yaml](../data/paints/store-sources.yaml)).

### A barcode in `calculatedEans` is right, or wrong

Nobody states it: we made it of the paint's number. If a page or the pot shows it beside the number or the name, add
it to `data/paints/confirmed-barcodes.yaml`, and the next release calls it calculated no more.

If they show another barcode, write that one as `barcode` in the brand's file under `data/paints/lists/`, or as `ean` in
`overrides.yaml`. Then take the codes of that range out of `barcodeCodes` in the maker's file, because the rule does not
hold there. The old barcode was published, so it stays beside the right one.

### A paint has the barcode of another pot

`shopBarcodes` in the roster names the shop that said so. Write the shop's row under `rejectEans` in
`matches.yaml`. The pot in your hand is evidence, and so is the maker's barcode for the other pot. A barcode
that was refused although it is right waits until the maker or a shop states it for the right pot.
