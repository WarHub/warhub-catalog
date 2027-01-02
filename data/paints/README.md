# The paints

The paint half of the catalog, one file per brand. The release takes the paints from `brands/`;
all other files here are what those are made from. Which paints look alike is worked out for the release and has no
file.

To correct something, start at [docs/adjudication.md](../../docs/adjudication.md#paints). To add a brand or a
colour chart, see [the README](../../README.md#add-a-paint-brand) of the repository.

## The files

People write these:

| file | holds |
|---|---|
| `overrides.yaml` | decisions about single paints; its top explains every section |
| `makers/<brand>.yaml` | what is known of a brand: its ranges, with the size, container and type of their paints, and how the maker's shop is read |
| `lists/<brand>.yaml` | a colour list that the maker prints, read by hand or by a script for this one time. Where the maker's own word cannot be had, what others say of its paints, marked with `statedBy`. That of Citadel Colour has the old pots that Games Workshop's former shops show elsewhere than on a product's page, and goes into the roster |
| `brand-order.yaml` | all brands. Of two paints that are equally close to a colour, the brand that stands first wins |
| `swatch-sources.yaml` | the charts and pictures from which colours are read |
| `standards.yaml` | the colours of the standards (FS 595, RAL …) whose numbers makers put into the names of paints |
| `charts/` | charts that their maker has taken from its site, unchanged. They are the maker's work, kept as the source of what we say from them; `swatch-sources.yaml` says where each is from, and `makers/p3.yaml` for the two that no program reads |
| `store-sources.yaml` | the shops from which barcodes are read, for brands whose maker states none, the most trusted shop first |
| `confirmed-barcodes.yaml` | barcodes that we make of the maker's number and that a page states too, by page |
| `pages/<brand>.yaml` | what single pages of shops that no reader reads state of a paint: its barcode, its picture, or only that it is sold there. It fills what the paint lacks and takes the place of nothing but a calculated barcode |

Commands write these. Do not edit them:

| file | written by | holds |
|---|---|---|
| `brands/<brand>.yaml` | `warhub paints` | the paints |
| `harvest/<brand>.yaml` | `warhub paints` | what the maker's shop and other shops say of its paints. A paint of which `lists/` says it all is not repeated here; under `candidates`, what was not taken, and why |
| `rosters/<brand>.yaml` | `warhub products` | the paints of Games Workshop, one row per release |
| `swatches/<brand>.yaml` | `warhub swatches` | the colours read from charts and pictures, most of them on one line; `charts` says once which file each chart is |
| `stores/<brand>.yaml` | `warhub stores` | the barcodes read from shops |
| `arcturus/` | `warhub paints --arcturus <clone>` | an unchanged copy of the lists of [Arcturus5404/miniature-paints](https://github.com/Arcturus5404/miniature-paints) that are in use |

## A paint

```yaml
- name: Black
  id: vallejo/black-model-color
  status: current          # or upcoming, suspected-discontinued, discontinued
  role: colour
  firstSeen: '2026-07-10'
  productCode: '70.950'
  ean: '8429551709507'
  details:
    set: Model Color       # the range; published as `range`
    hex: '#231D1D'
    volumeMl: 18
    container: dropper
    type: Standard
    finish: Matte
```

- `id` is given once and stored. It does not change when the paint gets another name, code or colour. An id
  whose paint is gone stands under `retiredIds` and is never given again. `formerIds` in `overrides.yaml` says
  which paint it was.
- `role` says what the thing is for: a colour, a primer, a varnish, a medium and so on.
  [categories.yaml](../catalog/taxonomy/categories.yaml) defines the words.
- `madeFor` says what its maker sells it for where that is not models and miniatures: `art`, `craft`, `fabric`,
  `leather`, `body`, `print`. It comes from the maker's file. Such a paint stands in only for its like among the
  equivalents, so that a painter of miniatures is not sent to a tube of artists' colour.
- `type: Ceramic Glaze` means that it is fired in a kiln. Its `hex` is the colour the maker shows, which the firing can
  change, and it stands in for no other paint. Its range gives a paint this type, never the word "glaze" in
  a name.
- `priceGbp`, `priceUsd` and `priceEur` are what the maker asks, or asked last, and `priceDate` is the first day on which it
  is known to have asked that: the day on which its page was first read with this price, or the day of the archived copy.
  Both come from one page. A price that no page shows any more stays, with its day.
- An empty `hex` means that nobody knows the colour. `colourless: true` means that there is none, as with a
  varnish.
- `hexBasis` says how a colour was read: `chart`, `gw-tile` and `svg-fill` (Games Workshop's pictures), or
  `override` when a person set it. `standard` marks the colour of a standard whose number the paint's name states,
  where neither its maker nor the list shows one. `shop` and `community` mark a colour that only a shop or a hobbyist states: it
  fills an empty one, never of a mirror, a shifting paint or one with flakes, and any colour of the maker takes its place.
  `estimate` marks a paint that nobody shows: it has the colour of its cap or bottle in a picture, or of the maker's own paint
  of the same colour in another range. It is there to draw the paint, takes no part in equivalents, and gives way to every
  other colour. `swatches/<brand>.yaml` names the chart that gave it. `hexBasis` is
  absent for a colour that a list states. The list counts before a chart, but for the charts
  that `chartsBeforeList` in the maker's file names.
- `effects`, `opacity`, `gradient` and `shiftColours` say how a paint looks where one flat colour does not:
  [How to show a paint](#how-to-show-a-paint).
- `statedBy` marks a paint that neither its maker nor the upstream list names: `maker-print` (the maker's print in
  other hands, such as an importer's list), `shop` (a shop that states the maker's code or barcode, or two shops that
  agree on name and range), `community` (two hobbyists who agree on code and name, and neither copied the other: each has
  errors of its own, or used the pot) or `unconfirmed` (one hobby list alone, or two that may have one origin). It goes
  when the maker names it.
- A barcode that was made of the code and that no source states is published under `calculatedEans` as well. No file here
  has that field: `warhub publish` finds it.
- A paint never leaves its file because it is no longer sold. Only `retract` in `overrides.yaml` takes one
  out.

[src/Core/Records/Paint.cs](../../src/Core/Records/Paint.cs) has all fields. The published files also say what follows
from these: `category`, which is always `paint`, `availability`, from the status, and which paints look alike.

## Where the values come from

A brand begins with the list that its maker's file names under `arcturus`, if there is one. Paints that only the
maker's own shop or printed list has are added. What is missing in one place is filled from the next:

| value | from |
|---|---|
| name, range, code | the list; else the maker's shop or printed list. A shop that sells other makers' paints never adds one by itself: only a person does, in `lists/`, with `statedBy`, where the maker's word cannot be had |
| colour | the list or the maker; else a chart; else a shop or a hobbyist. What was published stays when no source states a colour any more, unless `wrongHex` in `overrides.yaml` calls it a mistake |
| size and container | the paint's own page; else its range in the maker's file |
| type, finish, role | the maker; else the paint's name and its range in the maker's file |
| effects | what the paint's name, its range and the maker's file say of it; `effects` under `names` in the maker's file replaces all of that |
| opacity | the maker; else `transparent` for a wash, shade, ink, glaze, contrast or clear paint. Of others it is absent, because nobody stated it |
| barcode | the paint's code, where the maker's file has a `barcodeBlock` and `barcodeCodes` fits the code (Vallejo and AMMO make their barcodes of their codes); else the maker's shop; else other shops, by the maker's code; for some brands the product with the same code; else a page in `pages/`; else the same rule by the paint's item number, where its code is another (Tamiya's TS-1 is 85001) |
| status | the maker's list or shop: `discontinued` when it says that the paint was withdrawn or replaced, `suspected-discontinued` when it no longer has it. A paint that its sources have not named in three runs of `warhub paints` is suspected too. All others are `current`, and a suspected one is again when it comes back |

What a person writes into `overrides.yaml` wins over all of these.

`data/state/paint-liveness.yaml` counts the missed runs, so every run of `warhub paints` counts. It names only the paints
that the last run did not find.
[AGENTS.md](../../AGENTS.md#running-things-by-hand) says what to do when you need several.

## The paints of Games Workshop

Games Workshop sells them as Warhammer Colour since 2026, and as Citadel Colour before. These are two brands:
`citadel-colour` is a `former` one, and `warhammer-colour` its successor. Both are built from their roster
alone.

### One record per release

A release is one colour under one label, in one range and one size of pot. When Games Workshop gives the
colour another label, size or range, a new release takes the place of the old one. Both stay, and each names
the other (`supersedes`, `supersededBy`). `lineage` is the same for all releases of a colour. A new or
regional code for the same pot is no new release: it is one more entry in `skus`.

`releaseKey` names a release: `gw:<short code>/<range>/<size>ml`. It ties the paint to its row in the roster
and is not published. When better evidence changes the key, the code, barcode or name shows which paint it is.
When they do not, `warhub paints` stops and asks for a decision.

### Where the roster comes from

`warhub products` makes the rosters from the evidence of two sources: the trade files (`mfr-gw-trade`) and the
paints of the web shop (`mfr-gw-webstore-paints`). Other shops add barcodes of old pots, for which Games
Workshop states none. `shopBarcodes` names the shop. A barcode that could belong to two releases is left out.

### Status

The first line that is true decides. `statusBasis` says which it was, and `statusDate` when.

| when | status | statusBasis |
|---|---|---|
| the web shop listed it when it was last read | `current` | `gw-storefront` |
| it was withdrawn, as in the next two lines, and a later release took its place | `discontinued` | `superseded` |
| the register of codes withdrew it | `discontinued` | `gw-register` |
| the trade files have it only among old rows, or the order forms list its whole range without it | `discontinued` | `gw-trade` |
| the web shop has missed it only once or twice | `current` | `gw-storefront` |
| it stands in the list of new codes and was never on sale | `upcoming` | `gw-code-map` |
| the web shop was read and does not have it | `suspected-discontinued` | `absent-from-gw-storefront` |
| the web shop was never read | `current` | `gw-trade` |

`isDiscontinued` in `overrides.yaml` wins over them, with the basis `override`.

### Colour

The web shop shows each paint as a tile. `warhub swatches` measures it. A range's tiles are used only when
they agree with the colours that are known from elsewhere; the reports in `data/review/swatches/` show how
well they do. They fill paints that have no colour, and never change one. A Contrast or Shade tile runs from
light to dark, and gives a `gradient` too. A pot and its relabelled successor share a colour that one of them
lacks.

## How to show a paint

`hex` is one flat colour: of a paint that covers, the colour itself; of one that lets the ground show, its colour
over white; of a metal or a pearl, a tone somewhere between its shadow and its light. The other fields say what is
missing from that:

| field | says | show it as |
|---|---|---|
| `effects: metallic` | metal flakes: bright in the light, dark beside it | the `gradient` with `shows: sheen`, laid dark, bright, dark across the area like light on a tube; without one, a run made from the `hex` (below) |
| `effects: chrome` | a mirror; always with `metallic` | the same |
| `effects: pearl` | a sheen of mica over a hue that stays (pearl, iridescent) | the same |
| `effects: colour-shift` | the hue changes with the angle (chameleon, interference, holographic) | the `gradient` with `shows: shift`, its hues side by side; without one, the `hex` and, as a label, the maker's words in `shiftColours` ("tin", "cold blue": not to be looked up as colours) |
| `effects: glitter` | flakes that one sees one by one | the `hex` with a label, or with specks drawn on it |
| `effects: fluorescent` | brighter than a screen can show | the `hex` with a label, or with a bright rim |
| `effects: glow` | shines in the dark | the `hex`, its look by day, with a label |
| `opacity` | `opaque`, `semi-opaque`, `semi-transparent` or `transparent` | on a card half white, half black: the `hex` as it is on the white half, and mixed with the black on the other, a little for `semi-opaque`, by half for `semi-transparent`, nearly all for `transparent`. Where it is absent nobody stated it: draw the `hex` alone |
| `gradient`, `shows: thickness` | a wash or contrast paint, from where it lies thin to where it pools | the stops along `axis` |

A paint can have several effects. `effects` is absent when nothing says that there is one. It is the field to read:
`finish: Metallic` and the types `Metallic` and `Colorshift` are older and coarser, stay for readers that know them, and may
say less.

Many metals and pearls have a `hex` and no gradient, because no picture shows them in the light. They can still be drawn
as what they are. In OKLCH keep the hue and the chroma of the `hex`, and for the stops at 10, 30, 50, 70 and 90 percent
change its lightness: a metal by -0.11, -0.04, 0, +0.05 and +0.12, a pearl by two thirds of that, never beyond 1. In CSS the dark
end is `oklch(from #B58B3A calc(l - .11) c h)`. These are the medians of the sheens that were read, so it is the
picture of a usual metal in this colour and no measurement of this paint.

A sheen is read off the maker's chart or picture: its pixels in order from dark to bright, at 10, 30, 50, 70 and 90
percent. So it says how far the paint goes from shadow to light, and nothing about where the light came from: its `axis`
means nothing. Only charts with `showsSheen` in `swatch-sources.yaml` are read so. It is set after a look at the
contact sheet: the chart shows the metals themselves and no drawing of a shine. A chip in one even colour gives the `hex`
alone. A gradient never changes a `hex` that was there, so the `hex` need not be the middle stop.

## Equivalents

Two paints are compared by CIEDE2000, across brands only. Up to 5 is `close`, up to 10 is `substitute`. A paint
gets the nearest one of each brand, of the five nearest brands.
Metallics are compared with metallics, pearls with pearls, fluorescent paints with fluorescent ones, paints that
let the ground show with their like, and opaque paints with opaque ones. A paint that shifts, glitters or glows
gets none: its colour does not say what it looks like. Paints that are no longer sold are compared too: somebody may want to replace one.
