using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace WarHub.Catalog.Core;

/// <summary><c>paints/makers/&lt;brand&gt;.yaml</c>: what people know of a paint brand and no source states.</summary>
public sealed partial record PaintMaker : IJsonOnDeserialized
{
    public required string Name { get; init; }
    /// <summary>The manufacturer whose products hold the barcodes of this brand.</summary>
    public required string Maker { get; init; }
    /// <summary>The site of the maker, or of whom it leaves the brand to. Left out for a brand that has none any more.</summary>
    public string? Website { get; init; }
    /// <summary>For a brand of models or miniatures: what it is sold for, the first the most.</summary>
    public IReadOnlyList<Hobby> Hobbies { get; init; } = [];
    /// <summary>The manufacturers whose boxed sets hold paints of this brand.</summary>
    public IReadOnlyList<string> BoxesOf { get; init; } = [];
    /// <summary>The list in <c>paints/arcturus</c> that the brand is built from. Without one, what the harvest found is all of it.</summary>
    public string? Arcturus { get; init; }
    /// <summary>The sets that this list calls otherwise than we do, and our name of each. Decisions on their paints go by ours.</summary>
    public IReadOnlyDictionary<string, string> ArcturusSets { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    /// <summary>The sets of this list that are no range of the maker: each paint in them stands in another set too. They are left out.</summary>
    public IReadOnlyList<string> ArcturusRepeats { get; init; } = [];
    /// <summary>
    /// The charts of the maker, by their ids in <c>swatch-sources.yaml</c>, that count before the colour of that list. One that is
    /// a picture of each paint does so for all that it shows. In one print of many a metal, a wash or an ink looks as it does nowhere
    /// else, so there the list stays, unless the chart shows a metal's sheen and the list's colour is not in it.
    /// </summary>
    public IReadOnlyList<string> ChartsBeforeList { get; init; } = [];
    /// <summary>For a brand that goes on under another name.</summary>
    public FormerBrand? Former { get; init; }
    /// <summary>
    /// The first digits of the maker's barcodes, where the paint's code and the check digit are all that follows. Such a barcode
    /// counts before one that others state, because the maker's own rule says what is on the bottle and a shop may be wrong.
    /// </summary>
    public string? BarcodeBlock { get; init; }
    /// <summary>
    /// A pattern for the whole codes of the ranges in which a source confirms that rule and none refutes it, and for the item
    /// numbers of paints whose code is another (TS-1 is 85001). A barcode is never taken back, so a paint with another code
    /// gets one only when somebody states it. Left out: no code.
    /// </summary>
    public string? BarcodeCodes { get; init; }
    /// <summary>
    /// The codes whose five digits in the barcode are others than their own, by a pattern for the whole code, and what it becomes:
    /// with <c>IONIC-([0-9]{4})</c> as <c>9\1</c>, IONIC-0050 is 90050 in it. The first that fits and makes five digits decides.
    /// </summary>
    public IReadOnlyDictionary<string, string> BarcodeNumbers { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    /// <summary>What the paints are sold for. Left out: models and miniatures.</summary>
    public MadeFor? MadeFor { get; init; }
    /// <summary>The finish of a paint when its range and name say nothing. Left out for a brand whose ranges mix finishes.</summary>
    public string? Finish { get; init; }
    /// <summary>By the name of the set, without a closing "(discontinued)".</summary>
    public IReadOnlyDictionary<string, PaintRange> Ranges { get; init; } = ReadOnlyDictionary<string, PaintRange>.Empty;
    /// <summary>What a name or code says against its range. The first that fits and answers the question decides.</summary>
    public IReadOnlyList<PaintHint> Names { get; init; } = [];
    public PaintMakerHarvest Harvest { get; init; } = new();

    /// <summary>The barcode of the paint with this code, where the maker makes them of its codes: 9001 is 09001 in it, 434 is 00434, and of 71.001 and AMIG0001 only the digits count.
    /// Behind a dash (ATOM-20000) the number must have all five, unless <see cref="BarcodeNumbers"/> has the code: IONIC-0050 is another paint than AMIG0050.</summary>
    public string? BarcodeOf(string? code)
    {
        if (BarcodeBlock is null || (Rewritten(code ?? "") ?? Number(code ?? "")) is not { } number) return null;
        var body = BarcodeBlock + number;
        return body + Barcode.CheckDigit(body);
    }

    private static string? Number(string code) =>
        NumberIn().Match(code) is { Success: true } number ? (number.Groups[1].Value + number.Groups[2].Value + number.Groups[3].Value + number.Groups[4].Value).PadLeft(5, '0') : null;

    private string? Rewritten(string code) =>
        BarcodeNumbers.Where(rule => DataPattern.Whole(rule.Key).IsMatch(code))
            .Select(rule => DataPattern.Whole(rule.Key).Replace(code, DataPattern.Replacement(rule.Value))).FirstOrDefault(number => FiveDigits().IsMatch(number));

    /// <summary>The barcode of a paint for which nobody states one.</summary>
    public string? UnstatedBarcodeOf(string? code) => BarcodeCodes is not null && code is not null && DataPattern.Whole(BarcodeCodes).IsMatch(code) ? BarcodeOf(code) : null;

    void IJsonOnDeserialized.OnDeserialized()
    {
        DataPattern.Check(BarcodeCodes);
        foreach (var (pattern, digits) in BarcodeNumbers) DataPattern.Check(pattern, digits);
        if (Website is not null && !Uri.IsWellFormedUriString(Website, UriKind.Absolute)) throw new JsonException($"website: '{Website}' is no address");
        if (MadeFor is not null && Hobbies.Count > 0) throw new JsonException("a brand has madeFor or hobbies, not both");
    }

    [GeneratedRegex(@"^(?:[A-Z]*(?:([0-9]{2})\.?([0-9]{2,3})|-([0-9]{5}))|([0-9]{3}))\z", RegexOptions.CultureInvariant)] private static partial Regex NumberIn();
    [GeneratedRegex(@"^[0-9]{5}\z", RegexOptions.CultureInvariant)] private static partial Regex FiveDigits();
}

public sealed record FormerBrand(DateOnly RenamedOn, string SucceededBy);

/// <summary>What the paints of a range are, as far as their names do not say otherwise, and what they come in when no source says.</summary>
public sealed record PaintRange
{
    public required string Type { get; init; }
    /// <summary>The names say nothing about the type: a "Wash" among oil colours is one.</summary>
    public bool TypeIsFixed { get; init; }
    public Role Role { get; init; } = Role.Colour;
    /// <summary>Where it is not what the brand is for.</summary>
    public MadeFor? MadeFor { get; init; }
    public int? VolumeMl { get; init; }
    public Container? Container { get; init; }
    public string? Finish { get; init; }
    /// <summary>Metallics stand among its see-through paints.</summary>
    public bool HasMetallics { get; init; }
    /// <summary>What all of its paints do, where neither its own name nor theirs says it.</summary>
    public IReadOnlyList<Effect> Effects { get; init; } = [];
    public Opacity? Opacity { get; init; }
    /// <summary>The maker has ended it and we have all of it. A paint that the list puts there now belongs to another range and is left out.</summary>
    public bool IsClosed { get; init; }
    /// <summary>None of its paints is sold alone. They come in a box, and that has the barcode.</summary>
    public bool OnlyInBoxes { get; init; }
}

/// <summary>A pattern for names or codes, in any case, and what a paint that fits it is.</summary>
public sealed record PaintHint : IJsonOnDeserialized
{
    /// <summary>Left out: every range.</summary>
    public string? Range { get; init; }
    public string? Name { get; init; }
    public string? Code { get; init; }

    public Role? Role { get; init; }
    public string? Type { get; init; }
    public string? Finish { get; init; }
    /// <summary>A clear colour, through which the one below shows.</summary>
    public bool IsClear { get; init; }
    /// <summary>It leaves no colour at all, as a clear primer does. A medium, a varnish and a cleaner need no line for it.</summary>
    public bool IsColourless { get; init; }
    /// <summary>All that the paint does, whatever its name and range say. An empty list: it only sounds so.</summary>
    public IReadOnlyList<Effect>? Effects { get; init; }
    public Opacity? Opacity { get; init; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        foreach (var pattern in (string?[])[Name, Code]) DataPattern.Check(pattern);
    }
}
