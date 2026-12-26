using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>What the harvest says of each of the given paints. Two bottles under one name must not get each other's facts.</summary>
internal sealed class StatedFacts(Brand brand, IReadOnlyList<Draft> drafts)
{
    private readonly PaintIndex index = new([.. drafts.Select(draft => draft.Paint)]);
    private readonly ILookup<PaintKey, Addition> additions = brand.Harvest.Additions.ToLookup(addition => brand.Decisions.NameOf(new(addition.Name, addition.Set, addition.ProductCode)));

    /// <summary>The entry that means this very paint: by its name, set and code, or by name and set when that is clear.</summary>
    public Enrichment? EntryOf(Paint paint)
    {
        var key = PaintKey.Of(paint);
        if (!ReferenceEquals(index.Meant(key), paint)) return null;
        return brand.Entries.GetValueOrDefault(key)
            ?? (brand.Entries.GetValueOrDefault(key.WithoutCode) is { } entry && ReferenceEquals(index.Meant(key with { Code = entry.Sku }), paint) ? entry : null);
    }

    /// <summary>What kind of paint its maker says it is, by the addition it came from and by its entry.</summary>
    public StatedKind KindOf(Paint paint)
    {
        var (addition, entry) = (additions[PaintKey.Of(paint)].FirstOrDefault(), EntryOf(paint));
        return new(addition?.Type ?? entry?.Type, addition?.Finish ?? entry?.Finish, addition?.Metallic ?? entry?.Metallic);
    }
}

internal readonly record struct StatedKind(string? Type, string? Finish, bool? Metallic)
{
    public bool? IsMetallic => Metallic ?? (Finish is null ? null : Finish == Kinds.Metallic);
}
