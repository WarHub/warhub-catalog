using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Addresses as pages print them.</summary>
public static partial class Links
{
    /// <summary>The whole address of a link that leaves out the site, or only <c>https:</c>.</summary>
    public static string Whole(string link, string baseUrl) =>
        link.StartsWith("//", StringComparison.Ordinal) ? $"https:{link}" : link.StartsWith('/', StringComparison.Ordinal) ? baseUrl + link : link;

    /// <summary>The address of the first picture in a part of a page.</summary>
    /// <param name="baseUrl">Not needed where the site writes whole addresses.</param>
    public static string? Picture(string html, string baseUrl = "") =>
        Html.Trimmed(ImageSource().Match(html).Groups[1].Value) is { } link ? Whole(link, baseUrl) : null;

    /// <summary>
    /// An address in the form it is requested in: every byte but letters, digits, <c>_ . - ~</c> and those of
    /// <paramref name="keep"/> becomes %XX.
    /// </summary>
    public static string EscapePath(string path, string keep = "/")
    {
        var escaped = new StringBuilder(path.Length);
        foreach (var value in Encoding.UTF8.GetBytes(path))
        {
            var letter = (char)value;
            if (char.IsAsciiLetterOrDigit(letter) || "_.-~".Contains(letter, StringComparison.Ordinal) || keep.Contains(letter, StringComparison.Ordinal)) escaped.Append(letter);
            else escaped.Append(CultureInfo.InvariantCulture, $"%{value:X2}");
        }
        return escaped.ToString();
    }

    [GeneratedRegex(@"<img\b[^>]*?\ssrc=""([^""]+)""", RegexOptions.CultureInvariant)] private static partial Regex ImageSource();
}
