using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WarHub.Catalog.Core;

/// <summary>
/// Patterns that stand in our files. They are written as Python writes them, because that is what the files were made for;
/// each is translated and made once. A pattern that is no pattern is an <see cref="ArgumentException"/>.
/// </summary>
public static partial class DataPattern
{
    private static readonly ConcurrentDictionary<(string Pattern, bool IgnoreCase, bool Often), Regex> Known = new();

    /// <summary>For a pattern that may stand anywhere in the text.</summary>
    /// <param name="often">It is asked hundreds of thousands of times: slower to make and six times as fast.</param>
    public static Regex Find(string pattern, bool ignoreCase = false, bool often = false) =>
        Known.GetOrAdd((pattern, ignoreCase, often), static key => Make(key.Pattern, (key.IgnoreCase ? RegexOptions.IgnoreCase : 0) | (key.Often ? RegexOptions.Compiled : 0)));

    /// <summary>For a pattern that must fit the whole text.</summary>
    public static Regex Whole(string pattern, bool ignoreCase = false) => Find($@"\A(?:{pattern})\z", ignoreCase);

    /// <summary>For a name of ours that stands in the text as whole words, in any case: "Square Bases" does not name the game Quar.</summary>
    public static Regex Words(string name) => Find($@"(?<!\w){Regex.Escape(name)}(?!\w)", ignoreCase: true);

    /// <summary>What a match becomes, with <c>\1</c> for its first group.</summary>
    internal static string Replacement(string replacement) => GroupNumber().Replace(replacement.Replace("$", "$$", StringComparison.Ordinal), "$${$1}");

    /// <summary>For a record that holds a pattern, when it is read: a fault is told with its line.</summary>
    public static void Check(string? pattern, string replacement = "")
    {
        try
        {
            if (pattern is not null) Find(pattern);
        }
        catch (ArgumentException error)
        {
            throw new JsonException(error.Message);
        }
        if (replacement.Contains(@"\g<", StringComparison.Ordinal)) throw new JsonException($@"'{replacement}': write \1, not \g<1>");
    }

#pragma warning disable RS0030 // the one place that may make a pattern while the program runs
    private static Regex Make(string pattern, RegexOptions options) => new(Translate(pattern), RegexOptions.CultureInvariant | options);
#pragma warning restore RS0030

    // Python's $ also stands before a last line break, as here, and its \Z is our \z.
    private static string Translate(string pattern) => !NoMinimum().IsMatch(pattern)
        ? pattern.Replace("(?P<", "(?<", StringComparison.Ordinal).Replace(@"\Z", @"\z", StringComparison.Ordinal)
        : throw new ArgumentException($"'{pattern}': write {{0,n}}, because {{,n}} is plain text here", nameof(pattern));

    [GeneratedRegex(@"\\([0-9])", RegexOptions.CultureInvariant)] private static partial Regex GroupNumber();
    [GeneratedRegex(@"(?<!\\)\{,[0-9]+\}", RegexOptions.CultureInvariant)] private static partial Regex NoMinimum();
}
