using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// The colour list of a brand in the project miniature-paints: <c>|Name|Code|Set|R|G|B|![#RRGGBB](picture) `#RRGGBB`|</c>.
/// Some lists have no codes.
/// </summary>
internal static partial class UpstreamList
{
    /// <summary>The paints of a brand in our names for their sets.</summary>
    public static IEnumerable<Paint> Of(PaintMaker maker, IReadOnlyDictionary<string, string> lists) =>
        Read(maker.Arcturus is { } name ? lists.GetValueOrDefault(name, "") : "", _ => { })
            .Select(row => row with { Details = row.Details with { Set = maker.ArcturusSets.GetValueOrDefault(row.Details.Set, row.Details.Set) } });

    /// <param name="note">Is told of each row that cannot be read. Its paint counts as not listed.</param>
    public static IEnumerable<Paint> Read(string list, Action<string> note)
    {
        // The first two lines of the table are its heading.
        foreach (var line in list.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith('|', StringComparison.Ordinal)).Skip(2))
        {
            if (Row().Match(line) is not { Success: true } row)
            {
                note($"the upstream row '{line}' cannot be read");
                continue;
            }
            var (code, set) = (Html.Spaced(row.Groups["code"].Value), Html.Spaced(row.Groups["set"].Value));
            var paint = Draft.Blank(Html.Spaced(row.Groups["name"].Value), set, code is "" or "null" ? null : code);
            yield return paint with
            {
                Status = set.Contains("discontinued", StringComparison.OrdinalIgnoreCase) ? Status.Discontinued : Status.Current,
                Details = paint.Details.Coloured(row.Groups["hex"].Value.ToUpperInvariant(), basis: null),
            };
        }
    }

    [GeneratedRegex(@"^\|(?<name>[^|]+)\|((?<code>[^|]*)\|)?(?<set>[^|]+)(\|\s*[0-9]+\s*){3}\|[^|]*`(?<hex>#[0-9A-Fa-f]{6})`\s*\|\z", RegexOptions.CultureInvariant)]
    private static partial Regex Row();
}
