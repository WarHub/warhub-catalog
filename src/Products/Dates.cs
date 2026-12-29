using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>When a product came out and when it went, as far as its rows tell.</summary>
internal static class Dates
{
    /// <summary>A shop shows a product some weeks before it is out. One that was there much earlier did not come out on the day stated.</summary>
    private const int LongestPreorder = 45;
    /// <summary>So long a shop sells what it has left.</summary>
    private const int LongestSale = 180;

    public static Product AddTo(Product product, IReadOnlyList<Listing> members)
    {
        var makers = members.Where(row => row.IsAtMaker).ToList();
        var released = makers.SelectMany(row => new[] { DayIn(row, "releaseDate"), IsLaunch(row) ? DayIn(row, "launchDate") : null }).Min();
        var listed = members.SelectMany(row => new[] { ListedOn(row), row.CopiedOn, row.IsAtMaker && !IsLaunch(row) ? DayIn(row, "launchDate") : null }).Min();
        if (listed?.AddDays(LongestPreorder) < released) released = null;
        DateOnly? last = members.Any(Lifecycle.IsOnSale) ? null : members.Where(WasShown).Max(row => (DateOnly?)row.LastShown);
        // What the maker's shop still had long after was no withdrawal but a change of the code or the box.
        var withdrawn = product.Status == Status.Discontinued ? makers.Max(row => DayIn(row, "withdrawnDate")) : null;
        if (withdrawn?.AddDays(LongestSale) < makers.Where(WasShown).Max(row => (DateOnly?)row.LastShown)) withdrawn = null;
        return product with
        {
            ReleaseDate = released,
            FirstListed = released is null && !(listed > withdrawn) ? listed : null, // a copy from after the end tells no beginning
            LastListed = last < released ? null : last, // a copy from before the release tells no end
            WithdrawnDate = withdrawn,
        };
    }

    /// <summary>
    /// Whether <see cref="Listing.LastShown"/> is a day on which a page showed it for sale. A list of what exists and a printed
    /// catalogue are no such page, what a person wrote down is only where it is the maker's, and when a page was taken down we do not know.
    /// </summary>
    private static bool WasShown(Listing row) => row.Stated.Url?.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) != true && (row.CopiedOn is not null
        || (!row.Stated.Archived && row.Speaker != SourceKind.BarcodeDb && (row.Speaker != SourceKind.Curated || row.IsAtMaker)
            && row.Stated.Url is not null && row.Stated.Hints["registerOnly"].IsNone && row.Stated.Hints["pageGone"].IsNone));

    /// <summary>Another weekday is that of the page, unless the copy is older than the day: then it announces it.</summary>
    private static bool IsLaunch(Listing row) => row.Source.LaunchesOn is not { } weekday || DayIn(row, "launchDate") is not { } day || day.DayOfWeek == weekday || row.CopiedOn < day;

    /// <summary>A shop that puts a page back dates it anew, but we may have seen it before.</summary>
    private static DateOnly? ListedOn(Listing row) => DayIn(row, "listedDate") is { } day ? (row.Stated.FirstSeen < day ? row.Stated.FirstSeen : day) : null;

    private static DateOnly? DayIn(Listing row, string hint) =>
        row.Stated.Hints[hint].Text is { } text && DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture) is var day && !row.Source.NoLaunchDays.Contains(day) ? day : null;
}
