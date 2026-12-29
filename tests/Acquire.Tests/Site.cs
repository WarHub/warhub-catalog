using System.Net;
using System.Net.Http.Headers;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

/// <summary>
/// A site that answers by address, and what is posted by a part of the text: with a body, or a status such as "404" or
/// "301>/new", or a header and then a body, "200+X-Pages=2\n[]". It keeps what it was asked for.
/// </summary>
internal sealed class Site(IReadOnlyDictionary<string, string> answers) : HttpMessageHandler
{
    public const string Address = "https://shop.test";

    public List<string> Asked { get; } = [];
    public List<HttpRequestHeaders> Headers { get; } = [];

    public SiteClient Client() => new(this, TimeProvider.System, Address) { Waits = false };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var posted = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var question = posted ?? request.RequestUri!.OriginalString[Address.Length..];
        Asked.Add(question);
        Headers.Add(request.Headers);
        var answer = (posted is null ? answers.GetValueOrDefault(question) : answers.FirstOrDefault(entry => posted.Contains(entry.Key, StringComparison.Ordinal)).Value) ?? "404";
        if (answer.Length < 3 || !int.TryParse(answer[..3], out var status)) return new HttpResponseMessage { Content = new StringContent(answer) };
        var parts = answer.Split('\n', 2);
        var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(parts.Length > 1 ? parts[1] : "") };
        if (parts[0][3..] is ['>', .. var target]) response.Headers.TryAddWithoutValidation("Location", target);
        if (parts[0][3..] is ['+', .. var header]) response.Headers.TryAddWithoutValidation(header.Split('=')[0], header.Split('=')[1]);
        return response;
    }
}

/// <summary>A folder data/ with one maker, for as long as a test runs.</summary>
internal sealed class TestFolder : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("warhub-");

    public TestFolder(params string[] sources)
    {
        Write("catalog/taxonomy/manufacturers.yaml", "manufacturers: [{slug: acme, name: Acme, vendorNames: [Acme Games]}]");
        Write("catalog/taxonomy/settings.yaml", "settings: []");
        Write("catalog/taxonomy/game-systems.yaml", "gameSystems: []");
        Write("catalog/taxonomy/factions.yaml", "factions: []");
        Write("catalog/taxonomy/languages.yaml", "languages: []");
        Write("catalog/taxonomy/categories.yaml", "{schemaVersion: 1, categories: [], packaging: [], roles: []}");
        Write("catalog/taxonomy/category-lexicon.yaml", "{reason: none, entries: []}");
        Directory.CreateDirectory(Path.Combine(folder.FullName, "catalog/taxonomy/category-rules"));
        Write("state/source-health.yaml", "{schemaVersion: 1, sources: {}}");
        foreach (var source in sources) Write($"catalog/sources/{Yaml.Parse<Source>(source, "test").Id}.yaml", source);
    }

    public DataFolder Data => new(folder.FullName);

    public void Write(string path, string text)
    {
        var files = new OutputFiles(folder.FullName);
        files.Text(path, text);
        files.Save();
    }

    public string? Read(string path) => File.Exists(Path.Combine(folder.FullName, path)) ? File.ReadAllText(Path.Combine(folder.FullName, path)) : null;

    public void Dispose() => folder.Delete(recursive: true);
}

/// <summary>A dictionary that is short to write.</summary>
internal sealed class Map<T>() : Dictionary<string, T>(StringComparer.Ordinal);
