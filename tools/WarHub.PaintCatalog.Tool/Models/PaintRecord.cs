namespace WarHub.PaintCatalog.Tool.Models;

/// <summary>
/// Archival paint record: shared storage core at top level, paint-specific
/// color/physical fields nested under <see cref="Details"/>. This is the only
/// shape written to disk / reconciled / ledgered. Built from the flat working
/// <see cref="Paint"/> by PaintRecordMapper. Property order drives YAML order.
/// </summary>
public record PaintRecord
{
    public required string Name { get; init; }
    /// <summary>
    /// THE PUBLISHED ID, STORED: <c>brand-slug/paint-slug</c>, published verbatim and never
    /// recomputed. Seeded from the publisher's former rule on the archive as loaded (so the first
    /// run reproduced every published id), minted by the same rule for a record the reconciler
    /// inserts, carried through every merge and rename, and checked by
    /// <see cref="Reconcile.IdInvariant"/> before anything is written. See
    /// <see cref="WarHub.CatalogStore.PaintIds"/>. Null only on a record that has not been through
    /// a run yet; it sits right after <see cref="Name"/> so <c>- name:</c> stays each record's
    /// first YAML line.
    /// </summary>
    public string? Id { get; init; }
    /// <summary>Constant "paint" for this catalog.</summary>
    public required string Category { get; init; }
    /// <summary>
    /// Archival lifecycle: <c>current | upcoming | suspected-discontinued | discontinued</c>. The
    /// publisher refuses any other value.
    /// </summary>
    public required string Status { get; init; }
    /// <summary>
    /// WHAT DECIDED <see cref="Status"/>, for a brand whose status comes from manufacturer
    /// evidence (a GW roster): <c>gw-storefront | gw-register | gw-trade | gw-code-map |
    /// superseded | absent-from-gw-storefront | override</c>. Null on every other brand, whose
    /// status is the liveness ledger's and has no single basis to name.
    /// </summary>
    public string? StatusBasis { get; init; }
    /// <summary>
    /// <c>YYYY-MM-DD</c>: when the evidence behind <see cref="Status"/> took effect (the withdrawal,
    /// the last storefront sighting). Omitted when unknown; null wherever StatusBasis is.
    /// </summary>
    public string? StatusDate { get; init; }
    /// <summary>Volatile purchasability: in_stock | out_of_stock | pre_order | limited | unknown.</summary>
    public required string Availability { get; init; }
    /// <summary>
    /// WHETHER THE MANUFACTURER SELLS THIS POT ON ITS OWN. `null` -- the overwhelming default --
    /// means no source said, which is a different claim from "yes". `false` means a source stated
    /// the paint exists ONLY inside a boxed set.
    ///
    /// Deliberately NOT a `status` or `availability` value, for the reason `supersedes` gives a few
    /// lines down: those are free strings every consumer filters on, and a new value in them would
    /// silently drop exactly the records this exists to keep reachable. A sibling field is additive
    /// -- a consumer that has never heard of it behaves as before.
    ///
    /// The record it was added for is ak-interactive AK17082 "Wolf Blue Grey", which Warlord's own
    /// listing for the Winter Blue Soldiers set spells out: "Special color only for this set - not
    /// sold separately." Without this field the catalog would publish it as `current` / `unknown`,
    /// i.e. indistinguishable from a pot you can walk in and buy -- which is worse than silence for
    /// the one person most likely to look it up, somebody holding the bottle and reading the label.
    ///
    /// NOTHING WRITES `true`, deliberately. No source states the positive; a listed product's
    /// separate availability is implied by its having a page, and stamping `true` on all 8,461
    /// records (measured 2026-08-11; exactly one of them, AK17082, states anything at all) would
    /// assert a fact no source states -- the same argument set-member `quantity` loses on. `true`
    /// is reserved for a source that ever says it in words.
    /// </summary>
    public bool? SoldSeparately { get; init; }

