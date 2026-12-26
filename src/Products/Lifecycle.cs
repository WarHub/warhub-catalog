using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>Whether a product is still made. The maker decides; a shop that stops selling it says nothing about that.</summary>
internal static class Lifecycle
{
    /// <returns>The status, and whether every shop that had it has dropped it.</returns>
    public static (Status Status, bool IsOffEveryShelf) Of(IReadOnlyList<Listing> members)
    {
        // A person said so.
        var decided = members.Where(row => row.Speaker == SourceKind.Curated).Select(row => row.Stated.Hints["status"].Text).FirstOrDefault(status => status is not null);
        if (decided == "discontinued") return (Status.Discontinued, false);

        // The maker sells it.
        var shops = members.Where(row => !row.Stated.Archived && row.Speaker is not (SourceKind.Curated or SourceKind.BarcodeDb)).ToList();
        var listed = shops.Where(row => !Statements.IsGone(row) && !row.SaysDiscontinued).ToList();
        if (listed.Exists(SpeaksAsMaker)) return (Status.Current, false);

        // The maker's shop is left with an old page of it, or the maker or a person wrote it into the name.
        var isOldAtMaker = members.Any(row => SpeaksAsMaker(row) && row.Stated.Archived);
        var isSaid = members.Any(row => row.SaysDiscontinued && row.Speaker is (SourceKind.Manufacturer or SourceKind.Curated));
        if (isOldAtMaker || isSaid) return (Status.Discontinued, false);

        // Nothing but old pages. Those of the maker's own shop tell that it is gone, those of others only that they have it no more.
        if (members.All(row => row.Stated.Archived || row.Speaker == SourceKind.BarcodeDb))
            return members.Any(row => row.Source.IsMakersOwn(row.Maker)) ? (Status.Discontinued, false) : (Status.SuspectedDiscontinued, true);

        // No shop was asked about it, or shops sell it and the maker's own is not among our sources.
        if (shops.Count == 0 || (listed.Count > 0 && !members.Any(SpeaksAsMaker))) return (Status.Current, false);

        // The maker has it no more, or nobody has.
        return (Status.SuspectedDiscontinued, shops.TrueForAll(Statements.IsGone));

        static bool SpeaksAsMaker(Listing row) => row.Speaker == SourceKind.Manufacturer;
    }
}
