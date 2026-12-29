using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>How two statements about one paint become one.</summary>
internal static class Merge
{
    /// <summary>
    /// What the sources say today over what was published. A fact they no longer state is kept; what people decided is not,
    /// because a decision can be taken back.
    /// </summary>
    public static Paint Onto(this Paint fresh, Paint published) => fresh.PricedAfter(published) with
    {
        Id = published.Id,
        FirstSeen = published.FirstSeen,
        // A list may write a code in another way, and people look it up as it was published.
        ProductCode = NameKey.Letters(fresh.ProductCode ?? "") == NameKey.Letters(published.ProductCode ?? "") ? published.ProductCode : fresh.ProductCode,
        // Sources drop old paints sooner than they say that one is gone, so a paint once gone stays gone.
        Status = published.Status == Status.Discontinued ? published.Status : fresh.Status,
        Ean = fresh.Ean ?? published.Ean,
        AdditionalEans = Others(fresh.Ean ?? published.Ean, [published.Ean, .. fresh.AdditionalEans, .. published.AdditionalEans]),
        Skus = fresh.Skus.Count > 0 ? fresh.Skus : published.Skus,
        Url = fresh.Url ?? published.Url,
        ImageUrl = fresh.ImageUrl ?? published.ImageUrl,
        Details = fresh.Details.ColouredBy(published.Details).Holding(NetContents.Of(fresh.Details).Over(NetContents.Of(published.Details))),
    };

    /// <summary>The prices of one paint have one date, so they change together, and an old one in another currency goes.</summary>
    private static Paint PricedAfter(this Paint fresh, Paint published) => (fresh.PriceGbp ?? fresh.PriceUsd ?? fresh.PriceEur ?? fresh.PriceCad) is not null ? fresh
        : fresh with { PriceGbp = published.PriceGbp, PriceUsd = published.PriceUsd, PriceEur = published.PriceEur, PriceCad = published.PriceCad, PriceDate = published.PriceDate };

    /// <summary>A paint of the list with what its maker's shop, or people, say of it. The list has only its name, its colour and at times its code.</summary>
    public static Paint And(this Paint listed, Paint stated) => listed.Onto(stated) with
    {
        ProductCode = stated.ProductCode ?? listed.ProductCode,
        Status = stated.Status == Status.Current ? listed.Status : stated.Status,
        SoldSeparately = listed.SoldSeparately ?? stated.SoldSeparately,
        SupersededBy = listed.SupersededBy ?? stated.SupersededBy,
    };

    /// <summary>The barcodes beside the primary one. One that was replaced is among them: people still scan the old pot.</summary>
    public static IReadOnlyList<string> Others(string? primary, params IEnumerable<string?> barcodes) =>
        [.. barcodes.OfType<string>().Where(barcode => barcode != primary).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>A barcode first published on the wrong paint leaves it when the right one has it, or a scan would find both.</summary>
    public static IReadOnlyList<Draft> WithoutBarcodesOfOthers(this IReadOnlyList<Draft> drafts)
    {
        var own = drafts.Select(draft => draft.Paint.Ean).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return [.. drafts.Select(draft => draft with { Paint = draft.Paint with { AdditionalEans = [.. draft.Paint.AdditionalEans.Where(barcode => !own.Contains(barcode))] } })];
    }
}

/// <summary>What a pot holds: a volume or a weight, and never an old volume beside a new weight.</summary>
internal readonly record struct NetContents(int? VolumeMl, int? WeightG, Container? Container)
{
    public static NetContents Of(PaintDetails details) => new(details.VolumeMl, details.WeightG, details.Container);

    /// <summary>This claim over an older one. A weight means another pot, so the old container goes with the old volume.</summary>
    public NetContents Over(NetContents older) => (VolumeMl, WeightG) switch
    {
        (null, null) => older with { Container = Container ?? older.Container },
        (null, _) => this,
        _ => this with { Container = Container ?? older.Container },
    };
}

/// <summary>The colour of a paint and what it comes in.</summary>
internal static class DetailsExtensions
{
    public static PaintDetails Holding(this PaintDetails details, NetContents contents) =>
        details with { VolumeMl = contents.VolumeMl, WeightG = contents.WeightG, Container = contents.Container };

    /// <param name="hex">As <c>#RRGGBB</c>, or empty.</param>
    public static PaintDetails Coloured(this PaintDetails details, string hex, HexBasis? basis) => details with { Hex = hex, HexBasis = basis };

    /// <summary>
    /// With the colour of another record of the same paint where it lacks one, or has only the word of a shop or a hobbyist, and
    /// with where that has it from where they agree.
    /// </summary>
    public static PaintDetails ColouredBy(this PaintDetails details, PaintDetails other)
    {
        var isOthers = details.Hex.Length == 0 || details.Hex == other.Hex || (details.WantsColour && !other.WantsColour);
        var basis = details.Hex != other.Hex || other.WantsColour ? null : other.HexBasis;
        return (isOthers ? details.Coloured(other.Hex, details.Hex == other.Hex ? details.HexBasis ?? basis : other.HexBasis) : details) with
        {
            Gradient = details.Gradient ?? other.Gradient,
            ColourFamily = details.ColourFamily ?? other.ColourFamily,
        };
    }

    public static PaintDetails WithoutColour(this PaintDetails details) => details.Coloured("", null) with { Gradient = null };
}
