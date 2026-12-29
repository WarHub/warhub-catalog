using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>What the page of a paint says, read the same way for every maker, as an <see cref="Addition"/> that grows.</summary>
internal static partial class MakerFacts
{
    /// <summary>Where the page is, what it shows and costs, and its barcode if that is one. The name is the title as it stands.</summary>
    public static Addition Page(this Observation row) => new()
    {
        Name = Html.Spaced(Html.Decode(row.Name)),
        Set = "",
        ProductCode = string.IsNullOrEmpty(row.Sku) ? null : row.Sku,
        SourceUrl = row.Url ?? "",
        Source = row.SourceId,
        ImageUrl = row.ImageUrl,
        Ean = Barcode.Canonical(row.Ean),
        // A price of 0 is a free download.
        PriceEur = row.PriceEur > 0 ? row.PriceEur : null,
        PriceGbp = row.PriceGbp > 0 ? row.PriceGbp : null,
        PriceUsd = row.PriceUsd > 0 ? row.PriceUsd : null,
        PriceDate = row.PriceEur > 0 || row.PriceGbp > 0 || row.PriceUsd > 0 ? row.PriceDate : null,
        SoldSeparately = row.Hints["onlyInBox"].IsTrue ? false : null,
    };

    /// <summary>Every shelf that a shop puts the row on, whatever it calls them.</summary>
    public static IEnumerable<string> Shelves(this Observation row) =>
        new[] { "categorySlugs", "categorySlug", "collections", "productType", "line", "lines", "sheen", "shelves" }.SelectMany(name => row.Hints[name].Texts);

    public static bool HasTag(this Observation row, string tag) => row.Hints["tags"].Texts.Contains(tag, StringComparer.OrdinalIgnoreCase);

    /// <summary>In a range, with what is true of all its paints where the page is silent.</summary>
    public static Addition In(this Addition paint, ShopRange? range) => range is null ? paint : paint with
    {
        Set = range.Set,
        Name = range.Names.GetValueOrDefault(paint.Name.ToLowerInvariant()) ?? range.NamedAs.Replace("{name}", paint.Name, StringComparison.Ordinal),
        VolumeMl = paint.VolumeMl ?? range.VolumeMl,
        Container = paint.Container ?? range.Container,
        Type = paint.Type ?? range.Type,
        Finish = paint.Finish ?? range.Finish,
        Metallic = paint.Metallic ?? range.Metallic,
        ImageUrl = range.Picture ? paint.ImageUrl : null,
    };

    /// <summary>With the size that the page states. From 60 ml up it comes in a bottle, unless its range says otherwise.</summary>
    public static Addition WithSize(this Addition paint, Observation row)
    {
        var (millilitres, grams) = Size(row);
        if (grams is null) millilitres ??= paint.VolumeMl;
        return paint with
        {
            VolumeMl = millilitres,
            WeightG = grams,
            Container = paint.Container ?? (millilitres >= 60 ? Container.Bottle : null),
        };
    }

    /// <summary>
    /// The first of these that speaks: the shop's own field, the only size it offers, the title, the description. A text with
    /// two sizes speaks of a set or of another bottle, and then nothing is known.
    /// </summary>
    public static (int? Millilitres, int? Grams) Size(Observation row)
    {
        if (row.Hints["ml"].Number is { } field and > 0) return ((int)field, null);
        var title = Volumes(row.Name);
        var offered = row.Hints["sizes"].Texts.Select(size => OfferedSize().Match(size)).Where(size => size.Success).ToList();
        if (offered is [var only] && title.Count == 0)
        {
            var amount = Number(only.Groups[1]);
            return only.Groups[2].Value == "ml" ? (amount, null) : (null, amount);
        }
        var said = title.Count > 0 ? title : Volumes(row.Hints["description"].Text ?? "");
        return said is [var volume and > 0] ? (volume, null) : (null, null);
    }

    /// <summary>
    /// The same paint, with what <paramref name="other"/> says where this one is silent. Whether it is sold separately is not
    /// asked: a paint with a page of its own is.
    /// </summary>
    public static Addition Or(this Addition paint, Addition other) => (paint.PriceDate is null ? paint.PricedAs(other) : paint) with
    {
        ProductCode = paint.ProductCode ?? other.ProductCode,
        SourceUrl = paint.SourceUrl.Length > 0 ? paint.SourceUrl : other.SourceUrl,
        Source = paint.Source.Length > 0 ? paint.Source : other.Source,
        Status = paint.Status ?? other.Status,
        ImageUrl = paint.ImageUrl ?? other.ImageUrl,
        VolumeMl = paint.VolumeMl ?? other.VolumeMl,
        WeightG = paint.WeightG ?? other.WeightG,
        Container = paint.Container ?? other.Container,
        Ean = paint.Ean ?? other.Ean,
        AdditionalEans = other.AdditionalEans.Count == 0 ? paint.AdditionalEans : Merge.Others(paint.Ean ?? other.Ean, [other.Ean, .. paint.AdditionalEans, .. other.AdditionalEans]),
        ItemNumber = paint.ItemNumber ?? other.ItemNumber,
        Type = paint.Type ?? other.Type,
        Finish = paint.Finish ?? other.Finish,
        Metallic = paint.Metallic ?? other.Metallic,
        Opacity = paint.Opacity ?? other.Opacity,
        SupersededBy = paint.SupersededBy ?? other.SupersededBy,
    };

    /// <summary>At the price that <paramref name="other"/> has, and since then; at none where that is null.</summary>
    public static Addition PricedAs(this Addition paint, Addition? other) =>
        paint with { PriceEur = other?.PriceEur, PriceGbp = other?.PriceGbp, PriceUsd = other?.PriceUsd, PriceDate = other?.PriceDate };

    /// <summary>What the harvest says of a paint that the archive has.</summary>
    public static Enrichment ToEnrichment(this Addition paint) => new()
    {
        Sku = paint.ProductCode,
        Status = paint.Status,
        SourceUrl = paint.SourceUrl.Length > 0 ? paint.SourceUrl : null,
        Source = paint.Source.Length > 0 ? paint.Source : null,
        ImageUrl = paint.ImageUrl,
        VolumeMl = paint.VolumeMl,
        WeightG = paint.WeightG,
        Container = paint.Container,
        PriceGbp = paint.PriceGbp,
        PriceUsd = paint.PriceUsd,
        PriceEur = paint.PriceEur,
        PriceDate = paint.PriceDate,
        Ean = paint.Ean,
        EanFrom = paint.EanFrom,
        AdditionalEans = paint.AdditionalEans,
        ItemNumber = paint.ItemNumber,
        Type = paint.Type,
        Finish = paint.Finish,
        Metallic = paint.Metallic,
        Opacity = paint.Opacity,
        SupersededBy = paint.SupersededBy,
    };

    private static List<int> Volumes(string text) => [.. Volume().Matches(Html.Collapsed(text, " ")).Select(size => Number(size.Groups[1])).Distinct()];

    private static int Number(Group digits) => int.Parse(digits.ValueSpan, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\b([0-9]{1,4})\s?ml\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Volume();
    [GeneratedRegex(@"^([0-9]{1,4}) (ml|g)\z", RegexOptions.CultureInvariant)] private static partial Regex OfferedSize();
}
