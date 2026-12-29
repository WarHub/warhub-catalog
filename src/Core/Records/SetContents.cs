namespace WarHub.Catalog.Core;

/// <summary>What a boxed set holds: the paints that were found, and what the box lists beyond them.</summary>
public sealed record BoxedSet
{
    public required string Name { get; init; }
    public required ContentsFrom From { get; init; }
    public IReadOnlyList<SetMember> Members { get; init; } = [];
    public IReadOnlyList<UnresolvedMember> Unresolved { get; init; } = [];
}

/// <param name="Ref">The code or name that the box's source prints.</param>
/// <param name="ResolvedBy">Null when the box's own code led to the paint.</param>
/// <param name="StatedName">The name that led to it.</param>
/// <param name="Quantity">Null when the source does not say how many.</param>
public sealed record SetMember(string PaintId, string Ref, int? Quantity, string? ResolvedBy, string? StatedName);

public sealed record UnresolvedMember(string Ref, string Reason);
