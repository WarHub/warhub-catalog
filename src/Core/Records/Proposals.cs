using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>
/// <c>review/supersession-proposals.yaml</c>: what Games Workshop's registers say of changed codes, and what
/// <c>warhub products</c> makes of it.
/// </summary>
public sealed record ProposalsFile
{
    /// <summary>By bucket, how many.</summary>
    public required IReadOnlyDictionary<string, int> Summary { get; init; }
    /// <summary>The links that the products have from here: by the id of the retired one, that of the surviving one.</summary>
    public required IReadOnlyDictionary<string, string> Taken { get; init; }
    public required IReadOnlyList<Proposal> Proposals { get; init; }
}

public sealed record Proposal
{
    public required string Bucket { get; init; }
    public required string Manufacturer { get; init; }
    public required string RetiredCode { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public required string? RetiredEan { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public required string? RetiredSsc { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public required string? SurvivingSsc { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public required string? RetiredEntity { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public required string? SurvivingEntity { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public required string? SurvivingCode { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public required string? SurvivingName { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public required string? SurvivingEan { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public required string? ChangedOn { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public required string? AssertedBy { get; init; }
}
