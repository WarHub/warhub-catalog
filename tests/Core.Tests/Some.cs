namespace WarHub.Catalog.Core.Tests;

/// <summary>Records with their required fields filled.</summary>
internal static class Some
{
    public static Paint Paint(string name, string set = "Base", string? code = null) => new()
    {
        Name = name, Id = $"b/{Slug.Paint(name)}", Status = Status.Current, Role = Role.Colour, FirstSeen = new(2026, 1, 1), ProductCode = code,
        Details = new() { Set = set, Hex = "", Type = "acrylic" },
    };

    public static Product Product(string id) =>
        new() { Id = id, Name = id, Status = Status.Current, Evidence = ["s:1"] };

    public static BrandFile Brand(string slug, params Paint[] paints) => new() { Brand = slug, BrandSlug = slug, Source = "s", License = "l", Paints = paints };
}
