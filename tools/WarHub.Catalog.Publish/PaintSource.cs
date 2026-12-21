namespace WarHub.Catalog.Publish;

// Local read-models for the new nested paint brand-archive YAML (data/paints/brands/*.yaml).
// The publisher owns its read contract; these decouple it from the paint tool's model and
// avoid a name clash with the publisher's own output PaintRecord.
internal sealed class BrandFile
{
    public string Brand { get; set; } = "";
    public string BrandSlug { get; set; } = "";
    /// <summary>`former` for a retired brand label, null for a current one. PaintBuilder
    /// validates it with <see cref="RenamedOn"/> and <see cref="SucceededBy"/>.</summary>
    public string? Status { get; set; }
    public string? RenamedOn { get; set; }
    /// <summary>The successor brand's slug; its `predecessors` are derived from this.</summary>
    public string? SucceededBy { get; set; }
    public string Source { get; set; } = "";
    public string License { get; set; } = "";
    public List<PaintYaml> Paints { get; set; } = [];
}

internal sealed class PaintYaml
{
    public string Name { get; set; } = "";
    /// <summary>The paint's id, stored by the paint tool and published verbatim. PaintBuilder
    /// refuses a record without one rather than inventing it: an id minted here would exist in no
    /// archive, so the next publish could hand it to a different paint.</summary>
    public string? Id { get; set; }
    public string Category { get; set; } = "";
    public string Status { get; set; } = "";
    /// <summary>What decided <see cref="Status"/> (a GW roster brand only); see the schema enum.</summary>
    public string? StatusBasis { get; set; }
    public string? StatusDate { get; set; }
    public string? Introduced { get; set; }
    /// <summary>The manufacturer's identity of the colour across its releases (GW's SSC).
    /// `releaseKey`, the archive's key for one release, is deliberately not bound: it is
    /// archive-only and never published.</summary>
    public string? Lineage { get; set; }
    public List<string>? FormerNames { get; set; }
    public string Availability { get; set; } = "";
    /// <summary>`false` when a source states the pot is only sold inside a set; null unstated.
    /// Nullable on purpose -- a non-nullable bool would read an absent key as `false`, turning
    /// 8,460 silences (of 8,461 committed records, measured 2026-08-11) into an assertion that
    /// nothing is sold on its own.</summary>
    public bool? SoldSeparately { get; set; }
    /// <summary>`true` when the product has no colour at all (medium/thinner/varnish); null
    /// unstated. Nullable for the same reason as SoldSeparately above.</summary>
    public bool? Colourless { get; set; }
    /// <summary>What the product is FOR: colour | primer | varnish | medium | cleaner | texture |
    /// pigment | applicator | tool | basing | build. The paint tool stamps one on every archived
    /// record and refuses to write an archive that lacks one; nullable here only because this is
    /// a read shape and a hand-written fixture may omit it.</summary>
    public string? Role { get; set; }
    public string? FirstSeen { get; set; }
    public string? ProductCode { get; set; }
    public string? Ean { get; set; }
    public List<string>? AdditionalEans { get; set; }
    public List<PaintSkuYaml>? Skus { get; set; }
    public string? ImageUrl { get; set; }
    public decimal? PriceGbp { get; set; }
    public decimal? PriceUsd { get; set; }
    public decimal? PriceEur { get; set; }
    public decimal? PriceCad { get; set; }
    // Archival lineage: paint ids (`brand-slug/paint-slug`), possibly of another brand. A value
    // with a '|' in it is the transitional same-brand `{Name}|{Set}` key the paint tool still
    // writes for an overrides.yaml declaration. PaintBuilder resolves both to published ids and
    // fails the build on anything that names no paint, names several, or disagrees with the
    // other direction, so the catalog never publishes a dangling or one-sided link.
    public List<string>? Supersedes { get; set; }
    public string? SupersededBy { get; set; }
    public PaintDetailsYaml Details { get; set; } = new();
}

internal sealed class PaintDetailsYaml
{
    public string Set { get; set; } = "";
    public int R { get; set; }
    public int G { get; set; }
    public int B { get; set; }
    public string Hex { get; set; } = "";
    /// <summary>Where <see cref="Hex"/> came from when the paint tool knows (gw-tile | svg-fill |
    /// chart | override); PaintBuilder publishes it beside the hex it describes.</summary>
    public string? HexBasis { get; set; }
    public PaintGradientYaml? Gradient { get; set; }
    public string? ColourFamily { get; set; }
    public string? ColourGroup { get; set; }
    public int? Tone { get; set; }
    public int? VolumeMl { get; set; }
    /// <summary>Net contents in grams; sibling of <see cref="VolumeMl"/>, never a replacement.</summary>
    public int? WeightG { get; set; }
    public string? Container { get; set; }
    public string? Type { get; set; }
    public string? Finish { get; set; }
}

internal sealed class PaintSkuYaml
{
    public string Code { get; set; } = "";
    public string? Ean { get; set; }
    public string? Region { get; set; }
    public string? Introduced { get; set; }
    public string? Withdrawn { get; set; }
}

internal sealed class PaintGradientYaml
{
    public string Axis { get; set; } = "";
    public List<GradientStopYaml> Stops { get; set; } = [];
}

internal sealed class GradientStopYaml
{
    public double Pos { get; set; }
    public string Hex { get; set; } = "";
}
