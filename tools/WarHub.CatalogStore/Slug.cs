using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WarHub.CatalogStore;

/// <summary>
/// Deterministic slug generation for stable, URL-safe ids and partition keys: lowercase ASCII,
/// every run of anything else collapsed to a single hyphen, hyphens trimmed from both ends.
///
/// Shared by the paint tool, which stores paint ids, and the publisher, which publishes them, so
/// the two cannot disagree about what a name slugs to.
///
/// THERE IS NO UNICODE DECOMPOSITION, ON PURPOSE. This used to run <c>Normalize(FormD)</c> first
/// so that an accented letter would lose its accent (ü -> u). The publisher is built with
/// <c>InvariantGlobalization</c>, and there FormD did not decompose a precomposed letter: every
/// published id was computed without it, so "Olivgrün Base" has always published as
/// <c>olivgr-n-base</c> (40 ids carried such a hyphen in the 2026-12-17 release, none of them
/// Citadel's). A host with ICU -- the paint tool, a test run -- decomposed it and got
/// <c>olivgrun-base</c>. Ids are stored now and a stored id never changes, so the rule every host
/// runs is the one production has always run. A combining mark that is already separate in the
/// input is still dropped, exactly as before.
/// </summary>
public static partial class Slug
{
    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlnum();

    public static string Make(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }

        string lower = sb.ToString().ToLowerInvariant();
        string slug = NonAlnum().Replace(lower, "-").Trim('-');
        return slug.Length == 0 ? "unknown" : slug;
    }
}
