using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Makers' own shops made with WooCommerce.</summary>
public static class Woo
{
    private const int DaysBetweenReadings = 90;

    /// <param name="Manufacturer">Whose shop it is; the list does not say.</param>
    /// <param name="Currency">Of every price.</param>
    public sealed record Options(string Manufacturer, Currency Currency) : IJsonOnDeserialized
    {
        /// <summary>A pattern for the maker's number at the start of a name, where <c>sku</c> holds a number of the shop's own.</summary>
        public string? SkuInName { get; init; }
        /// <summary>The products' pages state barcodes that the list does not.</summary>
        public bool GtinFromJsonLd { get; init; }

        void IJsonOnDeserialized.OnDeserialized() => DataPattern.Check(SkuInName);
    }

    /// <summary>What the products' pages said when they were last read, by the number of the product.</summary>
    public sealed record Pages
    {
        public IReadOnlyDictionary<string, string> Gtin { get; init; } = ReadOnlyDictionary<string, string>.Empty;
        /// <summary>How often a page was read and had no barcode.</summary>
        public IReadOnlyDictionary<string, int> DetailMisses { get; init; } = ReadOnlyDictionary<string, int>.Empty;
        /// <summary>Where the page of a product leads now that the shop has taken it down, or the status it answers with.</summary>
        public IReadOnlyDictionary<string, string> Gone { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    }

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var products = await WooShop.List(run.Site, stop);
        var counts = new Tally { ["products_seen"] = products.Count };
        var pages = options.GtinFromJsonLd ? await ReadPages(run, products, counts, stop) : new();
        var mapping = run.Data.Taxonomy.MappingOf(run.Source.Id);
        return new([.. products.Select(product => ToRow(product, maker, pages, options, mapping, run.Source))], Full: true) { Cursor = pages, Counts = counts };
    }

    private static async Task<Pages> ReadPages(SourceRun run, IReadOnlyList<WooProduct> products, Tally counts, CancellationToken stop)
    {
        var known = run.Cursor<Pages>();
        var listed = products.Select(Number).ToHashSet(StringComparer.Ordinal);
        Dictionary<string, T> Kept<T>(IReadOnlyDictionary<string, T> notes) => notes.Where(note => listed.Contains(note.Key)).ToDictionary(StringComparer.Ordinal);
        var (gtin, misses, gone) = (Kept(known.Gtin), Kept(known.DetailMisses), Kept(known.Gone));
        await DetailQueue.Read(Due(products, known, run.Today), run.Budget, counts, async product =>
        {
            var number = Number(product);
            var page = await run.Site.GetText(product.Permalink!, stop);
            gone.Remove(number);
            if (JsonLd.Products(page).Select(node => Barcode.Digits(JsonLd.Barcode(node))).FirstOrDefault(digits => digits is not null) is { } barcode)
            {
                counts["gtins_found"]++;
                gtin[number] = barcode;
                misses.Remove(number);
            }
            else if (!gtin.ContainsKey(number)) misses[number] = misses.GetValueOrDefault(number) + 1; // one we know stays: a barcode does not change
        }, (product, failure) =>
        {
            if (failure.Location is null && failure.Status is not (404 or 410)) return false;
            counts["pages_gone"]++;
            gone[Number(product)] = failure.Location ?? $"{failure.Status}";
            return true;
        });
        return new() { Gtin = gtin, DetailMisses = misses, Gone = gone };
    }

    /// <summary>
    /// First the products whose barcode is still open, the ones never read before the others. Then those whose turn it is: a
    /// list without dates does not say which page has changed, so each is read again once in a while.
    /// </summary>
    public static IReadOnlyList<WooProduct> Due(IReadOnlyList<WooProduct> products, Pages known, DateOnly today)
    {
        bool IsOpen(WooProduct product) => Barcode.Digits(product.Barcode) is null && !known.Gtin.ContainsKey(Number(product)) && !known.Gone.ContainsKey(Number(product))
            && known.DetailMisses.GetValueOrDefault(Number(product)) < DetailQueue.MostMisses;
        bool HasItsTurn(WooProduct product) => (today.DayNumber + 1 - product.Id) % DaysBetweenReadings == 0;
        var readable = products.Where(product => !string.IsNullOrEmpty(product.Permalink)).OrderBy(product => product.Id).ToLookup(IsOpen);
        return [.. readable[true].OrderBy(product => known.DetailMisses.ContainsKey(Number(product))), .. readable[false].Where(HasItsTurn)];
    }

    public static Row ToRow(WooProduct product, string maker, Pages pages, Options options, Mapping mapping, Source source)
    {
        var shelves = product.CategorySlugs;
        var (name, sku) = NameAndCode(product, options.SkuInName);
        var hints = new Hints
        {
            ["categories"] = shelves.ToArray(),
            ["gameSystem"] = shelves.Select(shelf => mapping.GameSystem.GetValueOrDefault(shelf)).FirstOrDefault(game => game is not null),
            ["faction"] = shelves.Select(shelf => mapping.Faction.GetValueOrDefault(shelf)).FirstOrDefault(army => army is not null),
            ["pageGone"] = pages.Gone.GetValueOrDefault(Number(product)),
        };
        BoxText.AddTo(hints, source, maker, $"{product.ShortDescription}\n{product.Description}");
        return new(Number(product), name)
        {
            Url = product.Permalink,
            Manufacturer = maker,
            Sku = sku,
            Ean = Barcode.Digits(product.Barcode) ?? pages.Gtin.GetValueOrDefault(Number(product)),
            ImageUrl = product.Picture,
            Availability = product.Availability,
            Prices = Prices.Of(options.Currency, product.Prices?.ListPrice),
            Hints = hints,
        };
    }

    private static (string Name, string? Code) NameAndCode(WooProduct product, string? codeInName)
    {
        var name = Html.Decode(product.Name);
        if (codeInName is not null && DataPattern.Find($@"\A(?:{codeInName})").Match(name) is { Success: true } code
            && Html.Spaced(name[code.Length..].TrimStart(' ', '\t', ':', '.', '-', '–', '—')) is { Length: > 0 } rest)
            return (rest, code.Value);
        return (name, string.IsNullOrEmpty(product.Sku) ? null : product.Sku);
    }

    private static string Number(WooProduct product) => $"{product.Id}";
}
