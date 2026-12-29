using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Builds each product from all rows about its code. Only a row with the barcode of a single product makes one.</summary>
public static class TradeProducts
{
    /// <summary>A row about the product <paramref name="Unit"/>: about itself with its <paramref name="Ean"/>, or about a pack of it.</summary>
    private sealed record Line(TradeRow Row, string Unit, string? Ean, bool IsRebuilt, string? Pack, string? Case)
    {
        public bool IsPriceList => Row.Kind.Group == SheetGroup.PriceList;
        /// <summary>The code that the product had before. Most rows with such a column repeat the present one.</summary>
        public string? OldCode => Ean is not null && Row.OldCode != Unit ? Row.OldCode : null;
        public string? OldEan => OldCode is null ? null : GwBarcode.Read(Row.OldBarcode);
    }

    public static IReadOnlyList<Row> Of(IReadOnlyList<TradeRow> rows, IReadOnlyList<RegisterEvent> events, string maker)
    {
        var withdrawn = Register.Withdrawn(events);
        var added = events.Where(line => line.Event == RegisterEventKind.Insert).GroupBy(line => line.UnitCode, StringComparer.Ordinal)
            .ToDictionary(lines => lines.Key, lines => lines.Min(line => line.Date), StringComparer.Ordinal);
        var lines = rows.Where(row => row.Code is not null && row.Name is not null).Select(ToLine).OfType<Line>().ToList();
        // Where the old barcode is not known, the register repeats some other one. A real one belonged to a single code.
        var fillers = lines.Where(line => line.OldEan is not null).GroupBy(line => line.OldEan!, line => line.OldCode, StringComparer.Ordinal)
            .Where(codes => codes.Distinct(StringComparer.Ordinal).Count() > 1).Select(codes => codes.Key).ToHashSet(StringComparer.Ordinal);

        var products = new Dictionary<string, Row>(StringComparer.Ordinal);
        var successors = new List<(OldCode Old, Row Now)>();
        foreach (var about in lines.GroupBy(line => line.Unit, StringComparer.Ordinal))
        {
            // Packs only fill what the product's own rows leave open, and price lists what all others do. The row that makes the
            // product comes first, also when only a price list has it.
            var ordered = about.OrderBy(line => line.IsPriceList).ThenBy(line => line.Ean is null).ToList();
            if (ordered.Find(line => line.Ean is not null) is not { } first) continue;
            ordered = [first, .. ordered.Where(line => line != first)];
            var predecessors = Predecessors(ordered, fillers);
            var prices = Prices(ordered);
            var relisted = ordered.Where(line => line.Row.Kind.Group == SheetGroup.Listing).Max(line => line.Row.InForce);
            var hints = HintsOf(ordered, first.IsRebuilt, prices, predecessors);
            var isWithdrawn = withdrawn.TryGetValue(about.Key, out var day) && !(relisted > day);
            hints["listedDate"] = added.TryGetValue(about.Key, out var since) ? Day(since) : null;
            hints["withdrawnDate"] = isWithdrawn ? Day(day) : null;
            // The register keeps what was made once, also when it is not said to be withdrawn.
            hints["registerOnly"] = !isWithdrawn && ordered.TrueForAll(line => line.Row.Kind.Group is SheetGroup.Register or SheetGroup.Reference) ? true : default(Hint);
            var product = new Row(about.Key, first.Row.Name!)
            {
                Manufacturer = maker,
                Sku = about.Key,
                Ean = first.Ean,
                Prices = new(Gbp: prices.TryGetValue("GBP", out var pounds) ? pounds : null, Eur: prices.TryGetValue("EUR", out var euros) ? euros : null),
                // A list of the same day was written before the withdrawal.
                Archived = isWithdrawn,
                Hints = hints,
            };
            products.Add(product.Id, product);
            successors.AddRange(predecessors.Select(old => (old, product)));
        }
        foreach (var old in successors.GroupBy(pair => pair.Old.ProductCode, StringComparer.Ordinal))
            if (old.ToList() is [var (code, now)] && code.ProductCode.Length == 11 && !products.ContainsKey(code.ProductCode))
                products.Add(code.ProductCode, Retired(code, now));
        return [.. products.Values];
    }

    /// <summary>
    /// With the old codes that only the stored rows still name: a workbook leaves the site, and the change that it told of stays
    /// true. A code that a file gives to another product now is not kept, nor one that a file now has the other way round.
    /// </summary>
    public static IReadOnlyList<Row> WithFormerCodes(IReadOnlyList<Row> products, IReadOnlyList<Observation> stored)
    {
        var changes = products.SelectMany(product => OldCodes(product.Hints), (product, old) => (Old: old.ProductCode, New: product.Id)).ToHashSet();
        var named = changes.Select(change => change.Old).ToHashSet(StringComparer.Ordinal);
        var known = stored.ToDictionary(row => row.ItemId, row => row.Hints, StringComparer.Ordinal);
        foreach (var product in products)
            if (known.TryGetValue(product.Id, out var hints) && OldCodes(hints).Where(old => !named.Contains(old.ProductCode) && !changes.Contains((product.Id, old.ProductCode))).ToList() is { Count: > 0 } former)
                product.Hints["supersedes"] = Hint.Of(OldCodes(product.Hints).Concat(former).OrderBy(old => old.ProductCode, StringComparer.Ordinal).ToList());
        return products;
    }

