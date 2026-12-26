namespace WarHub.Catalog.Acquire;

/// <summary>
/// To add one, write a file with its <c>Options</c>, <c>Read</c> and <c>ToRow</c>, and a line here. Copy
/// <see cref="OpenCartPaints"/> when the list says all, <see cref="MrHobby"/> when each product's page adds something. The
/// other readers of pages keep the form of the cursors that are stored for them.
/// </summary>
public static class Readers
{
    /// <summary>Every way we can read a source, by the name its descriptor uses.</summary>
    private static readonly IReadOnlyList<Reader> All =
    [
    ];

    public static Reader? Named(string strategy) => All.FirstOrDefault(reader => reader.Strategy == strategy);
}
