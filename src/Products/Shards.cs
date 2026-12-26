using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>
/// The product files. A maker with more products than fit into one has them split by the beginning of the code. The number of
/// products decides and not the size of the file, so that a new field moves no product.
/// </summary>
public static class Shards
{
    private const int FitInOneFile = 4_000, FitInOnePart = 1_000, EnoughForAPart = 250;

    /// <summary>By the name of the file.</summary>
    /// <param name="products">By id.</param>
    public static IReadOnlyDictionary<string, ProductFile> Of(IReadOnlyList<Product> products)
    {
        var files = new SortedDictionary<string, ProductFile>(StringComparer.Ordinal);
        foreach (var ofMaker in products.GroupBy(product => product.Manufacturer, StringComparer.Ordinal))
        {
            // The first dot in the name of a file ends the maker.
            if (ofMaker.Key.Contains('.', StringComparison.Ordinal)) throw new DataException($"data/{DataFolder.MakersFile}", null, $"the maker '{ofMaker.Key}' has a dot in it");
            if (ofMaker.Count() <= FitInOneFile) files.Add($"{ofMaker.Key}.yaml", new() { Manufacturer = ofMaker.Key, Products = [.. ofMaker] });
            else
                foreach (var part in ofMaker.GroupBy(PartOf(ofMaker), StringComparer.Ordinal))
                    files.Add($"{ofMaker.Key}.{(part.Key.Length > 0 ? part.Key : "_")}.yaml", new() { Manufacturer = ofMaker.Key, Products = [.. part] });
        }
        return files;
    }

    /// <summary>The longest beginning that has a file of its own.</summary>
    private static Func<Product, string> PartOf(IEnumerable<Product> products)
    {
        var parts = new HashSet<string>(StringComparer.Ordinal);
        Split("", [.. products.Select(CodeOf)]);
        return product =>
        {
            var code = CodeOf(product);
            while (!parts.Contains(code)) code = code[..^1];
            return code;
        };

        void Split(string part, List<string> codes)
        {
            parts.Add(part);
            if (codes.Count <= FitInOnePart) return;
            var longer = codes.Where(code => code.Length > part.Length).GroupBy(code => code[..(part.Length + 1)], StringComparer.Ordinal).ToList();
            var own = longer.Where(group => group.Count() > EnoughForAPart).ToList();
            // What is left over has to fit as well.
            if (codes.Count - own.Sum(group => group.Count()) > FitInOnePart) own = longer;
            foreach (var group in own) Split(group.Key, [.. group]);
        }
    }

    private static string CodeOf(Product product) =>
        string.Concat(Join.CodeIn(product.Id).ToLowerInvariant().Select(letter => char.IsAsciiLetterOrDigit(letter) ? letter : '-'));
}
