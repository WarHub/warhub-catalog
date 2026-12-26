using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>The barcodes in Games Workshop's trade files: its own, and those of books.</summary>
public static class GwBarcode
{
    private static readonly string[] Prefixes = ["5011921", "978", "979"];

    /// <summary>The cell's 13 digits, when they are a barcode that Games Workshop may have given out.</summary>
    public static string? Read(string? cell) =>
        Barcode.Digits(cell) is { Length: 13 } digits && HasPrefix(digits) ? Barcode.Canonical(digits) : null;

    /// <summary>The same for a row about a single product, whose cell may have lost its last digit.</summary>
    public static string? ReadOrRebuild(string? cell, out bool rebuilt)
    {
        var digits = Barcode.Digits(cell);
        rebuilt = digits is { Length: 12 } && HasPrefix(digits);
        return rebuilt ? Read(digits + Barcode.CheckDigit(digits!)) : Read(digits);
    }

    /// <summary>The 14 digits on a case of packs: the pack's own code and a check digit.</summary>
    public static string? Case(string? cell) =>
        Barcode.Digits(cell) is { Length: 14 } digits && Barcode.CheckDigit(digits[..^1]) == digits[^1] ? digits : null;

    private static bool HasPrefix(string digits) => Prefixes.Any(prefix => digits.StartsWith(prefix, StringComparison.Ordinal));
}
