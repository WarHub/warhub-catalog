using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary><c>catalog/taxonomy/category-rules/&lt;source or maker&gt;.yaml</c>: what a source's own words, or a maker's codes and names, say about a product.</summary>
public sealed record RuleTable : IJsonOnDeserialized
{
    public string? Manufacturer { get; init; }
    public string? Source { get; init; }
    public required string Reason { get; init; }
    /// <summary>Signs that settle nothing: they only silence the questions they name in <see cref="Clause.Blocks"/>.</summary>
    public IReadOnlyList<Clause> NoneOf { get; init; } = [];
    public required IReadOnlyList<Clause> Clauses { get; init; }

    [JsonIgnore]
    public string About => Source ?? Manufacturer!;

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Source is null == Manufacturer is null) throw new JsonException("a table is about a source or a manufacturer");
        if (Clauses.Count == 0) throw new JsonException("a table without clauses decides nothing");
        if (Clauses.FirstOrDefault(clause => !clause.Answers || clause.Blocks.Count > 0) is { } idle)
            throw new JsonException($"{idle}: a clause gives an answer and blocks nothing");
        if (NoneOf.FirstOrDefault(clause => clause.Answers) is { } deciding)
            throw new JsonException($"{deciding}: a veto gives no answer");
        if (NoneOf.FirstOrDefault(clause => clause.Blocks.Count == 0) is { } mute)
            throw new JsonException($"{mute}: a veto names the questions it silences");
        // What a number means is the maker's to say: two makers use the same one.
        if (Source is not null && Clauses.Concat(NoneOf).FirstOrDefault(clause => clause.CodeMatches is not null) is { } coded)
            throw new JsonException($"{coded}: a code is read by the maker's table");
        if (Source is not null && Clauses.Concat(NoneOf).FirstOrDefault(clause => clause.IsDated) is { } dated)
            throw new JsonException($"{dated}: when a product was sold is known to the maker's table");
    }
}

/// <summary>A question a clause can answer about a product.</summary>
public enum Question
{
    Category,
    Packaging,
    Faction,
    [JsonStringEnumMemberName("gameSystems")] GameSystems, // the key of a product
    Settings,
    Role,
}

/// <summary>
/// One sign to look for, in the name, the code or the hints, and what follows from it. Patterns are found anywhere and
/// ignore case; a missing name or code is empty text.
/// </summary>
public sealed record Clause : IJsonOnDeserialized
{
    public string? NameMatches { get; init; }
    public string? CodeMatches { get; init; }
    /// <summary>Every hint named is exactly this text.</summary>
    public IReadOnlyDictionary<string, string> HintEquals { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    /// <summary>Every hint named has at least one of these texts.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> HintContainsAny { get; init; } = ReadOnlyDictionary<string, IReadOnlyList<string>>.Empty;
    /// <summary>Beside the sign: all that is known of its sale is from before this day.</summary>
    public DateOnly? GoneBy { get; init; }
    /// <summary>Beside the sign: it is known to have been sold before this day, and still after it.</summary>
    public DateOnly? SoldThrough { get; init; }

    public string? Category { get; init; }
    public Role? Role { get; init; }
    public string? Packaging { get; init; }
    public IReadOnlyList<string> GameSystems { get; init; } = [];
    public string? Faction { get; init; }
    public IReadOnlyList<string> Settings { get; init; } = [];
    /// <summary>It belongs to no game and no setting.</summary>
    public bool Generic { get; init; }
    public IReadOnlyList<Question> Blocks { get; init; } = [];
    public string? Note { get; init; }

    [JsonIgnore]
    public bool Answers => Category is not null || Role is not null || DecidesMoreThanPlace;

    /// <summary>It answers a question that is asked only of products.</summary>
    internal bool DecidesMoreThanPlace => Packaging is not null || GameSystems.Count > 0 || Faction is not null || Settings.Count > 0 || Generic;

    public bool Matches(string? name, string? code, Hints hints)
    {
        if (NameMatches is not null) return DataPattern.Find(NameMatches, ignoreCase: true).IsMatch(name ?? "");
        if (CodeMatches is not null) return DataPattern.Find(CodeMatches, ignoreCase: true).IsMatch(code ?? "");
        return HintEquals.Count > 0
            ? HintEquals.All(hint => hints[hint.Key].Text == hint.Value)
            : HintContainsAny.All(hint => hints[hint.Key].Texts.Intersect(hint.Value, StringComparer.Ordinal).Any());
    }

    [JsonIgnore]
    public bool IsDated => GoneBy is not null || SoldThrough is not null;

    /// <summary>Whether the product was sold when the clause says.</summary>
    public bool IsInTime(Product product)
    {
        if (!IsDated) return true;
        var isGone = (product.LastListed ?? product.WithdrawnDate) < (GoneBy ?? SoldThrough);
        return SoldThrough is { } day ? !isGone && (product.ReleaseDate ?? product.FirstListed) < day : isGone;
    }

    /// <summary>The sign as reports show it.</summary>
    public override string ToString() =>
        NameMatches is not null ? $"name~{NameMatches}"
        : CodeMatches is not null ? $"code~{CodeMatches}"
        : HintEquals.Count > 0 ? string.Join(' ', HintEquals.OrderBy(hint => hint.Key, StringComparer.Ordinal).Select(hint => $"{hint.Key}={hint.Value}"))
        : string.Join(' ', HintContainsAny.OrderBy(hint => hint.Key, StringComparer.Ordinal).Select(hint => $"{hint.Key}~{string.Join(',', hint.Value)}"));

    void IJsonOnDeserialized.OnDeserialized()
    {
        var signs = (NameMatches is null ? 0 : 1) + (CodeMatches is null ? 0 : 1) + (HintEquals.Count > 0 ? 1 : 0) + (HintContainsAny.Count > 0 ? 1 : 0);
        if (signs != 1 || NameMatches is "" || CodeMatches is "")
            throw new JsonException("a clause needs exactly one of nameMatches, codeMatches, hintEquals and hintContainsAny");
        if (GoneBy is not null && SoldThrough is not null) throw new JsonException("a clause has one of goneBy and soldThrough");
        DataPattern.Check(NameMatches ?? CodeMatches);
    }
}
