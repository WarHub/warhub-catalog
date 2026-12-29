using System.Text.Json.Serialization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Shops made with PrestaShop. They give a shelf as data when asked the way their own pages ask.</summary>
public static class PrestaShop
{
    private static readonly IReadOnlyDictionary<string, string> AsData = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["X-Requested-With"] = "XMLHttpRequest",
        ["Accept"] = "application/json",
    };

    /// <param name="Manufacturer">Of a product of which the shop names no maker.</param>
    /// <param name="Shelves">The paths of the shelves that together hold everything. A product may stand on several.</param>
    public sealed record Options(string Manufacturer, IReadOnlyList<string> Shelves)
    {
        /// <summary>Of every price. Absent where the shop's is one that we do not keep.</summary>
        public Currency? Currency { get; init; }
    }

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var own = run.Maker(options.Manufacturer);
        var products = new List<PrestaProduct>();
        foreach (var path in options.Shelves)
            for (int page = 1, last = 1; page <= last; page++)
            {
                var shelf = await run.Site.GetJson<Shelf>($"{path}?page={page}", stop, AsData);
                products.AddRange(shelf.Products);
                last = shelf.Pagination.PagesCount;
            }
        return new([.. products.DistinctBy(product => product.Id, StringComparer.Ordinal).Select(product => ToRow(product, MakerOf(product.Maker), options.Currency))], Full: true);

        // Null for a maker that we do not list: a maker's shop resells what others make.
        string? MakerOf(string? name) => string.IsNullOrEmpty(name) ? own : run.Source.MakerByVendor.GetValueOrDefault(name) ?? run.Data.Taxonomy.MakerOfVendor(name);
    }

    public static Row ToRow(PrestaProduct product, string? maker, Currency? currency) => new(product.Id, Html.Collapsed(product.Name, ""))
    {
        Url = product.Url.Split('?', '#')[0], // the rest says from which shelf one came
        Manufacturer = maker,
        Sku = string.IsNullOrEmpty(product.Reference) ? null : product.Reference,
        ImageUrl = product.Cover?.Large?.Url ?? product.Cover?.Medium?.Url,
        Prices = currency is { } known ? Prices.Of(known, product.ListPrice) : default,
        Hints = new()
        {
            ["vendor"] = string.IsNullOrEmpty(product.Maker) ? null : product.Maker,
            ["categories"] = string.IsNullOrEmpty(product.CategoryName) ? null : new[] { Html.Decode(product.CategoryName) },
        },
    };

    private sealed record Shelf(IReadOnlyList<PrestaProduct> Products, Pagination Pagination);

    private sealed record Pagination([property: JsonPropertyName("pages_count"), JsonRequired] int PagesCount);
}

public sealed record PrestaProduct
{
    [JsonPropertyName("id_product")]
    public required string Id { get; init; }
    /// <summary>With entities in it.</summary>
    public required string Name { get; init; }
    public required string Url { get; init; }
    /// <summary>The maker's number.</summary>
    public string? Reference { get; init; }
    [JsonPropertyName("manufacturer_name")]
    public string? Maker { get; init; }
    /// <summary>The shelf the shop files it under.</summary>
    [JsonPropertyName("category_name")]
    public string? CategoryName { get; init; }
    public Pictures? Cover { get; init; }
    /// <summary>The price without the sale.</summary>
    [JsonPropertyName("regular_price_amount")]
    public decimal? ListPrice { get; init; }

    public sealed record Pictures(Picture? Large, Picture? Medium);

    public sealed record Picture(string? Url);
}
