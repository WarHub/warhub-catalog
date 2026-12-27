using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>Which of the maker's codes a row is about: the one it states, or one that stands elsewhere in it.</summary>
internal static partial class Codes
{
    /// <summary>The code that a person gave the row, or else its number, read as the maker writes it.</summary>
    public static IReadOnlyList<Listing> Stated(IReadOnlyList<Listing> rows, Matches matches, MakerCodes codes) =>
    [
        .. rows.AsParallel().AsOrdered().Select(row =>
        {
            var isRejected = matches.RejectCodes.Contains(row.Stated.Key, StringComparer.Ordinal);
            var filed = isRejected ? null : codes.Normalize(row.Maker!, row.Source.SkuIsListingId ? null : row.Stated.Sku) ?? InTitle(row, codes);
            var given = matches.ReassignCodes.GetValueOrDefault(row.Stated.Key);
            // The shop's own number is kept beside that of the person, unless the person only completed it.
            var isCompleted = given is not null && (filed is null || given.StartsWith(filed, StringComparison.Ordinal));
            return row with { Code = given ?? filed, FiledCode = isCompleted ? given : filed };
        }),
    ];

    private static string? InTitle(Listing row, MakerCodes codes) =>
        row.Source.CodeFromTitle is { } pattern && DataPattern.Find(pattern).Match(row.Stated.Name ?? "") is { Success: true } title
            ? codes.Normalize(row.Maker!, title.Groups[1].Value) : null;

    /// <summary>
    /// Gives a row without a stated code the one that stands in its pack number, the name of its picture, its tags or its
    /// short number. Such a sign is weaker than a barcode, so it does not count where a barcode speaks against it.
    /// </summary>
    /// <param name="bundles">By the id of a bundle, the product in it. The two may share a barcode.</param>
    public static IReadOnlyList<Listing> ReadElsewhere(IReadOnlyList<Listing> rows, IReadOnlyDictionary<string, string> bundles, MakerCodes codes)
    {
        var signs = SignsOf(rows, codes);
        var barcodesOnPage = rows.Where(row => row.Barcode is not null).ToLookup(row => row.Page, row => row.Barcode!, StringComparer.Ordinal);
        // Which code goes with which barcode: as a row states both, and as a page shows them together.
        var stated = rows.Where(row => row is { Code: not null, Barcode: not null }).Select(row => (Id: row.CodeId!, row.Maker, Barcode: row.Barcode!)).ToList();
        var shown = signs.SelectMany(sign => barcodesOnPage[sign.Row.Page].Select(barcode => (sign.Id, sign.Row.Maker, Barcode: barcode))).ToList();
        var barcodesStated = stated.ToLookup(pair => pair.Id, pair => pair.Barcode, StringComparer.Ordinal);
        var barcodesShown = shown.ToLookup(pair => pair.Id, pair => pair.Barcode, StringComparer.Ordinal);
        var codesOf = stated.Concat(shown).ToLookup(pair => (pair.Maker, pair.Barcode), pair => pair.Id);
        var inBundles = bundles.SelectMany(pair => (string[])[pair.Key, pair.Value]).ToHashSet(StringComparer.Ordinal);

        var read = signs.Where(Counts).ToDictionary(sign => sign.Row.Stated.Key, sign => sign.Code, StringComparer.Ordinal);
        return [.. rows.Select(row => read.TryGetValue(row.Stated.Key, out var code) ? row with { Code = code, FiledCode = code } : row)];

        bool Counts(Sign sign)
        {
            var row = sign.Row;
            var onPage = barcodesOnPage[row.Page].ToHashSet(StringComparer.Ordinal);
            var ofCode = barcodesStated[sign.Id].ToHashSet(StringComparer.Ordinal);
            // A row without a barcode has the one of its page.
            string[] barcodes = row.Barcode is { } own ? [own] : [.. onPage];
            if (barcodes.Length == 0) return true;
            // A bundle and the product in it may share a barcode, so it does not matter who else has it, only whether the code is known with others.
            if (inBundles.Contains(sign.Id) && (ofCode.Count == 0 || ofCode.IsSupersetOf(barcodes))) return true;
            // A page with several barcodes does not say whose the code is, and a tag is too weak to go by the page.
            if (barcodes.Length > 1 || (sign.IsTag && row.Barcode is null)) return false;
            // The barcode goes with no other code, and the code with no barcode but those of this page.
            return codesOf[(row.Maker, barcodes[0])].All(id => id == sign.Id) && ofCode.Count == 0 && onPage.IsSupersetOf(barcodesShown[sign.Id]);
        }
    }