    /// <summary>
    /// This product HAS no colour: a mixing medium, thinner, varnish, sealer, flow improver,
    /// retarder or cleaner. A sibling field for the same reason <see cref="SoldSeparately"/> is
    /// one -- a consumer that has never heard of it behaves exactly as before.
    ///
    /// IT EXISTS BECAUSE AN EMPTY HEX ALREADY MEANS SOMETHING ELSE. `hex: ""` is the pipeline's
    /// word for "colour not yet known": <see cref="Enrichment.SwatchApplier"/> fills exactly those
    /// records from the next chart pass, and the publisher omits the key so a consumer reads it as
    /// absent rather than as black. Measured 2026-08-13 across the archive: of 391 hexless records
    /// only 68 are utility products -- the other 323 are ordinary colours awaiting extraction. So
    /// blanking a varnish says "come back and fill this in", which is the opposite of the truth,
    /// and the next chart pass duly does.
    ///
    /// The alternative the archive actually used was worse: 94 of 145 such records carried a
    /// STAND-IN, 48 of them exactly #FFFFFF and 92 of 94 neutral to within 12 per channel. Those
    /// are not colours, and nothing downstream could tell. They entered the equivalence graph as
    /// real ones -- <see cref="Equivalence.EquivalenceFinder"/> admits any non-empty hex -- so
    /// data/paints/equivalences.yaml published a clear brush-on sealer as a deltaE 0 `close` match
    /// for five white paints, 310 such rows in total, with 25 utility names appearing 216 times as
    /// the TARGET of somebody else's colour match.
    ///
    /// So the field is an assertion, and the hex is its consequence: `colourless: true` clears the
    /// hex and zeroes R/G/B in <see cref="Enrichment.OverrideApplier"/>, which runs after the
    /// swatch pass and therefore also undoes any fill that pass made. `null` means unstated, as
    /// with SoldSeparately; nothing writes `false`.
    /// </summary>
    public bool? Colourless { get; init; }

    /// <summary>
    /// WHAT THE PRODUCT IS FOR. `category` is the constant `paint` for everything a maker's
    /// chart lists -- colour or not, since 2026-09-02 -- so this is the key that tells a varnish
    /// from a colour: `colour` (deposits colour; the finer grain stays in <see cref="PaintDetails.Type"/>
    /// and <see cref="PaintDetails.Finish"/>), `primer`, `varnish`, `medium`, `cleaner`,
    /// `texture`, `pigment`, and the hobby-hardware values a chart should never list but a
    /// harvest can (`applicator`, `tool`, `basing`, `build`). The closed vocabulary lives in
    /// <see cref="Enrichment.RoleClassifier"/>, which derives the value from brand, range and
    /// name every run; a `role:` line in overrides.yaml outranks it per record.
    ///
    /// Sits beside <see cref="Colourless"/> because the two are one fact stated twice: a varnish,
    /// medium or cleaner HAS no colour, so a record carrying one of those roles must carry the
    /// flag, and a flagged record cannot be a `colour`. <see cref="Enrichment.RoleInvariant"/>
    /// holds that over every record the tool writes and fails the run otherwise -- the flag is
    /// what keeps the record out of the colour-equivalence graph, the role is what says why.
    ///
    /// Nullable in the type only because the working shape cannot promise a value before the
    /// classifier has run; every archived record carries one, and the invariant treats a missing
    /// role as a violation. A sibling field for the reason <see cref="SoldSeparately"/> is one:
    /// a consumer that has never heard of it behaves as before.
    /// </summary>
    public string? Role { get; init; }

