using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>
/// <c>review/supersession-proposals.yaml</c>: products that Games Workshop's registers say were replaced. A person copies
/// what is ready into <c>matches.yaml</c>.
/// </summary>
public sealed record ProposalsFile
{
    /// <summary>By bucket, how many.</summary>
    public required IReadOnlyDictionary<string, int> Summary { get; init; }
    /// <summary>By the id of the retired product, that of the surviving one.</summary>
    public required IReadOnlyDictionary<string, string> ReadyToPromote { get; init; }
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
