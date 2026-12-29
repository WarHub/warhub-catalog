using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>Whether a product is still made. The maker decides; a shop that stops selling it says nothing about that.</summary>
internal static class Lifecycle
{
    public static (Status Status, Witness Basis) Of(IReadOnlyList<Listing> members)
    {
        // A person said so.
        var decided = members.Where(row => row.Speaker == SourceKind.Curated).Select(row => row.Stated.Hints["status"].Text).FirstOrDefault(status => status is not null);
        if (decided == "discontinued") return (Status.Discontinued, Witness.Override);

        // The maker sells it.
        var listed = members.Where(row => IsOnSale(row) && !row.SaysDiscontinued).ToList();
        if (listed.Exists(SpeaksAsMaker)) return (Status.Current, Witness.Maker);

        // The maker's shop is left with an old page of it, or the maker or a person wrote it into the name.
        var isOldAtMaker = members.Any(row => SpeaksAsMaker(row) && row.Stated.Archived);
        var isSaid = members.Any(row => row.SaysDiscontinued && row.Speaker is (SourceKind.Manufacturer or SourceKind.Curated));
        if (isOldAtMaker || isSaid) return (Status.Discontinued, Witness.Maker);

        // Nothing but old pages. Those of the maker's own shop tell that it is gone, those of others only that they have it no more.
        if (members.All(row => row.Stated.Archived || row.Speaker == SourceKind.BarcodeDb) && members.Any(row => row.Stated.Archived))
            return (members.Any(row => row.Source.IsMakersOwn(row.Maker)) ? Status.Discontinued : Status.SuspectedDiscontinued, Witness.Archive);

        // Shops sell it, and the maker's own never had it or is not among our sources. If it once had it, they sell what is left.
        // A shop that hides what is sold out says nothing here: it does not have it, or the maker's would have decided above.
        var shops = members.Where(row => IsOfShop(row) && !row.Source.HidesSoldOut).ToList();
        var wasAtMaker = shops.Exists(SpeaksAsMaker) || members.Any(row => row.Stated.Archived && row.Source.IsMakersOwn(row.Maker));
        if (listed.Count > 0 && !wasAtMaker) return (Status.Current, Witness.Retailer);

        // It was for sale where none can tell when it is gone: a shop that hides had it, or a person saw it on a site that no other source reads.
        if (shops.Count == 0 && !wasAtMaker && members.Any(row => row.Source.HidesSoldOut
            || (row.Speaker == SourceKind.Curated && row.ReadAt.All(site => site.HidesSoldOut) && row.Stated.Url is not null && row.CopiedOn is null)))
            return (Status.Current, Witness.Unverified);

        // The maker has it no more, or nobody has. Or no shop was asked about it.
        return (Status.SuspectedDiscontinued, shops.Count > 0 ? Witness.Dropped : Witness.Unverified);

        static bool SpeaksAsMaker(Listing row) => row.Speaker == SourceKind.Manufacturer;
    }

    /// <summary>A shop has it today.</summary>
    public static bool IsOnSale(Listing row) => IsOfShop(row) && !Statements.IsGone(row);

    /// <summary>A list of all that was ever made is not a shop's, nor is what a person wrote down.</summary>
    private static bool IsOfShop(Listing row) =>
        !row.Stated.Archived && row.Speaker is not (SourceKind.Curated or SourceKind.BarcodeDb) && row.Stated.Hints["registerOnly"].IsNone;
}