    /// <summary>Write-once, immutable.</summary>
    public string? FirstSeen { get; init; }
    /// <summary>
    /// <c>YYYY-MM-DD</c> the manufacturer put this release on sale, from its own evidence (the
    /// earliest trade-register insert of any of its SKUs). Not <see cref="FirstSeen"/>, which is
    /// when this archive first saw the record; omitted when no evidence dates it.
    /// </summary>
    public string? Introduced { get; init; }
    /// <summary>
    /// The roster's key for ONE RELEASE of a colour (a brand label, range and pot size), e.g.
    /// <c>gw:29-67/contrast/18ml</c>. Archive-only: it ties the record to its roster row and is
    /// never published.
    /// </summary>
    public string? ReleaseKey { get; init; }
    /// <summary>
    /// The manufacturer's identity of the COLOUR across its releases, e.g. GW's SSC <c>gw:29-67</c>:
    /// every release of Baal Red, under either brand label and in any pot size, shares it. Published,
    /// so a consumer can tell that two records are one paint.
    /// </summary>
    public string? Lineage { get; init; }
    /// <summary>
    /// Earlier spellings of <see cref="Name"/> for this same release (a name-only rename is not a
    /// new release). Null, never empty, while there are none.
    /// </summary>
    public List<string>? FormerNames { get; init; }
    /// <summary>
    /// Ids of records that were folded into this one, all of them in the brand's
    /// <see cref="BrandArchive.RetiredIds"/>. Published, so a consumer that stored one finds the
    /// paint again. Written from overrides.yaml <c>formerIds:</c> on every run
    /// (<see cref="Reconcile.FormerIds"/>). Null, never empty, while there are none.
    /// </summary>
    public List<string>? FormerIds { get; init; }
    public string? ProductCode { get; init; }
    public string? Ean { get; init; }
    /// <summary>
    /// Further barcodes the SAME paint is sold under beyond the primary <see cref="Ean"/>, so a
    /// scan of any of them still identifies this paint. Today these are concurrent REGIONAL trade
    /// variants (e.g. a spray sold as both an R/O-Europe and a UK/ROW SKU with one shared SSC
    /// code), NOT retired barcodes -- do not present them as superseded. Null (never an empty
    /// list) when there is only one barcode, so the key is omitted from the archive YAML.
    ///
    /// Declared as <c>List</c>, not <c>IReadOnlyList</c>: YamlDotNet SERIALIZES a read-only list
    /// happily but has no node deserializer for one, so the archive wrote a shape it could not read
    /// back. That is invisible until a record actually gains the key -- which happened the first
    /// time the bridge matched the 9 regional spray pairs, and the very next load of
    /// citadel-colour.yaml then died with "No node deserializer was able to deserialize the node
    /// into type IReadOnlyList&lt;String&gt;" at the first `additionalEans` entry. Any list property
    /// added to this archival record must be round-trip tested, not just written.
    /// </summary>
    public List<string>? AdditionalEans { get; init; }
    /// <summary>
    /// The trade codes this release has been sold under -- regional variants and re-codes of the
    /// SAME pot, which is why they are history on one record rather than records of their own.
    /// Sorted by code; null, never empty, when the brand has no SKU evidence. Every SKU barcode is
    /// also in <see cref="Ean"/> or <see cref="AdditionalEans"/>, the two fields barcode lookups
    /// read.
    /// </summary>
    public List<PaintSku>? Skus { get; init; }
    public string? ImageUrl { get; init; }
    /// <summary>
    /// Manufacturer list price per currency, from a harvest bridge or a hand override. Note that
    /// <see cref="Availability"/> deliberately does NOT come from the same evidence: trade sheets
    /// carry no stock signal, and one paint identity spans several retail SKUs with different stock.
    /// </summary>
    public decimal? PriceGbp { get; init; }
    public decimal? PriceUsd { get; init; }
    public decimal? PriceEur { get; init; }
    public decimal? PriceCad { get; init; }
    /// <summary>
    /// Archival lineage between two releases of the same colour (a reformulation moved into another
    /// range, a pot resize, a relabel under a new brand). BOTH records are kept: the retired one
    /// keeps its own set/volume/code and points forward with <see cref="SupersededBy"/>, the
    /// replacement lists its predecessors in <see cref="Supersedes"/>. Mirrors ProductRecord: the
    /// relation is deliberately NOT encoded in <see cref="Status"/>, which every consumer filters on
    /// and would hide exactly the archival record this keeps reachable.
    ///
    /// The values are paint IDS (<c>brand-slug/paint-slug</c>) and nothing else, possibly of another
    /// brand -- a Citadel Colour pot is superseded by its Warhammer Colour relabel.
    /// <see cref="Reconcile.LineageLinker"/> writes them, resolving the same-brand
    /// <c>{Name}|{Set}</c> an overrides.yaml declaration may name a successor by. That form is never
    /// written: <see cref="Reconcile.LineageInvariant"/> and the publisher both refuse it as a
    /// broken link.
    /// </summary>
    public List<string>? Supersedes { get; init; }
    public string? SupersededBy { get; init; }
    public required PaintDetails Details { get; init; }
}

