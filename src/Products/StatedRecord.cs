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
        var (status, isOffEveryShelf) = Lifecycle.Of(entity.Members);
        var (name, sku) = (NameOf(rows), SkuOf(rows, code));
        var (category, description, role) = (rows.Hint("category").Text, rows.Hint("description").Text, rows.Hint("role").Text);
        var (games, gamesBasis) = GamesOf(rows, taxonomy);
        var (contents, contentsFrom) = BoxItems.Of(rows, description, sku, name);
        var product = new Product
        {
            Id = entity.Id, Name = name, Manufacturer = entity.Members[0].Maker!, ProductCode = code, Sku = sku,
            Ean = barcodes.Primary, EanConfidence = barcodes.Confidence, AdditionalEans = barcodes.Others,
            AdditionalCodes = Join.Sorted(entity.Members.Select(row => row.OtherCode).OfType<string>()),
            GameSystems = games, GameSystemsBasis = gamesBasis,
            Faction = rows.First("faction", row => taxonomy.KnownFaction(Statements.HintOf(row, "faction").Text)),
            Category = category, CategoryBasis = category is null ? Basis.Unknown : Basis.Stated,
            Role = role is null ? null : Json.ReadWord<Role>(role), RoleBasis = role is null ? null : Basis.Stated,
            Packaging = rows.Hint("packaging").Text, Quantity = (int?)rows.Hint("quantity").Number,
            VolumeMl = (int?)rows.Hint("volumeMl").Number, WeightG = (int?)rows.Hint("weightG").Number,
            Status = status, Availability = isOffEveryShelf ? "unknown" : rows.First("availability", row => row.Stated.Availability is { Length: > 0 } stock ? stock : null),
            FirstSeen = entity.Members.Min(row => row.Stated.FirstSeen),
            PriceGbp = Price("priceGbp", row => row.PriceGbp), PriceUsd = Price("priceUsd", row => row.PriceUsd),
            PriceEur = Price("priceEur", row => row.PriceEur), PriceCad = Price("priceCad", row => row.PriceCad),
            Url = rows.First("url", UrlOf), ImageUrl = rows.First("imageUrl", PictureOf), Description = description,
            Contents = contents, ContentsFrom = contentsFrom,
            Evidence = Join.Sorted(entity.Members.Select(row => row.Stated.Key)),
        };
        return new(product, barcodes.Doubt);

        // A price in the web archive is the last one of what is sold no longer, and an old one of what is.
        decimal? Price(string field, Func<Observation, decimal?> price) =>
            rows.First(field, row => status == Status.Current && ArchivedAt(row) is not null ? null : price(row.Stated));
    }

    /// <summary>
    /// The name, whole and in the form that a search finds. A source that cuts long names is completed by another whose name
    /// begins the same.
    /// </summary>
    private static string NameOf(Statements rows)
    {
        var ordered = rows.For("name").ToList();
        var name = ordered[0].Name;
        // Cut at a space, the name is one shorter.
        if (ordered[0].Source.NamesCutAt is { } length && name.Length >= length - 1 && name[^1] != ')')
        {
            var beginning = Letters(name);
            name = ordered.Select(row => row.Name).FirstOrDefault(IsLonger) ?? name;

            bool IsLonger(string other) => Letters(other).Length > beginning.Length && Letters(other).StartsWith(beginning, StringComparison.Ordinal);
        }
        return LooseEnd().Replace(name, "").Normalize(NormalizationForm.FormC);

        static string Letters(string name) => string.Concat(name.ToLowerInvariant().Where(char.IsLetterOrDigit));
    }

    /// <summary>
    /// The number a shop sells it under: one that holds the maker's code before any other, and none that is filed under
    /// another code. The number of a shop's page is nobody's number for the product, unless it holds the code.
    /// </summary>
    private static string? SkuOf(Statements rows, string? code)
    {
        var numbers = rows.For("sku").Where(row => code is null || row.FiledCode is null || row.FiledCode == code)
            .Where(row => row.Stated.Sku is { Length: > 0 } sku && !NoNumber().IsMatch(sku)).ToList();
        return (numbers.Find(HoldsCode) ?? numbers.Find(row => !row.Source.SkuIsListingId))?.Stated.Sku;

        bool HoldsCode(Listing row) => code is not null && Squashed(row.Stated.Sku!).Contains(Squashed(code), StringComparison.Ordinal);

        static string Squashed(string text) => string.Concat(text.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit));
    }

    /// <summary>The game that a row states, or else the one that the shelf of a price list stands for.</summary>
    private static (IReadOnlyList<string> Games, Basis? Basis) GamesOf(Statements rows, Taxonomy taxonomy)
    {
        if (rows.First("gameSystems", row => Statements.HintOf(row, "gameSystem").Text) is { } stated) return ([stated], Basis.Stated);
        return rows.First("gameSystems", OfShelf) is { } mapped ? ([mapped], Basis.Mapped) : ([], null);

        string? OfShelf(Listing row) =>
            row.Stated.Hints["tradeCategory"].Text is { } shelf ? taxonomy.MappingOf(row.Source.Id).GameSystem.GetValueOrDefault(shelf.Split(" - ")[0]) : null;
    }

    private static string? UrlOf(Listing row) =>
        row.Stated.Url is not { Length: > 0 } url ? null : ArchivedAt(row) is { } moment ? $"https://web.archive.org/web/{moment}/{url}" : url;

    private static string? PictureOf(Listing row) => row.Stated.ImageUrl is { Length: > 0 } picture && !NoPicture().IsMatch(picture) ? picture : null;

    private static string? ArchivedAt(Listing row) => row.Stated.Hints["archiveTimestamp"].Text;

    [GeneratedRegex(@"\s*[-–,;:]+\z", RegexOptions.CultureInvariant)] private static partial Regex LooseEnd();

    // A note that there is none, the logo of a brand, the background of a page.
    [GeneratedRegex(@"coming[-_ ]?soon|(?<![a-z])no-?image|/product-default|/demo_[0-9a-f]{8}-|/vallejo-logo|\);\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex NoPicture();

    // A word, a note, or the id that a shop's software gave.
    [GeneratedRegex(@"\A(?:bundle|not ?an ?item|not available|.*\(used elsewhere\)|[0-9]{7}_[0-9]{5}|[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12})\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex NoNumber();
}
