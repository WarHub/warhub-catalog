using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>
/// What one source says about one item: a line of <c>evidence/products/&lt;source&gt;/observations.jsonl</c>, where it stands as
/// <see cref="EvidenceFile"/> says. Values are the site's own; nothing in them is corrected.
/// </summary>
public sealed record Observation
{
    /// <summary><c>&lt;source&gt;:&lt;the site's own id&gt;</c>. The file names only the id.</summary>
    [JsonPropertyName("id")]
    public required string Key { get; init; }
    public required string Name { get; init; }
    public string? Manufacturer { get; init; }
    public string? Sku { get; init; }
    public string? Ean { get; init; }
    public string? Availability { get; init; }
    public decimal? PriceGbp { get; init; }
    public decimal? PriceUsd { get; init; }
    public decimal? PriceEur { get; init; }
    public decimal? PriceCad { get; init; }
    /// <summary>Since when the site asks these prices, where that is later than <see cref="FirstSeen"/>.</summary>
    public DateOnly? PriceSince { get; init; }
    public string? Url { get; init; }
    public string? ImageUrl { get; init; }
    public Hints Hints { get; init; } = new();
    /// <summary>The item was read from an archived copy of the site, so it says nothing about today.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Archived { get; init; }
    public string? Extractor { get; init; }
    public required DateOnly FirstSeen { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public DateOnly LastSeen { get; init; }
    /// <summary>How many full readings of the source in a row did not find it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int MissStreak { get; init; }

    [JsonIgnore]
    public string SourceId => Key[..Key.IndexOf(':', StringComparison.Ordinal)];

    /// <summary>What the site itself calls it.</summary>
    [JsonIgnore]
    public string ItemId => Key[(Key.IndexOf(':', StringComparison.Ordinal) + 1)..];
}
