using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>
/// The rows about products, each under its maker and with the product's name alone. The evidence keeps a name as the shop
/// wrote it, with what the shop says about its listing: how it sells, that it is a copy, or damaged, or whose it is.
/// </summary>
public static partial class Listings
{
    /// <summary>What a promotion's app adds to the id of the listing that it copies.</summary>
    private const string CopyEnding = "-sca_clone_freegift";

    public static IReadOnlyList<Listing> Of(
        IReadOnlyDictionary<string, IReadOnlyList<Observation>> evidence, IReadOnlyDictionary<string, Source> sources,
        Matches matches, Taxonomy taxonomy, Review review)
    {
        DataException.ThrowIfAny([.. evidence.Keys.Where(id => !sources.ContainsKey(id))
            .Select(id => new Problem($"data/{DataFolder.EvidencePath(id, DataFolder.Observations)}", null, $"there is no data/{DataFolder.SourceFile(id)}"))]);
        var shops = sources.Values.Where(source => HostOf(source.BaseUrl) is not null).ToLookup(source => HostOf(source.BaseUrl)!, StringComparer.OrdinalIgnoreCase);
        var listings = evidence.SelectMany(source => sources[source.Key].Catalog == Core.Catalog.Products
            ? OfShop(sources[source.Key], source.Value, taxonomy)
            : OfPaintShop(sources[source.Key], source.Value, matches, taxonomy, review)).ToList();
        if (listings.TrueForAll(listing => listing.Source.Catalog != Core.Catalog.Products))
            throw new DataException("data/evidence/products", null, "no source of products has a row, and without evidence there is no catalog");
        return Spelling.WithoutCapitals([.. listings.Select(listing => listing.Speaker == SourceKind.Curated && HostOf(listing.Stated.Url) is { } host ? listing with { ReadAt = [.. shops[host]] } : listing)], evidence.Values);
    }

    private static string? HostOf(string? address) => Uri.TryCreate(address, UriKind.Absolute, out var url) ? url.Host : null;

    private static IEnumerable<Listing> OfShop(Source source, IReadOnlyList<Observation> rows, Taxonomy taxonomy)
    {
        var byKey = rows.ToDictionary(row => row.Key, StringComparer.Ordinal);
        return rows.AsParallel().AsOrdered().Select(stored =>
        {
            var isCopy = stored.Key.EndsWith(CopyEnding, StringComparison.Ordinal);
            var (row, name) = isCopy ? Copied(stored, byKey.GetValueOrDefault(stored.Key[..^CopyEnding.Length]), source)
                : source.Kind == SourceKind.Retailer ? Resold(stored, NameOf(stored, source))
                : (stored, NameOf(stored, source));
            (name, var saysDiscontinued) = WithoutNotes(name);
            return new Listing
            {
                Stated = row, Source = source, Name = name, Maker = MakerOf(row, source, taxonomy), Barcode = BarcodeOf(row, source),
                SaysDiscontinued = saysDiscontinued, GiftCopy = isCopy,
            };
        });
    }

    /// <summary>
    /// The few rows of a paint shop that are products: boxed sets, brushes, thinners. One that has neither a code nor a
    /// barcode is refused, because its name alone would found a product, unless the rule of the source says that it does.
    /// </summary>
    private static IEnumerable<Listing> OfPaintShop(Source source, IReadOnlyList<Observation> rows, Matches matches, Taxonomy taxonomy, Review review)
    {
        foreach (var row in rows)
        {
            var name = Plain(row.Name);
            if (Crossover.Of(source, name, row.Sku, row.Hints) is not { } placement) continue;
            var barcode = BarcodeOf(row, source);
            if (!source.CrossoverToProducts!.WithoutCode && barcode is null && !matches.ReassignCodes.ContainsKey(row.Key) && taxonomy.Codes.Normalize(row.Manufacturer ?? "", row.Sku) is null)
            {
                review.Conflicts.Add(new() { Type = $"{placement.Category}-without-identity", Source = source.Id, Key = row.Key, Sku = row.Sku, Name = name });
                continue;
            }
            var hints = row.Hints.Copy();
            hints["category"] = placement.Category;
            if (placement.Role is { } role) hints["role"] = Json.WordOf(role);
            yield return new Listing { Stated = row with { Hints = hints }, Source = source, Name = NameOf(row, source), Maker = row.Manufacturer, Barcode = barcode };
        }
    }

    private static string? BarcodeOf(Observation row, Source source) =>
        Core.Barcode.Canonical(row.Ean) ?? (source.SkuIsListingId ? null : Core.Barcode.InNumber(row.Sku));

    /// <summary>The maker was looked up on the day of the reading, and our tables have grown since.</summary>
    private static string? MakerOf(Observation row, Source source, Taxonomy taxonomy)
    {
        var number = row.Sku?.Trim() ?? "";
        return source.MakerBySku.FirstOrDefault(maker => number.Length > 0 && DataPattern.Whole(maker.Key, ignoreCase: true).IsMatch(number)).Value
            ?? (row.Hints["vendor"].Text is { } vendor ? source.MakerByVendor.GetValueOrDefault(vendor) ?? taxonomy.MakerOfVendor(vendor) : null)
            ?? row.Manufacturer;
    }

