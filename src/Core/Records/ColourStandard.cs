using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>
/// <c>paints/standards.yaml</c>, by the short name: a standard of colours, such as FS 595, whose numbers makers put into the
/// names of paints.
/// </summary>
public sealed record ColourStandard : IJsonOnDeserialized
{
    public required string Title { get; init; }
    /// <summary>Where the colours are from: an address, or in words.</summary>
    public required string Source { get; init; }
    /// <summary>A pattern that finds the number in the name of a paint. Its first group is the number.</summary>
    public required string Number { get; init; }
    /// <summary>
    /// The first digits that say only how a surface shines, in the order in which one stands in for another: without a chip
    /// of 16375 its colour is that of 36375. Left out: every digit counts.
    /// </summary>
    public IReadOnlyList<string> Sheens { get; init; } = [];
    /// <summary>The numbers that are metals or pearls. A metal takes the colour of these only.</summary>
    public IReadOnlyList<string> Metals { get; init; } = [];
    /// <summary>As <c>#RRGGBB</c>, by number.</summary>
    public required IReadOnlyDictionary<string, string> Colours { get; init; }

    /// <summary>The colour that the name of a paint states by its number. Null where it states none, or two that differ, or no metal for a metal.</summary>
    public string? ColourIn(string name, bool isMetal)
    {
        var numbers = DataPattern.Find(Number, ignoreCase: true).Matches(name).Select(match => match.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return numbers is [var number] && ChipOf(number) is { } chip && (!isMetal || Metals.Contains(chip, StringComparer.Ordinal)) ? Colours[chip] : null;
    }

    private string? ChipOf(string number) => Colours.ContainsKey(number) ? number
        : Sheens.Any(sheen => number.StartsWith(sheen, StringComparison.Ordinal)) ? Sheens.Select(sheen => sheen + number[1..]).FirstOrDefault(Colours.ContainsKey) : null;

    void IJsonOnDeserialized.OnDeserialized()
    {
        DataPattern.Check(Number);
        if (Sheens.Any(sheen => sheen.Length != 1)) throw new System.Text.Json.JsonException("a sheen is one digit");
        if (Metals.FirstOrDefault(metal => !Colours.ContainsKey(metal)) is { } unknown) throw new System.Text.Json.JsonException($"the metal {unknown} has no colour");
    }
}
