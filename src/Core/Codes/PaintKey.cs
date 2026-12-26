using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>
/// How our files name a paint of a brand: <c>Name|Set|Code</c>, or <c>release:&lt;key&gt;</c> for one of Games Workshop, which
/// sells several under one name and set. Two keys are equal when they mean the same paint.
/// </summary>
[JsonConverter(typeof(Reader))]
public readonly record struct PaintKey(string Name, string Set, string? Code, string? Release = null)
{
    internal const string OfRelease = "release:";

    /// <summary>
    /// When are two paints the same? When set, name and code are, whatever their case, spaces and quotes: <c>set|name|code</c>.
    /// Of a code only letters and digits count: AMP-006 is AMP006, and PB 60 is PB60.
    /// What a shop or a box calls a paint does not count here. It only finds one, by <see cref="PaintIndex"/>.
    /// </summary>
    public string Identity => Release is null ? $"{NameKey.Identity(Set)}|{NameKey.Identity(Name)}|{NameKey.Letters(Code ?? "")}" : OfRelease + NameKey.Identity(Release);

    /// <summary>Name and set alone, by which a file names a paint where no other of the brand has both.</summary>
    public PaintKey WithoutCode => this with { Code = null };

    /// <summary>For a release its key alone: name and set are empty, because the files do not repeat them.</summary>
    public static PaintKey Of(Paint paint) =>
        paint.ReleaseKey is { } release ? new("", "", null, release) : new(paint.Name, paint.Details.Set, Given(paint.ProductCode));

    /// <summary>Name and set, of a release too.</summary>
    public static PaintKey NameAndSetOf(Paint paint) => new(paint.Name, paint.Details.Set, null);

    /// <summary><c>Name|Set|Code</c> or <c>Name|Set</c>.</summary>
    public static PaintKey Parse(string text) => text.StartsWith(OfRelease, StringComparison.Ordinal)
        ? new("", "", null, text[OfRelease.Length..])
        : text.Split('|') switch
        {
            [var name, var set] => new(name, set, null),
            [var name, var set, var code] => new(name, set, Given(code)),
            _ => throw new FormatException($"'{text}' is no Name|Set|Code"),
        };

    /// <summary>
    /// <see cref="Identity"/> and the hex, for a brand that has two paints of one set, name and code: only their colours tell
    /// them apart.
    /// </summary>
    public string WithColour(string hex) => $"{Identity}|{hex.ToLowerInvariant()}";

    public bool Equals(PaintKey other) => Identity == other.Identity;

    public override int GetHashCode() => Identity.GetHashCode(StringComparison.Ordinal);

    /// <summary>Always with three parts: <c>Name|Set|</c> for a paint without a code.</summary>
    public override string ToString() => Release is null ? $"{Name}|{Set}|{Code}" : OfRelease + Release;

    /// <summary>As people may write it, so that they find it in their file: without the last bar where there is no code.</summary>
    public string Short => ToString().TrimEnd('|');

    private static string? Given(string? code) => string.IsNullOrEmpty(code) ? null : code;

    private sealed class Reader() : Json.Text<PaintKey>(Parse);
}

/// <summary>
/// <c>Set|Name|Code|Hex</c>, as the archive once named its records: with the colour, because it had two of one set, name and
/// code. The hex is empty for a paint without one.
/// </summary>
[JsonConverter(typeof(Reader))]
public readonly record struct RecordKey(PaintKey Key, string Hex)
{
    public static RecordKey Of(Paint paint) => new(PaintKey.Of(paint), paint.ReleaseKey is null ? paint.Details.Hex.ToUpperInvariant() : "");

    public static RecordKey Parse(string text) => text.Split('|') switch
    {
        [_] when text.StartsWith(PaintKey.OfRelease, StringComparison.Ordinal) => new(PaintKey.Parse(text), ""),
        [var set, var name, var code, var hex] => new(new(name, set, code is "" ? null : code), hex.ToUpperInvariant()),
        _ => throw new FormatException($"'{text}' is no Set|Name|Code|Hex"),
    };

    public override string ToString() => Key.Release is null ? $"{Key.Set}|{Key.Name}|{Key.Code}|{Hex}" : Key.ToString();

    private sealed class Reader() : Json.Text<RecordKey>(Parse);
}

/// <summary>How people name a paint of a brand where its code does not count: <c>Name|Set</c>, or its id where two share both.</summary>
[JsonConverter(typeof(Reader))]
public readonly record struct PaintName(PaintKey? Key, string? Id)
{
    public static PaintName Parse(string text) => text.Split('|') switch
    {
        [var id] => new(null, id),
        [_, _] => new(PaintKey.Parse(text), null),
        _ => throw new FormatException($"'{text}' is no Name|Set and no id"),
    };

    public bool Means(Paint paint) => Key is { } key ? key == PaintKey.NameAndSetOf(paint) : Id == paint.Id;

    public override string ToString() => Id ?? Key!.Value.Short;

    private sealed class Reader() : Json.Text<PaintName>(Parse);
}
