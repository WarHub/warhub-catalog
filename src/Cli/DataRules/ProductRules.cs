using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli.DataRules;

public static partial class ProductRules
{
    /// <summary>Shops try their software out with articles of their own. The pattern leaves "Test of Honour" and "Test Hill" alone, which are products.</summary>
    public static IEnumerable<Problem> AreNoTestArticles(DataFolder data) => data.Products.Where(product => TestArticle().IsMatch(product.Name))
        .Select(product => new Problem($"data/{DataFolder.SourceFile(product.Evidence[0].Split(':')[0])}", null, $"{product.Id} ('{product.Name}') looks like an article with which the shop tests itself. Write its key under excludeKeys: {string.Join(", ", product.Evidence)}"));

    [GeneratedRegex(@"^(?:test|dummy|placeholder)(?: [0-9]+)?\z|\b(?:test|dummy|placeholder) (?:product|item|article|sku|bundle|paint)\b|^do not (?:buy|order|purchase)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TestArticle();
}
