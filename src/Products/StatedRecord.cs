using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>The record of a product as its rows alone give it. Each field is the first statement about it, the most believed first.</summary>
/// <param name="BarcodeDoubt">The remark that a person has to choose the primary barcode.</param>
internal sealed partial record StatedRecord(Product Product, Remark? BarcodeDoubt)
{
    /// <param name="preferred">The primary barcode, where a person decided it.</param>
    public static StatedRecord Of(Entity entity, string? preferred, Taxonomy taxonomy)
    {
        // The end of an id is a code only when a row has it. Otherwise it is the slug of a name.
        var ending = Join.CodeIn(entity.Id);
        var code = entity.Members.Any(row => row.Code == ending) ? ending : null;
        var rows = new Statements(entity.Members);
        var barcodes = BarcodeChoice.Of(entity, code, preferred);
        var (status, statusBasis) = Lifecycle.Of(entity.Members);
        // The newest one. That of an old copy is the last one known of what is sold no longer.
        var priced = rows.For("priceGbp").Where(row => row.IsAtMaker && PricesOf(row).Any(price => price > 0)).OrderByDescending(row => row.LastShown).FirstOrDefault();
        var (name, sku) = (NameOf(rows), code is null ? SkuOf(rows) : null);
        var (category, description, role) = (rows.Hint("category").Text, rows.Hint("description").Text, rows.Hint("role").Text);
        var (games, gamesBasis) = GamesOf(rows, taxonomy);
        var (contents, contentsFrom) = BoxItems.Of(rows, description, code ?? sku, name);
        var product = new Product
        {
            Id = entity.Id, Name = name, ProductCode = code, Sku = sku,
            Ean = barcodes.Primary, EanConfidence = barcodes.Confidence, AdditionalEans = barcodes.Others,
            ShortCode = rows.First("shortCode", row => taxonomy.Codes.ShortCode(row.Maker!, row.Stated.Hints["sscCode"].Text ?? row.Stated.Sku, row.Name)),
            AdditionalCodes = Join.Sorted(entity.Members.Select(row => row.OtherCode).OfType<string>()),
            GameSystems = games, GameSystemsBasis = gamesBasis,
            Range = rows.First("range", row => row.Source.IsMakersOwn(row.Maker) ? row.Source.Range?.Of(row.Stated) : null),
            Faction = rows.First("faction", row => taxonomy.KnownFaction(Statements.HintOf(row, "faction").Text)),
            Category = category, CategoryBasis = category is null ? Basis.Unknown : Basis.Stated,
            Role = role is null ? null : Json.ReadWord<Role>(role), RoleBasis = role is null ? null : Basis.Stated,
            Packaging = rows.Hint("packaging").Text, Quantity = PackIn(name),
            VolumeMl = (int?)rows.Hint("volumeMl").Number, WeightG = (int?)rows.Hint("weightG").Number,
            Status = status, StatusBasis = statusBasis,
            Availability = rows.First("availability", row => Lifecycle.IsOnSale(row) && row.Stated.Availability is { Length: > 0 } and not "unknown" ? row.Stated.Availability : null),
            PriceGbp = Price(priced?.Stated.PriceGbp), PriceUsd = Price(priced?.Stated.PriceUsd), PriceEur = Price(priced?.Stated.PriceEur), PriceCad = Price(priced?.Stated.PriceCad),
            PriceDate = priced is null ? null : priced.CopiedOn ?? priced.Stated.PriceSince ?? priced.Stated.FirstSeen,
            Url = rows.First("url", UrlOf), ImageUrl = rows.First("imageUrl", PictureOf),
            Contents = contents, ContentsFrom = contentsFrom,
            Evidence = Join.Sorted(entity.Members.Select(row => row.Stated.Key)),
        };
        return new(Dates.AddTo(product, entity.Members), barcodes.Doubt);

        static decimal?[] PricesOf(Listing row) => [row.Stated.PriceGbp, row.Stated.PriceUsd, row.Stated.PriceEur, row.Stated.PriceCad];

        // A shop that has no price for an item says 0.
        static decimal? Price(decimal? amount) => amount > 0 ? amount : null;
    }