    private static string NameOf(Observation row, Source source)
    {
        var (plain, ending) = (Plain(row.Name), $" - {row.Sku}");
        var name = plain.EndsWith(ending, StringComparison.Ordinal) ? plain[..^ending.Length] : plain;
        foreach (var addition in source.TitleAdds)
            name = DataPattern.Find(addition[0] == '^' ? addition : $@"(?:{addition})\z").Replace(name, "").Trim();
        return name.Length > 0 ? name : plain;
    }

    /// <summary>The name without the slips of a keyboard and of the shop's software.</summary>
    private static string Plain(string name)
    {
        // Between 80 and 9F stand control characters. A shop that has one there means the letter that Windows has there,
        // and so does an entity of that number.
        var text = WindowsLetter().Replace(Html.Decode(name), letter => Html.Decode($"&#{(int)letter.Value[0]};"));
        return Html.Spaced(Invisible().Replace(text, "")).Replace("( ", "(", StringComparison.Ordinal).Replace(" )", ")", StringComparison.Ordinal);
    }

    /// <summary>The original states what is true of both, and stays right when the shop corrects it.</summary>
    private static (Observation Row, string Name) Copied(Observation copy, Observation? original, Source source) => original is null
        ? (WithoutPrices(copy), CopyMarks().Replace(NameOf(copy, source), "").Trim())
        : (WithoutPrices(copy) with { Sku = original.Sku, Ean = original.Ean, Availability = null, Url = null, ImageUrl = null }, NameOf(original, source));

    private static (Observation Row, string Name) Resold(Observation row, string name)
    {
        // The stock of a damaged item is its own, and not the product's.
        if (Damaged().IsMatch(name)) return (row with { Availability = null }, Damaged().Replace(name, ""));
        return (row, InEnglish().Replace(name, "(English)"));
    }

    private static Observation WithoutPrices(Observation row) => row with { PriceGbp = null, PriceUsd = null, PriceEur = null, PriceCad = null };

    /// <summary>
    /// How a thing sells comes and goes while the product stays, and a product without a code is known by its name. Only
    /// that it is discontinued says something about the product.
    /// </summary>
    private static (string Name, bool SaysDiscontinued) WithoutNotes(string listed)
    {
        var (name, saysDiscontinued) = (listed, false);
        for (var note = NoteIn(name); note.Success; note = NoteIn(name))
        {
            name = name.Remove(note.Index, note.Length).Trim();
            saysDiscontinued |= note.Groups["note"].Value.StartsWith("DISCONTIN", StringComparison.OrdinalIgnoreCase);
        }
        return name.Length > 0 ? (name, saysDiscontinued) : (listed, false);
    }

    private static Match NoteIn(string name) =>
        NoteWithin().Match(name) is { Success: true } within ? within
        : NoteAfter().Match(name) is { Success: true } after ? after
        : NoteBefore().Match(name);

    private const string Note =
        @"(?<note>DISCONTIN[\p{L}\p{N}]*|PRE-?ORDERS? ENDED [^\])]+|(?:(?:JAN|FEB|MAR|APR|MAY|JUN|JUL|AUG|SEP|OCT|NOV|DEC)[A-Z]* [0-9]{4}\s+)?PRE-?ORDER(?: \(WAVE [0-9]+\))?" +
        "|SOLD OUT(?: FOR [0-9]{4})?|OUT OF STOCK|NOT AVAILABLE|LIMITED AVAILABILITY|NEW VERSION AVAILABLE|EARLY ACCESS|FIRST RESTOCK|ON SALE|CLEARANCE|FREEZE WARNING|(?:STORE|UK) ONLY)";
    private const RegexOptions AnyCase = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    // "[Special Issue – Sold Out for 2026]": the special issue is the product.
    [GeneratedRegex(@"\s*–\s*" + Note + @"(?=\]\z)", AnyCase)] private static partial Regex NoteWithin();
    [GeneratedRegex(@"(?:^|[\s/–-]+|(?<=[^\p{L}\p{N}_]))[(\[*""]?" + Note + @"[)\]*""]?\z", AnyCase)] private static partial Regex NoteAfter();
    [GeneratedRegex(@"^[(\[*]?" + Note + @"[)\]*]?[\s:–-]+", AnyCase)] private static partial Regex NoteBefore();
    [GeneratedRegex(@"^»|\(100% off\)\z", RegexOptions.CultureInvariant)] private static partial Regex CopyMarks();
    [GeneratedRegex(@"\s*\(ding (?:&|and) dent\)", AnyCase)] private static partial Regex Damaged();
    [GeneratedRegex(@"\(englisch\)", AnyCase)] private static partial Regex InEnglish();
    [GeneratedRegex("[\u0080-\u009F]", RegexOptions.CultureInvariant)] private static partial Regex WindowsLetter();
    // Also what stands for a picture that was pasted with the text.
    [GeneratedRegex("[\\p{Cf}\u0080-\u009F\uFFFC]", RegexOptions.CultureInvariant)] private static partial Regex Invisible();
}
