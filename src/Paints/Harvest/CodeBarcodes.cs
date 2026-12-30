using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// The barcodes of a maker whose own shop states none, found by the maker's code: in the product catalog, in other shops, or
/// in the code itself. One wrong digit names another product, so nobody is believed without a check.
/// </summary>
internal static partial class CodeBarcodes
{
    public static void Add(BrandReading brand)
    {
        if (brand.Rules.Barcodes is not { } rule) return;
        if (rule.OfProducts) OfProducts(brand);
        if (rule.Article is not null || rule.Named is not null) OfShops(brand, rule);
    }

    /// <summary>
    /// Adds barcodes to a paint. The one it is published under stays its first, because the others may only be of a newer label,
    /// unless a shop says that it is of a bottle of <paramref name="anotherSize"/>.
    /// </summary>
    public static Entry State(BrandReading brand, Paint paint, IReadOnlyList<string> barcodes, IReadOnlySet<string>? anotherSize = null)
    {
        var entry = brand.EntryOf(paint);
        if (entry.Paint.Ean is { } own && barcodes.All(barcode => barcode == own || entry.Paint.AdditionalEans.Contains(barcode, StringComparer.Ordinal))) return entry;
        var first = entry.Paint.Ean ?? (paint.Ean is { } published && anotherSize?.Contains(published) != true ? published : barcodes[0]);
        entry.Paint = entry.Paint with
        {
            Ean = barcodes.Contains(first, StringComparer.Ordinal) ? first : entry.Paint.Ean,
            AdditionalEans = [.. entry.Paint.AdditionalEans.Union(barcodes.Where(barcode => barcode != first), StringComparer.Ordinal)],
        };
        return entry;
    }

    /// <summary>The shops' barcodes that the join of products has judged. A code that two products carry gives none.</summary>
    private static void OfProducts(BrandReading brand)
    {
        var byCode = brand.MakerProducts.Where(product => product.ProductCode is not null && product.Ean is not null)
            .GroupBy(product => product.ProductCode!, StringComparer.Ordinal).Where(same => !same.Skip(1).Any()).ToDictionary(same => same.Key, same => same.First(), StringComparer.Ordinal);
        foreach (var addition in brand.Added.Where(addition => addition.Paint.Ean is null))
            Give(addition, addition.Paint.Name, addition.Paint.ProductCode);
        foreach (var paint in brand.Archive.Paints.Where(paint => brand.AddedWith(paint.ProductCode) is null && !brand.Archive.WithCode(paint.ProductCode).Skip(1).Any()))
            Give(null, paint.Name, paint.ProductCode, paint);

        void Give(Entry? entry, string name, string? code, Paint? paint = null)
        {
            if (!byCode.TryGetValue(code ?? "", out var product)) return;
            if (!ShareWord(name, product.Name))
            {
                brand.Refuse(name, code, product.Url, product.Id, $"the product with this code is called {product.Name}");
                return;
            }
            if (product.AdditionalEans.Prepend(product.Ean!).Where(ean => Barcode.Canonical(ean) is not null).ToList() is not [var first, .. var others]) return;
            var known = entry ?? brand.EntryOf(paint!);
            // The maker's own rules may have found one before. That one stays the first.
            if (known.Paint.Ean is { } found) known.Paint = known.Paint with { AdditionalEans = [.. known.Paint.AdditionalEans.Union(others.Prepend(first), StringComparer.Ordinal).Where(ean => ean != found)] };
            else
                known.Paint = known.Paint.Or(new() { Name = "", Set = "", SourceUrl = product.Url ?? "", Source = product.Id }) with { ProductCode = code, Ean = first, AdditionalEans = others, EanFrom = product.Id };
        }
    }

