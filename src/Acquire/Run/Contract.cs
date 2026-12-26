using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>What a source promises of each reading. A page that has changed its shape brings fewer rows, or rows with holes, and no error.</summary>
public static class Contract
{
    /// <summary>The first promise that is broken, in words, or null.</summary>
    /// <param name="lastGoodCount">How many rows the last full reading brought.</param>
    public static string? Broken(Source source, IReadOnlyList<Row> rows, bool full, int? lastGoodCount)
    {
        var promise = source.Contract ?? new();
        if (rows.Count < promise.MinCount) return $"{rows.Count} rows, and the source has at least {promise.MinCount}";
        if (full && lastGoodCount is { } last && (last - rows.Count) * 100m > promise.MaxDropPct * last)
            return Text($"{rows.Count} rows after {last}: a loss of {(last - rows.Count) * 100m / last:0.#} %, and {promise.MaxDropPct:0.##} % may be lost");

        // A row that another row implied was never on a page, so it says nothing about how pages are read.
        var read = rows.Where(row => !row.Hints["lineageDerived"].IsTrue).ToList();
        foreach (var (field, rate) in promise.RequiredFieldRates.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            var filled = read.Count(row => IsSet(row, field, source.Id));
            if (filled < rate * read.Count) return Text($"{field} is set in {filled} of {read.Count} rows, and must be in {rate * 100:0.##} %");
        }
        return null;
    }

    /// <summary>Tells of a field that no row has before anything is read.</summary>
    public static void Check(Source source)
    {
        foreach (var field in source.Contract?.RequiredFieldRates.Keys ?? []) IsSet(new Row("", ""), field, source.Id);
    }

    private static bool IsSet(Row row, string field, string source) => field switch
    {
        "name" => row.Name.Length > 0,
        "sku" => !string.IsNullOrEmpty(row.Sku),
        "ean" => !string.IsNullOrEmpty(row.Ean),
        "imageUrl" => !string.IsNullOrEmpty(row.ImageUrl),
        "priceGbp" => row.Prices.Gbp > 0,
        "priceUsd" => row.Prices.Usd > 0,
        "priceEur" => row.Prices.Eur > 0,
        "priceCad" => row.Prices.Cad > 0,
        _ => throw new DataException($"data/{DataFolder.SourceFile(source)}", null, $"contract.requiredFieldRates: '{field}' cannot be asked for"),
    };

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
