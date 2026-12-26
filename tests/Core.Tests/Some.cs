namespace WarHub.Catalog.Core.Tests;

/// <summary>Records with their required fields filled.</summary>
internal static class Some
{
    public static Paint Paint(string name, string set = "Base", string? code = null) => new()
    {
        Name = name, Id = $"b/{Slug.Paint(name)}", Category = "paint", Status = Status.Current, Availability = "available", Role = Role.Colour, FirstSeen = new(2026, 1, 1), ProductCode = code,
        Details = new() { Set = set, R = 0, G = 0, B = 0, Hex = "", Type = "acrylic" },
    };

    public static Product Product(string id) =>
        new() { Id = id, Name = id, Manufacturer = id.Split('/')[0], Status = Status.Current, FirstSeen = new(2026, 1, 1), Evidence = ["s:1"] };

    public static BrandFile Brand(string slug, params Paint[] paints) => new() { Brand = slug, BrandSlug = slug, Source = "s", License = "l", Paints = paints };
}