    private static int? PackIn(string name) => Pack().Match(name) is { Success: true } pack ? int.Parse(pack.Groups["n"].Value, CultureInfo.InvariantCulture) : null;

    /// <summary>
    /// The name, whole and in the form that a search finds. A source that cuts long names is completed by another whose name
    /// begins the same.
    /// </summary>
    private static string NameOf(Statements rows)
    {
        var ordered = rows.For("name").ToList();
        var (name, source) = (ordered[0].Name, ordered[0].Source);
        // Cut at a space, the name is one shorter.
        if (source.NamesCutAt is { } length && name.Length >= length - 1 && name[^1] != ')')
        {
            var beginning = Letters(name);
            if (ordered.FirstOrDefault(row => IsLonger(row.Name)) is { } whole) (name, source) = (whole.Name, whole.Source);

            bool IsLonger(string other) => Letters(other).Length > beginning.Length && Letters(other).StartsWith(beginning, StringComparison.Ordinal);
        }
        foreach (var (match, words) in source.NameRewrite)
            name = DataPattern.Find(match, ignoreCase: true).Replace(name, DataPattern.Replacement(words));
        return LooseEnd().Replace(name, "").Normalize(NormalizationForm.FormC);

        static string Letters(string name) => string.Concat(name.ToLowerInvariant().Where(char.IsLetterOrDigit));
    }

    /// <summary>The number a shop sells it under. That of a shop's page is nobody's number for the product, and a barcode is told elsewhere.</summary>
    private static string? SkuOf(Statements rows) =>
        rows.For("sku").Where(row => !row.Source.SkuIsListingId).Select(row => row.Stated.Sku)
            .FirstOrDefault(sku => sku is { Length: > 0 } && !NoNumber().IsMatch(sku) && Barcode.InNumber(sku) is null);

    /// <summary>The game that a row states, or else the one that the shelf of a price list stands for.</summary>
    private static (IReadOnlyList<string> Games, Basis? Basis) GamesOf(Statements rows, Taxonomy taxonomy)
    {
        if (rows.First("gameSystems", row => Statements.HintOf(row, "gameSystem").Text) is { } stated) return ([stated], Basis.Stated);
        return rows.First("gameSystems", OfShelf) is { } mapped ? ([mapped], Basis.Mapped) : ([], null);

        string? OfShelf(Listing row) =>
            row.Stated.Hints["tradeCategory"].Text is { } shelf ? taxonomy.MappingOf(row.Source.Id).GameSystem.GetValueOrDefault(shelf.Split(" - ")[0]) : null;
    }

    private static string? UrlOf(Listing row) =>
        row.Stated.Url is not { Length: > 0 } url ? null : ArchivedAt(row) is { } moment ? $"https://web.archive.org/web/{moment}/{url.Replace(":80/", "/", StringComparison.Ordinal)}" : url;

    private static string? PictureOf(Listing row) => row.Stated.ImageUrl is { Length: > 0 } picture && !NoPicture().IsMatch(picture) ? picture : null;

    private static string? ArchivedAt(Listing row) => row.Stated.Hints["archiveTimestamp"].Text;

    // "Abaddon Black (6-Pack)", "Bases (pack of 30)"
    [GeneratedRegex(@"[(\[] *(pack of (?<n>[1-9][0-9]{0,2})|(?<n>[1-9][0-9]{0,2})[ -]?pack) *[)\]]", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)] private static partial Regex Pack();
    [GeneratedRegex(@"\s*[-–,;:]+\z", RegexOptions.CultureInvariant)] private static partial Regex LooseEnd();

    // A note that there is none, the logo of a brand, the background of a page.
    [GeneratedRegex(@"coming[-_ ]?soon|(?<![a-z])no-?image|/product-default|/demo_[0-9a-f]{8}-|/vallejo-logo|\);\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex NoPicture();

    // A word, a note, or the id that a shop's software gave.
    [GeneratedRegex(@"\A(?:bundle|not ?an ?item|not available|.*\(used elsewhere\)|[0-9]{7}_[0-9]{5}|[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12})\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex NoNumber();
}
