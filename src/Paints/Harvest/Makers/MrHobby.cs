using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// The maker's site has a page for each series, with its codes as "C1～C189、C301": no paint, but it tells which codes are
/// its own. Its distributor in Europe has a page for each paint, and its colour list the finishes and the paints that nobody
/// else names. What the distributor does not sell gets its barcode from shops.
/// </summary>
internal static partial class MrHobby
{
    private const string Distributor = "mfr-mr-hobby-europe";

    /// <summary>What a page of the distributor or of a shop states of an article.</summary>
    /// <param name="Page">Its facts, where it is the distributor's.</param>
    private sealed record Stated(string Number, string Name, string? Ean, string? Url, string Source, Addition? Page = null);

    public static void AddBarcodes(BrandReading brand)
    {
        var added = brand.Added.ToDictionary(entry => Canonical(entry.Paint.ProductCode!), StringComparer.Ordinal);
        var site = ReadSite(brand, added);
        foreach (var (code, entry) in added)
            if (site.TryGetValue(code, out var page)) entry.Paint = entry.Paint with { SourceUrl = page.Url };
        var pages = brand.Rows(Distributor).Where(row => row.Sku is not null).Select(row => new Stated(row.Sku!, row.Name, row.Ean, row.Url, row.SourceId, row.Page()));
        // The distributor comes last: where a pot got a new barcode, the paint is published under the one that shops state.
        var items = brand.StoreItems.Select(item => new Stated(item.Sku, item.Name, item.Ean, item.Url, item.Store)).Concat(pages).Select(item =>
        {
            var number = (item.Number.StartsWith("GUNZE-", StringComparison.Ordinal) ? item.Number["GUNZE-".Length..] : item.Number).Replace("-", "", StringComparison.Ordinal);
            var code = Canonical(brand.Rules.Codes.GetValueOrDefault(number, number));
            return (Item: item, Number: number, Code: code, Ean: Ours(item.Ean ?? ""), Paint: InArchive(brand, code, item.Page is not null || site.ContainsKey(code)));
        }).ToList();
        // A barcode that the distributor states is of that paint, whatever a shop says.
        var holders = items.Where(row => row.Paint is not null && row.Ean is not null).GroupBy(row => row.Ean!, StringComparer.Ordinal)
            .SelectMany(same => same.Any(row => row.Item.Page is not null) ? same.Where(row => row.Item.Page is not null) : same).ToLookup(row => row.Ean!, row => row.Paint!, StringComparer.Ordinal);
        // Where a pot has a short barcode too, the one with the company's number stays the first.
        foreach (var (item, number, code, ean, paint) in items.OrderBy(row => row.Ean is { Length: 8 }))
        {
            var entry = AddedAs(code, paint);
            var page = site.GetValueOrDefault(code);
            if (entry is null && paint is null) Refuse(item.Page is not null || page.Url is not null ? "manufacturer range not in catalog" : "store-only code (tool/finish, or a range the catalog lacks)");
            else if (item.Ean is null) continue;
            else if (ean is null) Refuse($"rejected barcode {item.Ean}");
            else if (paint is not null && CodeBarcodes.OtherWith(brand, ean, paint, holders[ean]) is { } other) Refuse($"rejected barcode {item.Ean}: {other.ProductCode} has it too");
            else if (entry is not null) AddBarcode(entry, ean);
            else
            {
                entry = brand.EntryOf(paint!);
                if (entry.Paint.Ean is null) entry.Paint = entry.Paint with
                {
                    ProductCode = page.Code ?? number,
                    SourceUrl = page.Url ?? item.Url ?? "",
                    Source = page.Url is null ? item.Source : $"mfr-mr-hobby+{item.Source}",
                };
                AddBarcode(entry, ean);
            }

            void Refuse(string reason) => brand.Refuse(item.Name, number, item.Url, item.Source, reason);
        }
        // A page of the same paint in another bottle counts where its own page says nothing.
        foreach (var (item, number, code, _, paint) in items.OrderBy(row => row.Code == Canonical(row.Number)))
        {
            if (item.Page is not { } page || (AddedAs(code, paint) ?? (paint is null ? null : brand.EntryOf(paint))) is not { } entry) continue;
            entry.Paint = entry.Paint with
            {
                ProductCode = entry.Paint.ProductCode ?? number,
                SourceUrl = page.SourceUrl,
                Source = page.Source,
                ImageUrl = page.ImageUrl ?? entry.Paint.ImageUrl,
            };
        }

        // The maker's list has some under the archive's code, and that one is theirs.
        Entry? AddedAs(string code, Paint? paint) => added.GetValueOrDefault(code) ?? added.GetValueOrDefault(Canonical(paint?.ProductCode ?? ""));
    }

