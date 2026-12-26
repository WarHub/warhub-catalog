using System.Text.Json;
using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>
/// What one source says about one item: a line of <c>evidence/products/&lt;source&gt;/observations.jsonl</c>. Values are the
/// site's own; nothing in them is corrected.
/// </summary>
public sealed record Observation : IJsonOnDeserialized
{
    /// <summary>The item was read from an archived copy of the site, so it says nothing about today.</summary>
    public required bool Archived { get; init; }
    public string? Availability { get; init; }
    public string? Ean { get; init; }
    public required string Extractor { get; init; }
    public required DateOnly FirstSeen { get; init; }
    public Hints Hints { get; init; } = new();
    public string? ImageUrl { get; init; }
    /// <summary><c>&lt;source&gt;:&lt;the site's own id&gt;</c>.</summary>
    public required string Key { get; init; }
    public required DateOnly LastSeen { get; init; }
    public string? Manufacturer { get; init; }
    /// <summary>How many full readings of the source in a row did not find it.</summary>
    public required int MissStreak { get; init; }
    public required string Name { get; init; }
    public decimal? PriceCad { get; init; }
    public decimal? PriceEur { get; init; }
    public decimal? PriceGbp { get; init; }
    public decimal? PriceUsd { get; init; }
    public string? Sku { get; init; }
    public string? Url { get; init; }

    [JsonIgnore]
    public string SourceId => Key[..Key.IndexOf(':', StringComparison.Ordinal)];

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Key.IndexOf(':', StringComparison.Ordinal) < 1) throw new JsonException($"the key '{Key}' does not begin with a source and a colon");
    }
}
