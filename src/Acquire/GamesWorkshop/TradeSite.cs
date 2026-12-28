using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// Games Workshop's site for shops. Whoever asks is shown its documents, among them workbooks with every code and barcode.
/// All spreadsheets are read, because their names change; what one is, its sheets tell.
/// </summary>
public static partial class TradeSite
{
    private const string AboutInventory =
        "Every spreadsheet on Games Workshop's trade site, and what the last run made of it. Written by `warhub acquire`.\n"
        + "A sheet that is unrecognised shows its header: if it holds barcodes, SheetKind.cs needs a kind for it.";
    private static readonly HashSet<string> Spreadsheets =
        new([".xlsx", ".xlsm", ".xls", ".xlsb", ".ods", ".csv"], StringComparer.OrdinalIgnoreCase);

    /// <param name="Countries">The site's numbers of the countries to ask for. Each is shown other documents.</param>
    public sealed record Options(string Manufacturer, string ResourcesPath, IReadOnlyList<int> Countries);

    /// <summary>Never the whole range: a code stays in the evidence when the workbook that named it leaves the site.</summary>
    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var maker = run.Maker(run.Scope<Options>().Manufacturer);
        var sideFiles = new Dictionary<string, string>(StringComparer.Ordinal);
        var counts = new Tally();
        IReadOnlyList<TradeRow> rows;
        if (run.FromSnapshot) rows = TradeSheets.Read(run.Data.GwExtract, run.Today);
        else
        {
            var files = await ReadFiles(run, stop);
            rows = [.. files.SelectMany(file => file.Rows)];
            sideFiles["inventory.yaml"] = Yaml.Write(files.Select(file => file.Line), AboutInventory, dense: true);
            foreach (var file in files) counts[$"files_{file.Line.Status}".ToLowerInvariant()]++;
        }

        rows = TradeSheets.WithLostZeros(rows);
        var events = Register.EventsIn(rows);
        sideFiles["register.jsonl"] = JsonLines.Write(Register.Fold([.. run.Data.GwRegister, .. events]));
        var products = TradeProducts.Of(rows, events, maker);
        counts["rows"] = rows.Count;
        counts["archived"] = products.Count(product => product.Archived);
        return new(products, Full: false) { SideFiles = sideFiles, Counts = counts };
    }

    /// <summary>In the order of their addresses, which begin with year and month: where two disagree, the first stands.</summary>
    private static async Task<List<TradeFile>> ReadFiles(SourceRun run, CancellationToken stop)
    {
        var documents = (await Documents(run, stop)).DistinctBy(document => document.Url, StringComparer.Ordinal)
            .Where(document => Spreadsheets.Contains(Path.GetExtension(document.Name))).OrderBy(document => document.Url, StringComparer.Ordinal);
        var files = new List<TradeFile>();
        var nameByHash = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var document in documents)
        {
            byte[] bytes;
            try
            {
                bytes = await run.Site.GetBytes(document.Url, stop);
            }
            // The others are worth having without this one. Without all the rest, a code that was listed again would look withdrawn.
            catch (FetchException error) when (!error.EndsQueue)
            {
                files.Add(document.Became(FileFate.Error, $"{InventoryLine.NotDownloaded}{error.Message}"));
                continue;
            }
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            files.Add(nameByHash.TryAdd(hash, document.Name)
                ? Judge(document, bytes, run.Today)
                : document.Became(FileFate.Duplicate, $"same bytes as {nameByHash[hash]}"));
        }
        return files;
    }

    private static async Task<List<Document>> Documents(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        // The page gives every visitor a token for the list, and soon another one.
        var token = Token().Match(await run.Site.GetText(options.ResourcesPath, stop)) is { Success: true } found
            ? found.Groups[1].Value : throw new JsonException($"{options.ResourcesPath} has no token for the list of documents");
        var documents = new List<Document>();
        foreach (var country in options.Countries)
            for (int page = 1, seen = 0, total = 0; page == 1 || seen < total; page++)
            {
                var url = $"/wp-json/gw/v2/media?fe=1&type=118&order=desc&per_page=100&page={page}&lang=en&country={country}";
                var answer = await run.Site.GetJson<Answer>(url, stop, new Dictionary<string, string>(StringComparer.Ordinal) { ["X-WP-Nonce"] = token });
                if (page == 1) total = answer.Total;
                // Under load the site sends empty pages instead of a refusal, and may say that there is nothing at all.
                if (answer.Documents.Count == 0 && seen < total) throw new FetchException(FetchKind.RateLimited, 200, url);
                documents.AddRange(answer.Documents);
                seen += answer.Documents.Count;
            }
        return documents;
    }

    private static TradeFile Judge(Document document, byte[] bytes, DateOnly today)
    {
        if (!Xlsx.IsWorkbook(bytes)) return document.Became(FileFate.Unrecognised, "no workbook of Excel 2007 or later, whatever its name says");
        IReadOnlyList<TradeSheet> sheets;
        try
        {
            sheets = TradeSheets.Read(bytes, document.Name, document.Date, today);
        }
        catch (WorkbookException error)
        {
            return document.Became(FileFate.Error, $"unreadable workbook: {error.Message}");
        }
        var isKnown = sheets.Any(sheet => sheet.Kind is not null);
        var file = document.Became(isKnown ? FileFate.Parsed : FileFate.Unrecognised, isKnown ? null : "no sheet has a known layout");
        return new(file.Line with
        {
            Sheets = sheets.ToDictionary(sheet => sheet.Title, sheet => sheet.Kind is { } kind
                ? new SheetFate(kind.Name, sheet.State)
                : new SheetFate("unrecognised", sheet.State, sheet.Header), StringComparer.Ordinal),
        }, [.. sheets.SelectMany(sheet => sheet.Rows)]);
    }

    /// <summary>A listed file: its entry in the inventory, and the rows that may be used.</summary>
    private sealed record TradeFile(InventoryLine Line, IReadOnlyList<TradeRow> Rows);

    private sealed record Answer
    {
        [JsonPropertyName("total_items")]
        public required int Total { get; init; }
        [JsonPropertyName("assets")]
        public required IReadOnlyList<Document> Documents { get; init; }
    }

    private sealed record Document
    {
        [JsonPropertyName("file_url")]
        public required string Url { get; init; }
        [JsonPropertyName("file_name")]
        public required string Name { get; init; }
        public string? Title { get; init; }
        /// <summary>When it was put on the site: 2026-10-02 10:50:45.</summary>
        public required string Date { get; init; }

        public TradeFile Became(FileFate fate, string? reason) => new(new()
        {
            FileName = Name,
            Title = Title?.Trim() is { Length: > 0 } title && title != Path.GetFileNameWithoutExtension(Name) ? title : null,
            FileUrl = Url,
            Date = DateOnly.ParseExact(Date[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture),
            Status = fate,
            Reason = reason,
        }, []);
    }

    [GeneratedRegex(@"gwAssetData\s*=\s*\{\s*""nonce""\s*:\s*""([0-9a-f]+)""", RegexOptions.CultureInvariant)] private static partial Regex Token();
}
