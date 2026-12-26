using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

/// <summary>Rows and barcodes that are short to write.</summary>
internal static class TradeRows
{
    public static TradeRow Row(SheetKind kind, string? code, string? name = "KNIGHTS") => new()
    {
        Workbook = "Book.xlsx", Sheet = kind.Name, Kind = kind, Uploaded = "", Code = code, Name = name, Retail = new Map<decimal>(),
    };

    public static TradeRow Row(SheetKind kind, string code, DateOnly inForce, string currency, decimal price) =>
        Row(kind, code) with { InForce = inForce, Retail = new Map<decimal> { [currency] = price } };

    /// <summary>The barcode of a made-up product.</summary>
    public static string Ean(int number) => WithCheckDigit($"5011921{number:00000}");

    /// <summary>The barcode of a case holds the code of its packs.</summary>
    public static string Case(string pack) => WithCheckDigit(pack);

    private static string WithCheckDigit(string digits) => digits + Barcode.CheckDigit(digits);
}
