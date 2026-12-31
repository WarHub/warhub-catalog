using WarHub.Catalog.Core;

namespace WarHub.Catalog.Publish.Tests;

/// <summary>A small catalog of two makers, one of them in two files, and three brands. It has every field a record can have.</summary>
internal static class Sample
{
    private static readonly DataFolder Data = new(Path.Combine(AppContext.BaseDirectory, "sample"));

    public static PublishInputs Inputs { get; } = new(Data.Products, Data.Brands, ["vale", "brightone", "oldtone"],
        Yaml.Parse<Dictionary<string, PaintMaker>>("""
            brightone: {name: Brightone Colour, maker: brightone, website: https://www.brightone.example, hobbies: [scale-models, miniatures]}
            oldtone: {name: Old Tone, maker: brightone, website: https://www.brightone.example, hobbies: [miniatures]}
            vale: {name: Vale, maker: vale, madeFor: art}
            """, "makers"),
        new Dictionary<string, BoxedSet>(StringComparer.Ordinal)
        {
            ["acme/SET-1"] = new()
            {
                Name = "Iron paint set",
                From = ContentsFrom.Stated,
                Members = [new("vale/zinc", "V-2", 2, null, null), new("vale/moss", "Moss", null, "statedName", "Moss"), new("brightone/ash-grey", "B-10", null, null, null), new("vale/zinc", "V-2A", null, null, null)],
                Unresolved = [new("V-77", "no paint has this code")],
            },
            ["acme/SET-2"] = new() { Name = "Iron paint set, second edition", From = ContentsFrom.Description, Unresolved = [new("V-78", "no paint has this code")] },
        },
        [
            new("brightone/ash-grey", "vale/zinc", 2, Tier.Close), new("brightone/ash-grey", "vale/viking-grey-greys-v-3-c0c0c1", 2, Tier.Close), new("brightone/ash-grey", "vale/moss", 2.63, Tier.Substitute),
            new("vale/zinc", "brightone/ash-grey", 2, Tier.Close), new("vale/zinc", "oldtone/ash", 4.25, Tier.Substitute),
        ],
        new HashSet<string>(StringComparer.Ordinal) { "2000000000060" },
        // The first page of ash grey is on the maker's own site.
        new[] { ("2000000000046", "https://brightone.example/shop/b-10"), ("2000000000046", "https://shop.example/ash"), ("2000000000053", "https://other-shop.example/ash") }.ToLookup(page => page.Item1, page => page.Item2, StringComparer.Ordinal),
        // Moss has no barcode. Its first page is one of a shop that shows no picture. Ash grey has a picture of its own, and the one looked up goes before it.
        new[] { ("vale/moss", new PaintPage { Url = "https://shop.example/moss" }), ("vale/moss", new PaintPage { ImageUrl = "https://other-shop.example/moss.jpg" }), ("brightone/ash-grey", new PaintPage { ImageUrl = "https://shop.example/ash.jpg" }) }
            .ToLookup(page => page.Item1, page => page.Item2, StringComparer.Ordinal),
        Data.Taxonomy);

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