/// <summary>Paint-specific color/physical fields (the category extension block).</summary>
public record PaintDetails
{
    public required string Set { get; init; }
    public required int R { get; init; }
    public required int G { get; init; }
    public required int B { get; init; }
    public required string Hex { get; init; }
    /// <summary>
    /// WHERE <see cref="Hex"/> CAME FROM, when the tool knows: <c>gw-tile</c> or <c>svg-fill</c>
    /// (measured from the manufacturer's storefront tile by gen_paint_swatches.py: our own fill),
    /// <c>chart</c> (any other swatch chart the generator read), or <c>override</c> (a hand-set hex
    /// in overrides.yaml). Null when nothing recorded it -- unknown, never guessed: an upstream
    /// Arcturus hex states no basis. The swatch generator reads it to tell its own earlier fills
    /// from the reference hexes it calibrates against, so the closed vocabulary is shared with
    /// gen_paint_swatches.py (<see cref="HexBases"/>).
    /// </summary>
    public string? HexBasis { get; init; }
    /// <summary>
    /// The colour as a gradient, for a paint the manufacturer shows as one (a Contrast or Shade
    /// tile): stops along one axis of the swatch. <see cref="Hex"/> stays the single
    /// representative colour that equivalence matching reads.
    /// </summary>
    public PaintGradient? Gradient { get; init; }
    /// <summary>The manufacturer's colour family for the paint (GW's <c>Red</c>, <c>Blue</c>, ...).</summary>
    public string? ColourFamily { get; init; }
    /// <summary>
    /// The manufacturer's named group of graded tones this paint belongs to (a Tone Pro colour
    /// group); <see cref="Tone"/> places it within the group.
    /// </summary>
    public string? ColourGroup { get; init; }
    /// <summary>Position within <see cref="ColourGroup"/>: 1 is the darkest (Tone Pro runs 1-5).</summary>
    public int? Tone { get; init; }
    public int? VolumeMl { get; init; }
    /// <summary>
    /// NET CONTENTS in grams, for the products sold by mass rather than by volume -- not the
    /// gross shipping weight, which the Shopify evidence carries on 1,843 observations and which
    /// must never feed this. A sibling of <see cref="VolumeMl"/> in the style of the four
    /// <c>price*</c> scalars above: the unit is in the name, both may be stated, and a consumer
    /// that ignores this field behaves exactly as it did before it existed. <c>int</c> because
    /// every mass observed anywhere in this repo is integral (250 gr, 400 g, 15 g) and
    /// <see cref="VolumeMl"/> is already <c>int</c>; widening later is additive.
    ///
    /// Measured 2026-08-06: 2 of 8,547 committed records are sold by mass (Green Stuff World
    /// `Foam Primer and Coat - Black/Grey 250gr`). That is the whole population, not a sample --
    /// hobby pigments, weathering powders and basing sands are sold by JAR VOLUME in this corpus:
    /// re-measured 2026-08-07 over all 21 brand files, 283 records match pigment/powder/paste/
    /// putty/sand/glue in their set OR their name, 217 of them state a volume and ZERO state a
    /// mass. (An earlier draft of this comment said "317 records: 3 state a volume", which was
    /// wrong by roughly seventyfold AND inverted the fact it was quoting -- these records
    /// overwhelmingly DO carry a volume, which is the whole point.) The field exists because the
    /// write path could not say "no volume", not because a large repair was waiting.
    /// </summary>
    public int? WeightG { get; init; }
    /// <summary>Bottle type (dropper | pot | spray | ...). Was the legacy `packaging` field.</summary>
    public string? Container { get; init; }
    public string? Type { get; init; }
    public string? Finish { get; init; }
}

