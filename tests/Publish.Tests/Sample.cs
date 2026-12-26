using WarHub.Catalog.Core;

namespace WarHub.Catalog.Publish.Tests;

/// <summary>A small catalog of two makers, one of them in two files, and three brands. It has every field a record can have.</summary>
internal static class Sample
{
    public static PublishInputs Inputs { get; } = PublishInputs.From(new DataFolder(Path.Combine(AppContext.BaseDirectory, "sample")));

    public static Provenance Provenance { get; } = new()
    {
        Version = "2026.12.25",
        GeneratedAt = "2026-12-25T00:00:00Z",
        GitCommit = "0123abc",
        Repo = "WarHub/warhub-catalog",
        ReleaseTag = "v2026.12.25",
        PageBaseUrl = "https://pages.example/catalog",
    };

    public static PublishInputs WithBrand(string slug, Func<BrandFile, BrandFile> change) =>
        Inputs with { Brands = [.. Inputs.Brands.Select(brand => brand.BrandSlug == slug ? change(brand) : brand)] };

    public static PublishInputs WithPaint(string id, Func<Paint, Paint> change) =>
        WithBrand(id[..id.IndexOf('/', StringComparison.Ordinal)], brand => brand with { Paints = [.. brand.Paints.Select(paint => paint.Id == id ? change(paint) : paint)] });

    public static PublishInputs WithProduct(string id, Func<Product, Product> change) =>
        Inputs with { Products = [.. Inputs.Products.Select(product => product.Id == id ? change(product) : product)] };
}