    /// <summary>What shops state. No other barcode is believed where the maker makes them of its codes.</summary>
    private static void OfShops(BrandReading brand, BarcodeRule rule)
    {
        var rows = Rows(brand, rule);
        var shops = rows.Select(row => (row.Code, row.Item.Ean, row.Item.Store)).Distinct().ToLookup(row => (row.Code, row.Ean));
        // A paint that was renamed kept its number. The barcode goes to the one that has its place.
        // Where one number is a colour in several ranges, shops name each pot by its item number.
        var numbered = brand.Archive.Paints.OrderBy(paint => paint.SupersededBy is null)
            .SelectMany(paint => paint.Skus.Select(sku => sku.Code).Prepend(paint.ProductCode).OfType<string>().Select(number => (Number: number, Paint: paint))).ToList();
        var byCode = new Dictionary<string, Paint>(StringComparer.Ordinal);
        foreach (var (number, paint) in numbered) byCode[Comparable(brand.Maker, number)] = paint;
        foreach (var (number, paint) in numbered) byCode[number] = paint; // 57 and 057 may be two paints
        var stated = new List<(Paint Paint, StoreItem Item)>();
        var anotherSize = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (row, article, code) in rows)
        {
            // A spreadsheet drops the 0 before a UPC. Most numbers of 11 digits are none, so only one of the maker's own gets it back.
            var item = row.Ean.Length == 11 && IsOfMaker("00" + row.Ean) ? row with { Ean = "00" + row.Ean } : row;
            var barcode = item.Ean;
            // Outside the maker's own numbers two shops that say the same have read it from the bottle.
            var isConfirmed = brand.Maker.BarcodeBlock is not null ? barcode == code
                : IsOfMaker(barcode) || shops[(code, barcode)].Skip(1).Any();
            if (!isConfirmed || Barcode.Canonical(barcode) is null) Refuse(item, $"rejected barcode {barcode}");
            else if (byCode.GetValueOrDefault(article, byCode.GetValueOrDefault(code)!) is not { } paint) Refuse(item, code.Length == 0 ? "no paint that is sold has this name alone" : "no paint of the catalog has this code");
            else if (item.VolumeMl is { } size && paint.Details.VolumeMl is { } own && size != own)
            {
                anotherSize.Add(barcode);
                Refuse(item, $"rejected barcode {barcode}: it is of {size} ml, and the paint has {own}");
            }
            else stated.Add((paint, item));
        }
        var holders = stated.ToLookup(row => row.Item.Ean, row => row.Paint, StringComparer.Ordinal);
        foreach (var said in stated.Where(row => IsOnlyOf(row.Paint, row.Item)).GroupBy(row => row.Paint.Id, StringComparer.Ordinal))
        {
            var (paint, first) = said.First();
            var entry = State(brand, paint, [.. said.Select(row => row.Item.Ean)], anotherSize);
            entry.Paint = entry.Paint.Or(new() { Name = "", Set = "", SourceUrl = first.Url, Source = first.Store });
        }

        bool IsOfMaker(string barcode) => rule.Begin is { } begin && DataPattern.Find($"^(?:{begin})").IsMatch(barcode);

        bool IsOnlyOf(Paint paint, StoreItem item)
        {
            if (OtherWith(brand, item.Ean, paint, holders[item.Ean]) is not { } other) return true;
            Refuse(item, $"rejected barcode {item.Ean}: {other.ProductCode} has it too");
            return false;
        }

        void Refuse(StoreItem item, string reason) => brand.Refuse(item.Name, item.Sku, item.Url, item.Store, reason);
    }

    /// <summary>
    /// Another paint that shops or the archive give this barcode to: a mistake, and nobody can tell whose. Null when there is
    /// none, or when the paint is published with it.
    /// </summary>
    public static Paint? OtherWith(BrandReading brand, string barcode, Paint paint, IEnumerable<Paint> holders) => paint.Barcodes.Contains(barcode, StringComparer.Ordinal) ? null
        : holders.Concat(brand.Archive.WithBarcode(barcode)).FirstOrDefault(other => other.Id != paint.Id && other.SupersededBy != paint.Id);

    /// <summary>The rows whose article number holds a code of the maker, and where names count the others too: with no code if the name does not say which paint.</summary>
    private static List<(StoreItem Item, string Article, string Code)> Rows(BrandReading brand, BarcodeRule rule)
    {
        var called = rule.Named is not { } name ? null : brand.Archive.Paints.ToLookup(paint => NameKey.Letters(DataPattern.Whole(name).Match(paint.Name).Groups[1].Value), StringComparer.Ordinal);
        return [.. from item in brand.StoreItems
            let article = rule.Article is { } pattern ? DataPattern.Whole(pattern).Match(item.Sku) : Match.Empty
            where article.Success || called is not null
            let code = article.Success ? article.Groups[1].Value : CodeOf(item.Name)
            select (item, code, Comparable(brand.Maker, code))];

        // An older paint of the same name may be what the shop still has.
        string CodeOf(string name) => called![NameKey.Letters(name)].ToList() is [{ Status: Status.Current, ProductCode: { } code }] ? code : "";
    }

    /// <summary>
    /// The barcode that is made of the code, or the code as shops write it: they leave out its dash or the zeros before the
    /// number or add some, write Ex as EX, and leave out the letters AK before those of Abteilung 502.
    /// </summary>
    private static string Comparable(PaintMaker maker, string code) =>
        maker.BarcodeOf(code) ?? AbteilungOnly().Replace(FirstZeros().Replace(code.ToUpperInvariant().Replace("-", "", StringComparison.Ordinal), ""), "AKABT");

    /// <summary>The code has found the paint, so one word is enough, give or take its spelling: Ochre and Ocher, Viscera and Visceral.</summary>
    private static bool ShareWord(string name, string other) => Words(name).Any(word => Words(other).Any(otherWord => NameKey.Likeness(word, otherWord) >= 0.75));

    private static List<string> Words(string name) => [.. Word().Matches(name.ToLowerInvariant()).Select(word => word.Value)];

    [GeneratedRegex("(?<![0-9])0+(?=[0-9])", RegexOptions.CultureInvariant)] private static partial Regex FirstZeros();
    [GeneratedRegex("^ABT", RegexOptions.CultureInvariant)] private static partial Regex AbteilungOnly();
    [GeneratedRegex(@"\p{L}{3,}|[0-9]+", RegexOptions.CultureInvariant)] private static partial Regex Word();
}