    private static List<OldCode> OldCodes(Hints hints) => hints["supersedes"].As<List<OldCode>>() ?? [];

    private static Line? ToLine(TradeRow row)
    {
        var code = row.Code!;
        if (row.Kind.Group is SheetGroup.Listing or SheetGroup.PriceList)
        {
            // Some forms give a pack only its unit's code. The barcode of the case has all of the pack's.
            var gtin = GwBarcode.Case(row.Barcode) is { } printed && printed.StartsWith(code, StringComparison.Ordinal) ? printed : null;
            // Packs of three and six hold one paint or brush. Any other pack is a thing of its own.
            if ((code.Length == 13 ? code : gtin?[..13]) is { } pack)
                return pack[11..] is "03" or "06" ? new(row, pack[..11], null, false, pack, gtin) : null;
        }
        if (GwBarcode.ReadOrRebuild(row.Barcode, out var rebuilt) is not { } ean) return null;
        return new(row, code, ean, rebuilt, Barcode.Digits(row.PackCode), GwBarcode.Case(row.PackBarcode));
    }

    private static Hints HintsOf(IReadOnlyList<Line> lines, bool isRebuilt, IReadOnlyDictionary<string, decimal> prices, IReadOnlyList<OldCode> predecessors)
    {
        T? First<T>(Func<Line, T?> value) => lines.Select(value).FirstOrDefault(found => found is not null);
        var otherPrices = prices.Where(price => price.Key is not ("GBP" or "EUR")).ToDictionary(StringComparer.Ordinal);
        return new()
        {
            ["sscCode"] = First(line => line.Row.ShortCode),
            ["tradeCategory"] = First(line => line.Row.Category),
            ["tradeModule"] = First(line => line.Row.Module),
            ["tradeSystem"] = First(line => line.Row.System),
            ["tradeType"] = First(line => line.Row.Type),
            ["sheets"] = lines.Select(line => line.Row.Sheet.Trim()).Distinct(StringComparer.Ordinal).ToArray(),
            ["volumeMl"] = First(line => PotMl(line.Row.Size) ?? PotMl(line.Row.Name)),
            ["packQuantity"] = First(line => line.Row.PackQuantity),
            ["releaseDate"] = First(line => line.Row.Released) is { } released ? Day(released) : null,
            ["packCode"] = First(line => line.Pack),
            ["caseGtin"] = First(line => line.Case),
            ["eanCheckDigit"] = isRebuilt ? "rebuilt" : null,
            ["rrp"] = otherPrices.Count > 0 ? Hint.Of(otherPrices) : default,
            ["supersedes"] = predecessors.Count > 0 ? Hint.Of(predecessors) : default,
        };
    }

    private static string Day(DateOnly day) => day.ToString("O", CultureInfo.InvariantCulture);

    private static int? PotMl(string? text) => Sizes.PotsMl(text ?? "") is [var size, ..] ? size : null;

    /// <summary>In each currency the newest price in force. A price list only gives one that no list of goods gives.</summary>
    private static Dictionary<string, decimal> Prices(IReadOnlyList<Line> lines) => lines
        .Where(line => line.Ean is not null || line.Row.Kind.PricesSingles)
        .OrderBy(line => line.IsPriceList).ThenByDescending(line => line.Row.InForce).ThenByDescending(line => line.Row.Uploaded, StringComparer.Ordinal)
        .SelectMany(line => line.Row.Retail).DistinctBy(price => price.Key, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);

    /// <summary>The codes that the product had before, each once. The row that also knows the old barcode says more.</summary>
    private static List<OldCode> Predecessors(IReadOnlyList<Line> lines, HashSet<string> fillers) =>
    [
        .. lines.Where(line => line.OldCode is not null)
            .Select(line => new OldCode(line.OldCode!, line.OldEan is { } ean && !fillers.Contains(ean) ? ean : null, line.Row.OldShortCode, line.Row.Date))
            .GroupBy(old => old.ProductCode, StringComparer.Ordinal).Select(same => same.FirstOrDefault(old => old.Ean is not null) ?? same.First())
            .OrderBy(old => old.ProductCode, StringComparer.Ordinal),
    ];

    /// <summary>A code that only its successor's row still names. It gets a row of its own, so that the old box can be found.</summary>
    private static Row Retired(OldCode old, Row now) => new(old.ProductCode, now.Name)
    {
        Manufacturer = now.Manufacturer,
        Sku = old.ProductCode,
        Ean = old.Ean,
        Extractor = "gw-trade-sheets-lineage",
        Archived = true,
        Hints = new() { ["lineageDerived"] = true, ["withdrawnDate"] = old.ChangedOn is { } day ? Day(day) : null },
    };
}
