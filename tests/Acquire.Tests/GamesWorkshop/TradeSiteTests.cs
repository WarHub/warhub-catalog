using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class TradeSiteTests
{
    private const string A = "99100000001", B = "99100000002", Barcode = "5011921000005";
    private static readonly DateOnly Today = new(2026, 9, 15);
    private static readonly Source Trade = Yaml.Parse<Source>(
        "{id: mfr-gw-trade, kind: manufacturer, strategy: s, baseUrl: 'https://shop.test', scope: {manufacturer: acme, resourcesPath: /resources/, countries: [1, 2]}}", "f");

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    /// <summary>The trade site: documents by address, as they are listed for each country, two on a page.</summary>
    private sealed class TradeServer(params string[][] countries) : HttpMessageHandler
    {
        public Map<byte[]> Files { get; } = new() { ["/resources/"] = """<script>var gwAssetData = {"nonce":"0a1b2c","x":1}</script>"""u8.ToArray() };
        public List<string> Asked { get; } = [];
        /// <summary>What it answers for a document without a file.</summary>
        public HttpStatusCode Missing { get; init; } = HttpStatusCode.NotFound;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = Uri.UnescapeDataString(request.RequestUri!.PathAndQuery);
            Asked.Add(path);
            if (path.StartsWith("/wp-json/", StringComparison.Ordinal)) return Task.FromResult(List(request, path));
            return Task.FromResult(Files.TryGetValue(path, out var file) ? new HttpResponseMessage { Content = new ByteArrayContent(file) } : new(Missing));
        }

        private HttpResponseMessage List(HttpRequestMessage request, string path)
        {
            if (request.Headers.GetValues("X-WP-Nonce").Single() != "0a1b2c") return new(HttpStatusCode.Forbidden);
            var query = path.Split('?')[1].Split('&').Select(part => part.Split('=')).ToDictionary(part => part[0], part => part[1], StringComparer.Ordinal);
            var listed = countries[int.Parse(query["country"], null) - 1];
            var page = listed.Skip((int.Parse(query["page"], null) - 1) * 2).Take(2).Where(name => name.Length > 0).ToList();
            return new()
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    total_items = page.Count > 0 ? listed.Length : 0,
                    assets = page.Select(path => (Path: path, Name: path.Split('/')[^1])).Select(file => new
                    {
                        file_url = $"https://shop.test/{file.Path}", file_name = file.Name, title = $" {file.Name.Split('.')[0]}", date = "2026-09-01 10:50:45",
                    }),
                })),
            };
        }

        public SiteClient Client() => new(this, TimeProvider.System, "https://shop.test") { Waits = false };
    }

    private static byte[] Workbook(string code, string name) => new TestWorkbook()
        .Sheet("Insertions", ["Product Code", "Description", "SS Code", "Barcode", "Date"], [code, name, "10-01", Barcode, Today])
        .HiddenSheet("Notes", "hidden", ["Rack 1", "KNIGHTS"]).ToBytes();

    private static byte[] Zip(string part)
    {
        var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create)) zip.CreateEntry(part);
        return bytes.ToArray();
    }

    private static Task<Sweep> Read(TradeServer server, TestFolder folder) => TradeSite.Read(new(Trade, server.Client(), folder.Data, Today), Stop);

    [Fact]
    public async Task Every_spreadsheet_of_every_country_is_read_once_in_the_order_of_the_addresses()
    {
        using var folder = new TestFolder();
        const string Stored = $$"""
            {"date":"2026-09-15","description":"OLD","ean":"{{Barcode}}","event":"insert","ssc":"10-01","unitCode":"{{A}}","workbook":"Old.xlsx"}
            {"date":"2020-01-01","event":"insert","unitCode":"{{B}}","workbook":"Old.xlsx"}

            """;
        folder.Write("evidence/products/mfr-gw-trade/register.jsonl", Stored);
        var server = new TradeServer(["b/Two.xlsx", "a/Map.pdf", "a/One.XLSX"], ["b/Two.xlsx", "b/Copy.xlsx"]);
        server.Files["/a/One.XLSX"] = Workbook(A, "FIRST");
        server.Files["/b/Two.xlsx"] = server.Files["/b/Copy.xlsx"] = Workbook(A, "SECOND");
        var sweep = await Read(server, folder);

        Assert.Equal(("FIRST", "acme", false), (sweep.Rows.Single().Name, sweep.Rows.Single().Manufacturer, sweep.Full));
        Assert.Equal("/a/One.XLSX /b/Copy.xlsx /b/Two.xlsx", string.Join(' ', server.Asked.Skip(4)));
        // The register keeps what workbooks said that have left the site.
        Assert.Equal(Stored, sweep.SideFiles!["register.jsonl"], ignoreLineEndingDifferences: true);
        Assert.StartsWith("# ", sweep.SideFiles["inventory.yaml"], StringComparison.Ordinal);
        Assert.EndsWith("""
            - fileName: Two.xlsx
              fileUrl: https://shop.test/b/Two.xlsx
              date: '2026-09-01'
              status: duplicate
              reason: same bytes as Copy.xlsx

            """, sweep.SideFiles["inventory.yaml"], StringComparison.Ordinal);
        Assert.Contains("""
            - fileName: Copy.xlsx
              fileUrl: https://shop.test/b/Copy.xlsx
              date: '2026-09-01'
              status: parsed
              sheets:
                Insertions:
                  kind: register-insert
                  state: visible
                Notes:
                  kind: unrecognised
                  state: hidden
                  header:
                    - Rack 1
                    - KNIGHTS

            """, sweep.SideFiles["inventory.yaml"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_costs_no_other()
    {
        using var folder = new TestFolder();
        var server = new TradeServer(["1.xlsx", "2.xls", "3.csv", "4.ods", "5.xlsx", "6.xlsx", "7.xlsx"], []);
        server.Files["/2.xls"] = [0xD0, 0xCF, 0x11, 0xE0];
        server.Files["/3.csv"] = "a,b"u8.ToArray();
        server.Files["/4.ods"] = Zip("content.xml");
        server.Files["/5.xlsx"] = Workbook(B, "LOST")[..400];
        server.Files["/6.xlsx"] = new TestWorkbook().Sheet("Racks", ["Rack 1", "KNIGHTS"]).ToBytes();
        server.Files["/7.xlsx"] = Workbook(A, "KNIGHTS");
        var sweep = await Read(server, folder);
        Assert.Equal(A, sweep.Rows.Single().Id);
        var files = Yaml.Parse<IReadOnlyList<InventoryLine>>(sweep.SideFiles!["inventory.yaml"], "inventory.yaml");
        Assert.Equal("""
            Error download failed: failed to fetch https://shop.test/1.xlsx (status=404)
            Unrecognised no workbook of Excel 2007 or later, whatever its name says
            Unrecognised no workbook of Excel 2007 or later, whatever its name says
            Unrecognised no workbook of Excel 2007 or later, whatever its name says
            Error unreadable workbook: 5.xlsx: damaged workbook (InvalidDataException)
            Unrecognised no sheet has a known layout
            Parsed none
            """, string.Join('\n', files.Select(file => $"{file.Status} {file.Reason ?? "none"}")), ignoreLineEndingDifferences: true);
    }

    [Fact]
    public async Task A_throttle_between_two_files_ends_the_reading()
    {
        using var folder = new TestFolder();
        var server = new TradeServer(["1.xlsx", "2.xlsx"], []) { Missing = HttpStatusCode.TooManyRequests };
        server.Files["/1.xlsx"] = Workbook(A, "KNIGHTS");
        Assert.Equal(FetchKind.RateLimited, (await Assert.ThrowsAsync<FetchException>(() => Read(server, folder))).Kind);
    }

    [Fact]
    public async Task An_empty_page_before_the_last_document_is_a_refusal()
    {
        using var folder = new TestFolder();
        var error = await Assert.ThrowsAsync<FetchException>(() => Read(new(["a.pdf", "b.pdf", "", ""], []), folder));
        Assert.Equal(FetchKind.RateLimited, error.Kind);
    }

    [Fact]
    public async Task Without_the_token_the_page_is_not_the_one_we_know()
    {
        using var folder = new TestFolder();
        var server = new TradeServer([], []) { Files = { ["/resources/"] = "Are you a robot?"u8.ToArray() } };
        await Assert.ThrowsAsync<JsonException>(() => Read(server, folder));
    }

    [Fact]
    public async Task The_saved_extract_is_read_without_the_site_and_says_nothing_of_its_files()
    {
        using var folder = new TestFolder();
        folder.Write("snapshots/mfr-gw-trade/sheets.jsonl",
            $$$"""{"row":{"Product Code":"{{{A}}}","SS Code":"10-01","Barcode":"{{{Barcode}}}","Description":"KNIGHTS","Date":"2026-09-15"},"""
            + """
            "sheet":"Insertions","workbook":"One.xlsx"}

            """);
        var server = new TradeServer();
        var sweep = await TradeSite.Read(new(Trade, server.Client(), folder.Data, Today) { FromSnapshot = true }, Stop);
        Assert.Equal((A, 0), (sweep.Rows.Single().Id, server.Asked.Count));
        Assert.Equal(("register.jsonl", $$"""
            {"date":"2026-09-15","description":"KNIGHTS","ean":"{{Barcode}}","event":"insert","ssc":"10-01","unitCode":"{{A}}","workbook":"One.xlsx"}

            """.ReplaceLineEndings("\n")), (sweep.SideFiles!.Single().Key, sweep.SideFiles!.Single().Value));
    }
}
