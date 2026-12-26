using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// The barcodes of a Shopify shop, as far as its products' pages have been read. A shop has more pages than a run may read,
/// so this is the source's cursor, and a product keeps its barcode until its page is read again.
/// </summary>
public sealed record ShopifyBarcodes
{
    /// <summary>By handle, what its page said when it was last read.</summary>
    [JsonPropertyName("updated_at")]
    public IReadOnlyDictionary<string, Read> Pages { get; init; } = ReadOnlyDictionary<string, Read>.Empty;
    /// <summary>What was due in the last run and brought no barcode.</summary>
    [JsonPropertyName("pending_details")]
    public IReadOnlyList<string> Waiting { get; init; } = [];

    /// <param name="UpdatedAt">When the shop had last changed the product. Compared as text: a shop always writes it in one way.</param>
    /// <param name="DetailMisses">How often it was read since and had no barcode.</param>
    public sealed record Read(string UpdatedAt, string? Ean = null, int? DetailMisses = null);

    public string? Of(string handle) => Pages.GetValueOrDefault(handle)?.Ean;

    /// <summary>
    /// Reads the pages that are due and returns what is known then. A page without a barcode takes back the one we had: the
    /// newest word of the shop counts.
    /// </summary>
    /// <param name="taken">A pattern for the whole barcode, where a shop fills the field with numbers of its own too.</param>
    public async Task<ShopifyBarcodes> ReadDue(SourceRun run, IReadOnlyList<ShopifyProduct> products, Tally counts, CancellationToken stop, string prefix = "", string? taken = null)
    {
        var pages = products.Where(product => Pages.ContainsKey(product.Handle)).ToDictionary(product => product.Handle, product => Pages[product.Handle], StringComparer.Ordinal);
        var due = Due(products);
        var found = new HashSet<string>(StringComparer.Ordinal);
        var read = new Dictionary<string, ShopifyPage>(StringComparer.Ordinal); // the variants of a product share its page
        await DetailQueue.Read(due, run.Budget, counts, async product =>
        {
            var (page, variant) = product.Place;
            if (!read.ContainsKey(page)) read[page] = await ShopifyShop.Page(run.Site, page, stop, prefix);
            var barcode = read[page].Barcode(variant);
            if (barcode is not null && taken is not null && !DataPattern.Whole(taken).IsMatch(barcode))
            {
                counts["barcodes_not_taken"]++;
                barcode = null;
            }
            if (barcode is null)
            {
                var misses = IsChanged(product) ? 0 : Pages.GetValueOrDefault(product.Handle)?.DetailMisses ?? 0;
                pages[product.Handle] = new(product.UpdatedAt, DetailMisses: misses + 1);
                return;
            }
            counts["barcodes_found"]++;
            pages[product.Handle] = new(product.UpdatedAt, barcode);
            found.Add(product.Handle);
        });
        return new() { Pages = pages, Waiting = [.. due.Select(product => product.Handle).Where(handle => !found.Contains(handle)).Order(StringComparer.Ordinal)] };
    }

    /// <summary>First the products never seen before, then those that still lack a barcode, then the changed ones, the oldest first.</summary>
    public IReadOnlyList<ShopifyProduct> Due(IEnumerable<ShopifyProduct> products)
    {
        var waiting = Waiting.ToHashSet(StringComparer.Ordinal);
        int? Turn(ShopifyProduct product) => Pages.GetValueOrDefault(product.Handle) switch
        {
            null => waiting.Contains(product.Handle) ? 1 : 0,
            _ when IsChanged(product) => 2,
            { Ean: null, DetailMisses: null or < DetailQueue.MostMisses } => 1,
            _ => null,
        };
        return [.. products.Select(product => (Product: product, Turn: Turn(product))).Where(entry => entry.Turn is not null)
            .OrderBy(entry => entry.Turn).ThenBy(entry => entry.Turn == 2 ? Pages[entry.Product.Handle].UpdatedAt : "", StringComparer.Ordinal)
            .ThenBy(entry => entry.Product.Handle, StringComparer.Ordinal).Select(entry => entry.Product)];
    }

    private bool IsChanged(ShopifyProduct product) =>
        Pages.TryGetValue(product.Handle, out var known) && string.CompareOrdinal(product.UpdatedAt, known.UpdatedAt) > 0;
}