    /// <summary>For each row without a stated code, the code that its signs give, if they give only one.</summary>
    private static List<Sign> SignsOf(IReadOnlyList<Listing> rows, MakerCodes codes)
    {
        var stated = rows.Where(row => row.Code is not null).ToList();
        var known = stated.Select(row => row.CodeId!).ToHashSet(StringComparer.Ordinal);
        var ofShortNumber = stated.ToLookup(row => (row.Maker, row.Stated.Hints["sscCode"].Text?.Trim()));
        var candidates = rows.Where(row => row.Code is null).SelectMany(Candidates).ToList();
        var pagesOf = candidates.Select(sign => (sign.Id, sign.Row.Page)).Distinct().ToLookup(sign => sign.Id, sign => sign.Page, StringComparer.Ordinal);
        return
        [
            .. candidates.Where(sign => !IsShelf(sign)).GroupBy(sign => sign.Row.Stated.Key, StringComparer.Ordinal)
                .Where(ofRow => ofRow.Count() == 1).Select(ofRow => ofRow.Single()),
        ];

        // A code that nobody states is the name of a shelf when it is a word or stands on several pages.
        bool IsShelf(Sign sign) => !known.Contains(sign.Id) && (sign.Code.All(char.IsLetter) || pagesOf[sign.Id].Count() > 1);

        IEnumerable<Sign> Candidates(Listing row)
        {
            var number = row.Source.CodeFromImageName ? InPicture(row, codes) : InPackNumber(row, codes);
            if (number is not null) return [new(row, number)];
            var tags = InTags(row, codes);
            if (tags.Count > 0) return tags.Select(tag => new Sign(row, tag, IsTag: true));
            return OfShortNumber(row, ofShortNumber, codes) is { } code ? [new(row, code)] : [];
        }
    }

    /// <summary>
    /// The trade sells paints by the pack, under a number that holds the paint's. The barcode of a pack is its number with a
    /// check digit behind it; when it is that of another product, the row contradicts itself.
    /// </summary>
    private static string? InPackNumber(Listing row, MakerCodes codes)
    {
        var code = codes.PackCode(row.Maker!, row.Stated.Sku);
        var scanned = row.Stated.Ean is { Length: > 0 } printed ? codes.PackCode(row.Maker!, printed[..^1]) : null;
        return scanned is null || scanned == code ? code : null;
    }

    /// <summary>The shop names a picture <c>&lt;its number&gt;-&lt;words of the page's address&gt;-&lt;the maker's number&gt;-&lt;n&gt;.jpg</c>.</summary>
    private static string? InPicture(Listing row, MakerCodes codes)
    {
        if (string.IsNullOrEmpty(row.Stated.Url)) return null;
        var picture = PictureName().Match(row.Stated.ImageUrl ?? "");
        if (!picture.Success || picture.Groups["listing"].Value != row.Stated.Sku) return null;

        // The words are those of the address, but the hyphens between them may not be.
        var words = row.Stated.Url.Split('?')[0].TrimEnd('/').Split('/')[^1].ToLowerInvariant();
        var rest = picture.Groups["rest"].Value.ToLowerInvariant();
        foreach (var letter in words.Where(char.IsLetterOrDigit))
        {
            rest = rest.TrimStart('-', '_');
            if (rest.Length == 0 || rest[0] != letter) return null;
            rest = rest[1..];
        }
        var number = rest.TrimStart('-', '_');
        if (number.Length == rest.Length) return null;
        return codes.Normalize(row.Maker!, number) ?? codes.PackCode(row.Maker!, number);
    }

    /// <summary>A tag of several words is no code, though it may look like one without the spaces.</summary>
    private static List<string> InTags(Listing row, MakerCodes codes) => row.Source.CodeFromHint is not { } hint ? [] :
    [
        .. row.Stated.Hints[hint].Texts.Where(tag => !tag.Trim().Any(char.IsWhiteSpace))
            .Select(tag => codes.Normalize(row.Maker!, tag)).OfType<string>().Distinct(StringComparer.Ordinal),
    ];

    /// <summary>
    /// The maker's short number, where it means one product. The maker gives such a number to a later product again, so half
    /// of the words of the product's name have to be in the title.
    /// </summary>
    private static string? OfShortNumber(Listing row, ILookup<(string?, string?), Listing> ofShortNumber, MakerCodes codes)
    {
        if (codes.ShortCode(row.Maker!, row.Stated.Sku, row.Name) is not { } number) return null;
        var owners = ofShortNumber[(row.Maker, number)].ToList();
        if (owners.Select(owner => owner.Code).Distinct(StringComparer.Ordinal).Count() != 1) return null;
        var (title, words) = (Slug.Product(row.Name).Split('-'), Slug.Product(owners[0].Name).Split('-'));
        var said = words.Count(word => title.Any(other => other == word || (word.Length > 3 && other.StartsWith(word, StringComparison.Ordinal))));
        return 2 * said >= words.Length ? owners[0].Code : null;
    }

    /// <summary>A code that a row does not state, but shows.</summary>
    /// <param name="IsTag">It stands among the tags, and not as a number of the product's own.</param>
    private sealed record Sign(Listing Row, string Code, bool IsTag = false)
    {
        public string Id { get; } = $"{Row.Maker}/{Code}";
    }

    [GeneratedRegex(@"/(?<listing>[0-9]+)-(?<rest>[^/?]+)-[0-9]+\.[a-z]+(?:\?|\z)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex PictureName();
}