/// <summary>
/// The closed vocabulary of <see cref="PaintDetails.HexBasis"/>. gen_paint_swatches.py stops on any
/// other value, so a new basis is added there (OWN_FILL_BASES or REFERENCE_BASES) in the same change.
/// </summary>
public static class HexBases
{
    /// <summary>A flat or calibrated gradient sample of a GW storefront tile (our own fill).</summary>
    public const string GwTile = "gw-tile";
    /// <summary>The declared fill of a GW SVG tile (our own fill).</summary>
    public const string SvgFill = "svg-fill";
    /// <summary>Any other swatch chart the generator read (a reference).</summary>
    public const string Chart = "chart";
    /// <summary>A hex set by hand in overrides.yaml (a reference).</summary>
    public const string Override = "override";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>(StringComparer.Ordinal) { GwTile, SvgFill, Chart, Override };
}

/// <summary>One trade code a release is sold under. See <see cref="PaintRecord.Skus"/>.</summary>
public record PaintSku
{
    public required string Code { get; init; }
    public string? Ean { get; init; }
    /// <summary>
    /// The trade region of a regionally split code (<c>ROW</c>, <c>JUC</c>, <c>ROE</c>); omitted for
    /// a code sold everywhere.
    /// </summary>
    public string? Region { get; init; }
    /// <summary><c>YYYY-MM-DD</c> the code first went on sale, from the manufacturer's register.</summary>
    public string? Introduced { get; init; }
    /// <summary><c>YYYY-MM-DD</c> the code was withdrawn or re-coded away.</summary>
    public string? Withdrawn { get; init; }
}

/// <summary>A colour gradient along one axis of a swatch. See <see cref="PaintDetails.Gradient"/>.</summary>
public record PaintGradient
{
    /// <summary><c>horizontal | vertical</c>.</summary>
    public required string Axis { get; init; }
    /// <summary>At least two, in increasing <see cref="GradientStop.Pos"/>.</summary>
    public required List<GradientStop> Stops { get; init; }
}

/// <summary>One stop of a <see cref="PaintGradient"/>.</summary>
public record GradientStop
{
    /// <summary>Position along the axis, 0 to 1, rounded to 3 decimal places by whoever measures it.</summary>
    public required double Pos { get; init; }
    /// <summary><c>#rrggbb</c>.</summary>
    public required string Hex { get; init; }
}

/// <summary>Per-brand archival file envelope. No derived counts (recomputed at publish).</summary>
public record BrandArchive
{
    public required string Brand { get; init; }
    public required string BrandSlug { get; init; }
    /// <summary>
    /// <c>former</c> for a brand label the manufacturer has retired, null for a current one. A
    /// former brand keeps its records and their ids: they are the archive of what was sold under
    /// that label.
    /// </summary>
    public string? Status { get; init; }
    /// <summary><c>YYYY-MM-DD</c> the label was retired. Set exactly when <see cref="Status"/> is <c>former</c>.</summary>
    public string? RenamedOn { get; init; }
    /// <summary>
    /// The slug of the brand that replaced this one. Set exactly when <see cref="Status"/> is
    /// <c>former</c>; the successor's predecessors are derived from it, never stored.
    /// </summary>
    public string? SucceededBy { get; init; }
    public string Source { get; init; } = "Arcturus5404/miniature-paints";
    public string License { get; init; } = "MIT";
    /// <summary>
    /// Ids of records that LEFT this archive (a <c>retract:</c>, two records folded into one),
    /// sorted and distinct, never pruned. A published id that now 404s must never come back
    /// naming a different paint, so the minting rule counts every id here as taken. Null (the key
    /// omitted) while nothing has left.
    /// </summary>
    public List<string>? RetiredIds { get; init; }
    public required List<PaintRecord> Paints { get; init; }
}
