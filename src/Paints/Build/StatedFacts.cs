using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>What the harvest says of each of the given paints. Two bottles under one name must not get each other's facts.</summary>
internal sealed class StatedFacts(Brand brand, IReadOnlyList<Draft> drafts)
{
    private readonly PaintIndex index = new([.. drafts.Select(draft => draft.Paint)]);
    private readonly ILookup<PaintKey, (PaintKey Key, Addition Addition)> additions = brand.Harvest.Additions
        .Select(addition => (Key: brand.Decisions.NameOf(new(addition.Name, addition.Set, addition.ProductCode)), addition)).ToLookup(added => added.Key.WithoutCode);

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
        // The list may know a code that the maker's page leaves out.
        var (key, named) = (PaintKey.Of(paint), additions[PaintKey.NameAndSetOf(paint)].ToList());
        var addition = named.Find(added => added.Key == key).Addition ?? named.Find(added => added.Key.Code is null).Addition;
        var entry = EntryOf(paint);
        return new(addition?.Type ?? entry?.Type, addition?.Finish ?? entry?.Finish, addition?.Metallic ?? entry?.Metallic, addition?.Opacity ?? entry?.Opacity);
    }
}

internal readonly record struct StatedKind(string? Type, string? Finish, bool? Metallic, Opacity? Opacity)
{
    public bool? IsMetallic => Metallic ?? (Finish is null ? null : Finish == Kinds.Metallic);
}
