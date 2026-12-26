using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>The hints that say the same in every reader of a paint maker's site.</summary>
internal static class PaintHints
{
    /// <summary>
    /// A paint, and the ranges that list it, in the order in which we read them: the first is its <c>line</c>. Where there
    /// are more, <c>lines</c> names them all.
    /// </summary>
    public static Hints InLines(IEnumerable<string> lines)
    {
        var names = lines.ToArray();
        return new() { ["category"] = "paint", ["line"] = names[0], ["lines"] = names.Length > 1 ? names.Order(StringComparer.Ordinal).ToArray() : null };
    }
}
