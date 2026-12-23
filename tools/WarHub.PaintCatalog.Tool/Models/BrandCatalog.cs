namespace WarHub.PaintCatalog.Tool.Models;

/// <summary>
/// Per-brand output model containing all paints for a brand.
/// </summary>
public record BrandCatalog
{
    /// <summary>The source of a brand whose list comes from upstream, and its license.</summary>
    public const string Upstream = "Arcturus5404/miniature-paints";
    public const string UpstreamLicense = "MIT";

    public required string Brand { get; init; }
    public required string BrandSlug { get; init; }
    public string Source { get; init; } = Upstream;
    public string License { get; init; } = UpstreamLicense;
    public required int PaintCount { get; init; }
    public required List<Paint> Paints { get; init; }
}
