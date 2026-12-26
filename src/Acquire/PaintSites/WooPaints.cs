using System.Collections.ObjectModel;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Paint makers' own shops made with WooCommerce, read shelf by shelf. Their lists say all we keep.</summary>
public static class WooPaints
{
    /// <param name="Categories">The shelves with paints, by name or number.</param>
    public sealed record Options(string Manufacturer, IReadOnlyList<string> Categories)
    {
        /// <summary>What else the shop wants to be asked, such as <c>lang: en</c>.</summary>
        public IReadOnlyDictionary<string, string> ExtraParams { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    }

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var always = options.ExtraParams.Select(more => $"{more.Key}={more.Value}&");
        Task<IReadOnlyList<WooProduct>> List(string query) => WooShop.List(run.Site, stop, string.Concat(always) + query, shortPageEnds: true);

        var products = new List<WooProduct>();
        foreach (var category in options.Categories) products.AddRange(await List($"category={category}"));
        var rows = new List<Row>();
        foreach (var product in products.DistinctBy(product => product.Id))
            if (product.Variations.Count == 0) rows.Add(ToRow(product, null, maker, run.Source));
            else rows.AddRange(Variants(product, await List($"type=variation&parent={product.Id}")).Select(variant => ToRow(variant.Product, variant.Choice, maker, run.Source)));
        return new(rows, Full: true);
    }

    /// <summary>
    /// A colour that is chosen in the shop is an article with a price of its own. Only the product it belongs to says which colour
    /// it is, and one of which it says nothing has no name.
    /// </summary>
    public static IEnumerable<(WooProduct Product, string Choice)> Variants(WooProduct product, IReadOnlyList<WooProduct> variants)
    {
        var choices = product.Variations.ToDictionary(variation => variation.Id, variation => string.Join(' ', (variation.Attributes ?? []).Select(choice => choice.Value)));
        foreach (var variant in variants)
            if (choices.GetValueOrDefault(variant.Id) is { Length: > 0 } choice)
                yield return (variant with { Name = $"{product.Name}: {choice}", Categories = product.Categories }, choice);
    }

    public static Row ToRow(WooProduct product, string? choice, string maker, Source source)
    {
        var name = Html.Decode(product.Name);
        var sku = string.IsNullOrEmpty(product.Sku) ? null : product.Sku;
        var hints = new Hints
        {
            ["category"] = "paint",
            ["categorySlugs"] = product.CategorySlugs.ToArray(),
            ["variant"] = choice,
            // The sets of a shop without lists of contents name their paints in this text, and nobody has read it better yet.
            ["description"] = source.Contents is null && !string.IsNullOrWhiteSpace(product.ShortDescription) ? product.ShortDescription : null,
        };
        BoxContents.AddTo(hints, source, name, sku, $"{product.ShortDescription}<br>{product.Description}");
        return new($"{product.Id}", name)
        {
            Url = product.Permalink,
            Manufacturer = maker,
            Sku = sku,
            ImageUrl = product.Picture,
            Availability = product.Availability,
            Prices = Prices.Parse(product.Prices?.Currency) is { } currency ? Prices.Of(currency, product.Prices!.ListPrice) : default,
            Hints = hints,
        };
    }
}
