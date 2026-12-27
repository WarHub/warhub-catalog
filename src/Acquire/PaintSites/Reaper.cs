using System.Text.Json;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// Reaper's own shop. Each of its paint pages holds all its products as data for its script. Some paints are sold in sets
/// only: no page shows them, and the sets that name them are all we know of them.
/// </summary>
public static partial class Reaper
{
    /// <param name="LinePages">The pages of sets first: a set also stands on the page of its range, among the single paints.</param>
    public sealed record Options(string Manufacturer, IReadOnlyList<LinePage> LinePages);

    /// <param name="Line">What we call the page in the hints.</param>
    public sealed record LinePage(string Path, string Line, PageKind Kind);

    public enum PageKind { Set, Single }

    /// <param name="Price">In cents.</param>
    /// <param name="AssociatedProducts">What is in the box: paints, brushes and figures.</param>
    public sealed record Product(string Sku, string Name, int Price, int Inventory, IReadOnlyList<Image> Images, About Meta, IReadOnlyList<Part>? AssociatedProducts)
    {
        public string? Description { get; init; }
        public IEnumerable<Part> Paints => (AssociatedProducts ?? []).Where(part => string.Equals(part.Material, "paint", StringComparison.OrdinalIgnoreCase));
    }

    public sealed record Image(string Filename);

    public sealed record About(IReadOnlyList<string> Color);

    /// <param name="Category">The ranges it belongs to.</param>
    public sealed record Part(string Sku, string Name, IReadOnlyList<string> Category, string? Material);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        List<Row> listed = [], named = [];
        foreach (var page in options.LinePages)
            foreach (var product in Products(await run.Site.GetText(page.Path, stop)))
            {
                var url = run.Source.BaseUrl + page.Path;
                listed.Add(ToRow(product, page, maker, url));
                named.AddRange(product.Paints.Select(paint => ToRow(paint, product, maker, url)));
            }
        return new([.. listed, .. named], Full: true); // the first row of a number stays, so a paint that is only named comes last
    }

    public static bool HasProducts(string html) => Data().IsMatch(html);

    public static IReadOnlyList<Product> Products(string html) => Data().Match(html) is { Success: true } data
        ? JsonSerializer.Deserialize<IReadOnlyList<Product>>(data.Groups[1].Value, Json.Site)!
        : throw new JsonException("the page has no list of paints in it any more");

    private static Row ToRow(Product product, LinePage page, string maker, string url) => new(product.Sku, product.Name)
    {
        Url = url,
        Manufacturer = maker,
        Sku = product.Sku,
        ImageUrl = product.Images is [var picture, ..] ? $"https://images.reapermini.com/4/{picture.Filename}" : null,
        Prices = new(Usd: product.Price / 100m),
        Availability = Row.Stock(product.Inventory > 0),
        Hints = new()
        {
            ["category"] = page.Kind == PageKind.Set ? "paint-set" : "paint",
            ["line"] = page.Line,
            ["colorTags"] = product.Meta.Color.Order(StringComparer.Ordinal).ToArray(),
            ["contentSkus"] = product.Paints.Select(paint => paint.Sku).Order(StringComparer.Ordinal).ToArray(),
        },
    };

    private static Row ToRow(Part paint, Product set, string maker, string url) => new(paint.Sku, paint.Name)
    {
        Url = url,
        Manufacturer = maker,
        Sku = paint.Sku,
        Hints = new() { ["category"] = "paint", ["line"] = paint.Category[0], ["namedOnlyInSets"] = true, ["namedInSet"] = set.Sku },
    };

    [GeneratedRegex(@"^\s*paints:\s*(\[.*\])\s*,\s*$", RegexOptions.CultureInvariant | RegexOptions.Multiline)] private static partial Regex Data();
}
