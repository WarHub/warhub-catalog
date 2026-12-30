using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>
/// <c>paints/lists/&lt;slug&gt;.yaml</c>, under the brand's slug: a colour list that the maker prints, read by a person. What only
/// others say of its paints stands here too, and <see cref="PrintedRange.StatedBy"/> marks it.
/// </summary>
public sealed record MakerList
{
    /// <summary>What it is called where it is the source of a paint.</summary>
    public required string Source { get; init; }
    public required IReadOnlyList<PrintedList> Lists { get; init; }
    public IReadOnlyList<PrintedRange> Ranges { get; init; } = [];
    /// <summary>By new code, the code it took the place of.</summary>
    public IReadOnlyDictionary<string, string> Replaces { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    /// <summary>Sets that the maker says it no longer makes, and what followed them.</summary>
    [JsonConverter(typeof(Successors))]
    public IReadOnlyDictionary<string, string?> Withdrawn { get; init; } = ReadOnlyDictionary<string, string?>.Empty;
    /// <summary>Sets that the list just does not have any more.</summary>
    [JsonConverter(typeof(Successors))]
    public IReadOnlyDictionary<string, string?> Absent { get; init; } = ReadOnlyDictionary<string, string?>.Empty;
    /// <summary>By set, codes of a present set that the list does not have any more.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> AbsentPaints { get; init; } = ReadOnlyDictionary<string, IReadOnlyList<string>>.Empty;
    /// <summary>By finish, the codes that have it.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Finishes { get; init; } = ReadOnlyDictionary<string, IReadOnlyList<string>>.Empty;

    /// <summary>A list of sets, or a map from each to the set that followed it.</summary>
    private sealed class Successors : JsonConverter<IReadOnlyDictionary<string, string?>>
    {
        public override IReadOnlyDictionary<string, string?> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.StartArray
                ? Json.Part<IReadOnlySet<string>>(ref reader).ToDictionary(set => set, _ => (string?)null, StringComparer.Ordinal)
                : Json.Part<Dictionary<string, string?>>(ref reader);

        public override void Write(Utf8JsonWriter writer, IReadOnlyDictionary<string, string?> sets, JsonSerializerOptions options) =>
            throw new NotSupportedException("people write this file");
    }
}

/// <summary>Where a list was read, and when.</summary>
public sealed record PrintedList
{
    public required string Title { get; init; }
    public required string Url { get; init; }
    public string? Pages { get; init; }
    public string? Page { get; init; }
    public required DateOnly Read { get; init; }
}

public sealed record PrintedRange
{
    public required string Set { get; init; }
    /// <summary>Left out: the maker itself.</summary>
    public StatedBy? StatedBy { get; init; }
    /// <summary>Who states the colours, where that is somebody else.</summary>
    public StatedBy? HexStatedBy { get; init; }
    public string? Url { get; init; }
    public string? Type { get; init; }
    public Status? Status { get; init; }
    public int? VolumeMl { get; init; }
    public int? WeightG { get; init; }
    public Container? Container { get; init; }
    public bool? SoldSeparately { get; init; }
    /// <summary>The maker gave the numbers of these paints to new ones, so a number means one of these only together with its name.</summary>
    public bool NumbersReused { get; init; }
    [JsonConverter(typeof(ByCode))]
    public required IReadOnlyList<PrintedPaint> Paints { get; init; }

    /// <summary>A map from code to paint, or a list where the maker prints no codes.</summary>
    private sealed class ByCode : JsonConverter<IReadOnlyList<PrintedPaint>>
    {
        public override IReadOnlyList<PrintedPaint> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.StartArray
                ? Json.Part<List<PrintedPaint>>(ref reader)
                : [.. Json.Part<IReadOnlyDictionary<string, PrintedPaint>>(ref reader).Select(paint => paint.Value with { Code = paint.Key })];

        public override void Write(Utf8JsonWriter writer, IReadOnlyList<PrintedPaint> paints, JsonSerializerOptions options) =>
            throw new NotSupportedException("people write this file");
    }
}

public sealed record PrintedPaint
{
    [JsonIgnore]
    public string? Code { get; init; }
    public required string Name { get; init; }
    /// <summary>The number on the label, where several ranges have the same numbers and the code is the maker's item number.</summary>
    public string? Number { get; init; }
    /// <summary>The colour, where the maker writes it as a number.</summary>
    public string? Hex { get; init; }
    /// <summary>As with the range, for one paint of it.</summary>
    public StatedBy? StatedBy { get; init; }
    public StatedBy? HexStatedBy { get; init; }
    public string? NameJa { get; init; }
    /// <summary>As a price list prints it. One with a wrong check digit counts for nothing.</summary>
    public string? Barcode { get; init; }
    /// <summary>Those of earlier or later issues of the same paint.</summary>
    public IReadOnlyList<string> OtherBarcodes { get; init; } = [];
    public string? NameZh { get; init; }
    public int? VolumeMl { get; init; }
    public int? WeightG { get; init; }
    public Container? Container { get; init; }
    public string? Type { get; init; }
    public bool? Metallic { get; init; }
    public string? Finish { get; init; }
    public Opacity? Opacity { get; init; }
    /// <summary>The code of the paint it took the place of.</summary>
    public string? Previous { get; init; }
    /// <summary>The page of the maker's shop, where its name is another.</summary>
    public string? Page { get; init; }
    /// <summary>The maker's picture of it, where no page of the shop has one any more.</summary>
    public string? ImageUrl { get; init; }
}
