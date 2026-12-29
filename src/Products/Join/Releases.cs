using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>
/// Which products are releases of one, as a maker's own shop shows it: the page keeps its id and the code on it changes. Which
/// came first the page does not say, because a shop lists an old box again while it has stock. The barcodes say it, where the
/// maker gives them out in rising order, and for a code without one the day on which it was first listed.
/// </summary>
internal static class Releases
{
    /// <summary>The declared supersessions with those of the pages. What a person declared stands, and no circle arises.</summary>
    public static IReadOnlyDictionary<string, string> AddTo(IReadOnlyDictionary<string, string> declared, IReadOnlyList<string> rejected, IReadOnlyList<Listing> rows, Taxonomy taxonomy, Review review)
    {
        var supersessions = new Dictionary<string, string>(declared, StringComparer.Ordinal);
        var barcodesOf = rows.Where(row => row.Code is not null && row.Barcode is not null).ToLookup(row => row.CodeId, StringComparer.Ordinal);
        var pages = rows.Where(row => row.Source.IdOutlivesCode && row.Code is not null).Select(row => (Row: row, Id: PageId(row))).Where(row => row.Id is not null)
            .GroupBy(row => (row.Row.Maker, row.Id), row => row.Row).OrderBy(page => page.Key.Id, StringComparer.Ordinal);
        foreach (var page in pages)
        {
            var releases = page.GroupBy(row => row.CodeId!, StringComparer.Ordinal).Select(ofCode => new Release(ofCode.Key, ofCode.First().Stated, NumberOf(ofCode.Key, page.Key.Maker!))).ToList();
            // Codes on sale side by side are variants.
            var lastSeen = releases.Max(release => release.Row.LastSeen);
            if (releases.Count < 2 || releases.Count(release => release.Row.LastSeen == lastSeen) > 1) continue;
            if (OldestFirst(releases) is not { } ordered)
            {
                review.Conflicts.Add(new()
                {
                    Type = "unordered-releases", Page = page.Key.Id,
                    Codes = Join.Sorted(releases.Select(release => Join.CodeIn(release.Id))), Keys = Join.Sorted(releases.Select(release => release.Row.Key)),
                });
                continue;
            }
            foreach (var (old, successor) in ordered.Zip(ordered.Skip(1)))
                if (!rejected.Contains(old.Id, StringComparer.Ordinal) && !supersessions.ContainsKey(old.Id) && Join.Newest(successor.Id, supersessions) != old.Id) supersessions.Add(old.Id, successor.Id);
        }
        return supersessions;

        // Of the barcodes that rise with time, when it has just one. The maker's word goes before the shops'.
        long? NumberOf(string id, string maker)
        {
            if (taxonomy.Makers.GetValueOrDefault(maker)?.BarcodesRise is not { } rising) return null;
            var all = barcodesOf[id].ToList();
            var ofMaker = all.Where(row => row.Speaker == SourceKind.Manufacturer).ToList();
            var barcodes = (ofMaker.Count > 0 ? ofMaker : all).Select(row => row.Barcode!).Distinct(StringComparer.Ordinal)
                .Where(barcode => DataPattern.Find($@"\A(?:{rising})").IsMatch(barcode)).ToList();
            return barcodes is [var only] ? long.Parse(only, CultureInfo.InvariantCulture) : null;
        }
    }

    /// <summary>The key of the row without the number of the product, which stands at its end: <c>&lt;page&gt;-&lt;sku&gt;</c>.</summary>
    private static string? PageId(Listing row)
    {
        var ending = $"-{row.Stated.Sku}";
        return row.Stated.Key.EndsWith(ending, StringComparison.Ordinal) ? row.Stated.Key[..^ending.Length] : null;
    }

    /// <summary>The releases by age, or null where the signs do not say or contradict each other.</summary>
    private static List<Release>? OldestFirst(List<Release> releases)
    {
        var ordered = releases.Where(release => release.Number is not null).OrderBy(release => release.Number).ToList();
        foreach (var release in releases.Where(release => release.Number is null))
        {
            if (releases.Count(other => other.Row.FirstSeen == release.Row.FirstSeen) > 1) return null;
            // It goes behind those that were listed before it. None of them may stand further on, where the barcodes put it.
            var place = ordered.TakeWhile(other => other.Row.FirstSeen < release.Row.FirstSeen).Count();
            if (ordered.Skip(place).Any(other => other.Row.FirstSeen < release.Row.FirstSeen)) return null;
            ordered.Insert(place, release);
        }
        return ordered;
    }

    /// <param name="Id">Of the product.</param>
    /// <param name="Number">Its barcode, where that tells the age.</param>
    private sealed record Release(string Id, Observation Row, long? Number);
}
