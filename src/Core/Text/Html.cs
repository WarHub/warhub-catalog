using System.Text.Json;
using System.Text.RegularExpressions;

namespace WarHub.Catalog.Core;

/// <summary>The text in what a page contains.</summary>
public static partial class Html
{
    private static readonly EntityTable Entities = ReadEntities();

    /// <summary>
    /// The characters that entities stand for, as browsers read them: also the old names without a semicolon, and
    /// <c>&amp;#150;</c> as the dash that Windows has there.
    /// </summary>
    public static string Decode(string text) =>
        text.Contains('&', StringComparison.Ordinal) ? Reference().Replace(text, found => Character(found.Groups[1].Value)) : text;

    /// <summary>Decoded, without white space around it; null when nothing is left.</summary>
    public static string? Trimmed(string? text) => text is not null && Ends().Replace(Decode(text), "") is { Length: > 0 } trimmed ? trimmed : null;

    /// <summary>Every run of white space as one space, and none around the text.</summary>
    public static string Spaced(string text) => WhiteSpace().Replace(text, " ").Trim();

    /// <summary>What stands in the first heading of a page, and in its title, with the tags in it. "" where the page has none.</summary>
    public static string Heading(string page) => FirstHeading().Match(page).Groups[1].Value;
    public static string Title(string page) => PageTitle().Match(page).Groups[1].Value;

    /// <summary>The text between the tags, in one line. <paramref name="tagBecomes"/> stands for each tag: a space where tags part words.</summary>
    public static string Collapsed(string html, string tagBecomes) => Spaced(Decode(Tag().Replace(html, tagBecomes)));

    /// <summary>The lines a reader sees, each collapsed, the empty ones included. A block element, a list item and a line feed end a line.</summary>
    public static IReadOnlyList<string> Lines(string html) => [.. LineEnd().Split(html).Select(line => Collapsed(line, ""))];

    private static string Character(string reference)
    {
        if (reference[0] == '#') return Numbered(reference.TrimEnd(';'));
        // An old name counts also when letters follow it: "&notit;" is "¬it;".
        for (var length = reference.Length; length > 1; length--)
            if (Entities.Names.TryGetValue(reference[..length], out var character)) return character + reference[length..];
        return "&" + reference;
    }

    private static string Numbered(string reference)
    {
        var isHex = reference[1] is 'x' or 'X';
        // Nine digits are beyond the last character, whichever way they are read.
        var digits = reference[(isHex ? 2 : 1)..].TrimStart('0');
        var number = digits.Length > 8 ? int.MaxValue : digits.Length == 0 ? 0 : (int)Math.Min(int.MaxValue, Convert.ToInt64(digits, isHex ? 16 : 10));
        if (Entities.Numbers.TryGetValue(number, out var character)) return character;
        if (number is >= 0xD800 and <= 0xDFFF or > 0x10FFFF) return "\uFFFD";
        return Entities.Dropped.Contains(number) ? "" : char.ConvertFromUtf32(number);
    }

    private static EntityTable ReadEntities()
    {
        using var file = typeof(Html).Assembly.GetManifestResourceStream("entities.json")!;
        return JsonSerializer.Deserialize<EntityTable>(file, Json.Strict)!;
    }

    /// <summary>The tables of the HTML standard: by name, by number, and the numbers that stand for nothing.</summary>
    private sealed record EntityTable(IReadOnlyDictionary<string, string> Names, IReadOnlyDictionary<int, string> Numbers, IReadOnlyList<int> Dropped);

    [GeneratedRegex(@"&(#[0-9]+;?|#[xX][0-9a-fA-F]+;?|[^\t\n\f <&#;]{1,32};?)", RegexOptions.CultureInvariant)] private static partial Regex Reference();
    [GeneratedRegex("<h1[^>]*>(.*?)</h1>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex FirstHeading();
    [GeneratedRegex("<title[^>]*>(.*?)</title>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex PageTitle();
    [GeneratedRegex("<[^>]+>", RegexOptions.CultureInvariant)] private static partial Regex Tag();
    [GeneratedRegex(@"<br\b[^>]*>|</?(?:p|li|div|ul|ol|h[0-9]|tr|td|table)\b[^>]*>|\n", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex LineEnd();
    // With the four separators, which .NET does not count: the stored texts were trimmed of them.
    private const string White = @"[\s\x1C-\x1F]+";

    [GeneratedRegex(White, RegexOptions.CultureInvariant)] private static partial Regex WhiteSpace();
    [GeneratedRegex($@"\A{White}|{White}\z", RegexOptions.CultureInvariant)] private static partial Regex Ends();
}
