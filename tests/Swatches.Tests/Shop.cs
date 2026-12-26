using System.Net;
using System.Text;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches.Tests;

/// <summary>A folder data/ with a few paints, and the web that their pictures come from, for as long as a test runs.</summary>
internal sealed class Shop : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("warhub-");
    private readonly StringWriter log = new();

    /// <summary>By address. Any other is missing.</summary>
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);
    /// <summary>Addresses that answer with this status.</summary>
    public Dictionary<string, HttpStatusCode> Refusals { get; } = new(StringComparer.Ordinal);
    public List<string> Asked { get; } = [];
    /// <summary>How far the clock goes on with each request.</summary>
    public TimeSpan TimeOfARequest { get; set; }
    public string Log => log.ToString();

    public void Write(string path, string text) => Write(path, Encoding.UTF8.GetBytes(text));

    public void Write(string path, byte[] content)
    {
        var files = new OutputFiles(folder.FullName);
        files.Bytes(path, content);
        files.Save();
    }

    /// <param name="paints">Each in YAML's short form, without the keys that no swatch depends on.</param>
    public void WriteBrand(string brand, params string[] paints) => Write($"paints/brands/{brand}.yaml",
        $"brand: X\nbrandSlug: {brand}\nsource: x\nlicense: x\npaints:\n" + string.Concat(paints.Select((paint, i) =>
            $"- {{id: p{i}, category: paint, status: current, availability: x, role: colour, firstSeen: 2026-01-01, {paint}}}\n")));

    /// <summary>The part of a paint that says its set and colour.</summary>
    public static string Details(string set, string hex, string more = "") => $"details: {{set: {set}, r: 0, g: 0, b: 0, hex: '{hex}', type: x{more}}}";

    public void Remove(string path) => File.Delete(Path.Combine(folder.FullName, path));

    public string? Read(string path) => File.Exists(Path.Combine(folder.FullName, path)) ? File.ReadAllText(Path.Combine(folder.FullName, path)) : null;

    public RgbImage Sheet(string name) => RgbImage.Decode(File.ReadAllBytes(Path.Combine(folder.FullName, $"review/swatches/{name}.jpg")));

    public IReadOnlyDictionary<string, SwatchEntry> Swatches(string brand) => new DataFolder(folder.FullName).Swatches.GetValueOrDefault(brand) ?? new Dictionary<string, SwatchEntry>(StringComparer.Ordinal);

    public Task<int> Run(bool offline = false, bool refetch = false, TimeSpan? limit = null, params string[] brands) => SwatchRun.Run(
        new DataFolder(folder.FullName), new SwatchSettings(offline ? null : _ => new Web(this)) { Brands = brands, Refetch = refetch, TimeLimit = limit, Waits = false },
        new Clock(this), log, TestContext.Current.CancellationToken);

    public void Dispose() => folder.Delete(recursive: true);

    private sealed class Clock(Shop shop) : TimeProvider
    {
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => shop.Asked.Count * shop.TimeOfARequest.Ticks;
    }

    private sealed class Web(Shop shop) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.OriginalString;
            shop.Asked.Add(url);
            return Task.FromResult(shop.Files.TryGetValue(url, out var file)
                ? new HttpResponseMessage { Content = new ByteArrayContent(file) }
                : new HttpResponseMessage(shop.Refusals.GetValueOrDefault(url, HttpStatusCode.NotFound)));
        }
    }
}
