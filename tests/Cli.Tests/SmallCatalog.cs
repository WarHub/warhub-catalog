using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli.Tests;

/// <summary>
/// A whole <c>data/</c>, as the commands leave it: one maker with a book and a pot of paint that two shops sell, a brand of
/// paints, and one pot of Games Workshop's.
/// </summary>
internal static class SmallCatalog
{
    public const string Day = "2026-01-05", BookBarcode = "9900000000011", PaintBarcode = "9900000000028", OtherBarcode = "9900000000035";

    private static readonly Dictionary<string, string> ByHand = new(StringComparer.Ordinal)
    {
        ["catalog/taxonomy/manufacturers.yaml"] = "manufacturers: [{slug: iron, name: Iron, codePattern: '[0-9]{4}', vendorNames: [Iron]}, {slug: games-workshop, name: Games Workshop, codePattern: '[0-9]{11}', vendorNames: []}]\n",
        ["catalog/taxonomy/settings.yaml"] = "settings: [{slug: space, label: Space}]\n",
        ["catalog/taxonomy/game-systems.yaml"] = "gameSystems: [{slug: void, label: Void, setting: space}]\n",
        ["catalog/taxonomy/languages.yaml"] = "languages: [{slug: en, label: English, words: [English]}]\n",
        ["catalog/taxonomy/factions.yaml"] = "factions: [{slug: orks, label: Orks}]\n",
        ["catalog/taxonomy/categories.yaml"] = "{schemaVersion: 1, categories: [{slug: book, label: Book, status: current, definition: x}, {slug: paint, label: Paint, status: current, definition: x}], packaging: [], roles: ["
            + string.Join(", ", Enum.GetValues<Role>().Select(role => $"{{slug: {Core.Json.WordOf(role)}, label: x, status: current, definition: x}}")) + "]}\n",
        ["catalog/taxonomy/category-lexicon.yaml"] = "{reason: x, entries: [{nameMatches: rules, category: book, measured: x}]}\n",
        ["catalog/taxonomy/category-rules/shop.yaml"] = "{source: shop, reason: x, clauses: [{hintEquals: {shelf: Books}, category: book}]}\n",
        ["catalog/sources/maker.yaml"] = "{id: maker, kind: manufacturer, strategy: none}\n",
        ["catalog/sources/shop.yaml"] = "{id: shop, kind: retailer, strategy: none}\n",
        ["catalog/sources/mfr-gw-trade.yaml"] = "{id: mfr-gw-trade, kind: manufacturer, strategy: none}\n",
        ["catalog/sources/weekly.yaml"] = "{id: weekly, kind: retailer, strategy: none}\n",
        ["catalog/matches.yaml"] = "joins: {}\nreassignManufacturer: {}\nrejectEans: {}\nrejectEansByCode: {}\naliases: {iron/9: iron/1001}\nsupersessions: {}\nrejectSupersessions: []\nreassignCodes: {}\npreferEans: {}\nbundles: {}\nrejectCodes: []\ncodeAliases: {}\n",
        ["catalog/overrides.yaml"] = "retract: []\nproducts: {}\n",
        ["catalog/set-contents.yaml"] = "{}\n",
        ["catalog/retained-eans.yaml"] = "retained: {}\n",
        ["catalog/withdrawn-eans.yaml"] = "withdrawn: {}\n",
        ["catalog/set-refs.yaml"] = "ranges: {}\nsetRefs: {}\n",
        ["catalog/classifications/products.yaml"] = "{}\n",
        ["evidence/products/maker/observations.jsonl"] = Head("maker") + Row("1", "Void Rules", "1001", BookBarcode),
        ["evidence/products/shop/observations.jsonl"] = Head("shop") + Row("1", "Void Rules", "1001", BookBarcode, """{"shelf":"Books","gameSystem":"void"}""") + Row("2", "Red Pot", "1002", PaintBarcode)
            + Row("3", "Red Set", "1005", null, """{"contentSkus":["A1"]}"""),
        ["evidence/products/mfr-gw-trade/observations.jsonl"] = Head("mfr-gw-trade") + Row("1", "B: ORANGE 12ML ROW X6", "99100000001", null, """{"sscCode":"21-01","volumeMl":12}""", "games-workshop"),
        ["evidence/products/mfr-gw-trade/inventory.yaml"] = "- {fileName: Racks.xlsx, fileUrl: 'https://gw.test/Racks.xlsx', date: '2026-01-01', status: unrecognised, sheets: {One: {kind: unrecognised, state: visible, header: [Shelf]}}}\n"
            + "- {fileName: Prices.xlsx, fileUrl: 'https://gw.test/Prices.xlsx', date: '2026-01-01', status: error, reason: 'download failed: 503'}\n", // no fault of ours
        ["evidence/products/weekly/observations.jsonl"] = Head("weekly") + Row("1", "Void Rules", "1001", null),
        ["state/source-health.yaml"] = "schemaVersion: 1\nsources: {}\n",
        ["state/paint-liveness.yaml"] = "schemaVersion: 1\nsources: {}\nrecords: {}\n",
        ["paints/brand-order.yaml"] = "- acme\n- warhammer-colour\n",
        ["paints/store-sources.yaml"] = "{}\n",
        ["paints/swatch-sources.yaml"] = "acme: {charts: [{id: chart, type: grid-image, url: 'https://acme.test/chart.png', set: Base, grid: {cellWidth: 9, cellHeight: 9, cols: 1, rows: 1}, sample: {x0: 0, y0: 0, x1: 1, y1: 1}, names: [Red]}]}\n",
        ["paints/makers/acme.yaml"] = "{name: Acme, maker: iron, boxesOf: [iron], arcturus: Acme, ranges: {Base: {type: Standard}}}\n",
        ["paints/makers/warhammer-colour.yaml"] = "{name: Warhammer Colour, maker: games-workshop, ranges: {Base: {type: Base}}}\n",
        ["paints/arcturus/Acme.md"] = "|Name|Code|Set|R|G|B|Hex|\n|---|---|---|---|---|---|---|\n|Red|A1|Base|255|0|0|`#FF0000`|\n",
        ["paints/overrides.yaml"] = "acme: {}\n",
        ["paints/standards.yaml"] = "{}\n",
    };

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Built = new(Build);

    /// <summary>By path in <c>data/</c>, the files by hand and those the commands make of them.</summary>
    public static IReadOnlyDictionary<string, string> Files => Built.Value;

    public static string Head(string source) => $$"""{"source":"{{source}}","lastRead":"2026-01-01","extractor":"x"}""" + "\n";

    public static string Row(string id, string name, string code, string? barcode, string hints = "{}", string maker = "iron") =>
        $$"""{"id":"{{id}}","name":"{{name}}","manufacturer":"{{maker}}","sku":"{{code}}"{{(barcode is null ? "" : $",\"ean\":\"{barcode}\"")}},"hints":{{hints}},"firstSeen":"2026-01-01"}""" + "\n";

    private static IReadOnlyDictionary<string, string> Build()
    {
        using var repository = new Repository();
        repository.Write(ByHand);
        // Each half reads the other, so this order completes both.
        foreach (var command in (string[])["products", "paints", "products"])
            if (repository.Warhub(command) is var (code, said) && code != 0) Assert.Fail(said);
        return repository.Files;
    }
}
