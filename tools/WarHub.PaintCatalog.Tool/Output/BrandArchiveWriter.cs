using WarHub.CatalogStore;
using WarHub.CatalogStore.Reconcile;
using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;
using YamlDotNet.Core;

namespace WarHub.PaintCatalog.Tool.Output;

/// <summary>Writes/loads per-brand archival YAML files with the shared deterministic serializer.</summary>
public static class BrandArchiveWriter
{
    /// <summary>
    /// Writes the brand file, records ordered by <see cref="PaintRecordAdapter.FileOrderKey"/>
    /// (the composite key, whichever identity a record has), so a record keeps its place when a
    /// roster adopts it.
    /// </summary>
    public static async Task WriteAsync(BrandArchive archive, string outputDir, CancellationToken ct = default)
    {
        string brandsDir = Path.Combine(outputDir, "brands");
        Directory.CreateDirectory(brandsDir);

        var sorted = archive with
        {
            Paints = archive.Paints
                .OrderBy(PaintRecordAdapter.FileOrderKey, StringComparer.Ordinal)
                .ToList(),
        };

        string yaml = CatalogSerializer.CreateSerializer().Serialize(sorted);
        await File.WriteAllTextAsync(Path.Combine(brandsDir, $"{archive.BrandSlug}.yaml"), yaml, ct);
    }

    public static async Task<IReadOnlyList<PaintRecord>> LoadAsync(string filePath, CancellationToken ct = default) =>
        (await LoadArchiveAsync(filePath, ct))?.Paints ?? [];

    /// <summary>
    /// The whole envelope, brand display name included -- what a run needs to classify the
    /// records of a brand it did not produce (PaintCatalogApp's archive-only pass). Null when
    /// the file is absent.
    ///
    /// STRICT: a key the model has no property for throws, naming the file. This tool rewrites
    /// every file it loads, so a key it silently skipped here would be erased by the next write --
    /// the trap every new archive field fell into before the loader refused it.
    /// </summary>
    /// <exception cref="InvalidDataException">The file holds a key the archive model does not know.</exception>
    public static async Task<BrandArchive?> LoadArchiveAsync(string filePath, CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
            return null;
        string yaml = await File.ReadAllTextAsync(filePath, ct);
        try
        {
            return CatalogSerializer.CreateStrictDeserializer().Deserialize<BrandArchive>(yaml);
        }
        catch (YamlException ex)
        {
            throw new InvalidDataException(
                $"{filePath}: {ex.Message} -- the archive model has no home for this key, and "
                + "loading past it would erase it on the next write.", ex);
        }
    }
}
