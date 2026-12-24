namespace WarHub.PaintCatalog.Tool.Models;

/// <summary>
/// Represents a single paint in the catalog.
/// </summary>
public record Paint
{
    public required string Name { get; init; }
    /// <summary>
    /// What the source calls this paint, once <see cref="Enrichment.OverrideApplier.CorrectIdentities"/>
    /// has given it its corrected name, set and code: the name an overrides.yaml key goes by. Null on a
    /// paint that step never saw, an archived record above all. It is never written.
    /// </summary>
    internal (string Name, string Set, string? ProductCode)? SourceIdentity { get; init; }

    /// <summary>
    /// See PaintRecord.Id. No source produces one: it rides on this shape only so an archived
    /// record survives the working-shape round trip (OverrideApplier.ApplyToArchived) with its
    /// stored id intact.
    /// </summary>
    public string? Id { get; init; }

    // ---- ARCHIVAL FIELDS. Every PaintRecord field has a home here, so the record -> working shape
    // -> record round trip that OverrideApplier.ApplyToArchived runs on every unseen and
    // archive-only record, every run, loses nothing (PaintRecordMapperTests proves it by
    // reflection). A field missing from this shape was silently erased from those records. The
    // classic sources produce none of these; each is documented on PaintRecord.

    /// <summary>Constant "paint" for this catalog.</summary>
    public string Category { get; init; } = "paint";
    /// <summary>
    /// The archived lifecycle value; null on a fresh paint, whose status a source states only
    /// through <see cref="IsDiscontinued"/>. See PaintRecordMapper.ToRecord for how they combine.
    /// </summary>
    public string? Status { get; init; }
    public string? StatusBasis { get; init; }
    public string? StatusDate { get; init; }
    /// <summary>The archived availability; null on a fresh paint (see <see cref="Status"/>).</summary>
    public string? Availability { get; init; }
    /// <summary>Stamped by the reconciler on insert; never set by a source.</summary>
    public string? FirstSeen { get; init; }
    public string? Introduced { get; init; }
    public string? ReleaseKey { get; init; }
    public string? Lineage { get; init; }
    public List<string>? FormerNames { get; init; }
    /// <summary>Retired ids of records folded into this one; see <see cref="PaintRecord.FormerIds"/>.</summary>
    public List<string>? FormerIds { get; init; }
    public List<PaintSku>? Skus { get; init; }
    public PaintGradient? Gradient { get; init; }
    public string? ColourFamily { get; init; }
    public string? ColourGroup { get; init; }
    public int? Tone { get; init; }
    public string? ProductCode { get; init; }
    public required string Set { get; init; }
    public required int R { get; init; }
    public required int G { get; init; }
    public required int B { get; init; }
    public required string Hex { get; init; }
    /// <summary>
    /// See PaintRecord's Details.HexBasis -- where <see cref="Hex"/> came from, when the tool knows
    /// (<see cref="HexBases"/>). Written by the step that sets the hex (SwatchApplier, an override,
    /// relabel colour sharing) and null wherever the hex came with the source row.
    /// </summary>
    public string? HexBasis { get; init; }
    public int? VolumeMl { get; init; }
    /// <summary>
    /// NET CONTENTS in grams, for a product sold by mass rather than by volume. Sibling of
    /// <see cref="VolumeMl"/>, never a replacement: a record may state either, both (a pigment
    /// weighed into a jar of known size) or neither. See <see cref="NetContents"/> for the merge
    /// rule and for why the Shopify `hints.grams` shipping weight must never feed it.
    /// </summary>
    public int? WeightG { get; init; }
    public string? Packaging { get; init; }
    public string? Ean { get; init; }
    /// <summary>Extra barcodes the same paint is sold under (regional variants). See PaintRecord.</summary>
    public List<string>? AdditionalEans { get; init; }
    public bool IsDiscontinued { get; init; }
    /// <summary>See PaintRecord.SoldSeparately -- null means unstated, false means set-exclusive.</summary>
    public bool? SoldSeparately { get; init; }

    /// <summary>See PaintRecord.Colourless -- true means the product has no colour at all
    /// (medium/thinner/varnish); null means unstated. Nothing writes false.</summary>
    public bool? Colourless { get; init; }

    /// <summary>
    /// See PaintRecord.Role -- WHAT THE PRODUCT IS FOR, from the closed vocabulary in
    /// <see cref="Enrichment.RoleClassifier"/>. Derived every run from brand, range and name, or
    /// declared by a `role:` override; null only before the classifier has run.
    /// </summary>
    public string? Role { get; init; }

    /// <summary>
    /// Paint type derived from brand and set classification.
    /// Examples: "Base", "Layer", "Shade", "Contrast", "Dry", "Air",
    /// "Technical", "Wash", "Speedpaint", "Glaze", "Standard".
    /// </summary>
    public string? Type { get; init; }

    /// <summary>
    /// Paint finish derived from set name and paint name patterns.
    /// Values: "Matte", "Metallic", "Gloss", "Satin".
    /// </summary>
    public string? Finish { get; init; }

    /// <summary>
    /// URL to product/swatch image from manufacturer or retailer.
    /// </summary>
    public string? ImageUrl { get; init; }

    /// <summary>Manufacturer list price per currency. See PaintRecord for why availability does NOT follow.</summary>
    public decimal? PriceGbp { get; init; }
    public decimal? PriceUsd { get; init; }
    public decimal? PriceEur { get; init; }
    public decimal? PriceCad { get; init; }

    /// <summary>
    /// The paint that REPLACED this one, the single declared direction: a paint id in every archive
    /// (see PaintRecord.SupersededBy). An overrides.yaml declaration may name the successor by its
    /// same-brand <c>{Name}|{Set}</c> instead, which stands here only until
    /// <see cref="Reconcile.LineageLinker"/> resolves it to the id, before anything is written.
    /// </summary>
    public string? SupersededBy { get; init; }

    /// <summary>
    /// The paints this one replaced, by id. DERIVED from the forward links by
    /// <see cref="Reconcile.LineageLinker"/> once every brand is final, never hand-written, and
    /// checked with the other direction by <see cref="Reconcile.LineageInvariant"/> before anything
    /// is written.
    /// </summary>
    public List<string>? Supersedes { get; init; }
}
