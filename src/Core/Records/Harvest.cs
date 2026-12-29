using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>
/// <c>paints/harvest/&lt;slug&gt;.yaml</c>, under the brand's slug: what makers, shops and printed lists say about the
/// paints of a brand.
/// </summary>
public sealed record HarvestFile
{
    /// <summary>By <c>Name|Set</c>, or <c>Name|Set|Code</c> where several paints share both.</summary>
    public IReadOnlyDictionary<string, Enrichment> Enrich { get; init; } = ReadOnlyDictionary<string, Enrichment>.Empty;
    /// <summary>In the file only those of which the maker's printed list does not say it all.</summary>
    public IReadOnlyList<Addition> Additions { get; init; } = [];
    public IReadOnlyList<Candidate> Candidates { get; init; } = [];
}

/// <summary>What is known about a paint the archive has.</summary>
public sealed record Enrichment
{
    public string? Sku { get; init; }
    public Status? Status { get; init; }
    public string? SourceUrl { get; init; }
    public string? Source { get; init; }
    public string? ImageUrl { get; init; }
    public int? VolumeMl { get; init; }
    public int? WeightG { get; init; }
    public Container? Container { get; init; }
    public decimal? PriceGbp { get; init; }
    public decimal? PriceUsd { get; init; }
    public decimal? PriceEur { get; init; }
    /// <summary>The first day on which the maker is known to have asked this price.</summary>
    public DateOnly? PriceDate { get; init; }
    public string? Ean { get; init; }
    /// <summary>Who states the barcode, where that is not <see cref="Source"/>.</summary>
    public string? EanFrom { get; init; }
    public IReadOnlyList<string> AdditionalEans { get; init; } = [];
    public string? ItemNumber { get; init; }
    public string? Type { get; init; }
    public string? Finish { get; init; }
    public bool? Metallic { get; init; }
    public Opacity? Opacity { get; init; }
    public string? SupersededBy { get; init; }
}

/// <summary>A paint that only this evidence names.</summary>
public sealed record Addition
{
    public required string Name { get; init; }
    public required string Set { get; init; }
    public string? ProductCode { get; init; }
    public Status? Status { get; init; }
    public required string SourceUrl { get; init; }
    public required string Source { get; init; }
    public string? ImageUrl { get; init; }
    public int? VolumeMl { get; init; }
    public int? WeightG { get; init; }
    public Container? Container { get; init; }
    public decimal? PriceGbp { get; init; }
    public decimal? PriceUsd { get; init; }
    public decimal? PriceEur { get; init; }
    public DateOnly? PriceDate { get; init; }
    public string? Ean { get; init; }
    public string? EanFrom { get; init; }
    public IReadOnlyList<string> AdditionalEans { get; init; } = [];
    public string? ItemNumber { get; init; }
    public IReadOnlyList<string> AdditionalItemNumbers { get; init; } = [];
    public string? Type { get; init; }
    public string? Finish { get; init; }
    public bool? Metallic { get; init; }
    public Opacity? Opacity { get; init; }
    public bool? SoldSeparately { get; init; }
    public string? SupersededBy { get; init; }
    public StatedBy? StatedBy { get; init; }
    /// <summary>The maker's printed list says all of it, so the file leaves it out.</summary>
    [JsonIgnore]
    public bool IsAsListed { get; init; }
    /// <summary>From the list too: <see cref="PrintedRange.NumbersReused"/>.</summary>
    [JsonIgnore]
    public bool IsNumberReused { get; init; }
}

/// <summary>A row that became no paint, and why, for a person to look at.</summary>
public sealed record Candidate
{
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string? Name { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string? Sku { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string? Url { get; init; }
    public required string Source { get; init; }
    public required string Reason { get; init; }
}
