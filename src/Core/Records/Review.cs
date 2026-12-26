using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>What a stage has to say to people beside its result. Nothing here stops a run.</summary>
public sealed class Review
{
    /// <summary>What a person has to decide: <c>review/conflicts.yaml</c>.</summary>
    public List<Remark> Conflicts { get; } = [];
    /// <summary>What was put elsewhere than the source has it: <c>review/rehomed.yaml</c>.</summary>
    public List<Remark> Rehomed { get; } = [];
    /// <summary>What is worth knowing about a file of ours, such as a decision that names nothing.</summary>
    public List<Problem> Notices { get; } = [];
}

public sealed record ConflictsFile(IReadOnlyList<Remark> Conflicts);

public sealed record RehomedFile(IReadOnlyList<Remark> Rehomed);

/// <summary>One remark. <see cref="Type"/> says what it is about and which of the other values it has.</summary>
public sealed record Remark
{
    public required string Type { get; init; }
    public string? Source { get; init; }
    public string? Entity { get; init; }
    public string? Key { get; init; }
    public string? Page { get; init; }
    public string? Sku { get; init; }
    public string? Name { get; init; }
    public string? Shelf { get; init; }
    public string? Maker { get; init; }
    public string? Url { get; init; }
    public string? Ean { get; init; }
    [JsonPropertyName("listed_code")]
    public string? ListedCode { get; init; }
    [JsonPropertyName("barcode_code")]
    public string? BarcodeCode { get; init; }
    public string? Manufacturer { get; init; }
    public string? Bundle { get; init; }
    public string? Component { get; init; }
    public string? Retired { get; init; }
    public string? Surviving { get; init; }
    public string? Alias { get; init; }
    public string? Canonical { get; init; }
    public string? Target { get; init; }
    public string? Chosen { get; init; }
    public IReadOnlyList<string>? Codes { get; init; }
    public IReadOnlyList<string>? Keys { get; init; }
    public IReadOnlyList<string>? Eans { get; init; }
    public IReadOnlyList<string>? Entities { get; init; }
    public IReadOnlyList<string>? AdditionalIn { get; init; }
    public IReadOnlyList<string>? Candidates { get; init; }
    public IReadOnlyList<string>? Missing { get; init; }
    public IReadOnlyList<StatedBarcode>? Assertions { get; init; }
}

public sealed record StatedBarcode(string Ean, IReadOnlyList<string> Sources);
