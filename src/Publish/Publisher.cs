using System.Security.Cryptography;
using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Publish;

public sealed record DistFile(string Path, string Kind, byte[] Content, string? Partition = null, int? Records = null);

/// <summary>A release as it stands in the folder <c>dist/</c>. The manifest is also the last of the files.</summary>
public sealed record Dist(Manifest Manifest, IReadOnlyList<DistFile> Files);

/// <summary>Makes a release: both catalogs, joined, as JSON documents and as a database, with the schemas and a manifest.</summary>
public static class Publisher
{
    public static Dist Run(PublishInputs inputs, Provenance provenance)
    {
        var catalog = PublishedCatalog.Of(inputs);
        // Beside the documents: it takes as long as they do and needs nothing of them.
        var database = Task.Run(() => Database.Of(catalog, provenance));
        List<DistFile> files =
        [
            .. CheckedDocuments(catalog, provenance),
            new("catalog.sqlite", "sqlite", database.GetAwaiter().GetResult()),
            .. Schemas.Files.Select(schema => new DistFile(schema.Key, "schema", schema.Value)),
        ];
        var manifest = Documents.ManifestOf(catalog, files.Select(EntryOf), provenance);
        return new(manifest, [.. files, new("manifest.json", manifest.Kind, JsonSerializer.SerializeToUtf8Bytes(manifest, Documents.Json))]);
    }

    /// <summary>The documents as they are written, once all of them have passed their schemas. To know whether a catalog can be published, this is enough.</summary>
    public static IReadOnlyList<DistFile> CheckedDocuments(PublishedCatalog catalog, Provenance provenance)
    {
        var made = Documents.Of(catalog, provenance).AsParallel().AsOrdered().Select(document =>
        {
            var content = JsonSerializer.SerializeToUtf8Bytes(document, Documents.Json);
            return (File: new DistFile(document.Path, document.Kind, content, document.Partition?.Key, document.Records), Faults: Schemas.Faults(document.Path, document.Kind, content));
        }).ToList();
        DataException.ThrowIfAny([.. made.SelectMany(document => document.Faults)]);
        return [.. made.Select(document => document.File)];
    }

    private static ManifestEntry EntryOf(DistFile file) =>
        new(file.Path, file.Kind, file.Partition, file.Records, file.Content.Length, Convert.ToHexStringLower(SHA256.HashData(file.Content)));
}
