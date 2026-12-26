namespace WarHub.Catalog.Core;

/// <summary><c>catalog/set-contents/&lt;maker&gt;.yaml</c>, under the maker's slug: which paints its boxed sets hold.</summary>
public sealed record SetContentsFile
{
    public required SetCounts Counts { get; init; }
    /// <summary>By the id of the product.</summary>
    public required IReadOnlyDictionary<string, BoxedSet> Sets { get; init; }
}

public sealed record SetCounts(int Sets, int Refs, int Members, int Unresolved, int Quantified);

public sealed record BoxedSet
{
    public required string Name { get; init; }
    /// <summary>The paint brand it was searched in.</summary>
    public required string Brand { get; init; }
    public required ContentsFrom From { get; init; }
    public IReadOnlyList<SetMember> Members { get; init; } = [];
    public IReadOnlyList<UnresolvedMember> Unresolved { get; init; } = [];
}

public sealed record SetMember
{
    /// <summary>The code or name that the box's source prints.</summary>
    public required string Ref { get; init; }
    public required string Brand { get; init; }
    /// <summary><c>Name|Set</c>.</summary>
    public required string Paint { get; init; }
    /// <summary>Empty for a paint without a code.</summary>
    public required string ProductCode { get; init; }
    public string? ResolvedBy { get; init; }
    public string? StatedName { get; init; }
    public int? Quantity { get; init; }
}

public sealed record UnresolvedMember(string Ref, string Reason);