    /// <summary>
    /// The barcode, if it can be the maker's: one with the company's number, or a short one of Japan, as small pots have. In
    /// those the company has another number.
    /// </summary>
    private static string? Ours(string stated) =>
        Barcode.Canonical(stated) is { } barcode && (barcode.StartsWith("4973028", StringComparison.Ordinal) || barcode is { Length: 8 } and ['4', '5' or '9', ..]) ? barcode : null;

    /// <summary>The codes on the site, each with the page of its series. A series with codes that nobody names as a paint is told.</summary>
    private static Dictionary<string, (string Code, string Url)> ReadSite(BrandReading brand, Dictionary<string, Entry> added)
    {
        var site = new Dictionary<string, (string Code, string Url)>(StringComparer.Ordinal);
        foreach (var row in brand.Rows("mfr-mr-hobby"))
        {
            var codes = CodesIn(row.Sku ?? "");
            foreach (var code in codes) site.TryAdd(Canonical(code), (code, row.Url!));
            var absent = codes.Where(code => !added.ContainsKey(Canonical(code)) && InArchive(brand, Canonical(code), true) is null).ToList();
            if (codes.Count == 0) brand.Refuse(row, "product number is not a code range");
            else if (absent.Count == codes.Count) brand.Refuse(row, $"manufacturer range absent from catalog ({codes.Count} code{(codes.Count == 1 ? "" : "s")})");
            else if (absent.Count > 0) brand.Refuse(row, $"codes of a known range absent from catalog: {string.Join(", ", absent)}");
        }
        return site;
    }

    private static void AddBarcode(Entry entry, string barcode)
    {
        if (entry.Paint.Ean is null) entry.Paint = entry.Paint with { Ean = barcode };
        else if (entry.Paint.Ean != barcode && !entry.Paint.AdditionalEans.Contains(barcode, StringComparer.Ordinal)) entry.Paint = entry.Paint with { AdditionalEans = [.. entry.Paint.AdditionalEans, barcode] };
    }

    /// <summary>The archive writes 1 for the site's C1, 01 for some, and SP for its S. A shop's code is read so only when the site has it too.</summary>
    private static Paint? InArchive(BrandReading brand, string code, bool isOnSite)
    {
        var (letters, number) = Parts(code);
        string? archived = !isOnSite ? null : letters switch { "C" or "MC" => "", "S" => "SP", _ => null };
        return new[] { archived, letters }.OfType<string>().SelectMany(line => new[] { $"{line}{number}", $"{line}{number:00}", $"{line}{number:000}" }).SelectMany(brand.Archive.WithCode).FirstOrDefault();
    }

    /// <summary>H1 for H01.</summary>
    private static string Canonical(string code) => Code().IsMatch(code) && Parts(code) is var (letters, number) ? $"{letters}{number}" : code.ToUpperInvariant();

    private static (string Letters, int Number) Parts(string code) =>
        Code().Match(code) is { Success: true } parts ? (parts.Groups[1].Value.ToUpperInvariant(), int.Parse(parts.Groups[2].ValueSpan, CultureInfo.InvariantCulture)) : (code, 0);

    /// <summary>Every code in "C1～C3、7": C1, C2, C3, C7. None when a part is no code, or a span that no series is so long for.</summary>
    private static List<string> CodesIn(string text)
    {
        var codes = new List<string>();
        var letters = "";
        foreach (var part in text.Split([',', '，', '、', '・', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var span = Span().Match(part);
            if (!span.Success) return [];
            if (span.Groups["letters"].Length > 0) letters = span.Groups["letters"].Value.ToUpperInvariant();
            var (first, last) = (span.Groups["first"].Value, span.Groups["last"].Success ? span.Groups["last"].Value : span.Groups["first"].Value);
            var from = int.Parse(first, CultureInfo.InvariantCulture);
            var length = int.Parse(last, CultureInfo.InvariantCulture) - from + 1;
            if (length is < 1 or > 400) return [];
            codes.AddRange(Enumerable.Range(from, length).Select(number => letters + number.ToString(CultureInfo.InvariantCulture).PadLeft(first.Length, '0')));
        }
        return codes;
    }

    [GeneratedRegex(@"^([A-Za-z]*)([0-9]{1,9})\z", RegexOptions.CultureInvariant)] private static partial Regex Code();
    [GeneratedRegex(@"^(?<letters>[A-Za-z]*)(?<first>[0-9]{1,9})(?:\s*[～~-]\s*(?:\k<letters>)?(?<last>[0-9]{1,9}))?\z", RegexOptions.CultureInvariant)] private static partial Regex Span();
}
